#!/usr/bin/env bash
# nuScenes scene -> DriveStudio (OmniRe) reconstruction -> StreetVoyager export, on the RunPod pod.
# Prerequisites: bash /workspace/setup-drivestudio.sh, and the scene package (tools/datasets/pack_nuscenes_scene.py)
# uploaded to /workspace/upload/. Re-runnable: finished steps are skipped.
# Usage:  bash run_scene.sh 2>&1 | tee /workspace/run_<scene>.log      (inside tmux)
set -euo pipefail

SCENE=${SCENE:-scene-0916}          # nuScenes scene name
SCENE_IDX=${SCENE_IDX:-6}           # its index in v1.0-mini/scene.json (scene-0916 = 6, scene-0655 = 3)
PACKAGE=${PACKAGE:-${WS:-/workspace}/upload/nusc_scene0916.tar}
DOWNSCALE=${DOWNSCALE:-2}           # 1600x900 / 2 = 800x450 per image (DriveStudio's 6-cam default is 3)
ITERS=${ITERS:-}                    # empty = config default (40k)
RUN=${RUN:-nusc_${SCENE#scene-}}

WS=${WS:-/workspace}          # where setup-drivestudio.sh installed (local disk on global-volume pods)
PERSIST=${PERSIST:-}           # optional: copy checkpoint + export here at the end (e.g. the global volume)
HERE=$(cd "$(dirname "$0")" && pwd)
RAW=$WS/data/nuscenes/raw
source $WS/ds_env.sh                # activates the env, cds into the repo

echo "=== [1/6] Raw data ==="
if [ ! -d "$RAW/v1.0-mini" ]; then
  mkdir -p "$RAW"
  tar -xf "$PACKAGE" -C "$RAW" --no-same-owner
fi
mkdir -p data/nuscenes
[ -e data/nuscenes/raw ] || ln -s "$RAW" data/nuscenes/raw
SCENE_DIR=data/nuscenes/processed_10Hz/mini/$(printf %03d $SCENE_IDX)

echo "=== [2/6] Preprocess (10 Hz interpolation, 6 cameras, lidar, boxes) ==="
if [ ! -f "$SCENE_DIR/instances/instances_info.json" ]; then
  python datasets/preprocess.py --data_root data/nuscenes/raw --target_dir data/nuscenes/processed \
    --dataset nuscenes --split v1.0-mini --start_idx $SCENE_IDX --num_scenes 1 --interpolate_N 4 --workers 8 \
    --process_keys images lidar calib dynamic_masks objects
fi
echo "  $(ls $SCENE_DIR/images | wc -l) images"

echo "=== [3/6] Sky masks (SegFormer-B5 Cityscapes via transformers) ==="
python "$HERE/sky_masks.py" "$SCENE_DIR"

echo "=== [4/6] Config: OmniRe extended-camera, every vehicle as an object, no SMPL humans ==="
python - <<'PY'
from omegaconf import OmegaConf
cfg = OmegaConf.load("configs/omnire_extended_cam.yaml")
cfg.model.pop("SMPLNodes", None)                  # SMPL needs extra human-pose data; humans become deformable nodes
cfg.model.RigidNodes.init.only_moving = False     # parked cars become separate, editable objects
OmegaConf.save(cfg, "configs/streetvoyager_nuscenes.yaml")
print("  wrote configs/streetvoyager_nuscenes.yaml")
PY

echo "=== [5/6] Train ==="
LOG_DIR=$WS/runs/parking/$RUN
if [ ! -f "$LOG_DIR/checkpoint_final.pth" ]; then
  DS="[$(printf "$DOWNSCALE,%.0s" 1 2 3 4 5 6 | sed 's/,$//')]"
  EXTRA=""
  [ -n "$ITERS" ] && EXTRA="trainer.optim.num_iters=$ITERS"
  python tools/train.py --config_file configs/streetvoyager_nuscenes.yaml --output_root $WS/runs \
    --project parking --run_name $RUN dataset=nuscenes/6cams \
    data.scene_idx=$SCENE_IDX data.start_timestep=0 data.end_timestep=-1 \
    data.pixel_source.load_smpl=False "data.pixel_source.downscale_when_loading=$DS" $EXTRA
fi

echo "=== [6/6] Export for Unity ==="
OUT=$WS/export/$RUN
python "$HERE/export.py" --ckpt "$LOG_DIR/checkpoint_final.pth" --nusc_root data/nuscenes/raw \
  --scene $SCENE --out_dir "$OUT"
tar -cf "$WS/export/$RUN.tar" -C "$WS/export" "$RUN"
du -sh "$OUT" "$WS/export/$RUN.tar"
if [ -n "$PERSIST" ]; then
  mkdir -p "$PERSIST/runs/parking/$RUN" "$PERSIST/export"
  cp "$LOG_DIR/checkpoint_final.pth" "$LOG_DIR/config.yaml" "$PERSIST/runs/parking/$RUN/"
  cp "$WS/export/$RUN.tar" "$PERSIST/export/"
  echo "  saved checkpoint + export to $PERSIST"
fi
echo "Done: download $WS/export/$RUN.tar, then on any machine: streetvoyager ingest <folder> --name parking_0916"
