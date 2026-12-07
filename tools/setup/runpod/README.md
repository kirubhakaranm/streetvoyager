# Cloud GPU setup

Scripts that install the reconstruction methods on a Linux GPU machine. They are written for
[RunPod](https://www.runpod.io/) pods but work on any Ubuntu machine with an NVIDIA GPU. Each one is safe to re-run:
finished steps are skipped.

| Script | What it does |
|---|---|
| `setup-street-gaussians.sh` | Street Gaussians and the Waymo example scenes |
| `setup-drivestudio.sh` | DriveStudio / OmniRe environment (CUDA 11.7, torch 2.0, gsplat 1.3, pytorch3d); set `WS=/root/ws` on pods with a global volume |
| `setup-asset-harvester.sh` | NVIDIA Asset Harvester environment and model weights |
| `env-archive.sh` | `save` / `restore` the whole built environment as one archive, so a new pod is ready in minutes instead of a ~40 min rebuild |

## Requirements and tips

- **GPU:** A100 or L40S. Hopper (H100) and Blackwell GPUs do not work with the CUDA 11.x builds these methods need.
- **Ubuntu 24.04 images:** use gcc-9; `setup-street-gaussians.sh` applies the needed `types.h` `__int128` patch.
- **Open files:** run `ulimit -n 65536` before training (a low limit shows up as "CUDA devices busy").
- **Threads:** set `OMP_NUM_THREADS=8`. For COLMAP, use the CPU with limited threads and the sequential matcher
  for video frames.
- **Memory:** a ~1000-image run needs about 52 GB of host RAM; run one training at a time per machine.
- **Storage:** keep data on a network volume (100 GB holds two Waymo scenes and their outputs).
- **RunPod global volumes** are object storage mounted with FUSE: use them for data, checkpoints, exports and the
  `env-archive.sh` archive, but install and run on the pod's local disk (`WS=/root/ws`). Keep `HF_HOME` on local
  disk too, because `chmod` fails on the volume.
