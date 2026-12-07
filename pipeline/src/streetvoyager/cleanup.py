"""Bake hand cleanup into a new scene folder: remove floaters from the background and drop badly reconstructed objects.

A cut file (JSON) lists what to remove from the background:

    {"cuts": [{"shape": [[x, y, z], ...], "path": [[x, y, z], ...]}, ...],   # volumes: a shape swept along a path
                                                                          # (points may also be {"x", "y", "z"})
     "remove": [x, y, z, x, y, z, ...],                                    # single splats, by their centres
     "removeTolerance": 0.03}

Coordinates are the background PLY's own (Unity: x right, y up, z forward, metres). A volume is the cross-section
`shape` riding along `path` with its centre on it, turned to face along each segment and kept upright; a splat is
inside when it lies inside the shape in the plane across some segment. Each listed centre removes the nearest
background splat within the tolerance. The input scene folder is never changed.
"""

from __future__ import annotations

import json
import shutil
from pathlib import Path

import numpy as np
from scipy.spatial import cKDTree

from . import ply_io
from .scene_manifest import SceneManifest

UP = np.array([0.0, 1.0, 0.0])


def _frame(forward: np.ndarray, fallback_side: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    side = np.cross(UP, forward)
    n = np.linalg.norm(side)
    side = fallback_side if n < 1e-3 else side / n
    up = np.cross(forward, side)
    return side, up / np.linalg.norm(up)


def _inside_polygon(poly: np.ndarray, x: np.ndarray, y: np.ndarray) -> np.ndarray:
    """Even-odd rule, vectorised over points."""
    inside = np.zeros(x.shape, bool)
    j = len(poly) - 1
    for i in range(len(poly)):
        xi, yi = poly[i]
        xj, yj = poly[j]
        crosses = (yi > y) != (yj > y)
        with np.errstate(divide="ignore", invalid="ignore"):
            x_at = (xj - xi) * (y - yi) / (yj - yi) + xi
        inside ^= crosses & (x < x_at)
        j = i
    return inside


def volume_mask(points: np.ndarray, shape: np.ndarray, path: np.ndarray) -> np.ndarray:
    """True for the points inside the shape swept along the path."""
    mask = np.zeros(len(points), bool)
    if len(shape) < 3 or len(path) < 2:
        return mask
    centre = shape.mean(axis=0)
    # the shape's plane (Newell's normal), facing along the path's first step
    nxt = np.roll(shape, -1, axis=0)
    normal = np.array(
        [
            np.sum((shape[:, 1] - nxt[:, 1]) * (shape[:, 2] + nxt[:, 2])),
            np.sum((shape[:, 2] - nxt[:, 2]) * (shape[:, 0] + nxt[:, 0])),
            np.sum((shape[:, 0] - nxt[:, 0]) * (shape[:, 1] + nxt[:, 1])),
        ]
    )
    first = path[1] - path[0]
    first = first / np.linalg.norm(first)
    normal = first if np.dot(normal, normal) < 1e-12 else normal / np.linalg.norm(normal)
    if np.dot(normal, first) < 0:
        normal = -normal
    helper = np.array([1.0, 0.0, 0.0]) if abs(np.dot(normal, [1.0, 0.0, 0.0])) < 0.9 else np.array([0.0, 0.0, 1.0])
    any_side = np.cross(normal, helper)
    side0, up0 = _frame(normal, any_side / np.linalg.norm(any_side))
    d = shape - centre
    poly = np.stack([d @ side0, d @ up0], axis=1)
    radius = float(np.max(np.linalg.norm(poly, axis=1)))

    last_side = side0
    n = len(path) - 1
    for s in range(n):
        a, b = path[s], path[s + 1]
        seg = b - a
        length = float(np.linalg.norm(seg))
        t = seg / length if length > 1e-6 else first
        side, up = _frame(t, last_side)
        last_side = side
        before = radius if s > 0 else 0.0
        after = radius if s < n - 1 else 0.0
        lo, hi = np.minimum(a, b) - radius * 1.01, np.maximum(a, b) + radius * 1.01
        near = np.all((points >= lo) & (points <= hi), axis=1) & ~mask
        idx = np.nonzero(near)[0]
        if len(idx) == 0:
            continue
        rel = points[idx] - a
        along = rel @ t
        ok = (along >= -before) & (along <= length + after)
        idx, rel = idx[ok], rel[ok]
        mask[idx[_inside_polygon(poly, rel @ side, rel @ up)]] = True
    return mask


def _points(values) -> np.ndarray:
    """[[x, y, z], ...] or Unity's [{"x": .., "y": .., "z": ..}, ...] as an (N, 3) array."""
    return np.array([[v["x"], v["y"], v["z"]] if isinstance(v, dict) else v for v in values], float).reshape(-1, 3)


def cut_mask(points: np.ndarray, cut_file: str | Path) -> tuple[np.ndarray, dict]:
    """Which points the cut file removes, and how many each part removed."""
    spec = json.loads(Path(cut_file).read_text(encoding="utf-8-sig"))  # files saved by C# start with a BOM
    mask = np.zeros(len(points), bool)
    by_volume = 0
    for c in spec.get("cuts", []):
        m = volume_mask(points, _points(c["shape"]), _points(c["path"]))
        by_volume += int((m & ~mask).sum())
        mask |= m
    listed = np.asarray(spec.get("remove", []), float).reshape(-1, 3)
    matched = 0
    if len(listed):
        tolerance = float(spec.get("removeTolerance", 0.03))
        dist, nearest = cKDTree(points).query(listed, distance_upper_bound=tolerance)
        found = nearest[np.isfinite(dist)]
        matched = len(found)
        mask[found] = True
    return mask, {
        "volumes": len(spec.get("cuts", [])),
        "by_volume": by_volume,
        "listed": len(listed),
        "listed_found": matched,
    }


def cleanup(
    scene: str | Path,
    out_root: str | Path,
    name: str,
    *,
    cuts: str | Path | None = None,
    drop: tuple[str, ...] = (),
    log=print,
) -> SceneManifest:
    """Copy `scene` to `<out_root>/<name>` with the cut floaters removed and the `drop` objects left out."""
    scene, out = Path(scene), Path(out_root) / name
    if out.exists():
        raise FileExistsError(f"{out} exists: choose a new --name (scenes are never overwritten)")
    m = SceneManifest.load(scene)
    unknown = set(drop) - {o.id for o in m.objects}
    if unknown:
        raise ValueError(f"no objects named {sorted(unknown)} in {scene}")
    if cuts:
        json.loads(Path(cuts).read_text(encoding="utf-8-sig"))  # fail on a bad cut file before copying anything
    shutil.copytree(scene, out)
    m.name = name

    if cuts:
        h, data = ply_io.read(scene / m.background.file)
        xyz = data[:, [h.properties.index(k) for k in ("x", "y", "z")]].astype(np.float64)
        remove, stats = cut_mask(xyz, cuts)
        ply_io.write(out / m.background.file, h.properties, data[~remove])
        m.background.splats = int((~remove).sum())
        log(
            f"cuts: {stats['volumes']} volumes removed {stats['by_volume']:,}; {stats['listed_found']:,} of "
            f"{stats['listed']:,} listed splats found; background {len(xyz):,} -> {m.background.splats:,}"
        )

    if drop:
        for o in [o for o in m.objects if o.id in drop]:
            (out / o.file).unlink()
        m.objects = [o for o in m.objects if o.id not in drop]
        if m.tracks:
            tracks_path = out / m.tracks
            t = json.loads(tracks_path.read_text(encoding="utf-8-sig"))
            t["objects"] = [tr for tr in t.get("objects", []) if tr.get("name") not in drop]
            tracks_path.write_text(json.dumps(t))
        log(f"dropped {', '.join(drop)}")

    m.save(out)
    problems = m.validate(out)
    if problems:
        raise ValueError(f"{out} failed validation:\n" + "\n".join(problems))
    log(f"scene '{name}': background {m.background.splats:,} splats, {len(m.objects)} objects -> {out}")
    return m
