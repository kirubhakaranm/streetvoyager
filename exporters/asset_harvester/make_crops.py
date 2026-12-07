"""Camera crops of each vehicle in a nuScenes scene, for NVIDIA Asset Harvester (image -> complete 3D Gaussian car).

For every vehicle instance, picks the keyframe/camera where it is fully visible (nuScenes visibility 80-100 %) and
largest, and writes a square crop around its projected 3D box, resized to 512x512:
    <out>/<instance_token>/frame.jpeg        (+ crops.json: class, camera, box size, source image)
Masks come from Asset Harvester's own segmentation model on the GPU machine
(python -m asset_harvester.utils.image_segment ... --frame_name frame.jpeg --mask_name mask.png).

    python make_crops.py <nuscenes_root> scene-0916 crops_0916 [--min_px 120] [--margin 0.12]
"""

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image


def quat_to_matrix(q):
    w, x, y, z = np.asarray(q, dtype=float) / np.linalg.norm(q)
    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
            [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
            [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)],
        ]
    )


def box_corners(ann):
    """8 corners of a nuScenes box in global coordinates (size = w, l, h; box x axis = length)."""
    w, length, h = ann["size"]
    x = np.array([1, 1, 1, 1, -1, -1, -1, -1]) * length / 2
    y = np.array([1, -1, -1, 1, 1, -1, -1, 1]) * w / 2
    z = np.array([1, 1, -1, -1, 1, 1, -1, -1]) * h / 2
    return quat_to_matrix(ann["rotation"]) @ np.vstack([x, y, z]) + np.array(ann["translation"])[:, None]


def project(corners_global, ego_pose, cal):
    """Global points -> pixel coordinates of a camera; also returns depth."""
    p = corners_global - np.array(ego_pose["translation"])[:, None]
    p = quat_to_matrix(ego_pose["rotation"]).T @ p
    p = p - np.array(cal["translation"])[:, None]
    p = quat_to_matrix(cal["rotation"]).T @ p
    K = np.array(cal["camera_intrinsic"])
    uv = K @ p
    return uv[:2] / uv[2:3], p[2]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("nusc_root")
    ap.add_argument("scene")
    ap.add_argument("out")
    ap.add_argument("--min_px", type=int, default=120, help="skip cars smaller than this on screen (box height, px)")
    ap.add_argument("--margin", type=float, default=0.12, help="extra border around the box, fraction of its size")
    args = ap.parse_args()
    root, out = Path(args.nusc_root), Path(args.out)
    version = next(p.name for p in root.iterdir() if p.name.startswith("v1.0-"))

    def J(n):
        return json.loads((root / version / f"{n}.json").read_text())

    scene = next(s for s in J("scene") if s["name"] == args.scene)
    samples = {s["token"]: s for s in J("sample")}
    poses = {p["token"]: p for p in J("ego_pose")}
    cals = {c["token"]: c for c in J("calibrated_sensor")}
    sensors = {s["token"]: s["channel"] for s in J("sensor")}
    cats = {c["token"]: c["name"] for c in J("category")}
    inst_cat = {i["token"]: cats[i["category_token"]] for i in J("instance")}
    vis = {v["token"]: v["level"] for v in J("visibility")}

    keys, t = [], scene["first_sample_token"]
    while t:
        keys.append(t)
        t = samples[t]["next"]
    cams = {}
    for sd in J("sample_data"):
        ch = sensors[cals[sd["calibrated_sensor_token"]]["sensor_token"]]
        if sd["is_key_frame"] and sd["sample_token"] in set(keys) and ch.startswith("CAM_"):
            cams.setdefault(sd["sample_token"], []).append((ch, sd))

    best = {}  # instance -> (area, record)
    for ann in J("sample_annotation"):
        if ann["sample_token"] not in cams or not inst_cat[ann["instance_token"]].startswith("vehicle."):
            continue
        if inst_cat[ann["instance_token"]] == "vehicle.bicycle" or vis.get(ann["visibility_token"]) != "v80-100":
            continue
        corners = box_corners(ann)
        for ch, sd in cams[ann["sample_token"]]:
            uv, depth = project(corners, poses[sd["ego_pose_token"]], cals[sd["calibrated_sensor_token"]])
            if (depth <= 0.5).any():
                continue
            x0, y0 = uv.min(axis=1)
            x1, y1 = uv.max(axis=1)
            W, H = sd["width"], sd["height"]
            if x0 < 0 or y0 < 0 or x1 > W or y1 > H or (y1 - y0) < args.min_px:
                continue  # only boxes fully inside the image and big enough
            area = (x1 - x0) * (y1 - y0)
            if area > best.get(ann["instance_token"], (0, None))[0]:
                best[ann["instance_token"]] = (
                    area,
                    dict(
                        file=sd["filename"],
                        camera=ch,
                        box=[x0, y0, x1, y1],
                        size_wlh=ann["size"],
                        category=inst_cat[ann["instance_token"]],
                    ),
                )

    out.mkdir(parents=True, exist_ok=True)
    index = {}
    for tok, (_, rec) in sorted(best.items(), key=lambda kv: -kv[1][0]):
        x0, y0, x1, y1 = rec["box"]
        cx, cy, side = (x0 + x1) / 2, (y0 + y1) / 2, max(x1 - x0, y1 - y0) * (1 + 2 * args.margin)
        im = Image.open(root / rec["file"]).convert("RGB")
        crop = im.crop(
            (int(cx - side / 2), int(cy - side / 2), int(cx + side / 2), int(cy + side / 2))
        )  # pads black off-image
        d = out / tok
        d.mkdir(exist_ok=True)
        crop.resize((512, 512), Image.LANCZOS).save(d / "frame.jpeg", quality=95)
        index[tok] = rec
    (out / "crops.json").write_text(json.dumps(index, indent=1))
    print(f"{args.scene}: {len(index)} vehicles with a full, large view -> {out}")


if __name__ == "__main__":
    main()
