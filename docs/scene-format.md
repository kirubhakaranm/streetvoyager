# Scene folder format (v1)

A scene folder is the hand-off between reconstruction (Python, GPU machines) and the viewer (Unity).
`streetvoyager prepare` (or `ingest`) writes it; the Unity importer reads it.

```
scenes/<name>/
  scene.json            manifest (below)
  background.ply        static scene
  objects/car_01.ply    one file per object, in the object's own frame
  tracks.json           optional: per-frame object poses
  ego.json              optional: recording-vehicle path
  sky.png               optional: equirectangular 360° sky
```

## Coordinates

All poses and PLY positions are in **Unity coordinates**: metres, left-handed, **x right, y up,
z forward**, relative to the scene root. Data from right-handed z-up datasets (Waymo, nuScenes:
x forward, y left, z up) is converted with

```
            [ 0 -1  0 ]
TO_UNITY =  [ 0  0  1 ]      p_unity = TO_UNITY · p,   R_unity = TO_UNITY · R · TO_UNITYᵀ
            [ 1  0  0 ]
```

The aras-p importer does not flip any axis. Objects are stored in their own frame: +z is the front
of the car, +x its right side, +y up, origin at the box centre.

## PLYs

Standard 3D Gaussian Splatting PLYs (`binary_little_endian`, float properties): `x y z`, `nx ny nz`,
`f_dc_0..2`, `f_rest_*` (0, 9, 24 or 45 → SH degree 0–3), `opacity` (logit), `scale_0..2` (log),
`rot_0..3` (w, x, y, z). Check files with `streetvoyager validate`, and a whole folder with `streetvoyager check`.

## scene.json

```json
{
  "format": "streetvoyager-scene", "version": 1, "name": "waymo_002",
  "background": {"id": "bg", "file": "background.ply", "splats": 4772046, "sh_degree": 3, "class": "background"},
  "objects": [
    {"id": "car_01", "file": "objects/car_01.ply", "splats": 31385, "sh_degree": 3,
     "class": "vehicle", "source_name": "obj_000", "animated": true}
  ],
  "tracks": "tracks.json", "ego": "ego.json", "sky": "sky.png",
  "fps": 10, "units": "meters", "up_axis": "y", "notes": ""
}
```

| Field | Meaning |
|---|---|
| `id` | Unique name. It becomes the Unity GameObject name and the track name. Prefix by class: `car_`, `pedestrian_`, `cyclist_`, `sign_`, `object_`. |
| `source_name` | Original file stem (e.g. `obj_000`), kept for traceability |
| `animated` | `true` if the object has a track. Objects without a track are static but still editable in VR. |
| `tracks`, `ego`, `sky` | Optional; `null` when absent |

## tracks.json

```json
{"fps": 10, "first_frame": 0, "last_frame": 198,
 "objects": [{"name": "car_01", "cls": "vehicle", "frames": [0, 1, ...],
              "pos": [x, y, z, ...], "rot": [x, y, z, w, ...]}]}
```

`frames` are integer frame numbers (they may skip). The object is visible only between its first and
last frame. `pos` / `rot` give the object frame in the scene, one pose per entry in `frames`.

## ego.json

```json
{"fps": 10, "frames": [0, 1, ...], "pos": [x, y, z, ...], "rot": [x, y, z, w, ...]}
```

This is the recording vehicle's pose per frame, on the same clock and in the same frame as
`tracks.json`. It places the recording car and its cameras, and is used by the Driver, Drone and Tabletop views and the top-view screen. Create it from Waymo
poses with `streetvoyager ego-waymo`.

## Versioning

Readers must check `format` and `version`. New optional fields can be added without changing the
version; any change to existing fields means `version: 2`.
