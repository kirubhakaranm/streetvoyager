# StreetVoyager

**Step inside a real self-driving log in VR: replay the traffic, change it, and re-record it through the car's
cameras.**

## The problem

Self-driving cars have to handle rare, risky moments: a car cutting in, a near miss, a vehicle stopped in the wrong
place. Real driving logs contain few of these moments, and staging them on real roads is unsafe and expensive.
Recorded drives can already be rebuilt as 3D scenes, but they are viewed on flat screens and they are fixed: you
can watch what happened, but you cannot change it.

## What StreetVoyager does

StreetVoyager rebuilds recorded drives (Waymo Open Dataset, nuScenes) as 3D Gaussian Splatting scenes and puts you
inside them with a Meta Quest headset. You can walk the street, change the traffic, and capture what the car's
cameras would have seen in your edited version, with the labels a driving model needs.

## Features

- **Four views of a street.** Walk at street level, ride in the recording car (with a top-view map on its screen),
  fly above it as a drone, or see the whole street as a miniature on a table.
- **Time controls.** Pause, play, rewind, fast-forward and replay the recorded traffic.
- **Traffic editing.** Select any vehicle, then drag, turn, speed up, park, reverse, copy or delete it. Add complete
  3D cars from a library, picked from pictures. Edits apply from the moment you make them, so rewinding still shows
  the original drive.
- **The recording car.** Marked EGO. Move it and its whole drive moves with it, or take the wheel and drive it
  yourself.
- **Camera capture with labels.** Take a snapshot or a 5-second clip from the car's surround cameras (nuScenes or
  Waymo layout). Each capture saves the images, camera calibration, the car's pose and a 3D box for every vehicle,
  in a nuScenes-style format, and opens in VR right away.
- **Scene pipeline.** One command, `streetvoyager prepare`, turns a reconstruction into a clean scene folder that
  Unity builds into a playable scene.
- **Works without a headset.** Mouse and keyboard in the Unity editor, plus a steady spectator view for a monitor.

## Videos

<table>
  <tr>
    <th>Trailer</th>
    <th>Demo: editing a driving log in VR</th>
  </tr>
  <tr>
    <td><a href="https://youtu.be/TfYvstwR0WI"><img src="https://img.youtube.com/vi/TfYvstwR0WI/maxresdefault.jpg" width="520" alt="StreetVoyager trailer"></a></td>
    <td><a href="https://youtube.com/shorts/j__MrWOU_sc"><img src="docs/media/demo-thumbnail.jpg" width="260" alt="StreetVoyager demo"></a></td>
  </tr>
</table>

## Learn more

| | |
|---|---|
| [How to run it](docs/getting-started.md) | Requirements, setup, making and importing a scene, controls, building the app |
| [Architecture](docs/architecture.md) | How the pipeline and the VR app fit together, and why |
| [Repository structure](docs/repo-structure.md) | Every folder and file, and what it is for |
| [Scene format](docs/scene-format.md) · [Capture format](docs/capture-format.md) | The data formats in and out of the app |
| [Pipeline](pipeline/README.md) · [Exporters](exporters/README.md) | Turning a reconstruction into a scene |

Driving data and reconstructions are not included; [NOTICE.md](NOTICE.md) explains why and how to make your own.

## Credits

Driving data from the [Waymo Open Dataset](https://waymo.com/open/) and [nuScenes](https://www.nuscenes.org/).
Reconstruction with [Street Gaussians](https://github.com/zju3dv/street_gaussians),
[DriveStudio / OmniRe](https://github.com/ziyc/drivestudio) and
[NVIDIA Asset Harvester](https://github.com/NVIDIA/asset-harvester). Rendering with
[UnityGaussianSplatting](https://github.com/aras-p/UnityGaussianSplatting) by Aras Pranckevičius. Logo font
[Orbitron](https://github.com/theleagueof/orbitron); icons from Google
[Material Icons](https://github.com/google/material-design-icons).

Created by Kirubhakaran Meenakshi Sundaram at the Rochester Institute of Technology, and shown at the Frameless XR
Showcase 2026.

[LinkedIn](https://www.linkedin.com/in/kirubhakaranm/)

## License

[MIT](LICENSE), except the third-party files listed in [NOTICE.md](NOTICE.md), which keep their own licences (the
nuScenes camera calibration, for example, is CC BY-NC-SA 4.0).
