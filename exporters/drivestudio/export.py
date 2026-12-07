"""Export a trained DriveStudio (OmniRe / StreetGS) nuScenes model for Unity, in the layout `streetvoyager ingest` reads:
    background.ply            static scene (Background node)
    objects/obj_XXX.ply       one per vehicle (RigidNodes), in its own box frame (Unity: +z forward, +x right)
    tracks.json               per-frame Unity pose of every vehicle, 10 Hz
    ego.json                  recording vehicle's path (driver / drone / bird's-eye views)
    sky_latlong.png           the learned sky (EnvLight cube map) as an equirectangular image for Skybox/Panoramic

Frames: DriveStudio trains in the frame of the front camera at the first timestep (OpenCV: x right, y down,
z forward), which is tilted with the camera. We move everything into the ego frame at t=0 (x forward, y left,
z up; ground level) with CAM_FRONT's calibration, then into Unity (x right, y up, z forward) with A_UNITY.
Pedestrians (Deformable / SMPL nodes) are not exported.

Run in the DriveStudio environment (PYTHONPATH = repo root), on the GPU machine:
    python export.py --ckpt runs/parking/nusc0916/checkpoint_final.pth \
        --nusc_root data/nuscenes/raw --scene scene-0916 --out_dir /workspace/export/nusc_0916
"""

import argparse
import json
import math
import os
import sys
from pathlib import Path

import numpy as np
import torch
from omegaconf import OmegaConf
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "common"))
from splat_io import A_UNITY, apply_frame, quaternion_to_matrix, rotate_gaussians, unity_pose, write_ply  # noqa: E402

C0 = 0.28209479177387814
# nuScenes category -> class name used by streetvoyager ingest (car_01, truck_01, ...)
CLASS_OF = {
    "vehicle.car": "vehicle",
    "vehicle.emergency.police": "vehicle",
    "vehicle.emergency.ambulance": "vehicle",
    "vehicle.truck": "truck",
    "vehicle.construction": "truck",
    "vehicle.trailer": "truck",
    "vehicle.bus.bendy": "bus",
    "vehicle.bus.rigid": "bus",
    "vehicle.motorcycle": "motorcycle",
}


def quat_wxyz_to_matrix_np(q):
    w, x, y, z = q / np.linalg.norm(q)
    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
            [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
            [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)],
        ]
    )


def cam_front_to_ego(nusc_root, scene_name):
    """CAM_FRONT -> ego (4x4) from nuScenes calibration (constant within a scene)."""
    root = Path(nusc_root)
    version = next(p.name for p in root.iterdir() if p.name.startswith("v1.0-"))

    def J(n):
        return json.loads((root / version / f"{n}.json").read_text())

    scene = next(s for s in J("scene") if s["name"] == scene_name)
    sensors = {s["token"]: s["channel"] for s in J("sensor")}
    cals = {c["token"]: c for c in J("calibrated_sensor")}
    sd = next(
        d
        for d in J("sample_data")
        if d["sample_token"] == scene["first_sample_token"]
        and d["is_key_frame"]
        and sensors[cals[d["calibrated_sensor_token"]]["sensor_token"]] == "CAM_FRONT"
    )
    c = cals[sd["calibrated_sensor_token"]]
    T = np.eye(4)
    T[:3, :3] = quat_wxyz_to_matrix_np(np.array(c["rotation"], dtype=float))
    T[:3, 3] = c["translation"]
    return T


def gaussian_params(model, mask=None):
    """xyz, quats (wxyz), scales, opacity (N,1), sh (N,16,3) from a DriveStudio VanillaGaussians-like model."""
    xyz = model._means.detach()
    rot = model.get_quats.detach()
    scale = model.get_scaling.detach()
    opacity = model.get_opacity.detach()
    if model.sh_degree > 0:
        sh = torch.cat([model._features_dc.detach()[:, None], model._features_rest.detach()], dim=1)
    else:  # degree 0 stores logit colours
        sh = ((torch.sigmoid(model._features_dc.detach()) - 0.5) / C0)[:, None]
    if mask is not None:
        xyz, rot, scale, opacity, sh = xyz[mask], rot[mask], scale[mask], opacity[mask], sh[mask]
    return xyz, rot, scale, opacity, sh


