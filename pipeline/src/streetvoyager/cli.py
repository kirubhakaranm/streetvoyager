"""Command line: streetvoyager <command> ...  (see `streetvoyager -h`)."""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path

from . import ego as ego_mod
from . import ply_io
from .ingest import ingest
from .prune import prune
from .scene_manifest import SceneManifest
from .sky import fill_sky


def _cmd_validate(a):
    ok = True
    for path in a.files:
        try:
            h = ply_io.validate(path)
            print(f"OK   {path}: {h.vertex_count:,} splats, SH degree {h.sh_degree}")
        except ply_io.PlyError as e:
            ok = False
            print(f"FAIL {e}")
    return 0 if ok else 1


def _cmd_ingest(a):
    m = ingest(
        a.source,
        a.out,
        a.name,
        background=a.background,
        tracks=a.tracks,
        ego=a.ego,
        sky=a.sky,
        skip_classes=tuple(a.skip_class or ()),
        min_splats=a.min_splats,
        mode=a.mode,
        tabletop_background=a.tabletop_background,
    )
    print(
        f"scene '{m.name}': background {m.background.splats:,} splats, {len(m.objects)} objects"
        f"{', tracks' if m.tracks else ''}{', ego' if m.ego else ''}{', sky' if m.sky else ''}"
    )
    for o in m.objects:
        print(
            f"  {o.id:<14} <- {o.source_name:<14} {o.cls:<10} {o.splats:>8,} splats{'  animated' if o.animated else ''}"
        )
    if m.notes:
        print(f"  note: {m.notes}")
    print(f"-> {Path(a.out) / a.name / 'scene.json'}")
    return 0


def _cmd_prepare(a):
    from .prepare import prepare

    prepare(
        a.source,
        a.out,
        a.name,
        road_clean=not a.no_road_clean,
        max_height=a.max_height or None,
        stabilize=a.stabilize,
        sky=not a.no_sky,
        skip_classes=tuple(a.skip_class or ()),
    )
    return 0


def _cmd_cleanup(a):
    from .cleanup import cleanup

    cleanup(a.scene, a.out, a.name, cuts=a.cuts, drop=tuple(a.drop or ()))
    return 0


def _cmd_check(a):
    m = SceneManifest.load(a.scene)
    problems = m.validate(a.scene)
    print("valid" if not problems else "\n".join(problems))
    return 0 if not problems else 1


def _cmd_ego(a):
    e = ego_mod.from_waymo_ego_dir(a.ego_pose_dir, a.fps, a.center)
    ego_mod.save(e, a.out)
    print(f"{len(e['frames'])} frames -> {a.out}")
    return 0


def _cmd_prune(a):
    r = prune(
        a.src,
        a.dst,
        min_opacity=a.min_opacity,
        corridor=a.corridor,
        ego=a.ego,
        max_splats=a.max_splats,
        max_scale=a.max_scale,
    )
    print(f"{r['input']:,} -> {r['output']:,} splats ({100 * r['output'] / max(r['input'], 1):.0f}%) -> {a.dst}")
    return 0


def _cmd_stabilize(a):
    from .tracks import stabilize

    static = set(Path(a.static_tokens).read_text().split()) if a.static_tokens else None
    r = stabilize(a.src, a.dst, parked_move=a.parked_move, window=a.window, static_tokens=static)
    print(f"{r['parked']} parked (frozen, shown for the whole clip), {r['moving']} moving (smoothed) -> {a.dst}")
    return 0


def _cmd_trim(a):
    from .trim import trim

    r = trim(a.src, a.dst, ego=a.ego, max_height=a.max_height, ground_offset=a.ground_offset)
    print(
        f"{r['input']:,} -> {r['output']:,} splats ({100 * r['output'] / max(r['input'], 1):.0f}%), kept up to "
        f"{r['max_height']} m above the ground (ground = ego pose {r['ground_offset']:+.2f} m) -> {a.dst}"
    )
    return 0


def _cmd_road_clean(a):
    from .road import road_clean

    _safe_output(a.src, a.dst, a.overwrite)
    r = road_clean(a.src, a.dst, ego=a.ego, lane=a.lane, side=a.side, lane_top=a.lane_top)
    print(
        f"{r['input']:,} -> {r['output']:,} splats; removed over the lane {r['lane']:,}, faint at the roadside "
        f"{r['side']:,}, rising off the road {r['rising']:,}; kept {r['protected']:,} in solid upright structures -> {a.dst}"
    )
    return 0


