"""Shared helpers for exporters: 3DGS PLY writing and frame conversions to Unity.
Includes rotate_gaussians for non-axis-aligned rotations. Quaternions are (w, x, y, z) unless noted; Unity rotations in JSON are (x, y, z, w).
"""

import numpy as np
import torch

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


def unity_pose(R_world, t_world):
    """World-frame actor pose -> Unity localPosition / localRotation (x, y, z, w)."""
    M = A_UNITY @ R_world @ A_UNITY.T
    q = matrix_to_quaternion(torch.tensor(M, dtype=torch.float32)[None])[0].tolist()  # (w, x, y, z)
    return (A_UNITY @ t_world).tolist(), [q[1], q[2], q[3], q[0]]


def rotate_gaussians(R, xyz, rot, sh, t=None):
    """Apply a proper rotation R (3x3, det +1) and optional translation t to Gaussians. Scales are unchanged
    (cov' = R cov R^T keeps the eigenvalues); degree-1 SH rotate like directions, higher bands are zeroed."""
    Rt = torch.as_tensor(R, dtype=xyz.dtype, device=xyz.device)
    xyz = xyz @ Rt.T
    if t is not None:
        xyz = xyz + torch.as_tensor(t, dtype=xyz.dtype, device=xyz.device)
    rot = matrix_to_quaternion(Rt @ quaternion_to_matrix(rot))
    if sh.shape[1] >= 4:
        v = torch.stack([-sh[:, 3], -sh[:, 1], sh[:, 2]], dim=1)
        v = torch.einsum('ij,njc->nic', Rt, v)
        sh = sh.clone()
        sh[:, 1], sh[:, 2], sh[:, 3] = -v[:, 1], v[:, 2], -v[:, 0]
    if sh.shape[1] > 4:
        sh = sh.clone()
        sh[:, 4:] = 0
    return xyz, rot, sh
