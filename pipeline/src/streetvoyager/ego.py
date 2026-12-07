"""ego.json: the recording vehicle's path (for the driver / drone / bird's-eye views).

Format: {"fps": 10, "frames": [...], "pos": [x, y, z, ...], "rot": [x, y, z, w, ...]} in Unity coordinates,
relative to the scene root, same frame as tracks.json.
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np

# right-handed z-up world (Waymo / nuScenes: x forward, y left, z up) -> Unity (x right, y up, z forward)
TO_UNITY = np.array([[0, -1, 0], [0, 0, 1], [1, 0, 0]], dtype=float)


def matrix_to_quaternion(m: np.ndarray) -> list[float]:
    """Proper rotation matrix -> quaternion (x, y, z, w)."""
    t = np.trace(m)
    if t > 0:
        s = np.sqrt(t + 1.0) * 2
        return [(m[2, 1] - m[1, 2]) / s, (m[0, 2] - m[2, 0]) / s, (m[1, 0] - m[0, 1]) / s, 0.25 * s]
    if m[0, 0] > m[1, 1] and m[0, 0] > m[2, 2]:
        s = np.sqrt(1.0 + m[0, 0] - m[1, 1] - m[2, 2]) * 2
        return [0.25 * s, (m[0, 1] + m[1, 0]) / s, (m[0, 2] + m[2, 0]) / s, (m[2, 1] - m[1, 2]) / s]
    if m[1, 1] > m[2, 2]:
        s = np.sqrt(1.0 + m[1, 1] - m[0, 0] - m[2, 2]) * 2
        return [(m[0, 1] + m[1, 0]) / s, 0.25 * s, (m[1, 2] + m[2, 1]) / s, (m[0, 2] - m[2, 0]) / s]
    s = np.sqrt(1.0 + m[2, 2] - m[0, 0] - m[1, 1]) * 2
    return [(m[0, 2] + m[2, 0]) / s, (m[1, 2] + m[2, 1]) / s, 0.25 * s, (m[1, 0] - m[0, 1]) / s]


def from_poses(poses: np.ndarray, fps: float = 10.0, center: str = "mean") -> dict:
    """poses: (N, 4, 4) vehicle-to-world in a right-handed z-up frame (vehicle x = forward).
    center: 'mean' subtracts the mean position (what Street Gaussians does), 'none' keeps them."""
    poses = np.array(poses, dtype=float)
    if center == "mean":
        poses[:, :3, 3] -= poses[:, :3, 3].mean(axis=0)
    elif center != "none":
        raise ValueError("center must be 'mean' or 'none'")
    pos, rot = [], []
    for p in poses:
        pos += (TO_UNITY @ p[:3, 3]).round(4).tolist()
        rot += np.round(matrix_to_quaternion(TO_UNITY @ p[:3, :3] @ TO_UNITY.T), 6).tolist()
    return {"fps": fps, "frames": list(range(len(poses))), "pos": pos, "rot": rot}


def from_waymo_ego_dir(ego_pose_dir: str | Path, fps: float = 10.0, center: str = "mean") -> dict:
    """Street Gaussians' preprocessed Waymo layout: ego_pose/000000.txt ... (4x4 per frame);
    per-camera files (000000_0.txt) are ignored."""
    files = sorted(p for p in Path(ego_pose_dir).glob("*.txt") if "_" not in p.stem)
    if not files:
        raise FileNotFoundError(f"no frame pose files in {ego_pose_dir}")
    return from_poses(np.stack([np.loadtxt(p) for p in files]), fps, center)


def save(ego: dict, path: str | Path) -> None:
    Path(path).write_text(json.dumps(ego))
