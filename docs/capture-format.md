# Capture format

A capture is what a self-driving car's cameras would have recorded in the (edited) scene: one image per camera per
frame, the camera calibration, the car's pose and a 3D box for every car. The cars you placed, moved or added are
labelled exactly, so a capture is ready-made, perfectly labelled data for training or testing driving models
(perception, prediction, end-to-end planners) on rare situations.

Made in the app with the Home menu's **Snapshot** (this moment) and **Clip** (the next 5 seconds at 10 frames per
second) buttons. The result opens in VR right away, and each camera's view cone lights up on the recording car for a
few seconds. The camera layout follows the scene's dataset (nuScenes 6 cameras, Waymo 5 cameras); the `rig` setting
in `streetvoyager.json` picks another ([getting-started.md](getting-started.md#settings-and-defaults)).

## Folder

```
<app folder>/Captures/<scene>_<date>_<time>/
  capture.json
  CAM_FRONT/000000.jpg  000001.jpg …
  CAM_FRONT_RIGHT/…  CAM_BACK_RIGHT/…  CAM_BACK/…  CAM_BACK_LEFT/…  CAM_FRONT_LEFT/…
```

One folder per camera of the rig: the six above for nuScenes; `FRONT`, `FRONT_LEFT`, `FRONT_RIGHT`, `SIDE_LEFT`,
`SIDE_RIGHT` for Waymo.

`<app folder>` is the folder of `StreetVoyager.exe` (in the editor: the Unity project folder). The `capturesFolder`
setting changes it.

## capture.json

```jsonc
{
  "format": "streetvoyager-capture", "version": 1,
  "scene": "parking_0916", "created": "2026-11-20T14:05:31",
  "frame": "global: x forward, y left, z up …",
  "rig": { "name": "nuScenes 6-camera surround rig", "source": "nuScenes v1.0-mini calibrated_sensor, scene-0916 …" },
  "sensors": {
    "CAM_FRONT": {
      "translation": [1.70, 0.02, 1.51],          // camera position in the ego frame (m)
      "rotation": [0.4998, -0.5030, 0.4998, -0.4974],   // camera -> ego (w, x, y, z)
      "camera_intrinsic": [[1266.4, 0, 816.3], [0, 1266.4, 491.5], [0, 0, 1]],
      "width": 1600, "height": 900
    }, …
  },
  "frames": [
    {
      "index": 0, "time_s": 13.1, "scene_frame": 131.0,
      "ego_pose": { "translation": [x, y, z], "rotation": [w, x, y, z] },   // ego -> global
      "images": { "CAM_FRONT": "CAM_FRONT/000000.jpg", … },
      "objects": [
        { "track_id": "car_07", "class": "vehicle", "added": false,
          "translation": [x, y, z],            // box centre, global
          "size_wlh": [w, l, h],               // width, length, height (m)
          "rotation": [w, x, y, z] }, …        // box -> global
      ]
    }, …
  ]
}
```

The calibration values in this example are from the nuScenes dataset (CC BY-NC-SA 4.0, see
[NOTICE.md](../NOTICE.md)).

## Conventions (the same as nuScenes)

- **Global frame:** right-handed, metres, x forward / y left / z up, fixed for the scene (Unity's world turned into
  this convention: x = Unity z, y = −Unity x, z = Unity y).
- **Ego frame:** the recording car, origin at the rear axle on the ground, x forward, y left, z up.
- **Camera frame:** x right, y down, z forward (OpenCV); pixels from the top-left corner.
- **Quaternions:** (w, x, y, z), each mapping the named frame into its parent (camera → ego, ego → global,
  box → global).
- **Box frame:** x along the car's length (forward), y across it (left), z up; `size_wlh` = width, length, height.
- A point **p** on a box goes to pixels as: global `g = R_box·p + t_box` → ego `e = R_egoᵀ(g − t_ego)` → camera
  `c = R_camᵀ(e − t_cam)` → pixel `K·c / c_z`. `tools/diagnostics/check_boxes.py` does exactly this and draws the boxes
  on the images (green: recorded cars, orange: cars added in the editor).

## Notes

- Images are rendered with each camera's exact intrinsics (including its principal point), at its full resolution.
- The nuScenes rig is the real calibration of the car that recorded nuScenes scene-0916; the Waymo rig follows
  Waymo's published 5-camera layout.
- Box sizes come from each car's splat bounds, so they can be slightly larger than the car's body.
- Hidden and deleted cars are left out; cars added in the editor are marked `"added": true`.
- Coordinates are in the scene's own frame (the recording's start), not latitude / longitude.
