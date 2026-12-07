#!/usr/bin/env bash
# One-time setup of Street Gaussians (zju3dv/street_gaussians) + its Waymo example scenes on RunPod.
# Installs its own CUDA 11.3 toolkit and miniforge under /workspace.
# Safe to re-run: finished steps are skipped. System packages are re-installed on every new pod.
# Usage:  bash /workspace/setup-street-gaussians.sh 2>&1 | tee /workspace/setup_sg.log
set -euo pipefail

WS=/workspace
ARCH="8.0"                         # A100 = 8.0 | 3090/A40/A6000 = 8.6 | 4090/L40S = 8.9
REPO=$WS/street_gaussians
CUDA_DIR=$WS/cuda-11.3
CONDA_DIR=$WS/miniforge3
ENV=street-gaussian
# COLMAP on the CPU (apt build has no CUDA). Container RAM is ~117 GB on RunPod A100 pods.
COLMAP_EXTRACT_THREADS=16   # SIFT extraction holds a full image per thread; one per core (252) got OOM-killed
COLMAP_MAX_IMAGE_SIZE=1600  # features detected at 1600 px, keypoints rescaled to full resolution by COLMAP
COLMAP_MATCH_THREADS=64     # matching needs far less memory per thread than extraction
COLMAP_OVERLAP=10           # sequential neighbours per image; poses are known, matches only add points

echo "=== [1/8] System packages (gcc-9, COLMAP) ==="
apt-get update
apt-get install -y git wget unzip tmux build-essential libgl1 libglib2.0-0 libxml2 gcc-9 g++-9 colmap
# Ubuntu 24.04 kernel headers declare __int128 types that nvcc 11.x cannot parse; hide them from nvcc.
if grep -q '^#ifdef __SIZEOF_INT128__$' /usr/include/linux/types.h; then
  cp -n /usr/include/linux/types.h /usr/include/linux/types.h.orig
  sed -i 's/^#ifdef __SIZEOF_INT128__$/#if defined(__SIZEOF_INT128__) \&\& !defined(__CUDACC__)/' /usr/include/linux/types.h
fi

echo "=== [2/8] CUDA 11.3 toolkit (nvcc for building extensions) ==="
if [ ! -x "$CUDA_DIR/bin/nvcc" ]; then
  wget -q -O /tmp/cuda113.run \
    https://developer.download.nvidia.com/compute/cuda/11.3.1/local_installers/cuda_11.3.1_465.19.01_linux.run
  sh /tmp/cuda113.run --silent --toolkit --toolkitpath="$CUDA_DIR" --override --no-man-page
  rm -f /tmp/cuda113.run
fi

echo "=== [3/8] Miniforge ==="
if [ ! -d "$CONDA_DIR" ]; then
  wget -q -O /tmp/miniforge.sh \
    https://github.com/conda-forge/miniforge/releases/latest/download/Miniforge3-Linux-x86_64.sh
  bash /tmp/miniforge.sh -b -p "$CONDA_DIR"
  rm -f /tmp/miniforge.sh
fi

# Environment needed for building now AND at train time (nvdiffrast compiles its CUDA plugin on first use).
cat > $WS/sg_env.sh <<EOF
source $CONDA_DIR/etc/profile.d/conda.sh
conda activate $ENV
export CUDA_HOME=$CUDA_DIR PATH=$CUDA_DIR/bin:\$PATH
export CC=gcc-9 CXX=g++-9 TORCH_CUDA_ARCH_LIST="$ARCH"
export QT_QPA_PLATFORM=offscreen   # COLMAP CLI without a display
export OMP_NUM_THREADS=8 MKL_NUM_THREADS=8   # many-core pods: torch's thread-per-core default made training ~3x slower
ulimit -n 65536   # the Waymo reader leaves ~1 file open per image; with ~1000 images the default 1024 leaves CUDA none ("devices busy or unavailable")
cd $REPO
EOF

echo "=== [4/8] Repo ==="
if [ ! -d "$REPO" ]; then
  git clone --depth 1 https://github.com/zju3dv/street_gaussians.git "$REPO"
fi
cd "$REPO"
# Patch the COLMAP calls for CPU-only COLMAP. Safe to re-run: the values below are re-applied every time.
CM=script/waymo/colmap_waymo_full.py
# extractor: add CPU flags once, then (re)set the values
sed -i 's/colmap feature_extractor \\/colmap feature_extractor --SiftExtraction.use_gpu 0 \\/' $CM
grep -q 'SiftExtraction.num_threads' $CM || \
  sed -i 's/--SiftExtraction.use_gpu 0 /--SiftExtraction.use_gpu 0 --SiftExtraction.num_threads 0 /' $CM
grep -q 'SiftExtraction.max_image_size' $CM || \
  sed -i 's/--SiftExtraction.use_gpu 0 /--SiftExtraction.use_gpu 0 --SiftExtraction.max_image_size 0 /' $CM
