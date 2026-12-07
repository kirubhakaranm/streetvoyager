"""Height trim: drop background splats higher than a limit above the ground (tree tops, upper floors, roofs,
high floaters). The renderer sorts every splat for every camera each frame, hidden or not, so only splats
removed from the file make the viewer faster.

The ground follows the recorded drive: the height of the nearest ego pose plus an offset, which is found
from the data (the densest layer of splats near the path, i.e. the road surface).
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from . import ply_io


def _nearest_path_index(xz: np.ndarray, path_xz: np.ndarray, chunk: int = 50_000) -> np.ndarray:
    out = np.empty(len(xz), np.int64)
    for i in range(0, len(xz), chunk):
        d = ((xz[i : i + chunk, None, :] - path_xz[None]) ** 2).sum(2)
        out[i : i + chunk] = d.argmin(1)
    return out


def trim(
    src: str | Path,
    dst: str | Path,
    *,
    ego: str | Path,
    max_height: float = 4.0,
    ground_offset: float | None = None,
    near: float = 10.0,
) -> dict:
    h, d = ply_io.read(src)
    c = {k: i for i, k in enumerate(h.properties)}
    xyz = d[:, [c["x"], c["y"], c["z"]]]
    path = np.array(json.loads(Path(ego).read_text())["pos"], np.float64).reshape(-1, 3)
    path = path[:: max(1, len(path) // 200)]
    idx = _nearest_path_index(xyz[:, [0, 2]], path[:, [0, 2]])
    rel = xyz[:, 1] - path[idx, 1]
    if ground_offset is None:
        # the road: the most populated 10 cm layer within `near` metres of the path, between 3 m below and 1 m above
        close = np.hypot(*(xyz[:, [0, 2]] - path[idx][:, [0, 2]]).T) < near
        hist, edges = np.histogram(rel[close], bins=np.arange(-3.0, 1.0, 0.1))
        ground_offset = float(edges[hist.argmax()] + 0.05)
    height = rel - ground_offset
    keep = height <= max_height
    ply_io.write(dst, h.properties, d[keep])
    return {
        "input": len(d),
        "output": int(keep.sum()),
        "ground_offset": round(ground_offset, 2),
        "max_height": max_height,
    }
