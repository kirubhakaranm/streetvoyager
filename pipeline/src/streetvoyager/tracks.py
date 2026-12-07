"""Clean up object tracks from reconstructions.

Per-frame object poses refined during training drift and jitter (they also absorb camera pose errors): fine when
each frame is seen from its own camera, but in VR the scene is watched from a fixed place over time, so parked cars
bob up and down and moving cars shake. stabilize():
  parked (start-to-end move below a threshold): one pose for the whole clip (median position, mean rotation), and
          visible in every frame, so parked cars do not pop in and out as the recording car passes
  moving: positions smoothed with a centred moving average, rotations renormalised after averaging
"""

from __future__ import annotations

import json
import math
from pathlib import Path

import numpy as np


def _mean_quat(q):
    q = np.array(q, dtype=float)
    q[(q @ q[0]) < 0] *= -1  # same hemisphere before averaging
    m = q.mean(0)
    return m / np.linalg.norm(m)


def stabilize(
    src: str | Path,
    dst: str | Path,
    *,
    parked_move: float = 1.0,
    window: int = 9,
    static_tokens: set[str] | None = None,
) -> dict:
    """static_tokens: source_tokens known to be stationary (dataset labels); otherwise the move threshold decides."""
    data = json.loads(Path(src).read_text())
    first, last = data.get("first_frame", 0), data.get("last_frame", 0)
    parked = moving = 0
    for o in data["objects"]:
        pos = np.array(o["pos"], dtype=float).reshape(-1, 3)
        rot = np.array(o["rot"], dtype=float).reshape(-1, 4)
        if len(pos) < 2:
            continue
        is_static = (
            (o.get("source_token") in static_tokens) if static_tokens else math.dist(pos[0], pos[-1]) < parked_move
        )
        if is_static:
            p, q = np.median(pos, axis=0), _mean_quat(rot)
            o["frames"] = list(range(first, last + 1))
            o["pos"] = np.tile(p, len(o["frames"])).round(4).tolist()
            o["rot"] = np.tile(q, len(o["frames"])).round(6).tolist()
            o["parked"] = True
            parked += 1
        else:
            k = max(1, min(window, len(pos)) // 2)
            sp = np.array([pos[max(0, i - k) : i + k + 1].mean(0) for i in range(len(pos))])
            sq = np.array([_mean_quat(rot[max(0, i - k) : i + k + 1]) for i in range(len(rot))])
            o["pos"] = sp.round(4).ravel().tolist()
            o["rot"] = sq.round(6).ravel().tolist()
            moving += 1
    Path(dst).write_text(json.dumps(data))
    return {"parked": parked, "moving": moving}
