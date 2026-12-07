"""
Split a trained Street Gaussians scene into Unity-ready pieces:
    background.ply            static scene (world frame)
    objects/obj_XXX.ply       one per tracked actor, in its own box frame (x length, y width, z height)
    tracks.json               per-frame Unity position/rotation of every actor (for TrackPlayer.cs)
    sky_latlong.png           equirectangular sky (use as a Unity panoramic skybox)
    axes_test.ply             (with --axes_test) coloured axis markers to check orientation in Unity

Run from the street_gaussians repo root after training, e.g.:
    python streetvoyager_export.py --config configs/example/waymo_train_002.yaml mode evaluate
Our own options go before or after; they are stripped before Street Gaussians parses its config:
    --out_dir DIR  --importer_flips_z 0|1  --min_opacity 0.005  --axes_test
"""

import argparse
import json
import os
import shutil
import sys

import numpy as np
import torch

_ours = argparse.ArgumentParser(add_help=False)
_ours.add_argument('--out_dir', default='')
_ours.add_argument(
    '--importer_flips_z',
    type=int,
    default=0,
    help='1 if the Unity importer negates z on import; check with --axes_test',
)
_ours.add_argument('--min_opacity', type=float, default=0.005)
_ours.add_argument('--axes_test', action='store_true')
ARGS, _rest = _ours.parse_known_args()
sys.argv = [sys.argv[0]] + _rest  # leave --config / opts for lib.config

from lib.config import cfg  # noqa: E402  (parses sys.argv on import)
from lib.datasets.dataset import Dataset  # noqa: E402
from lib.models.scene import Scene  # noqa: E402
from lib.models.street_gaussian_model import StreetGaussianModel  # noqa: E402

# Waymo world/ego frame: x forward, y left, z up (right-handed).
# Unity: x right, y up, z forward (left-handed). Signed permutation, det = -1.
A_UNITY = np.array([[0, -1, 0], [0, 0, 1], [1, 0, 0]], dtype=np.float64)
FLIP_Z = np.diag([1.0, 1.0, -1.0])


# Quaternion helpers, (w, x, y, z); keep the input's device/dtype (the repo's versions hard-code cuda/float32).
def quaternion_to_matrix(q):
    w, x, y, z = torch.nn.functional.normalize(q, dim=-1).unbind(-1)
    return torch.stack(
        [
            1 - 2 * (y * y + z * z),
            2 * (x * y - w * z),
            2 * (x * z + w * y),
            2 * (x * y + w * z),
            1 - 2 * (x * x + z * z),
            2 * (y * z - w * x),
            2 * (x * z - w * y),
            2 * (y * z + w * x),
            1 - 2 * (x * x + y * y),
        ],
        -1,
    ).reshape(q.shape[:-1] + (3, 3))


def matrix_to_quaternion(R):
    """Shepperd's method: pick the largest of w, x, y, z to divide by, for numerical stability."""
    m = R.reshape(-1, 3, 3)
    t = torch.stack(
        [
            1 + m[:, 0, 0] + m[:, 1, 1] + m[:, 2, 2],
            1 + m[:, 0, 0] - m[:, 1, 1] - m[:, 2, 2],
            1 - m[:, 0, 0] + m[:, 1, 1] - m[:, 2, 2],
            1 - m[:, 0, 0] - m[:, 1, 1] + m[:, 2, 2],
        ],
        -1,
    )
    s = 2 * t.clamp_min(1e-12).sqrt()  # 4 * the chosen component
    cands = torch.stack(
        [
            torch.stack(
                [
                    s[:, 0] / 4,
                    (m[:, 2, 1] - m[:, 1, 2]) / s[:, 0],
                    (m[:, 0, 2] - m[:, 2, 0]) / s[:, 0],
                    (m[:, 1, 0] - m[:, 0, 1]) / s[:, 0],
                ],
                -1,
            ),
            torch.stack(
                [
                    (m[:, 2, 1] - m[:, 1, 2]) / s[:, 1],
                    s[:, 1] / 4,
                    (m[:, 0, 1] + m[:, 1, 0]) / s[:, 1],
                    (m[:, 0, 2] + m[:, 2, 0]) / s[:, 1],
                ],
                -1,
            ),
            torch.stack(
                [
                    (m[:, 0, 2] - m[:, 2, 0]) / s[:, 2],
                    (m[:, 0, 1] + m[:, 1, 0]) / s[:, 2],
                    s[:, 2] / 4,
                    (m[:, 1, 2] + m[:, 2, 1]) / s[:, 2],
                ],
                -1,
            ),
            torch.stack(
                [
                    (m[:, 1, 0] - m[:, 0, 1]) / s[:, 3],
                    (m[:, 0, 2] + m[:, 2, 0]) / s[:, 3],
                    (m[:, 1, 2] + m[:, 2, 1]) / s[:, 3],
                    s[:, 3] / 4,
                ],
                -1,
            ),
        ],
        1,
    )
    q = cands[torch.arange(m.shape[0]), t.argmax(-1)]
    return q.reshape(R.shape[:-2] + (4,))


