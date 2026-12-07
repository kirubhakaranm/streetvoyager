"""Fit a generated car (e.g. NVIDIA Asset Harvester's gaussians.ply) into the object frame of a scene folder:
metres, Unity axes (+z front, +y up, +x the car's right), origin at the box centre (docs/scene-format.md).

Asset Harvester writes cars normalised to about unit length in a right-handed frame with +z front and +y up,
so x is mirrored (Unity is left-handed) and the car is scaled to its estimated real size: the median of the
length, width and height ratios (a generated body can be out of proportion, e.g. a truck's box too tall). The output has the
full 3DGS layout (normals and higher SH bands as zeros), which every viewer reads.

Generated cars are not always level (the blue taxi's rear wheels were 17 cm higher than its front ones) and have
faint splats under the tyres. So the car is pitched until its front and rear wheels touch the same height, the
splats below the tyres and well outside the body are dropped, and the box is set from the tyres up: a viewer
that puts the box's bottom on the road then puts the wheels on it.
"""

from __future__ import annotations

from pathlib import Path

import numpy as np

from . import ply_io

_REST = [f"f_rest_{i}" for i in range(45)]
_LAYOUT = [
    "x",
    "y",
    "z",
    "nx",
    "ny",
    "nz",
    "f_dc_0",
    "f_dc_1",
    "f_dc_2",
    *_REST,
    "opacity",
    "scale_0",
    "scale_1",
    "scale_2",
    "rot_0",
    "rot_1",
    "rot_2",
    "rot_3",
]


def fit_car(
    src: str | Path,
    dst: str | Path,
    *,
    size_lwh: tuple[float, float, float],
    mirror_x: bool = True,
    min_opacity: float = 0.02,
) -> dict:
    h, d = ply_io.read(src)
    c = {k: i for i, k in enumerate(h.properties)}
    op = 1 / (1 + np.exp(-d[:, c["opacity"]]))
    d = d[op >= min_opacity]
    op = op[op >= min_opacity]
    xyz = d[:, [c["x"], c["y"], c["z"]]].astype(np.float64)
    solid = xyz[op > 0.3]
    lo, hi = np.percentile(solid, 1, 0), np.percentile(solid, 99, 0)  # the body, not stray floaters
    ext = hi - lo
    s = float(np.median([size_lwh[0] / ext[2], size_lwh[1] / ext[0], size_lwh[2] / ext[1]]))
    xyz = (xyz - (lo + hi) / 2) * s
    rot = d[:, [c["rot_0"], c["rot_1"], c["rot_2"], c["rot_3"]]].astype(np.float64)  # w, x, y, z
    if mirror_x:
        # reflecting x: positions x -> -x; a Gaussian's rotation R -> M R M (M = diag(-1, 1, 1)), i.e. y, z negated
        xyz[:, 0] *= -1
        rot[:, 2] *= -1
        rot[:, 3] *= -1
    xyz, rot, keep, box_lo, box_hi = _level(xyz, rot, op)
    d, op = d[keep], op[keep]
    centre = (box_lo + box_hi) / 2
    xyz -= centre
    out = np.zeros((len(d), len(_LAYOUT)), np.float32)
    o = {k: i for i, k in enumerate(_LAYOUT)}
    out[:, [o["x"], o["y"], o["z"]]] = xyz
    for k in ("f_dc_0", "f_dc_1", "f_dc_2", "opacity"):
        out[:, o[k]] = d[:, c[k]]
    for k in _REST:
        if k in c:
            out[:, o[k]] = d[:, c[k]]
    out[:, [o["scale_0"], o["scale_1"], o["scale_2"]]] = d[:, [c["scale_0"], c["scale_1"], c["scale_2"]]] + np.log(s)
    out[:, [o["rot_0"], o["rot_1"], o["rot_2"], o["rot_3"]]] = rot
    ply_io.write(dst, _LAYOUT, out)
    size = box_hi - box_lo
    return {"splats": len(out), "scale": round(float(s), 4), "size_m": [round(float(v), 3) for v in size]}


def _contact(xyz: np.ndarray, mask: np.ndarray) -> tuple[float, float]:
    """Where the tyres in `mask` touch the ground: (height, position along the car)."""
    y = xyz[mask, 1]
    low = np.percentile(y, 0.5)
    near = mask.copy()
    near[mask] = y < low + 0.03
    return float(low), float(np.median(xyz[near, 2]))


def _level(xyz: np.ndarray, rot: np.ndarray, op: np.ndarray, margin: float = 0.15):
    """Pitch the car (Unity frame: +z front, +y up) so its front and rear wheels touch the same height, then keep
    only splats above the tyres' contact and within `margin` of the body. Returns positions, rotations, the kept
    mask and the body box (lo, hi) with lo.y at the tyres' contact."""
    solid = op > 0.3
    z = xyz[:, 2]
    length = np.percentile(z[solid], 99) - np.percentile(z[solid], 1)
    front = solid & (z > 0.15 * length)
    rear = solid & (z < -0.15 * length)
    if front.sum() > 50 and rear.sum() > 50:
        (yf, zf), (yr, zr) = _contact(xyz, front), _contact(xyz, rear)
        a = np.arctan2(yf - yr, zf - zr)  # the wheels' line is tilted by a: rotating about x by a levels it
        ca, sa = np.cos(a), np.sin(a)
        y, z = xyz[:, 1].copy(), xyz[:, 2].copy()
        xyz[:, 1], xyz[:, 2] = y * ca - z * sa, y * sa + z * ca
        # the same rotation for every Gaussian: q' = q_x(a) * q   (w, x, y, z)
        qw, qx = np.cos(a / 2), np.sin(a / 2)
        w, x, yq, zq = rot.T.copy()
        rot = np.stack([qw * w - qx * x, qw * x + qx * w, qw * yq - qx * zq, qw * zq + qx * yq], 1)
    ground = (
        min(_contact(xyz, front)[0], _contact(xyz, rear)[0])
        if front.sum() > 50 and rear.sum() > 50
        else float(np.percentile(xyz[solid, 1], 0.5))
    )
    lo, hi = np.percentile(xyz[solid], 1, 0), np.percentile(xyz[solid], 99, 0)
    lo[1] = ground
    keep = np.all((xyz >= lo - [margin, 0.01, margin]) & (xyz <= hi + margin), 1)
    return xyz[keep], rot[keep], keep, lo, hi
