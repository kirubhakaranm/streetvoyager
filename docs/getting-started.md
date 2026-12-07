# Getting started

This guide takes you from a fresh clone to walking through a street in VR, and then to a standalone app.

## What you need

- **Windows 10/11 PC** with an NVIDIA GPU that supports DirectX 12.
- **Meta Quest** (tested with Quest 3) and the **Meta Horizon Link** app, with a Link cable or Air Link. Without a
  headset the editor still runs, with mouse and keyboard.
- **Unity Hub** and **Unity 2022.3.62f3** (Hub offers to install it when you open the project).
- **Git** and **Python 3.9+**.
- **A scene folder.** Driving data and reconstructions are not included in this repository; step 3 explains how
  to make one.

## 1. Get the code and the splat renderer

StreetVoyager draws Gaussian splats with Aras Pranckevičius' UnityGaussianSplatting, plus two small patches. The
Unity project expects the renderer in `deps/` inside the repository:

```bash
git clone https://github.com/kirubhakaranm/streetvoyager.git
cd streetvoyager
git clone https://github.com/aras-p/UnityGaussianSplatting.git deps/UnityGaussianSplatting
cd deps/UnityGaussianSplatting
git checkout 2c6fed3
git apply ../../third_party/unity-gaussian-splatting-patches/0001-composite-skip-empty-pixels.patch
git apply ../../third_party/unity-gaussian-splatting-patches/0002-respect-camera-culling-mask.patch
cd ../..
```

The same commands work in PowerShell and in a macOS or Linux terminal. What the patches do:

| Patch | What it does |
|---|---|
| `0001-composite-skip-empty-pixels.patch` | Discards pixels that no splat covers in the composite pass, instead of dividing by a zero alpha (which shows as black holes in the sky on Metal). |
| `0002-respect-camera-culling-mask.patch` | Makes each camera skip splat objects on layers it does not render. The bird's-eye camera and the Tabletop view rely on it. |

## 2. Open the Unity project

1. In Unity Hub: **Add > Add project from disk**, and pick `unity/StreetVoyagerProject`.
2. Open it with Unity 2022.3.62f3. The first import takes a few minutes. When it finishes, the **Console**
   (Window > General > Console) should show no red errors.
3. Import the VR rig: **Window > Package Manager > XR Interaction Toolkit > Samples > Starter Assets > Import**.
   Without it, imported scenes get a desktop camera instead of a VR rig.
4. For VR: in the Meta Horizon Link app, go to **Settings > General** and set Meta Horizon Link as the active
   OpenXR runtime. Then put on the headset and turn on Link.

The project already has OpenXR, the Oculus Touch controller profile and DirectX 12 set up.

## 3. Make a scene folder

A scene folder holds a street as StreetVoyager reads it: `scene.json`, the background, one file per vehicle,
their tracks, the recording car's path and the sky ([scene-format.md](scene-format.md)).

1. **Reconstruct a scene** from your own copy of the Waymo Open Dataset or nuScenes on a Linux GPU machine, with
   Street Gaussians or DriveStudio, and export it. See [exporters/README.md](../exporters/README.md), and
   [tools/setup/runpod/README.md](../tools/setup/runpod/README.md) to install the methods on a cloud GPU.
2. **Turn the export into a scene folder** with the pipeline, on any machine:

   ```bash
   cd pipeline
   python -m venv .venv              # Windows, if `python` is older than 3.9: py -3.12 -m venv .venv
   .venv\Scripts\activate            # macOS / Linux: source .venv/bin/activate
   pip install -e ".[dev]"
   streetvoyager prepare <export folder> --name my_street --out ../scenes
   ```

   `prepare` cleans the road, trims splats high above the street (faster in VR), fills the sky and checks the
   result. Each step, and how to change it, is in [pipeline/README.md](../pipeline/README.md).

Run `pytest -q` in `pipeline/` to check the pipeline itself.

## 4. Import the scene and play

1. In Unity: **StreetVoyager > Import Scene Folder…** and pick your scene folder. The importer builds a Unity
   scene with the splats, the sky, the traffic and the VR rig, and opens it. The first import of a large scene
   takes a few minutes.
