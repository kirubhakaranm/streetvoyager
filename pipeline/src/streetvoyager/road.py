"""Road cleanup: remove the haze floating over the road, keep what really stands there.

Reconstructions fill the air over the road with faint, often upright Gaussians (they explain view-dependent
reflections and moving things for the training cameras); in VR they read as fog along the roadway. The road
follows the recorded drive (ego.json), with the ground found as in `trim`. Removed:
  lane   within `lane` metres of the path, `low`..`lane_top` metres above the ground: anything (nothing permanent
         stands in the lane at that height; overhanging trees above `lane_top` stay)
  side   from `lane` to `side` metres, `low`..`side_top` above the ground: faint splats (opacity < `faint`)
         at least `clearance` metres from anything solid, so the soft edges of bushes, trees and walls stay
  upright in the road layer itself (centre below `low`), within `side` metres: faint, long Gaussians standing up
         (longest axis within ~45 degrees of vertical, longer than `upright_len`): haze rising off the road
Kept always: solid upright structures (lampposts, poles, sign posts, trunks): `cell`-sized columns whose opaque
splats rise from near the ground (below 0.5 m) through more than `column` metres (a tree's canopy over the lane
does not count: it does not reach the ground).
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

from . import ply_io
from .trim import _nearest_path_index


def _keys(ijk: np.ndarray) -> np.ndarray:
    ijk = ijk.astype(np.int64) + 1_000_000
    return (ijk[:, 0] << 42) | (ijk[:, 1] << 21) | ijk[:, 2]


def road_clean(
    src: str | Path,
    dst: str | Path,
    *,
    ego: str | Path,
    lane: float = 2.0,
    side: float = 6.0,
    low: float = 0.3,
    lane_top: float = 2.2,
    side_top: float = 3.0,
    faint: float = 0.25,
    clearance: float = 0.3,
    cell: float = 0.3,
    column: float = 1.0,
    upright_len: float = 0.15,
    near: float = 10.0,
) -> dict:
    h, d = ply_io.read(src)
    c = {k: i for i, k in enumerate(h.properties)}
    xyz = d[:, [c["x"], c["y"], c["z"]]].astype(np.float64)
    op = 1 / (1 + np.exp(-d[:, c["opacity"]]))
    path = np.array(json.loads(Path(ego).read_text())["pos"], np.float64).reshape(-1, 3)
    path = path[:: max(1, len(path) // 200)]
    idx = _nearest_path_index(xyz[:, [0, 2]], path[:, [0, 2]])
    rel = xyz[:, 1] - path[idx, 1]
    lat = np.hypot(*(xyz[:, [0, 2]] - path[idx][:, [0, 2]]).T)
    # the road: the most populated 10 cm layer near the path (as in trim)
    hist, edges = np.histogram(rel[lat < near], bins=np.arange(-3.0, 1.0, 0.1))
    height = rel - (edges[hist.argmax()] + 0.05)

    # solid upright structures: columns of opaque splats from near the ground up through more than `column` metres
    solid = (op > 0.6) & (lat < side + 1) & (height > low / 2) & (height < 4)
    col = np.floor(xyz[:, [0, 2]] / cell).astype(np.int64)
    ckey = col[:, 0] * 2_000_003 + col[:, 1]
    u, inv = np.unique(ckey[solid], return_inverse=True)
    lo = np.full(len(u), np.inf)
    hi = np.full(len(u), -np.inf)
    np.minimum.at(lo, inv, height[solid])
    np.maximum.at(hi, inv, height[solid])
    poles = u[(lo < 0.5) & (hi - lo > column) & (np.bincount(inv) >= 30)]
    protect = np.isin(ckey, poles)

    # how upright each Gaussian's longest axis is (|world-up component|)
    sc = d[:, [c["scale_0"], c["scale_1"], c["scale_2"]]]
    q = d[:, [c["rot_0"], c["rot_1"], c["rot_2"], c["rot_3"]]].astype(np.float64)
    w, x, y, z = (q / np.linalg.norm(q, axis=1, keepdims=True)).T
    up = np.stack([2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)], 1)  # rotation matrix row y
    longest = sc.argmax(1)
    upright = np.abs(up[np.arange(len(d)), longest]) > 0.7
    long_ = np.exp(sc.max(1)) > upright_len

    lane_rm = (lat < lane) & (height > low) & (height < lane_top)
    rise_rm = (lat < side) & (height > -low) & (height <= low) & upright & long_ & (op < 0.5)
    side_rm = (lat >= lane) & (lat < side) & (height > low) & (height < side_top) & (op < faint)
    if side_rm.any():
        # ...only away from anything solid (the road surface itself does not count): no opaque splat in the
        # surrounding 3 x 3 x 3 cells
        vox = np.floor(xyz / clearance).astype(np.int64)
        opaque = np.unique(_keys(vox[(op > 0.5) & (lat < side + 1) & (height > 0.2)]))
        cand = np.flatnonzero(side_rm)
        near_solid = np.zeros(len(cand), bool)
        for dx in (-1, 0, 1):
            for dy in (-1, 0, 1):
                for dz in (-1, 0, 1):
                    near_solid |= np.isin(_keys(vox[cand] + [dx, dy, dz]), opaque)
        side_rm[cand[near_solid]] = False
    remove = (lane_rm | side_rm | rise_rm) & ~protect
    ply_io.write(dst, h.properties, d[~remove])
    return {
        "input": len(d),
        "output": int((~remove).sum()),
        "lane": int((lane_rm & ~protect).sum()),
        "side": int((side_rm & ~protect).sum()),
        "rising": int((rise_rm & ~protect).sum()),
        "protected": int(protect.sum()),
    }
