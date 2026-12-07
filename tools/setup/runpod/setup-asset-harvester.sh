#!/usr/bin/env bash
# One-time setup of NVIDIA Asset Harvester (image -> complete 3D Gaussian object) on a GPU pod, plus its checkpoints.
# Uses the same Miniforge as setup-drivestudio.sh but its own env (CUDA 12.8, torch 2.10). ~20 min, mostly CPU.
# Usage:  WS=/root/ws bash setup-asset-harvester.sh 2>&1 | tee $WS/setup_ah.log
set -euo pipefail
WS=${WS:-/workspace}
REPO=$WS/asset-harvester
COMMIT=fc58186                         # version the StreetVoyager scripts were written against
export PATH=$WS/miniforge3/bin:$PATH MAX_JOBS=${MAX_JOBS:-12}
# RunPod points HF_HOME at /workspace; on a global volume (FUSE object storage) chmod fails and transformers'
# remote-code models (C-RADIO) crash, so keep the Hugging Face cache on local disk. Export the same when running.
export HF_HOME=$WS/hf_cache
[ -d "$REPO/.git" ] || { git clone https://github.com/NVIDIA/asset-harvester.git "$REPO"; git -C "$REPO" checkout -q $COMMIT; }
cd "$REPO"
# setup.sh rebuilds gsplat every time; skip it once the env works
if ! $WS/miniforge3/envs/asset-harvester/bin/python -c "from gsplat.cuda._backend import _C" 2>/dev/null; then
  bash setup.sh
fi
source $WS/miniforge3/etc/profile.d/conda.sh
set +u                              # conda's cuda-nvcc activate script reads unset variables
conda activate asset-harvester
set -u
pip install -q "huggingface_hub[cli]" hf_transfer   # RunPod images set HF_HUB_ENABLE_HF_TRANSFER=1
[ -f checkpoints/AH_tokengs_lifting.safetensors ] || hf download nvidia/asset-harvester --local-dir checkpoints
ls -la checkpoints
echo "Asset Harvester ready"
