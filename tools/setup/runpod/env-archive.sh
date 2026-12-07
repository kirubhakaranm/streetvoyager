#!/usr/bin/env bash
# Save / restore the built pod environment (Miniforge envs, CUDA 11.7, DriveStudio, Asset Harvester code,
# Hugging Face cache, preprocessed data) as ONE archive on the RunPod global volume.
# A global volume is object storage (FUSE): fine for one big file, too slow / broken (no chmod) to run envs from.
#   bash env-archive.sh save      # on a pod with a working /root/ws, before terminating  (~10 min)
#   bash env-archive.sh restore   # on a fresh pod, then re-run the setup scripts (they skip built parts)
set -euo pipefail
WS=${WS:-/root/ws}
ARCHIVE=${ARCHIVE:-/workspace/env/ws_env.tar.zst}
case "${1:-}" in
  save)
    mkdir -p "$(dirname "$ARCHIVE")"
    cd "$WS"
    # Asset Harvester weights (12 GB) re-download from Hugging Face in about a minute
    tar -cf - --exclude=asset-harvester/checkpoints miniforge3 cuda-11.7 drivestudio asset-harvester hf_cache data ds_env.sh \
      | zstd -T12 -3 -o "$ARCHIVE"
    ls -la "$ARCHIVE" ;;
  restore)
    mkdir -p "$WS" && cd "$WS"
    zstd -dc -T0 "$ARCHIVE" | tar -x
    echo "restored to $WS. Next: WS=$WS bash setup-drivestudio.sh; WS=$WS bash setup-asset-harvester.sh" ;;
  *) echo "usage: $0 save|restore"; exit 1 ;;
esac
