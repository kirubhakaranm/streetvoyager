"""List the nuScenes instance tokens of vehicles that never move in a scene (attributes vehicle.parked / stopped,
cycle.without_rider), for `streetvoyager stabilize --static-tokens`.

    python nuscenes_static.py <nuscenes_root> scene-0916 > static_tokens.txt
"""

import json
import sys
from pathlib import Path

root, scene_name = Path(sys.argv[1]), sys.argv[2]
version = next(p.name for p in root.iterdir() if p.name.startswith("v1.0-"))


def J(n):
    return json.loads((root / version / f"{n}.json").read_text())


scene = next(s for s in J("scene") if s["name"] == scene_name)
samples = {s["token"]: s for s in J("sample")}
keys, t = set(), scene["first_sample_token"]
while t:
    keys.add(t)
    t = samples[t]["next"]
attr = {a["token"]: a["name"] for a in J("attribute")}
STATIC = {"vehicle.parked", "vehicle.stopped", "cycle.without_rider"}
seen = {}
for a in J("sample_annotation"):
    if a["sample_token"] in keys:
        names = {attr[x] for x in a["attribute_tokens"]}
        seen.setdefault(a["instance_token"], set()).update(names)
static = sorted(tok for tok, names in seen.items() if names and names <= STATIC)
print("\n".join(static))
print(f"{len(static)} static of {len(seen)} annotated instances", file=sys.stderr)
