"""Make lighter backgrounds: drop faint / far-away splats, optionally keep only the most visible N.

Works on any 3DGS PLY. If an ego path is given, the corridor is measured from that path (a buffer around
where the vehicle drove); otherwise it is an axis-aligned box from percentiles of the splat positions.
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from . import ply_io


def _distance_to_path(xz: np.ndarray, path_xz: np.ndarray, chunk: int = 20_000) -> np.ndarray:
    """Horizontal distance from each point to a polyline (Unity x / z)."""
    a, b = path_xz[:-1], path_xz[1:]
    ab = b - a
    ab_len2 = np.maximum((ab**2).sum(1), 1e-9)
    out = np.empty(len(xz))
    for i in range(0, len(xz), chunk):
        p = xz[i : i + chunk, None, :]
        t = np.clip(((p - a) * ab).sum(2) / ab_len2, 0, 1)
        proj = a + t[..., None] * ab
        out[i : i + chunk] = np.sqrt(((p - proj) ** 2).sum(2)).min(1)
    return out


def prune(
    src: str | Path,
    dst: str | Path,
    *,
    min_opacity: float = 0.2,
    corridor: float | None = 25.0,
    ego: str | Path | None = None,
    height: tuple[float, float] = (-3.0, 20.0),
    max_splats: int | None = None,
    max_scale: float | None = None,
) -> dict:
    h, d = ply_io.read(src)
    c = {k: i for i, k in enumerate(h.properties)}
    xyz = d[:, [c["x"], c["y"], c["z"]]]
    opacity = 1 / (1 + np.exp(-d[:, c["opacity"]]))
    scale = np.exp(d[:, [c["scale_0"], c["scale_1"], c["scale_2"]]])

    keep = opacity >= min_opacity
    if max_scale:
        # very large flat splats look right only from the training cameras (a painted backdrop) and smear in VR
        keep &= scale.max(1) <= max_scale
    keep &= (xyz[:, 1] >= height[0]) & (xyz[:, 1] <= height[1])
    if corridor:
        if ego:
            e = json.loads(Path(ego).read_text())
            path = np.array(e["pos"]).reshape(-1, 3)[:, [0, 2]]
            keep &= _distance_to_path(xyz[:, [0, 2]], path) <= corridor
        else:
            lo, hi = np.percentile(xyz[:, [0, 2]], [0.5, 99.5], axis=0)
            keep &= np.all((xyz[:, [0, 2]] >= lo) & (xyz[:, [0, 2]] <= hi), axis=1)
    if max_splats and keep.sum() > max_splats:
        importance = opacity * np.cbrt(scale.prod(1))  # visible, sizeable splats first
        idx = np.flatnonzero(keep)
        top = idx[np.argsort(-importance[idx])[:max_splats]]
        keep = np.zeros(len(d), bool)
        keep[top] = True
    ply_io.write(dst, h.properties, d[keep])
    return {"input": int(len(d)), "output": int(keep.sum())}
