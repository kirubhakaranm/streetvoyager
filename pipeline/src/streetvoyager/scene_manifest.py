"""scene.json: the manifest describing one scene folder (see docs/scene-format.md)."""

from __future__ import annotations

import json
from dataclasses import asdict, dataclass, field
from pathlib import Path

FORMAT = "streetvoyager-scene"
VERSION = 1


@dataclass
class SplatEntry:
    id: str  # clean name used everywhere downstream (bg, car_01, object_03, ...)
    file: str  # path relative to the scene folder
    splats: int = 0
    sh_degree: int = 0
    cls: str = "object"  # vehicle, pedestrian, object, background
    source_name: str = ""  # original file / track name, for traceability
    animated: bool = False  # has a track in tracks.json


@dataclass
class SceneManifest:
    name: str
    background: SplatEntry
    objects: list[SplatEntry] = field(default_factory=list)
    tabletop_background: SplatEntry | None = None  # optional lighter / cleaner background for the miniature view
    tracks: str | None = None  # tracks.json (object ids already renamed)
    ego: str | None = None  # ego.json (recording-vehicle path)
    sky: str | None = None  # equirectangular sky image
    fps: float | None = None
    units: str = "meters"
    up_axis: str = "y"  # Unity convention
    notes: str = ""

    def to_json(self) -> dict:
        d = {"format": FORMAT, "version": VERSION, **asdict(self)}
        for e in [d["background"], *d["objects"], d["tabletop_background"]]:
            if e is not None:
                e["class"] = e.pop("cls")
        return d

    def save(self, folder: str | Path) -> Path:
        path = Path(folder) / "scene.json"
        path.write_text(json.dumps(self.to_json(), indent=2))
        return path

    @staticmethod
    def load(folder: str | Path) -> "SceneManifest":
        d = json.loads(
            (Path(folder) / "scene.json").read_text(encoding="utf-8-sig")
        )  # tolerate a BOM (files saved on Windows)
        if d.get("format") != FORMAT:
            raise ValueError(f"{folder}/scene.json is not a {FORMAT} manifest")
        d.pop("format"), d.pop("version")

        def entry(e):
            e = dict(e)
            e["cls"] = e.pop("class", "object")
            return SplatEntry(**e)

        d["background"] = entry(d["background"])
        d["objects"] = [entry(e) for e in d.get("objects", [])]
        if d.get("tabletop_background"):
            d["tabletop_background"] = entry(d["tabletop_background"])
        return SceneManifest(**d)

    def validate(self, folder: str | Path) -> list[str]:
        """Problems found (empty list = valid). Checks files exist and ids are unique."""
        folder = Path(folder)
        problems = []
        extra = [self.tabletop_background] if self.tabletop_background else []
        ids = [e.id for e in [self.background, *self.objects, *extra]]
        if len(set(ids)) != len(ids):
            problems.append("duplicate ids")
        for e in [self.background, *self.objects, *extra]:
            if not (folder / e.file).is_file():
                problems.append(f"missing {e.file}")
        for opt in (self.tracks, self.ego, self.sky):
            if opt and not (folder / opt).is_file():
                problems.append(f"missing {opt}")
        return problems
