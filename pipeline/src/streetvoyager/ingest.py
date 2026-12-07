"""Turn a folder of 3DGS PLY files (+ optional tracks / ego / sky) into a clean scene folder.

Input can be anything, e.g. the output of exporters/street_gaussians/export.py:
    background.ply  objects/obj_000.ply ...  tracks.json  sky_latlong.png
or just a loose set of PLYs. The output always looks the same:
    <out>/<name>/scene.json  background.ply  objects/car_01.ply ...  tracks.json  ego.json  sky.png
"""

from __future__ import annotations

import json
import re
import shutil
from pathlib import Path

from . import ply_io
from .scene_manifest import SceneManifest, SplatEntry

# class name (from tracks.json) -> id prefix
PREFIX = {
    "vehicle": "car",
    "truck": "truck",
    "bus": "bus",
    "motorcycle": "motorcycle",
    "pedestrian": "pedestrian",
    "cyclist": "cyclist",
    "sign": "sign",
}
BACKGROUND_HINT = re.compile(r"(^|[_\-.])(background|bg|scene|static)([_\-.]|$)", re.I)
SKY_NAMES = ("sky_filled.png", "sky.png", "sky_latlong.png")


def _find_plys(folder: Path) -> list[Path]:
    return sorted(p for p in folder.rglob("*.ply") if p.is_file())


def pick_background(plys: list[Path], explicit: str | None = None) -> Path:
    """Explicit path or name > a file named like background/bg/static > the largest file."""
    if explicit and Path(explicit).is_file():
        return Path(explicit)
    if explicit:
        for p in plys:
            if p.name == explicit or str(p).endswith(explicit):
                return p
        raise FileNotFoundError(f"background '{explicit}' not found among {[p.name for p in plys]}")
    named = [p for p in plys if BACKGROUND_HINT.search(p.stem)]
    if len(named) == 1:
        return named[0]
    return max(plys, key=lambda p: p.stat().st_size)


def _transfer(src: Path, dst: Path, mode: str) -> None:
    dst.parent.mkdir(parents=True, exist_ok=True)
    if dst.exists() or dst.is_symlink():
        dst.unlink()
    if mode == "copy":
        shutil.copy2(src, dst)
    elif mode == "move":
        shutil.move(str(src), dst)
    elif mode == "link":
        dst.symlink_to(src.resolve())
    else:
        raise ValueError(f"unknown mode {mode}")


def ingest(
    source: str | Path,
    out_root: str | Path,
    name: str,
    *,
    background: str | None = None,
    tracks: str | Path | None = None,
    ego: str | Path | None = None,
    sky: str | Path | None = None,
    skip_classes: tuple[str, ...] = (),
    min_splats: int = 1,
    mode: str = "copy",
    tabletop_background: str | Path | None = None,
) -> SceneManifest:
    source = Path(source)
    out = Path(out_root) / name
    if out.exists() and any(out.iterdir()):
        raise FileExistsError(f"{out} already exists and is not empty")
    plys = _find_plys(source)
    if not plys:
        raise FileNotFoundError(f"no .ply files under {source}")

    # optional side files: explicit path, else found next to the PLYs
    tracks = Path(tracks) if tracks else next(iter(source.rglob("tracks.json")), None)
    ego = Path(ego) if ego else next(iter(source.rglob("ego.json")), None)
    sky = Path(sky) if sky else next((p for n in SKY_NAMES for p in source.rglob(n)), None)
    track_data = json.loads(tracks.read_text()) if tracks else None
    track_by_name = {o["name"]: o for o in track_data["objects"]} if track_data else {}

    bg_path = pick_background(plys, background)
    bg_header = ply_io.validate(bg_path)
    _transfer(bg_path, out / "background.ply", mode)
    manifest = SceneManifest(
        name=name,
        background=SplatEntry(
            "bg", "background.ply", bg_header.vertex_count, bg_header.sh_degree, "background", bg_path.name
        ),
    )

    # objects: if the source has an objects/ folder, only PLYs inside it count (so background variants or
    # test files next to the background are not mistaken for objects); otherwise every other PLY is an object
    obj_dir = source / "objects"
    external_bg = bg_path not in plys  # e.g. a pruned background: the source's own background is not an object
    candidates = [
        p
        for p in plys
        if p != bg_path
        and (not obj_dir.is_dir() or obj_dir in p.parents)
        and not (external_bg and BACKGROUND_HINT.search(p.stem))
    ]
    ignored = [p.name for p in plys if p != bg_path and p not in candidates]
    if ignored:
        manifest.notes = "ignored (not in objects/): " + ", ".join(ignored)

    # validate, drop skipped / near-empty ones, number per class in a stable order
    counters: dict[str, int] = {}
    renamed: dict[str, str] = {}
    for p in candidates:
        h = ply_io.validate(p)
        track = track_by_name.get(p.stem)
        cls = track["cls"] if track else "object"
        if cls in skip_classes or h.vertex_count < min_splats:
            continue
        prefix = PREFIX.get(cls, "object")
        counters[prefix] = counters.get(prefix, 0) + 1
        new_id = f"{prefix}_{counters[prefix]:02d}"
        rel = f"objects/{new_id}.ply"
        _transfer(p, out / rel, mode)
        manifest.objects.append(SplatEntry(new_id, rel, h.vertex_count, h.sh_degree, cls, p.stem, track is not None))
        renamed[p.stem] = new_id

    if track_data:
        kept = []
        for o in track_data["objects"]:
            if o["name"] in renamed:
                o = dict(o, name=renamed[o["name"]])
                kept.append(o)
        track_data["objects"] = kept
        (out / "tracks.json").write_text(json.dumps(track_data))
        manifest.tracks = "tracks.json"
        manifest.fps = track_data.get("fps")
    if ego:
        _transfer(ego, out / "ego.json", "copy")
        manifest.ego = "ego.json"
    if sky:
        _transfer(sky, out / f"sky{sky.suffix}", "copy")
        manifest.sky = f"sky{sky.suffix}"

    if tabletop_background:
        th = ply_io.validate(tabletop_background)
        _transfer(Path(tabletop_background), out / "background_tabletop.ply", "copy")
        manifest.tabletop_background = SplatEntry(
            "bg_tabletop",
            "background_tabletop.ply",
            th.vertex_count,
            th.sh_degree,
            "background",
            Path(tabletop_background).name,
        )
    problems = manifest.validate(out)
    if problems:
        raise RuntimeError(f"ingest produced an invalid scene: {problems}")
    manifest.save(out)
    return manifest
