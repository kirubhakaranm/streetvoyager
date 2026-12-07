"""One command from an exporter's output to a scene folder ready for the Unity importer.

The standard path, each step optional:

    exporter folder (background.ply, objects/, tracks.json, ego.json, sky image)
      -> road-clean   remove the haze floating over the road along the drive (needs ego.json)
      -> trim         drop background splats more than N metres above the ground (needs ego.json)
      -> stabilize    freeze parked vehicles and smooth moving ones in tracks.json (opt-in)
      -> sky          fill the untrained parts of the sky image
      -> ingest       write <out>/<name>/ with scene.json
      -> check        validate the result

Intermediate files go to a temporary folder; the exporter's folder is never changed.
"""

from __future__ import annotations

import tempfile
from pathlib import Path

from .ingest import SKY_NAMES, _find_plys, ingest, pick_background
from .scene_manifest import SceneManifest


def prepare(
    source: str | Path,
    out_root: str | Path,
    name: str,
    *,
    road_clean: bool = True,
    max_height: float | None = 4.0,
    stabilize: bool = False,
    sky: bool = True,
    skip_classes: tuple[str, ...] = (),
    log=print,
) -> SceneManifest:
    """Run the standard steps on an exporter folder and return the new scene's manifest."""
    source = Path(source)
    if not source.is_dir():
        raise FileNotFoundError(f"no exporter folder at {source}")
    out_scene = Path(out_root) / name
    if out_scene.exists():
        raise FileExistsError(f"{out_scene} exists: choose a new --name (scenes are never overwritten)")

    background = pick_background(_find_plys(source))
    ego = source / "ego.json" if (source / "ego.json").exists() else None
    tracks = source / "tracks.json" if (source / "tracks.json").exists() else None
    sky_image = next((p for n in SKY_NAMES for p in source.rglob(n)), None)
    log(
        f"source: background {background.name}, tracks {'yes' if tracks else 'no'}, "
        f"ego {'yes' if ego else 'no'}, sky {sky_image.name if sky_image else 'no'}"
    )

    with tempfile.TemporaryDirectory(prefix=f"streetvoyager_{name}_") as work:
        work = Path(work)
        if (road_clean or max_height) and ego is None:
            log("no ego.json: skipping road-clean and trim (both follow the recorded drive)")
        if road_clean and ego is not None:
            from .road import road_clean as clean_road

            cleaned = work / "background_road_clean.ply"
            r = clean_road(background, cleaned, ego=ego)
            log(f"road-clean: {r['input']:,} -> {r['output']:,} splats")
            background = cleaned
        if max_height and ego is not None:
            from .trim import trim

            trimmed = work / "background_trim.ply"
            r = trim(background, trimmed, ego=ego, max_height=max_height)
            log(f"trim at {max_height} m: {r['input']:,} -> {r['output']:,} splats")
            background = trimmed
        if stabilize and tracks is not None:
            from .tracks import stabilize as stabilize_tracks

            steady = work / "tracks.json"
            r = stabilize_tracks(tracks, steady)
            log(f"stabilize: {r['parked']} parked, {r['moving']} moving")
            tracks = steady
        if sky and sky_image is not None:
            from .sky import fill_sky, sky_from_env_map

            filled = work / "sky.png"
            # DriveStudio writes a learned environment map; other exporters a partly trained sky image
            r = (
                sky_from_env_map(sky_image, filled)
                if sky_image.name == "sky_latlong.png"
                else fill_sky(sky_image, filled)
            )
            log(f"sky: {sky_image.name} -> sky.png")
            sky_image = filled

        manifest = ingest(
            source,
            out_root,
            name,
            background=str(background),
            tracks=tracks,
            ego=ego,
            sky=sky_image,
            skip_classes=skip_classes,
        )

    problems = manifest.validate(out_scene)
    if problems:
        raise ValueError(f"{out_scene} failed validation:\n" + "\n".join(problems))
    log(
        f"scene '{name}': background {manifest.background.splats:,} splats, {len(manifest.objects)} objects -> {out_scene}"
    )
    return manifest
