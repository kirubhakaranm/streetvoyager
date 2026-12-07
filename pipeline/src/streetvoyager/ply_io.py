"""Reading, validating and writing 3D Gaussian Splatting PLY files (binary little-endian, float32 properties)."""

from __future__ import annotations

from dataclasses import dataclass
from pathlib import Path

import numpy as np

# properties every 3DGS PLY must have (normals and f_rest_* are optional)
REQUIRED = (
    ["x", "y", "z", "f_dc_0", "f_dc_1", "f_dc_2", "opacity"]
    + [f"scale_{i}" for i in range(3)]
    + [f"rot_{i}" for i in range(4)]
)


class PlyError(ValueError):
    pass


@dataclass
class PlyHeader:
    path: Path
    vertex_count: int
    properties: list[str]
    data_offset: int

    @property
    def sh_degree(self) -> int:
        """Spherical-harmonics degree from the number of f_rest_* properties (0, 3, 8 or 15 per channel)."""
        rest = sum(1 for p in self.properties if p.startswith("f_rest_")) // 3
        return {0: 0, 3: 1, 8: 2, 15: 3}.get(rest, -1)

    def missing(self) -> list[str]:
        return [p for p in REQUIRED if p not in self.properties]


def read_header(path: str | Path) -> PlyHeader:
    path = Path(path)
    with open(path, "rb") as f:
        if f.readline().strip() != b"ply":
            raise PlyError(f"{path.name}: not a PLY file")
        fmt, count, props = None, None, []
        in_vertex = False
        while True:
            line = f.readline()
            if not line:
                raise PlyError(f"{path.name}: header has no end_header")
            tokens = line.decode("ascii", "replace").split()
            if not tokens:
                continue
            if tokens[0] == "format":
                fmt = tokens[1]
            elif tokens[0] == "element":
                in_vertex = tokens[1] == "vertex"
                if in_vertex:
                    count = int(tokens[2])
            elif tokens[0] == "property" and in_vertex:
                if tokens[1] != "float":
                    raise PlyError(f"{path.name}: property '{tokens[-1]}' is {tokens[1]}, expected float")
                props.append(tokens[-1])
            elif tokens[0] == "end_header":
                break
        if fmt != "binary_little_endian":
            raise PlyError(f"{path.name}: format is {fmt}, expected binary_little_endian")
        if count is None:
            raise PlyError(f"{path.name}: no vertex element")
        return PlyHeader(path, count, props, f.tell())


def validate(path: str | Path) -> PlyHeader:
    """Header checks + file size; raises PlyError with a readable message."""
    h = read_header(path)
    missing = h.missing()
    if missing:
        raise PlyError(f"{h.path.name}: not a 3D Gaussian Splatting PLY, missing {', '.join(missing)}")
    if h.sh_degree < 0:
        raise PlyError(f"{h.path.name}: unexpected number of f_rest_* properties")
    expected = h.data_offset + h.vertex_count * len(h.properties) * 4
    actual = h.path.stat().st_size
    if actual < expected:
        raise PlyError(f"{h.path.name}: truncated ({actual} bytes, expected {expected})")
    return h


def read(path: str | Path) -> tuple[PlyHeader, np.ndarray]:
    """All vertex data as an (N, P) float32 array, columns in header order."""
    h = validate(path)
    with open(h.path, "rb") as f:
        f.seek(h.data_offset)
        data = np.fromfile(f, dtype="<f4", count=h.vertex_count * len(h.properties))
    return h, data.reshape(h.vertex_count, len(h.properties))


def write(path: str | Path, properties: list[str], data: np.ndarray) -> None:
    data = np.ascontiguousarray(data, dtype="<f4")
    if data.ndim != 2 or data.shape[1] != len(properties):
        raise ValueError("data must be (N, len(properties))")
    header = ["ply", "format binary_little_endian 1.0", f"element vertex {data.shape[0]}"]
    header += [f"property float {p}" for p in properties] + ["end_header"]
    with open(path, "wb") as f:
        f.write(("\n".join(header) + "\n").encode("ascii"))
        f.write(data.tobytes())
