"""Pack one nuScenes scene (all camera + lidar files of its keyframes and sweeps) plus the metadata tables,
so a GPU pod gets ~0.5 GB instead of the whole 4 GB mini split. The nuScenes devkit loads all tables but
only the chosen scene's files are read when preprocessing it.

    python pack_nuscenes_scene.py <nuscenes_root> <scene-name> <out.tar>
    python pack_nuscenes_scene.py ~/data/nuscenes scene-0916 nusc_scene0916.tar
"""

import json
import sys
import tarfile
from pathlib import Path

root, scene_name, out = Path(sys.argv[1]), sys.argv[2], Path(sys.argv[3])
version = next(p.name for p in root.iterdir() if p.name.startswith("v1.0-"))


def J(n):
    return json.loads((root / version / f"{n}.json").read_text())


scene = next(s for s in J("scene") if s["name"] == scene_name)
samples = {s["token"]: s for s in J("sample")}
sensors = {s["token"]: s["channel"] for s in J("sensor")}
cal = {c["token"]: sensors[c["sensor_token"]] for c in J("calibrated_sensor")}
keep_channels = {c for c in sensors.values() if c.startswith("CAM_") or c == "LIDAR_TOP"}

# every sample_data (keyframe or sweep) between the scene's first and last timestamps, for kept channels
tokens, t = set(), scene["first_sample_token"]
while t:
    tokens.add(t)
    t = samples[t]["next"]
t0 = min(samples[t]["timestamp"] for t in tokens) - 600_000  # sweeps a little before / after (0.6 s)
t1 = max(samples[t]["timestamp"] for t in tokens) + 600_000
log_token = scene["log_token"]
scene_sample_tokens = tokens
files = set()
for sd in J("sample_data"):
    if cal[sd["calibrated_sensor_token"]] not in keep_channels:
        continue
    in_scene = sd["sample_token"] in scene_sample_tokens or (t0 <= sd["timestamp"] <= t1 and not sd["is_key_frame"])
    if in_scene:
        files.add(sd["filename"])
missing = [f for f in files if not (root / f).exists()]
print(f"{scene_name}: {len(tokens)} keyframes, {len(files)} files ({len(missing)} missing)")
with tarfile.open(out, "w") as tar:
    tar.add(root / version, arcname=version)
    tar.add(root / "maps", arcname="maps")  # the devkit checks the map images exist when it loads (5 MB)
    for f in sorted(files):
        if (root / f).exists():
            tar.add(root / f, arcname=f)
print(f"-> {out} ({out.stat().st_size / 1e9:.2f} GB)")
