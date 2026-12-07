# Notices

StreetVoyager's own code and scripts are under the MIT License (see `LICENSE`).

## Included third-party material

| What | Where | Licence |
|---|---|---|
| Material Icons (Google), v1.017 | `unity/com.streetvoyager.viewer/Runtime/Resources/StreetVoyager/Icons/` | Apache License 2.0 (`Icons/LICENSE.txt`) |
| SV Display: the Bold instance of Orbitron (The Orbitron Project Authors), renamed as the licence asks | `…/Resources/StreetVoyager/Fonts/` | SIL Open Font License 1.1 (`Fonts/OFL.txt`) |
| Patches to UnityGaussianSplatting (commit `2c6fed3`), Copyright (c) 2023 Aras Pranckevičius | `third_party/unity-gaussian-splatting-patches/` | MIT, like the renderer they patch (`LICENSE.md` in that folder) |
| nuScenes camera calibration (the 6-camera layout of the car that recorded scene-0916), from the [nuScenes](https://www.nuscenes.org) dataset by Motional, converted to StreetVoyager's rig format | `…/Resources/StreetVoyager/Rigs/nuscenes_6cam.json`, and the example values in `docs/capture-format.md` | [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/): non-commercial use only, and shared under the same licence, not MIT |
| Street Gaussians training config for Waymo scene 002, modified from its `configs/example/waymo_train_002.yaml`, Copyright (c) 2026 ZJU3DV Group at Zhejiang University | `exporters/street_gaussians/configs/` | Project Registration License v1.0 (`LICENSE-street_gaussians.md` in that folder) |
| XR Interaction Toolkit project settings | `unity/StreetVoyagerProject/Assets/XR`, `Assets/XRI` | Unity Companion License |

Details for the icons and the font: `unity/com.streetvoyager.viewer/Runtime/Resources/StreetVoyager/NOTICE.md`.

## Not included

These are needed for a full experience but are not distributed here; see the docs for how to get them.

- **Driving data and reconstructions.** Scenes come from the Waymo Open Dataset (Waymo Dataset License Agreement
  for Non-Commercial Use) and nuScenes (CC BY-NC-SA 4.0). Reconstructions trained on them are derived from that
  data, so they are not published; the exporters and the pipeline rebuild them from your own copy of the data.
- **Reconstruction methods.** Street Gaussians, DriveStudio / OmniRe and NVIDIA Asset Harvester are installed
  separately (`tools/setup/runpod/`) under their own licences.
- **The splat renderer.** UnityGaussianSplatting is downloaded into `deps/` and patched with the patches above
  ([docs/getting-started.md](docs/getting-started.md), step 1).
- **Meta Quest controller models.** They are under the Oculus SDK License; if the Meta XR Core SDK is installed,
  copy them in as described in `ControllerHint.cs`, otherwise generic controllers are shown.
