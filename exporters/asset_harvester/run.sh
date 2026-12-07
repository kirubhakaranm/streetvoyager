#!/usr/bin/env bash
# Asset Harvester on a folder of <name>/frame.jpeg crops: masks (its own segmentation model) -> multiview diffusion
# -> 3D Gaussian lifting. Run after tools/setup/runpod/setup-asset-harvester.sh.
# Usage:  WS=/root/ws bash run.sh <crops_dir> <out_dir>
set -eo pipefail
WS=${WS:-/workspace}
IN=$(realpath "$1"); OUT=$(realpath -m "$2")
export HF_HOME=$WS/hf_cache          # never the global volume: chmod fails there (transformers remote code)
source $WS/miniforge3/etc/profile.d/conda.sh
conda activate asset-harvester
cd $WS/asset-harvester
missing=$(for d in "$IN"/*/; do [ -f "$d/mask.png" ] || echo "$d"; done | wc -l)
if [ "$missing" -gt 0 ]; then
  python -m asset_harvester.utils.image_segment --checkpoint checkpoints/AH_object_seg_jit.pt \
    --image_folder "$IN" --frame_name frame.jpeg --mask_name mask.png
fi
python3 run_inference.py --diffusion_checkpoint checkpoints/AH_multiview_diffusion.safetensors \
  --ahc_checkpoint checkpoints/AH_camera_estimator.safetensors --image_dir "$IN" --output_dir "$OUT" \
  --lifting_checkpoint checkpoints/AH_tokengs_lifting.safetensors ${AH_EXTRA:-}
find "$OUT" -name "*.ply" | head -50
