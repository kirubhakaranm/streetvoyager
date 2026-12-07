"""Check a StreetVoyager capture: project every 3D box into every camera image using the exported calibration and
ego pose, and save an overlay per frame. If the boxes sit on the cars, images, calibration, poses and labels agree.

    python tools/diagnostics/check_boxes.py <capture folder> [--frame 0] [--max-distance 40]

Writes <capture folder>/check_<frame>.png (a 3 x 2 grid like the nuScenes camera layout). Needs numpy and pillow.
"""

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

LAYOUT = ["CAM_FRONT_LEFT", "CAM_FRONT", "CAM_FRONT_RIGHT", "CAM_BACK_LEFT", "CAM_BACK", "CAM_BACK_RIGHT"]
EDGES = [(0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7)]


def rot(q):
    w, x, y, z = q
    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y)],
            [2 * (x * y + w * z), 1 - 2 * (x * x + z * z), 2 * (y * z - w * x)],
            [2 * (x * z - w * y), 2 * (y * z + w * x), 1 - 2 * (x * x + y * y)],
        ]
    )


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("capture")
    ap.add_argument("--frame", type=int, default=0)
    ap.add_argument("--max-distance", type=float, default=40.0)
    a = ap.parse_args()
    root = Path(a.capture)
    cap = json.loads((root / "capture.json").read_text())
    fr = cap["frames"][a.frame]
    r_ego, t_ego = rot(fr["ego_pose"]["rotation"]), np.array(fr["ego_pose"]["translation"])
    cams = [c for c in LAYOUT if c in cap["sensors"]] or list(cap["sensors"])
    tiles = []
    for cam in cams:
        s = cap["sensors"][cam]
        r_s, t_s, k = rot(s["rotation"]), np.array(s["translation"]), np.array(s["camera_intrinsic"])
        im = Image.open(root / fr["images"][cam]).convert("RGB")
        draw = ImageDraw.Draw(im)
        for o in fr["objects"]:
            c = np.array(o["translation"])
            if np.linalg.norm(c - t_ego) > a.max_distance:
                continue
            w, length, h = o["size_wlh"]
            corners = np.array(
                [[sx * length / 2, sy * w / 2, sz * h / 2] for sx in (1, -1) for sy in (1, -1) for sz in (1, -1)]
            )
            g = corners @ rot(o["rotation"]).T + c  # global
            e = (g - t_ego) @ r_ego  # ego
            p_cam = (e - t_s) @ r_s  # camera: x right, y down, z forward
            if (p_cam[:, 2] < 0.5).any():
                continue
            p = p_cam @ k.T
            p = p[:, :2] / p[:, 2:3]
            if p[:, 0].max() < 0 or p[:, 0].min() > s["width"] or p[:, 1].max() < 0 or p[:, 1].min() > s["height"]:
                continue
            colour = (255, 160, 0) if o.get("added") else (0, 255, 0)
            for i, j in EDGES:
                draw.line([tuple(p[i]), tuple(p[j])], fill=colour, width=3)
        draw.text((12, 10), cam, fill=(255, 255, 0))
        tiles.append(im.resize((s["width"] // 3, s["height"] // 3)))
    tw, th = tiles[0].size
    cols = 3
    grid = Image.new("RGB", (tw * cols, th * ((len(tiles) + cols - 1) // cols)))
    for i, t in enumerate(tiles):
        grid.paste(t, ((i % cols) * tw, (i // cols) * th))
    out = root / f"check_{a.frame}.png"
    grid.save(out)
    print(f"{len(fr['objects'])} objects, {len(cams)} cameras -> {out}")


if __name__ == "__main__":
    main()
