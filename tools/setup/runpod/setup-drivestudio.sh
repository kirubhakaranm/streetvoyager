#!/usr/bin/env bash
# One-time setup of DriveStudio / OmniRe (github.com/ziyc/drivestudio) on a RunPod GPU pod, for nuScenes scenes.
# Finished steps are skipped; system packages are re-installed on every new pod. WS (default /workspace) holds
# everything. On a RunPod *global* volume (object storage via FUSE) use local disk instead (WS=/root/ws) and keep
# only data and results on the volume: thousands of small files and compiles are very slow there.
#   GPU: A100 / L40S / A6000 / RTX 4090 (torch 2.0 + CUDA 11.7 has no Hopper / Blackwell kernels).
# Usage:  bash /workspace/setup-drivestudio.sh 2>&1 | tee /workspace/setup_ds.log
set -euo pipefail

WS=${WS:-/workspace}
# compile target for our CUDA extensions; CUDA 11.7 has no Ada (8.9) target, and 8.6 code runs on Ada GPUs
if [ -z "${ARCH:-}" ]; then
  CC_GPU=$(nvidia-smi --query-gpu=compute_cap --format=csv,noheader | head -1)
  case "$CC_GPU" in 8.0) ARCH=8.0 ;; 8.6|8.7|8.9) ARCH=8.6 ;; *) echo "GPU compute capability $CC_GPU is not supported by CUDA 11.7 (use A100 / A40 / A6000 / L40S / 4090)"; exit 1 ;; esac
fi
echo "GPU compute capability ${CC_GPU:-?}, building for $ARCH"
REPO=$WS/drivestudio
COMMIT=e59bda4                     # version the StreetVoyager exporter was written against
CUDA_DIR=$WS/cuda-11.7
CONDA_DIR=$WS/miniforge3
ENV=drivestudio

echo "=== [1/7] System packages ==="
apt-get update
apt-get install -y git wget tmux build-essential libgl1 libglib2.0-0 gcc-11 g++-11 ffmpeg
# Ubuntu 24.04 kernel headers declare __int128 types that nvcc 11.x cannot parse; hide them from nvcc.
if grep -q '^#ifdef __SIZEOF_INT128__$' /usr/include/linux/types.h; then
  cp -n /usr/include/linux/types.h /usr/include/linux/types.h.orig
  sed -i 's/^#ifdef __SIZEOF_INT128__$/#if defined(__SIZEOF_INT128__) \&\& !defined(__CUDACC__)/' /usr/include/linux/types.h
fi

echo "=== [2/7] CUDA 11.7 toolkit (nvcc for gsplat, pytorch3d, nvdiffrast) ==="
if [ ! -x "$CUDA_DIR/bin/nvcc" ]; then
  wget -q -O /tmp/cuda117.run \
    https://developer.download.nvidia.com/compute/cuda/11.7.1/local_installers/cuda_11.7.1_515.65.01_linux.run
  sh /tmp/cuda117.run --silent --toolkit --toolkitpath="$CUDA_DIR" --override --no-man-page
  rm -f /tmp/cuda117.run
fi

echo "=== [3/7] Miniforge ==="
if [ ! -d "$CONDA_DIR" ]; then
  wget -q -O /tmp/miniforge.sh \
    https://github.com/conda-forge/miniforge/releases/latest/download/Miniforge3-Linux-x86_64.sh
  bash /tmp/miniforge.sh -b -p "$CONDA_DIR"
  rm -f /tmp/miniforge.sh
fi

# Environment for building now AND at train time (nvdiffrast compiles its CUDA plugin on first use).
cat > $WS/ds_env.sh <<EOF
source $CONDA_DIR/etc/profile.d/conda.sh
conda activate $ENV
export CUDA_HOME=$CUDA_DIR PATH=$CUDA_DIR/bin:\$PATH
export CC=gcc-11 CXX=g++-11 TORCH_CUDA_ARCH_LIST="$ARCH" MAX_JOBS=16
export OMP_NUM_THREADS=8 MKL_NUM_THREADS=8   # many-core pods: torch's thread-per-core default slows training
export PYTHONPATH=$REPO
ulimit -n 65536
cd $REPO
EOF

echo "=== [4/7] Repo ==="
if [ ! -d "$REPO/.git" ]; then
  git clone --recursive https://github.com/ziyc/drivestudio.git "$REPO"
  git -C "$REPO" checkout -q $COMMIT
  git -C "$REPO" submodule update --init --recursive
fi

echo "=== [5/7] Conda env + Python packages ==="
source $CONDA_DIR/etc/profile.d/conda.sh
if [ ! -d "$CONDA_DIR/envs/$ENV" ]; then
  conda create -y -n $ENV python=3.9
fi
source $WS/ds_env.sh
if ! python -c "import torch, xformers" 2>/dev/null; then
  pip install -r requirements.txt
fi

echo "=== [6/7] CUDA extensions (gsplat, pytorch3d, nvdiffrast; pytorch3d takes ~15 min) ==="
python -c "import gsplat" 2>/dev/null || pip install --no-build-isolation "git+https://github.com/nerfstudio-project/gsplat.git@v1.3.0"
python -c "import pytorch3d" 2>/dev/null || pip install --no-build-isolation "git+https://github.com/facebookresearch/pytorch3d.git@v0.7.5"
python -c "import nvdiffrast" 2>/dev/null || pip install --no-build-isolation "git+https://github.com/NVlabs/nvdiffrast"
python -c "import smplx" 2>/dev/null || pip install -e third_party/smplx
# nuScenes toolkit, and SegFormer through transformers for sky masks (replaces their mmcv-1.2.7 tool)
pip install -q nuscenes-devkit "transformers==4.40.2" "huggingface_hub<0.25"

echo "=== [7/7] Check ==="
python - <<'PY'
import torch, gsplat, pytorch3d, nvdiffrast.torch as dr
print("torch", torch.__version__, "cuda", torch.version.cuda, "gpu", torch.cuda.get_device_name(0))
x = torch.zeros(1, device="cuda")
print("gsplat", gsplat.__version__, "pytorch3d", pytorch3d.__version__, "ok")
PY
echo "Setup done. Next: WS=$WS bash <repo>/exporters/drivestudio/run_scene.sh"