2. Press **Play**. With Link on, you are in the street in VR; without a headset, see the desktop controls below.

### Pictures and extra cars for the Add menu (optional)

In edit mode, the Add menu offers copies of the scene's own vehicles. To show a picture of each, and to add
complete cars from a library:

1. Make a car library from NVIDIA Asset Harvester output with `streetvoyager car-library`
   ([exporters/README.md](../exporters/README.md)), then **StreetVoyager > Import Car Library…** and pick its folder.
   Do this once per project.
2. With a street scene open: **StreetVoyager > Set Up Add Menu for Open Scene**. This renders a picture of every
   vehicle, links the library (if imported) and saves the scene. Do this once per scene.

## 5. Build the start screen and the app

1. **StreetVoyager > Build Start Screen.** This builds a start screen for every imported scene (with a preview
   picture of each) and puts it first in the build settings.
2. **File > Build Settings > Build** (target: Windows) and choose an output folder.
3. Turn on Link in the headset, then run `StreetVoyager.exe`. Without a headset it runs on the monitor.

To import and build without opening the editor:
`tools\build\build.ps1 -Project unity\StreetVoyagerProject -Scene scenes\my_street -Player builds\StreetVoyager.exe`
(macOS / Linux: `tools/build/build.sh`).

## Controls

In VR, the left controller's menu button opens the **Home menu**, which has every action as a button: views,
time, editing, capture, settings and help. **Help** shows the controls card below.

| Action | Quest controllers |
|---|---|
| Open / close the menu | Left menu button |
| Press a button | Point with the right controller, pull the trigger |
| Walk / turn | Left stick / right stick |
| Up / down | B / A |
| Walk faster / slower | Y / X |
| Pause / play | Right trigger (pointing away from menus) |
| Rewind / fast-forward | Hold right grip / hold left grip |
| Replay from the start | Left trigger |
| Next view | Click the right stick |
| Edit cars | Click the left stick |
| Select a car | Point at it, pull the trigger |
| Drag a car | Hold the right grip; while dragging, the left stick turns it and the right stick slides it |

Without a headset (in the editor):

| Action | Mouse and keyboard |
|---|---|
| Look around | Hold the right mouse button and drag, or hold Alt / Option and move the mouse; F / H turn, T / G look up / down |
| Move | W A S D, Shift for faster |
| Press a button | Left click |
| Spectator view on / off | F2 |

## Settings and defaults

- **In the app:** the start screen's **Settings** picks the street, its detail level, the starting view, first-time
  tips and the spectator view. Choices are remembered between runs.
- **Defaults for your build:** put a `streetvoyager.json` next to `StreetVoyager.exe` (or next to the Unity
  project folder in the editor) with any field of `StreetVoyagerConfig`, for example:

  ```json
  {"startView": "Driver", "tipsOnByDefault": false, "rig": "waymo_5cam", "capturesFolder": "D:/captures"}
  ```

- **Top-down view:** a fifth view, a bird's-eye camera screen in front of you. It is off by default because it
  renders the street twice and is slow on laptop GPUs. Turn it on with
  `"offeredViews": ["Walk", "Driver", "Drone", "TopDown", "Tabletop"]` in `streetvoyager.json`.
- **Captures** are saved to `Captures/` next to the app by default ([capture-format.md](capture-format.md)).

## Troubleshooting

| Problem | Fix |
|---|---|
| Red errors about `GaussianSplatting` when the project opens | The renderer is missing from `deps/UnityGaussianSplatting`; redo step 1. |
| Desktop camera instead of VR in an imported scene | Import the XRI Starter Assets (step 2.3), then import the scene again. |
| Play does not show in the headset | Link must be on and set as the active OpenXR runtime (step 2.4). |
| Low frame rate in VR | Close the Unity editor before running the built app (both share the GPU), and choose a lower detail level in Settings. Trim the scene harder with `streetvoyager prepare --max-height 2.5`. |
| The start screen says "No streets" | Import at least one scene, then run **Build Start Screen** again. |