def build_trainer(ckpt, device):
    from datasets.driving_dataset import DrivingDataset
    from utils.misc import import_str

    cfg = OmegaConf.load(os.path.join(os.path.dirname(ckpt), "config.yaml"))
    dataset = DrivingDataset(data_cfg=cfg.data)
    trainer = import_str(cfg.trainer.type)(
        **cfg.trainer,
        num_timesteps=dataset.num_img_timesteps,
        model_config=cfg.model,
        num_train_images=len(dataset.train_image_set),
        num_full_images=len(dataset.full_image_set),
        test_set_indices=dataset.test_timesteps,
        scene_aabb=dataset.get_aabb().reshape(2, 3),
        device=device,
    )
    trainer.resume_from_checkpoint(ckpt_path=ckpt, load_only_model=True)
    return cfg, dataset, trainer


def rigid_classes(cfg, dataset, n_instances):
    """Class and nuScenes instance token of each RigidNodes instance, in the model's instance order (the
    insertion order of dataset.get_init_objects, as in models/trainers/scene_graph.py)."""
    init = OmegaConf.to_container(cfg.model.RigidNodes.get("init", {}), resolve=True)
    keys = list(dataset.get_init_objects(cur_node_type="RigidNodes", **init).keys())
    info_path = Path(cfg.data.data_root) / f"{int(cfg.data.scene_idx):03d}" / "instances" / "instances_info.json"
    info = json.loads(info_path.read_text())
    if len(keys) != n_instances:
        print(f"  warning: {len(keys)} init instances vs {n_instances} in the model; classes default to vehicle")
        return ["vehicle"] * n_instances, [""] * n_instances
    names, tokens = [], []
    for k in keys:
        true_id = int(dataset.pixel_source.instances_true_id[k])
        names.append(CLASS_OF.get(info[str(true_id)]["class_name"], "object"))
        tokens.append(info[str(true_id)].get("id", ""))
    return names, tokens


def sky_latlong(sky, R_ce, size=(2048, 1024), device="cuda"):
    """Sample the EnvLight cube map into an equirectangular image laid out for Unity's Skybox/Panoramic
    (u = 0.5 - atan2(z, x) / 2pi, top row = straight up), in Unity world directions."""
    W, H = size
    u = (torch.arange(W, device=device) + 0.5) / W
    v = (torch.arange(H, device=device) + 0.5) / H
    lon = (0.5 - u)[None, :] * 2 * math.pi
    lat = v[:, None] * math.pi  # 0 at the top (up), pi at the bottom
    d_unity = torch.stack(
        [torch.cos(lon) * torch.sin(lat), torch.cos(lat).expand(H, W), torch.sin(lon) * torch.sin(lat)], -1
    )  # (H, W, 3)
    M = torch.tensor(R_ce.T @ A_UNITY.T, dtype=torch.float32, device=device)  # unity -> ego -> cam0
    d_cam0 = d_unity @ M.T
    rgb = sky({"viewdirs": d_cam0.contiguous()}).clamp(0, 1)
    return Image.fromarray((rgb.cpu().numpy() * 255).astype(np.uint8))