def _cmd_car_library(a):
    """Asset Harvester cars (cars/index.json) -> a car library folder: fitted PLYs plus library.json."""
    from .car_fit import fit_car

    src, out = Path(a.src), Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    entries = []
    for e in json.loads((src / "index.json").read_text()):
        dst = out / f"{e['name']}.ply"
        if dst.exists() and not a.overwrite:
            raise SystemExit(f"{dst} exists; pass --overwrite to replace it")
        r = fit_car(src / e["name"] / "gaussians.ply", dst, size_lwh=e["estimated_size_lwh_m"])
        label = e.get("description", e["name"])
        entries.append(
            {
                "id": e["name"],
                "label": label[:1].upper() + label[1:],
                "file": dst.name,
                "class": e.get("category", "vehicle").split(".")[-1],
                "size_m": r["size_m"],
                "source": "NVIDIA Asset Harvester",
                "splats": r["splats"],
            }
        )
        print(f"{e['name']}: {r['splats']:,} splats, {r['size_m']} m ({label})")
    (out / "library.json").write_text(
        json.dumps({"format": "streetvoyager-car-library", "version": 1, "cars": entries}, indent=2)
    )
    return 0


def _cmd_sky(a):
    if a.from_env_map:
        from .sky import sky_from_env_map

        r = sky_from_env_map(a.src, a.dst)
    else:
        r = fill_sky(a.src, a.dst)
    print(json.dumps(r))
    return 0


def _safe_output(src, dst, overwrite=False):
    """Never touch an input: prune / trim / stabilize / sky always write a new file."""
    if Path(dst).resolve() == Path(src).resolve():
        raise SystemExit(f"refusing to write over the input {src}: choose a new output name")
    if Path(dst).exists() and not overwrite:
        raise SystemExit(f"{dst} exists; pass --overwrite to replace it (inputs are never replaced)")