def quaternion_raw_multiply(a, b):
    aw, ax, ay, az = a.unbind(-1)
    bw, bx, by, bz = b.unbind(-1)
    return torch.stack(
        [
            aw * bw - ax * bx - ay * by - az * bz,
            aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
        ],
        -1,
    )


def signed_perm_parts(P):
    """For a signed permutation matrix P: column index feeding each output row."""
    return np.abs(P).argmax(axis=1)


def apply_frame(P, xyz, rot, scale, sh):
    """Re-express Gaussians under an orthogonal signed-permutation map P (may include a reflection).
    cov' = P R S^2 R^T P^T = (P R P^T) (P S^2 P^T) (P R P^T)^T, and P S^2 P^T is still diagonal."""
    Pt = torch.tensor(P, dtype=xyz.dtype, device=xyz.device)
    xyz = xyz @ Pt.T
    R = quaternion_to_matrix(rot)  # (N, 3, 3), quats are (w, x, y, z)
    R = Pt @ R @ Pt.T
    rot = matrix_to_quaternion(R)
    scale = scale[:, signed_perm_parts(P)]
    # degree-1 SH: colour = C1 * dot(d, v) with v = (-c3, -c1, c2); v transforms like a direction
    if sh.shape[1] >= 4:
        v = torch.stack([-sh[:, 3], -sh[:, 1], sh[:, 2]], dim=1)  # (N, 3dir, 3rgb)
        v = torch.einsum('ij,njc->nic', Pt, v)
        sh = sh.clone()
        sh[:, 1], sh[:, 2], sh[:, 3] = -v[:, 1], v[:, 2], -v[:, 0]
    if sh.shape[1] > 4:
        print('  note: SH bands above degree 1 are zeroed (not rotated)')
        sh = sh.clone()
        sh[:, 4:] = 0
    return xyz, rot, scale, sh


def write_ply(path, xyz, rot, scale, opacity, sh):
    """Standard 3DGS layout, SH padded to degree 3 (45 f_rest) so any viewer reads it."""
    n = xyz.shape[0]
    shp = torch.zeros((n, 16, 3), dtype=sh.dtype, device=sh.device)
    shp[:, : sh.shape[1]] = sh[:, :16]
    f_dc = shp[:, 0, :]
    f_rest = shp[:, 1:, :].transpose(1, 2).reshape(n, -1)
    opacity = opacity.clamp(1e-6, 1 - 1e-6)
    cols = [
        xyz,
        torch.zeros_like(xyz),
        f_dc,
        f_rest,
        torch.log(opacity / (1 - opacity)),
        torch.log(scale.clamp_min(1e-8)),
        torch.nn.functional.normalize(rot, dim=-1),
    ]
    data = torch.cat(cols, dim=1).float().cpu().numpy()
    names = (
        ['x', 'y', 'z', 'nx', 'ny', 'nz', 'f_dc_0', 'f_dc_1', 'f_dc_2']
        + [f'f_rest_{i}' for i in range(45)]
        + ['opacity', 'scale_0', 'scale_1', 'scale_2']
        + ['rot_0', 'rot_1', 'rot_2', 'rot_3']
    )
    header = ['ply', 'format binary_little_endian 1.0', f'element vertex {n}']
    header += [f'property float {k}' for k in names] + ['end_header']
    with open(path, 'wb') as f:
        f.write(('\n'.join(header) + '\n').encode('ascii'))
        f.write(data.astype('<f4').tobytes())


def axes_test(path, P):
    """Red line +x (forward), green +y (left), blue +z (up), 5 m each, in the Waymo world frame."""
    pts, cols = [], []
    for axis, rgb in enumerate([(1, 0, 0), (0, 1, 0), (0, 0, 1)]):
        for t in np.linspace(0.2, 5.0, 200):
            p = np.zeros(3)
            p[axis] = t
            pts.append(p)
            cols.append(rgb)
    xyz = torch.tensor(np.array(pts), dtype=torch.float32)
    n = xyz.shape[0]
    sh = torch.zeros((n, 1, 3))
    sh[:, 0] = (torch.tensor(np.array(cols), dtype=torch.float32) - 0.5) / 0.28209479177387814
    rot = torch.tensor([[1.0, 0, 0, 0]]).repeat(n, 1)
    scale = torch.full((n, 3), 0.05)
    xyz, rot, scale, sh = apply_frame(P, xyz, rot, scale, sh)
    write_ply(path, xyz, rot, scale, torch.full((n, 1), 0.99), sh)