sed -i -E "s/--SiftExtraction.num_threads [0-9]+/--SiftExtraction.num_threads $COLMAP_EXTRACT_THREADS/; s/--SiftExtraction.max_image_size [0-9]+/--SiftExtraction.max_image_size $COLMAP_MAX_IMAGE_SIZE/" $CM
# matcher: frames are a video sequence, so sequential matching (neighbours only) instead of exhaustive (all pairs)
sed -i 's/colmap exhaustive_matcher \\/colmap sequential_matcher --SiftMatching.use_gpu 0 --SequentialMatching.loop_detection 0 \\/' $CM
grep -q 'SiftMatching.num_threads' $CM || \
  sed -i 's/--SiftMatching.use_gpu 0 /--SiftMatching.use_gpu 0 --SiftMatching.num_threads 0 /' $CM
grep -q 'SequentialMatching.overlap' $CM || \
  sed -i 's/--SiftMatching.num_threads \([0-9]*\) /--SiftMatching.num_threads \1 --SequentialMatching.overlap 0 /' $CM
sed -i -E "s/--SiftMatching.num_threads [0-9]+/--SiftMatching.num_threads $COLMAP_MATCH_THREADS/; s/--SequentialMatching.overlap [0-9]+/--SequentialMatching.overlap $COLMAP_OVERLAP/" $CM
grep -E 'colmap (feature_extractor|sequential_matcher)' $CM

echo "=== [5/8] Python env ==="
source "$CONDA_DIR/etc/profile.d/conda.sh"
if ! conda env list | grep -q "^$ENV "; then
  conda create -y -n $ENV python=3.8
fi
source $WS/sg_env.sh
TORCH_IDX=https://download.pytorch.org/whl/cu116
pip install torch==1.13.1+cu116 torchvision==0.14.1+cu116 torchaudio==0.13.1 --extra-index-url $TORCH_IDX
# Pin torch so newer requirements (torchmetrics, kornia, timm) can't pull in torch 2.x.
printf 'torch==1.13.1+cu116\ntorchvision==0.14.1+cu116\ntorchaudio==0.13.1\nnumpy==1.23.5\nprotobuf<3.20\n' > /tmp/sg_constraints.txt
grep -v nvdiffrast requirements.txt > /tmp/sg_requirements.txt
pip install -r /tmp/sg_requirements.txt -c /tmp/sg_constraints.txt --extra-index-url $TORCH_IDX
pip install gdown ninja -c /tmp/sg_constraints.txt
# nvdiffrast must build against the env's torch, not a fresh one in an isolated build env
pip install --no-build-isolation git+https://github.com/NVlabs/nvdiffrast.git -c /tmp/sg_constraints.txt

echo "=== [6/8] CUDA extensions (sm_$ARCH) ==="
pip install --no-build-isolation ./submodules/diff-gaussian-rasterization
pip install --no-build-isolation ./submodules/simple-knn
pip install ./submodules/simple-waymo-open-dataset-reader -c /tmp/sg_constraints.txt
python script/test_gaussian_rasterization.py
python -c "import torch, diff_gaussian_rasterization, simple_knn._C, nvdiffrast.torch; \
print('torch', torch.__version__, '| cuda ok:', torch.cuda.is_available(), '|', torch.cuda.get_device_name(0))"

echo "=== [7/8] Waymo example scenes (authors' preprocessed data) ==="
mkdir -p data/waymo/training data/_download
if [ ! -d data/waymo/training/002 ]; then
  # Only scene 002 is fetched (each scene is ~4 GB zipped, ~4 GB extracted); skip if a zip is already here.
  if ! ls data/_download/*.zip >/dev/null 2>&1; then
    gdown 1ljFCHVrAXIKDOAFP8t7FxggzQo31FaIc -O data/_download/002.zip || \
      echo "!! gdown failed -- download 002.zip manually into $REPO/data/_download/"
  fi
  find data/_download -name '*.zip' -exec unzip -q -o {} -d data/_download \;
  find data/_download \( -name '*.tar' -o -name '*.tar.gz' -o -name '*.tgz' \) -exec tar --no-same-owner -xf {} -C data/_download \;
  for id in 002 031; do
    src=$(find data/_download -type d -name "$id" | head -1)
    if [ -n "$src" ] && [ ! -d "data/waymo/training/$id" ]; then mv "$src" "data/waymo/training/$id"; fi
  done
  [ -d data/waymo/training/002 ] && rm -f data/_download/*.zip   # extracted; free the space
fi
ls data/waymo/training
ls data/waymo/training/002 2>/dev/null | head -20 || true

echo "=== [8/8] Cleanup ==="
conda clean -a -y >/dev/null; pip cache purge >/dev/null || true
echo
echo "Setup done. Each new terminal:   source $WS/sg_env.sh"
echo "Train (scene 002):               python -u train.py --config configs/example/waymo_train_002.yaml to_cuda True"
echo "Export for Unity (after train):  python streetvoyager_export.py --config configs/example/waymo_train_002.yaml mode evaluate --axes_test"
