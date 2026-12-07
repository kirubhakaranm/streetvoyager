# streetvoyager (scene pipeline)

The Python side of StreetVoyager. It takes the output of an exporter (`../exporters/`) and turns it into a scene
folder with a `scene.json` that the Unity importer reads (format: `../docs/scene-format.md`).

```bash
pip install -e ".[dev]"
pytest -q
```

## The standard path

```bash
streetvoyager prepare <exporter output folder> --name my_street --out ../scenes
```

`prepare` runs these steps in order, writing intermediate files to a temporary folder (the exporter's folder is
never changed) and validating the result:

| Step | What it does | Turn it off / change it |
|---|---|---|
| road-clean | removes the haze floating over the road along the recorded drive | `--no-road-clean` |
| trim | drops background splats more than 4 m above the ground; the biggest speed win in VR | `--max-height 0` (off) or another height |
| stabilize | freezes parked vehicles and smooths moving ones in `tracks.json` | opt-in: `--stabilize` |
| sky | fills the untrained parts of the 360° sky image | `--no-sky` |
| ingest | writes `<out>/<name>/` with `scene.json`, `background.ply`, `objects/`, `tracks.json`, `ego.json`, `sky.png` | `--skip-class pedestrian` drops a class |

road-clean and trim follow the recorded drive, so they need an `ego.json`; without one they are skipped. Remaining
floaters can be removed by hand in a splat editor such as SuperSplat before importing, or with `cleanup` from a cut
file (below).

Then, in Unity: **StreetVoyager > Import Scene Folder…** and pick the new folder.

## The single steps

`prepare` is built from these commands, which can also be run one at a time (each writes a new file and refuses to
overwrite its input):

| Command | Purpose |
|---|---|
| `validate <ply>…` | check that PLY files are 3D Gaussian splatting PLYs |
| `ingest <folder> --name …` | turn a folder of PLYs into a scene folder |
| `check <scene folder>` | validate a scene folder against its `scene.json` |
| `road-clean`, `trim`, `prune` | lighter, cleaner backgrounds |
| `stabilize` | steadier vehicle tracks |
| `sky` | a full 360° sky (`--from-env-map` for DriveStudio's `sky_latlong.png`) |
| `ego-waymo` | `ego.json` from a Street Gaussians Waymo `ego_pose/` folder |
| `car-library` | Asset Harvester cars → a car library for the Add menu |
| `cleanup <scene folder> --name … [--cuts cuts.json] [--drop id …]` | a new scene folder with hand-marked floaters removed (cut file: volumes and single splats) and badly reconstructed objects left out |

Run `streetvoyager <command> -h` for the options of each.