@torch.no_grad()
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ckpt", required=True)
    ap.add_argument("--nusc_root", required=True, help="raw nuScenes root (for CAM_FRONT calibration)")
    ap.add_argument("--scene", required=True, help="nuScenes scene name, e.g. scene-0916")
    ap.add_argument("--out_dir", required=True)
    ap.add_argument("--min_opacity", type=float, default=0.005)
    ap.add_argument("--fps", type=float, default=10.0)
    args = ap.parse_args()
    device = torch.device("cuda")
    out = Path(args.out_dir)
    (out / "objects").mkdir(parents=True, exist_ok=True)

    cfg, dataset, trainer = build_trainer(args.ckpt, device)
    T_ce = cam_front_to_ego(args.nusc_root, args.scene)
    R_ce, t_ce = T_ce[:3, :3], T_ce[:3, 3]
    print(f"CAM_FRONT in ego: t = {np.round(t_ce, 3)}")

    # ---- background: cam0 frame -> ego0 frame -> Unity
    bg = trainer.models["Background"]
    keep = bg.get_opacity[:, 0] > args.min_opacity
    xyz, rot, scale, opacity, sh = gaussian_params(bg, keep)
    xyz, rot, sh = rotate_gaussians(R_ce, xyz, rot, sh, t=t_ce)
    xyz, rot, scale, sh = apply_frame(A_UNITY, xyz, rot, scale, sh)
    write_ply(out / "background.ply", xyz, rot, scale, opacity, sh)
    print(f"background: {int(keep.sum()):,} of {bg.num_points:,} gaussians")

    # ---- vehicles: local box frame (x forward, y left, z up) -> Unity car frame; per-frame poses -> tracks.json
    objects = []
    if "RigidNodes" in trainer.models:
        rn = trainer.models["RigidNodes"]
        n_inst = rn.num_instances
        classes, tokens = rigid_classes(cfg, dataset, n_inst)
        quats = rn.instances_quats.detach()
        quats = quats / quats.norm(dim=-1, keepdim=True)
        trans = rn.instances_trans.detach()
        fv = rn.instances_fv.detach().bool()
        ids = rn.point_ids[:, 0]
        opac = rn.get_opacity[:, 0]
        for i in range(n_inst):
            mask = (ids == i) & (opac > args.min_opacity)
            frames = torch.nonzero(fv[:, i])[:, 0].tolist()
            if int(mask.sum()) < 10 or not frames:
                continue
            name = f"obj_{i:03d}"
            xyz, rot, scale, opacity, sh = gaussian_params(rn, mask)
            xyz, rot, scale, sh = apply_frame(A_UNITY, xyz, rot, scale, sh)
            write_ply(out / "objects" / f"{name}.ply", xyz, rot, scale, opacity, sh)
            pos, qs = [], []
            for f in frames:
                R_wo = quaternion_to_matrix(quats[f, i][None])[0].cpu().numpy().astype(np.float64)
                t_wo = trans[f, i].cpu().numpy().astype(np.float64)
                p, q = unity_pose(R_ce @ R_wo, R_ce @ t_wo + t_ce)
                pos += [round(x, 4) for x in p]
                qs += [round(x, 6) for x in q]
            # source_token: nuScenes instance token, to match completed cars (e.g. Asset Harvester) later
            objects.append(
                {"name": name, "cls": classes[i], "source_token": tokens[i], "frames": frames, "pos": pos, "rot": qs}
            )
            print(f"  {name} {classes[i]:<10} {int(mask.sum()):>7,} gaussians, frames {frames[0]}-{frames[-1]}")
    n_frames = dataset.num_img_timesteps
    (out / "tracks.json").write_text(
        json.dumps({"fps": args.fps, "first_frame": 0, "last_frame": n_frames - 1, "objects": objects})
    )

    # ---- ego path from CAM_FRONT extrinsics: ego_t (in ego0) = T_ce @ inv(E0) @ E_t @ inv(T_ce)
    scene_dir = Path(cfg.data.data_root) / f"{int(cfg.data.scene_idx):03d}"
    E0 = np.loadtxt(scene_dir / "extrinsics" / "000_0.txt")
    inv_ce = np.linalg.inv(T_ce)
    pos, qs = [], []
    for f in range(n_frames):
        Et = np.loadtxt(scene_dir / "extrinsics" / f"{f:03d}_0.txt")
        ego = T_ce @ np.linalg.inv(E0) @ Et @ inv_ce
        p, q = unity_pose(ego[:3, :3], ego[:3, 3])
        pos += [round(x, 4) for x in p]
        qs += [round(x, 6) for x in q]
    (out / "ego.json").write_text(json.dumps({"fps": args.fps, "frames": list(range(n_frames)), "pos": pos, "rot": qs}))

    # ---- sky
    if "Sky" in trainer.models:
        sky_latlong(trainer.models["Sky"], R_ce).save(out / "sky_latlong.png")
    print(f"-> {out}: background, {len(objects)} vehicles, {n_frames} frames, ego, sky")


if __name__ == "__main__":
    main()
