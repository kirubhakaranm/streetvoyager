# Exporters

An exporter runs next to one reconstruction method, usually on the GPU machine, and writes plain 3D Gaussian
Splatting PLYs plus `tracks.json`, `ego.json` and a sky image when the method has them. The pipeline
(`streetvoyager prepare`, see [../pipeline/README.md](../pipeline/README.md)) turns that output into a scene folder,
so an exporter does not need to know about naming or `scene.json`.

| Folder | Method | Dataset | Output |
|---|---|---|---|
| `street_gaussians/` | [Street Gaussians](https://github.com/zju3dv/street_gaussians) | Waymo Open Dataset | `background.ply`, `objects/obj_XXX.ply`, `tracks.json`, `sky_latlong.png` (+ `ego.json` via `streetvoyager ego-waymo`) |
| `drivestudio/` | [DriveStudio / OmniRe](https://github.com/ziyc/drivestudio) | nuScenes | `background.ply`, `objects/obj_XXX.ply`, `tracks.json`, `ego.json`, `sky_latlong.png` |
| `asset_harvester/` | [NVIDIA Asset Harvester](https://github.com/NVIDIA/asset-harvester) | nuScenes | Complete 3D cars for the Add menu's car library |
| `common/` | | | Shared PLY reading/writing and the conversion to Unity coordinates |

The GPU environments for all three are installed by the scripts in
[../tools/setup/runpod/](../tools/setup/runpod/README.md).

## Street Gaussians: Waymo scenes

`street_gaussians/export.py` splits a trained Street Gaussians model into a background, one PLY per tracked
vehicle, `tracks.json` and the sky panorama. Copy it into the street_gaussians repository root as
`streetvoyager_export.py` and run it after training:

```bash
python streetvoyager_export.py --config configs/example/waymo_train_002.yaml mode evaluate \
    --out_dir /workspace/export/waymo_002 --min_opacity 0.005
# optional: --axes_test writes coloured axis markers to check orientation in Unity
```

Then, on any machine:

```bash
streetvoyager ego-waymo <street_gaussians>/data/waymo/training/002/ego_pose export/waymo_002/ego.json
streetvoyager prepare export/waymo_002 --name waymo_002 --out scenes
```

`street_gaussians/configs/waymo_train_002_full.yaml` trains Waymo segment 002 with all five cameras, frames 0–198,
for 80k steps. `lambda_sky_scale` needs one entry per camera.

## DriveStudio (OmniRe): nuScenes scenes

OmniRe reconstructs a static background, one Gaussian model per vehicle, deformable humans and a learned sky.

| File | Runs on | What it does |
|---|---|---|
| `../tools/datasets/pack_nuscenes_scene.py` | any machine | packs one scene's files and metadata (~0.5 GB instead of the 4 GB mini split) |
| `../tools/setup/runpod/setup-drivestudio.sh` | GPU machine | one-time environment: CUDA 11.7, torch 2.0, gsplat 1.3, pytorch3d, nvdiffrast |
| `drivestudio/run_scene.sh` | GPU machine | preprocess → sky masks → train → export → tar |
| `drivestudio/sky_masks.py` | GPU machine | SegFormer-B5 sky masks (Hugging Face transformers) |
| `drivestudio/export.py` | GPU machine | checkpoint → Unity-ready files |
| `drivestudio/nuscenes_static.py` | any machine | lists vehicles that never move, for `streetvoyager stabilize --static-tokens` |

Settings in `run_scene.sh`:

- `RigidNodes.init.only_moving = False`: parked cars become separate, editable objects instead of being part of
  the background.
- No SMPL humans (they need separately downloaded pose data); pedestrians are not exported.
- Images at 800 × 450 (`DOWNSCALE=2`), OmniRe's extended-camera config (40k iterations).

Coordinates: DriveStudio trains in the first front-camera frame. The exporter re-expresses everything in the ego
frame at t = 0 (level ground) using CAM_FRONT's calibration, then converts to Unity coordinates, so the recording car
starts at the origin facing +z.

Example (nuScenes scene-0916, a parking lot):

```bash
# any machine
python tools/datasets/pack_nuscenes_scene.py <nuscenes-mini> scene-0916 nusc_scene0916.tar
# upload nusc_scene0916.tar to /workspace/upload/ and this repository to /workspace/streetvoyager/, then on the GPU machine:
bash /workspace/streetvoyager/tools/setup/runpod/setup-drivestudio.sh 2>&1 | tee /workspace/setup_ds.log
SCENE=scene-0916 SCENE_IDX=6 bash /workspace/streetvoyager/exporters/drivestudio/run_scene.sh 2>&1 | tee /workspace/run_0916.log
```

## Car library (Asset Harvester)

Asset Harvester turns one photo of a vehicle into a complete 3D Gaussian car.

```bash
# any machine with the nuScenes data: one 512 x 512 crop per vehicle
python exporters/asset_harvester/make_crops.py <nuscenes_root> scene-0916 crops
# GPU machine, after tools/setup/runpod/setup-asset-harvester.sh: a 3D car per crop
bash exporters/asset_harvester/run.sh crops cars
```

`streetvoyager car-library <cars> <library>` then fits each car to real-world scale and axes and writes the
library (`library.json` + one PLY per car). It reads a folder with one `<name>/gaussians.ply` per car and an
`index.json` listing them:

```json
[{"name": "car_0cfdfb5b", "description": "Nissan Qashqai", "category": "vehicle.car",
  "estimated_size_lwh_m": [4.28, 1.91, 1.49]}]
```

Then in Unity: **StreetVoyager > Import Car Library…** ([../docs/getting-started.md](../docs/getting-started.md)).

## Writing a new exporter

Write positions converted from the method's world frame to Unity coordinates
([../docs/scene-format.md](../docs/scene-format.md)), and each object in its own box frame (+z forward) when tracks
are written. `common/splat_io.py` does both.