def unity_pose(R_world, t_world):
    """World-frame actor pose -> Unity localPosition / localRotation (x, y, z, w)."""
    M = A_UNITY @ R_world @ A_UNITY.T
    q = matrix_to_quaternion(torch.tensor(M, dtype=torch.float32)[None])[0].tolist()  # (w, x, y, z)
    return (A_UNITY @ t_world).tolist(), [q[1], q[2], q[3], q[0]]


@torch.no_grad()
def main():
    P = FLIP_Z @ A_UNITY if ARGS.importer_flips_z else A_UNITY  # world -> coordinates written to the PLY
    out_dir = ARGS.out_dir or os.path.join(cfg.model_path, 'unity_export')
    os.makedirs(os.path.join(out_dir, 'objects'), exist_ok=True)

    if ARGS.axes_test:
        axes_test(os.path.join(out_dir, 'axes_test.ply'), P)
        print('wrote', os.path.join(out_dir, 'axes_test.ply'))

    dataset = Dataset()
    gaussians = StreetGaussianModel(dataset.scene_info.metadata)
    Scene(gaussians=gaussians, dataset=dataset)  # loads the trained checkpoint (mode evaluate)
    cameras = sorted(dataset.train_cameras[1] + dataset.test_cameras[1], key=lambda c: c.meta['frame'])

    # ---- background (already in world frame) ----
    bg = gaussians.background
    keep = bg.get_opacity[:, 0] >= ARGS.min_opacity
    xyz, rot, scale, sh = apply_frame(
        P, bg.get_xyz[keep], bg.get_rotation[keep], bg.get_scaling[keep], bg.get_features[keep]
    )
    write_ply(os.path.join(out_dir, 'background.ply'), xyz, rot, scale, bg.get_opacity[keep], sh)
    print(f'background.ply: {xyz.shape[0]:,} Gaussians')

    # ---- one camera per frame, for pose lookup ----
    frame_cam = {}
    for cam in cameras:
        f = cam.meta['frame']
        if f not in frame_cam or cam.meta['cam'] < frame_cam[f].meta['cam']:
            frame_cam[f] = cam
    frames = sorted(frame_cam)

    objects = []
    for name in gaussians.obj_list:
        obj = getattr(gaussians, name)
        keep = obj.get_opacity[:, 0] >= ARGS.min_opacity
        if keep.sum() == 0:
            continue
        mid = (obj.start_frame + obj.end_frame) // 2  # appearance is time-varying; take the middle
        feats = obj.get_features_fourier(mid)[keep]
        xyz, rot, scale, sh = apply_frame(P, obj.get_xyz[keep], obj.get_rotation[keep], obj.get_scaling[keep], feats)
        write_ply(os.path.join(out_dir, 'objects', f'{name}.ply'), xyz, rot, scale, obj.get_opacity[keep], sh)

        track = {'name': name, 'cls': str(obj.obj_class), 'frames': [], 'pos': [], 'rot': []}
        for f in frames:
            if not (obj.start_frame <= f <= obj.end_frame):
                continue
            cam = frame_cam[f]
            # (w,x,y,z) and xyz in the ego frame; the repo may return them with an extra leading dim
            q_ego = gaussians.actor_pose.get_tracking_rotation(obj.track_id, cam).reshape(4)
            t_ego = gaussians.actor_pose.get_tracking_translation(obj.track_id, cam).reshape(3)
            E = cam.ego_pose
            q_world = quaternion_raw_multiply(matrix_to_quaternion(E[:3, :3][None]), q_ego[None])[0]
            t_world = (E[:3, :3] @ t_ego + E[:3, 3]).cpu().numpy().astype(np.float64)
            R_world = quaternion_to_matrix(q_world[None])[0].cpu().numpy().astype(np.float64)
            pos, qu = unity_pose(R_world, t_world)
            track['frames'].append(int(f))
            track['pos'] += pos
            track['rot'] += qu
        if len(track['frames']) > 0:
            objects.append(track)
        print(f'{name}: {int(keep.sum()):,} Gaussians, {len(track["frames"])} frames, class {track["cls"]}')

    with open(os.path.join(out_dir, 'tracks.json'), 'w') as f:
        json.dump({'fps': 10.0, 'first_frame': int(frames[0]), 'last_frame': int(frames[-1]), 'objects': objects}, f)

    sky = os.path.join(cfg.model_path, 'sky_latlong.png')
    if os.path.exists(sky):
        shutil.copy(sky, out_dir)
    print('exported to', out_dir)


if __name__ == '__main__':
    main()
