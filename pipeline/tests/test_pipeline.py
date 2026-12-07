import json

import numpy as np
import pytest
from PIL import Image
from streetvoyager import cli, ego, ply_io
from streetvoyager.ingest import ingest
from streetvoyager.prune import prune
from streetvoyager.scene_manifest import SceneManifest
from streetvoyager.sky import fill_sky

PROPS = (
    ["x", "y", "z", "nx", "ny", "nz", "f_dc_0", "f_dc_1", "f_dc_2"]
    + [f"f_rest_{i}" for i in range(45)]
    + ["opacity", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3"]
)


def make_ply(path, n, seed=0, spread=10.0):
    rng = np.random.default_rng(seed)
    d = rng.normal(size=(n, len(PROPS))).astype(np.float32)
    d[:, :3] *= spread
    path.parent.mkdir(parents=True, exist_ok=True)
    ply_io.write(path, PROPS, d)
    return d


def test_ply_roundtrip(tmp_path):
    d = make_ply(tmp_path / "a.ply", 100)
    h, d2 = ply_io.read(tmp_path / "a.ply")
    assert h.vertex_count == 100 and h.sh_degree == 3 and not h.missing()
    np.testing.assert_array_equal(d, d2)


def test_validate_rejects_truncated_and_non_3dgs(tmp_path):
    make_ply(tmp_path / "a.ply", 100)
    raw = (tmp_path / "a.ply").read_bytes()
    (tmp_path / "t.ply").write_bytes(raw[:-50])
    with pytest.raises(ply_io.PlyError):
        ply_io.validate(tmp_path / "t.ply")
    ply_io.write(tmp_path / "pts.ply", ["x", "y", "z"], np.zeros((5, 3), np.float32))
    with pytest.raises(ply_io.PlyError):
        ply_io.validate(tmp_path / "pts.ply")


def _street_gaussians_export(src):
    make_ply(src / "background.ply", 500)
    make_ply(src / "objects" / "obj_004.ply", 50, 1)
    make_ply(src / "objects" / "obj_020.ply", 60, 2)
    make_ply(src / "objects" / "obj_031.ply", 40, 3)
    make_ply(src / "background_lite.ply", 200, 4)  # variant next to the background: must be ignored
    tracks = {
        "fps": 10,
        "objects": [
            {"name": "obj_004", "cls": "vehicle", "frames": [0], "pos": [0, 0, 0], "rot": [0, 0, 0, 1]},
            {"name": "obj_020", "cls": "pedestrian", "frames": [0], "pos": [0, 0, 0], "rot": [0, 0, 0, 1]},
            {"name": "obj_031", "cls": "vehicle", "frames": [0], "pos": [0, 0, 0], "rot": [0, 0, 0, 1]},
        ],
    }
    (src / "tracks.json").write_text(json.dumps(tracks))
    Image.new("RGB", (8, 4), (100, 150, 230)).save(src / "sky_latlong.png")


def test_ingest_street_gaussians_layout(tmp_path):
    src = tmp_path / "export"
    _street_gaussians_export(src)
    m = ingest(src, tmp_path / "scenes", "demo")
    out = tmp_path / "scenes" / "demo"
    assert [o.id for o in m.objects] == ["car_01", "pedestrian_01", "car_02"]
    assert [o.source_name for o in m.objects] == ["obj_004", "obj_020", "obj_031"]
    assert all(o.animated for o in m.objects)
    assert "background_lite.ply" in m.notes
    t = json.loads((out / "tracks.json").read_text())
    assert [o["name"] for o in t["objects"]] == ["car_01", "pedestrian_01", "car_02"]
    loaded = SceneManifest.load(out)
    assert loaded.validate(out) == [] and loaded.sky == "sky.png" and loaded.fps == 10
    with pytest.raises(FileExistsError):
        ingest(src, tmp_path / "scenes", "demo")


def test_ingest_loose_plys_and_skip(tmp_path):
    src = tmp_path / "loose"
    make_ply(src / "my_street.ply", 400)
    make_ply(src / "thing_a.ply", 30, 1)
    make_ply(src / "thing_b.ply", 3, 2)
    m = ingest(src, tmp_path / "scenes", "loose", min_splats=10)
    assert m.background.source_name == "my_street.ply"
    assert [o.id for o in m.objects] == ["object_01"] and not m.objects[0].animated
    assert m.tracks is None


def test_ingest_background_from_elsewhere(tmp_path):
    src = tmp_path / "export"
    _street_gaussians_export(src)
    make_ply(tmp_path / "work" / "bg_lite.ply", 120, 9)
    m = ingest(src, tmp_path / "scenes", "lite", background=str(tmp_path / "work" / "bg_lite.ply"))
    assert m.background.splats == 120 and m.background.source_name == "bg_lite.ply"
    assert "background.ply" in m.notes and len(m.objects) == 3  # the original background is not an object


def test_cli_ingest_and_check(tmp_path, capsys):
    src = tmp_path / "export"
    _street_gaussians_export(src)
    assert (
        cli.main(["ingest", str(src), "--name", "s", "--out", str(tmp_path / "scenes"), "--skip-class", "pedestrian"])
        == 0
    )
    assert cli.main(["check", str(tmp_path / "scenes" / "s")]) == 0
    assert "pedestrian_01" not in capsys.readouterr().out


def test_ego_identity_and_heading(tmp_path):
    poses = np.tile(np.eye(4), (3, 1, 1))
    poses[:, 0, 3] = [0, 1, 2]  # driving along +x (forward)
    e = ego.from_poses(poses, center="mean")
    pos = np.array(e["pos"]).reshape(-1, 3)
    np.testing.assert_allclose(pos[:, 2], [-1, 0, 1])  # Waymo forward -> Unity +z
    np.testing.assert_allclose(e["rot"][:4], [0, 0, 0, 1], atol=1e-6)
    yaw = np.eye(4)
    yaw[:2, :2] = [[0, -1], [1, 0]]  # turned 90 deg left (towards +y)
    q = ego.from_poses(yaw[None], center="none")["rot"]
    # left turn in Waymo = rotation about Unity -y: q = (0, -sin45, 0, cos45)
    np.testing.assert_allclose(q, [0, -np.sqrt(0.5), 0, np.sqrt(0.5)], atol=1e-6)
    d = tmp_path / "ego_pose"
    d.mkdir()
    for i, p in enumerate(poses):
        np.savetxt(d / f"{i:06d}.txt", p)
        np.savetxt(d / f"{i:06d}_0.txt", np.eye(4))
    assert len(ego.from_waymo_ego_dir(d)["frames"]) == 3


def test_prune(tmp_path):
    make_ply(tmp_path / "bg.ply", 2000, spread=5)
    r = prune(tmp_path / "bg.ply", tmp_path / "small.ply", min_opacity=0.5, corridor=None, max_splats=300)
    assert r["output"] <= 300
    h, d = ply_io.read(tmp_path / "small.ply")
    assert h.vertex_count == r["output"]
    assert (1 / (1 + np.exp(-d[:, PROPS.index("opacity")])) >= 0.5).all()
    (tmp_path / "ego.json").write_text(json.dumps({"pos": [0, 0, -5, 0, 0, 5]}))
    r2 = prune(tmp_path / "bg.ply", tmp_path / "c.ply", min_opacity=0, corridor=2.0, ego=tmp_path / "ego.json")
    _, d2 = ply_io.read(tmp_path / "c.ply")
    assert r2["output"] < 2000 and (np.abs(d2[:, 0]) <= 2.0 + 1e-5).all()


def test_fill_sky(tmp_path):
    img = np.full((64, 128, 3), 255, np.uint8)
    img[5:25] = (90, 140, 220)  # a band of trained blue sky
    Image.fromarray(img).save(tmp_path / "sky.png")
    r = fill_sky(tmp_path / "sky.png", tmp_path / "out.png", size=(64, 32))
    out = np.asarray(Image.open(tmp_path / "out.png"))
    assert out.shape == (32, 64, 3) and 0 < r["trained_fraction"] < 1
    assert out[0, 0, 2] > out[0, 0, 0] and tuple(out[-1, 0]) == (118, 112, 104)