def main(argv=None):
    p = argparse.ArgumentParser(prog="streetvoyager", description=__doc__)
    sub = p.add_subparsers(dest="cmd", required=True)

    s = sub.add_parser("validate", help="check that PLY files are 3D Gaussian Splatting PLYs")
    s.add_argument("files", nargs="+")
    s.set_defaults(fn=_cmd_validate)

    s = sub.add_parser("ingest", help="turn a folder of PLYs into a clean scene folder with scene.json")
    s.add_argument("source", help="folder with PLYs (and optionally objects/, tracks.json, ego.json, sky image)")
    s.add_argument("--name", required=True, help="scene name (folder name under --out)")
    s.add_argument("--out", default="scenes", help="scenes root folder (default: scenes)")
    s.add_argument(
        "--background",
        help="background: a file name in the source, or a path to any PLY (e.g. a pruned one); default: auto-detect",
    )
    s.add_argument("--tracks"), s.add_argument("--ego"), s.add_argument("--sky")
    s.add_argument("--skip-class", action="append", help="drop objects of this class, e.g. pedestrian")
    s.add_argument("--min-splats", type=int, default=1, help="drop objects with fewer splats")
    s.add_argument("--mode", choices=["copy", "move", "link"], default="copy")
    s.add_argument("--tabletop-background", help="optional cleaner background PLY used only in the Tabletop view")
    s.set_defaults(fn=_cmd_ingest)

    s = sub.add_parser("prepare", help="the standard path: exporter folder -> cleaned, validated scene folder")
    s.add_argument("source", help="an exporter's output folder (background.ply, objects/, tracks.json, ego.json, sky)")
    s.add_argument("--name", required=True, help="scene name (folder name under --out)")
    s.add_argument("--out", default="scenes", help="scenes root folder (default: scenes)")
    s.add_argument("--max-height", type=float, default=4.0, help="trim background above this many metres (0 = no trim)")
    s.add_argument("--no-road-clean", action="store_true", help="keep the haze over the road")
    s.add_argument("--stabilize", action="store_true", help="freeze parked vehicles and smooth moving ones")
    s.add_argument("--no-sky", action="store_true", help="use the sky image as exported")
    s.add_argument("--skip-class", action="append", help="drop objects of this class, e.g. pedestrian")
    s.set_defaults(fn=_cmd_prepare)

    s = sub.add_parser("cleanup", help="bake hand cleanup into a new scene: cut floaters, drop broken objects")
    s.add_argument("scene", help="a scene folder (with scene.json)")
    s.add_argument("--name", required=True, help="name of the new scene folder")
    s.add_argument("--out", default="scenes", help="scenes root folder (default: scenes)")
    s.add_argument("--cuts", help="cut file (JSON): volumes and listed splats to remove from the background")
    s.add_argument("--drop", action="append", help="leave out an object, e.g. bus_01 (repeatable)")
    s.set_defaults(fn=_cmd_cleanup)

    s = sub.add_parser("check", help="validate a scene folder against its scene.json")
    s.add_argument("scene")
    s.set_defaults(fn=_cmd_check)

    s = sub.add_parser("ego-waymo", help="ego.json from a Street Gaussians Waymo ego_pose/ folder")
    s.add_argument("ego_pose_dir"), s.add_argument("out")
    s.add_argument("--fps", type=float, default=10.0)
    s.add_argument("--center", choices=["mean", "none"], default="mean")
    s.set_defaults(fn=_cmd_ego)

    s = sub.add_parser("prune", help="lighter background: drop faint / far splats, optionally keep top-N")
    s.add_argument("src"), s.add_argument("dst")
    s.add_argument("--min-opacity", type=float, default=0.2)
    s.add_argument("--corridor", type=float, default=25.0, help="metres from the ego path (or bounds); 0 = off")
    s.add_argument("--ego", help="ego.json to measure the corridor from")
    s.add_argument("--max-splats", type=int)
    s.add_argument("--max-scale", type=float, help="drop splats larger than this (metres, largest axis)")
    s.set_defaults(fn=_cmd_prune)

    s = sub.add_parser("trim", help="drop background splats higher than a limit above the ground (faster rendering)")
    s.add_argument("src"), s.add_argument("dst")
    s.add_argument("--ego", required=True, help="ego.json: the ground follows the recorded drive")
    s.add_argument("--max-height", type=float, default=4.0, help="metres above the ground to keep")
    s.add_argument(
        "--ground-offset", type=float, help="ground relative to the ego pose (m); default: found from the data"
    )
    s.set_defaults(fn=_cmd_trim)

    s = sub.add_parser("road-clean", help="remove the haze floating over the road, keep lampposts, poles, trees")
    s.add_argument("src"), s.add_argument("dst")
    s.add_argument("--ego", required=True, help="ego.json: the road follows the recorded drive")
    s.add_argument("--lane", type=float, default=2.0, help="metres from the path where anything 0.3-2.2 m up goes")
    s.add_argument("--side", type=float, default=6.0, help="metres from the path where faint haze goes")
    s.add_argument("--lane-top", type=float, default=2.2, help="height (m) up to which the lane is cleared")
    s.add_argument("--overwrite", action="store_true")
    s.set_defaults(fn=_cmd_road_clean)

    s = sub.add_parser("car-library", help="Asset Harvester cars -> a car library for the add-car menu")
    s.add_argument("src", help="Asset Harvester cars folder (with index.json)")
    s.add_argument("out", help="library folder to write (fitted PLYs + library.json)")
    s.add_argument("--overwrite", action="store_true")
    s.set_defaults(fn=_cmd_car_library)

    s = sub.add_parser("stabilize", help="tracks.json: freeze parked vehicles, smooth moving ones")
    s.add_argument("src"), s.add_argument("dst")
    s.add_argument("--parked-move", type=float, default=1.0, help="start-to-end move below which a track is parked (m)")
    s.add_argument("--window", type=int, default=9, help="smoothing window for moving tracks (frames)")
    s.add_argument(
        "--static-tokens",
        help="file with source_tokens of stationary objects (e.g. exporters/drivestudio/nuscenes_static.py)",
    )
    s.set_defaults(fn=_cmd_stabilize)

    s = sub.add_parser("sky", help="full 360-degree sky from a partially trained equirectangular sky")
    s.add_argument("src"), s.add_argument("dst")
    s.add_argument(
        "--from-env-map",
        action="store_true",
        help="src is a learned environment map (DriveStudio sky_latlong.png): keep only its sky colours",
    )
    s.set_defaults(fn=_cmd_sky)

    for name in ("prune", "trim", "stabilize", "sky"):
        sub.choices[name].add_argument("--overwrite", action="store_true", help="replace an existing output file")
    a = p.parse_args(argv)
    if a.cmd in ("prune", "trim", "stabilize", "sky"):
        _safe_output(a.src, a.dst, a.overwrite)
    return a.fn(a)


if __name__ == "__main__":
    sys.exit(main())
