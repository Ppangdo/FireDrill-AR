import hashlib
import json
from concurrent.futures import ThreadPoolExecutor

import pytest
from fastapi.testclient import TestClient
from sqlmodel import Session

from app import refs
from app.db import ButtonPair, FloorMapVersion
from app.factory import create_app
from fixtures import bundle, settings, upload

FM = "fm_demo_3f"
VERSIONS = f"/maps/{FM}/versions"
AUTH = {"X-Device-Token": "token"}


@pytest.fixture
def client(tmp_path):
    with TestClient(create_app(settings(tmp_path)), headers=AUTH) as c:
        yield c


@pytest.mark.parametrize("change,code,path,target", [
    (lambda f, s: f["edges"][0].update(to="z_room_301"), "edge_same_zone", "floor_map.edges[0].to", "e_301_door"),
    (lambda f, s: f["edges"][0].update(to="z_none"), "edge_side_missing", "floor_map.edges[0].to", "e_301_door"),
    (lambda f, s: [z.update(type="room") for z in f["zones"]], "no_exit", "floor_map.zones", None),
    (lambda f, s: f["anchors"].update(baseline_m=0.5), "baseline_short", "floor_map.anchors.baseline_m", None),
    (lambda f, s: f["anchors"]["A"].update(photo="a.jpg"), "file_missing", "floor_map.anchors.A.photo", None),
    (lambda f, s: s.append(s[0]), "schema_invalid", "scenarios", None),
    (lambda f, s: s[0].update(building_id="other"), "bundle_floor_mismatch", "scenarios[0].building_id", None),
    (lambda f, s: s[0]["player_spawn"].update(pos=[99, 0, 99]), "spawn_outside", "scenarios[0].player_spawn.pos", None),
    (lambda f, s: s[0].update(blocked_edges=["e_bad"]), "schema_invalid", "scenarios[0].blocked_edges[0]", "e_bad"),
    (lambda f, s: f["edges"].pop(0), "zone_unreachable", "floor_map.zones[6]", "z_room_301"),
    (lambda f, s: f["edges"].pop(0), "no_exit_path", "floor_map.zones[6]", "z_room_301"),
    (lambda f, s: f["edges"][0].update(jamb_left=[20, 0, 5]), "edge_far_from_zones", "floor_map.edges[0]", "e_301_door"),
    (lambda f, s: f["zones"][1].update(polygon=f["zones"][0]["polygon"]), "zone_overlap", "floor_map.zones[1].polygon", "z_corr_m"),
    (lambda f, s: f["edges"][0].pop("handle"), "schema_invalid", "floor_map.edges[0]", "e_301_door"),
    (lambda f, s: f["zones"][0].update(type="unknown"), "schema_invalid", "floor_map.zones[0].type", "z_corr_s"),
])
def test_invalid(client, change, code, path, target):
    b = bundle()
    change(b["floor_map"], b["scenarios"])
    result = client.post("/maps/validate", json=b).json()
    assert not result["ok"]
    response = upload(client, b)
    assert response.status_code == 422 and response.json()["error"]["code"] == "map_invalid"
    assert response.json()["issues"] == result["issues"]
    assert any((i["code"], i["level"], i["path"], i["target"]) == (code, "error", "$." + path, target)
               and i["message_ko"] for i in result["issues"])
    assert client.get("/maps").json()["maps"] == []


def test_folder_left_by_a_replaced_db_does_not_block(tmp_path):
    cfg = settings(tmp_path)
    left = cfg.maps_dir / FM / "1"
    left.mkdir(parents=True)
    (left / "old").write_bytes(b"old")
    with TestClient(create_app(cfg), headers=AUTH) as c:
        assert upload(c, bundle()).json()["version"] == 1
    assert not (left / "old").exists()
    assert [p.read_bytes() for p in (cfg.maps_dir / FM).glob("1.orphan-*/old")] == [b"old"]


def test_warn_versions_editor_graph(client):
    b = bundle()
    b["editor_state"] = {"draft": {"uninterpreted": ["가", 3]}, "anchor_corners": {"A": "c_a", "B": "c_b"}}
    b["floor_map"].update(version=99, created_at="client")
    b["scenarios"][0].update(title="실습", lighting={"mode": "night"})
    result = client.post("/maps/validate", json=b).json()
    assert result["ok"] and result["issues"]
    assert all(i["level"] == "warn" and i["code"] == "anchor_near_door" for i in result["issues"])
    for version in (1, 2, 3):
        b["name"] = str(version)
        assert upload(client, b).json() == dict(schema_version=1, floor_map_id=FM, version=version)
    assert client.get("/maps").json()["maps"][0]["latest_version"] == 3
    rows = client.get(VERSIONS).json()["versions"]
    assert [r["version"] for r in rows] == [3, 2, 1]
    assert rows[0]["scenario_ids"] == [b["scenarios"][0]["id"]]
    assert client.get(VERSIONS + "/latest").json()["name"] == "3"
    first = client.get(VERSIONS + "/1").json()
    fm = first["floor_map"]
    assert fm["created_at"] == rows[-1]["created_at"] != "client"
    assert first["name"] == "1" and fm["version"] == 1
    assert first["editor_state"] == b["editor_state"] and first["scenarios"] == b["scenarios"]
    ref, _ = refs.load_tools(client.app.state.settings.contracts_tools_dir)
    assert first["zone_graph"] == ref.to_zone_graph(fm)
    with Session(client.app.state.engine) as s:
        assert s.get(FloorMapVersion, (FM, 1)).warnings == result["issues"]
    fm = b["floor_map"]
    fm["building_id"] = b["scenarios"][0]["building_id"] = "other"
    assert "bundle_floor_mismatch" in {i["code"] for i in upload(client, b).json()["issues"]}


def test_concurrent(client):
    with ThreadPoolExecutor(2) as pool:
        results = list(pool.map(lambda _: upload(client, bundle()).json()["version"], range(2)))
    assert sorted(results) == [1, 2]


def test_photos(client):
    b = bundle()
    b["files"] = ["a.jpg", "a.png"]
    b["floor_map"]["anchors"]["A"]["photo"] = "a.jpg"
    assert "file_missing" in {i["code"] for i in upload(client, b).json()["issues"]}
    for data in (b"old", b"new"):
        assert upload(client, b, [("a.jpg", data), ("a.png", b"png")]).status_code == 200
    client.headers.pop("X-Device-Token")
    for v, data in (("1", b"old"), ("latest", b"new")):
        url = VERSIONS + f"/{v}/files/a.jpg"
        assert client.get(url).status_code == 401
        r = client.get(url + "?token=token")
        assert r.content == data and r.headers["content-type"] == "image/jpeg"
        assert r.headers["etag"] == '"' + hashlib.sha256(data).hexdigest() + '"'
    client.headers.update(AUTH)
    assert client.get(VERSIONS + "/1/files/other.png").status_code == 404
    assert client.get(VERSIONS + "/1/files/a.png").headers["content-type"] == "image/png"
    r = upload(client, b, [("../a.jpg", b"a")])
    assert r.status_code == 422 and "file_unlisted" in {i["code"] for i in r.json()["issues"]}
    b["files"] = ["../a.jpg"]
    assert upload(client, b, [("../a.jpg", b"a")]).status_code == 422


def test_pairs(client):
    b = bundle()
    upload(client, b)
    url = VERSIONS + "/1"
    assert client.get(url).json()["buttons"] == []
    with Session(client.app.state.engine) as s:
        for name, target in (("a", "e_301_door"), ("b", "o_missing")):
            s.add(ButtonPair(floor_map_id=FM, button_id="btn_" + name, target_id=target, label=name))
        s.commit()
        assert len(client.get(f"/maps/{FM}/buttons").json()["buttons"]) == 2
        assert client.get(url).json()["buttons"] == [dict(button_id="btn_a", target_id="e_301_door", label="a")]
        s.get(ButtonPair, (FM, "btn_a")).target_id = "o_document"
        s.commit()
    assert client.get(url).json()["buttons"][0]["target_id"] == "o_document"
    assert len(client.get(VERSIONS).json()["versions"]) == 1


def test_authoring(client, tmp_path, monkeypatch):
    cfg = client.app.state.settings
    kit = client.get("/maps/authoring-kit").json()
    alignment = json.loads((cfg.config_dir / "mobile_runtime.json").read_text(encoding="utf8"))["alignment"]
    assert kit["settings"]["alignment"].items() >= alignment.items()
    assert kit["settings"]["maps"]["max_file_bytes"] == cfg.maps_max_file_bytes
    assert client.get("/maps/editor").status_code == 200
    with monkeypatch.context() as missing:
        missing.setattr(cfg, "static_dir", tmp_path / "without-editor")
        assert client.get("/maps/editor").status_code == 404
    scan = {"scan": ("x.json", b"123")}
    assert client.post("/maps/draft", files=scan).status_code == 422
    client.app.state.convert_scan = lambda raw: {"schema_version": 1, "raw": raw.decode()}
    assert client.post("/maps/draft", files=scan).json() == {"schema_version": 1, "raw": "123"}
    cfg.maps_max_scan_bytes = 2
    assert client.post("/maps/draft", files=scan).status_code == 413
    assert not client.get("/maps").json()["maps"]


def test_limits(client):
    cfg = client.app.state.settings
    cfg.maps_max_file_bytes = 3
    cfg.maps_max_files = 1
    b = bundle()
    b["files"] = ["a.jpg"]
    assert upload(client, b, [("a.jpg", b"abc")]).status_code == 200
    for files in ([("a.jpg", b"abcd")], [("a.jpg", b"a"), ("b.jpg", b"b")]):
        r = upload(client, b, files)
        assert r.status_code == 413 and r.json()["error"]["code"] == "too_large"
    assert client.post("/maps/validate", content=b"{").status_code == 422
    cfg.maps_max_bundle_bytes = 10
    assert upload(client, b).status_code == client.post("/maps/validate", json=b).status_code == 413


def test_not_found(client):
    for path in (VERSIONS, VERSIONS + "/latest", VERSIONS + "/4", VERSIONS + "/bad"):
        assert client.get(path).status_code == 404



def test_photo_write_failure(client, monkeypatch):
    from pathlib import Path

    def fail(*args):
        raise OSError("disk full")

    b = bundle()
    b["files"] = ["a.jpg"]
    monkeypatch.setattr(Path, "write_bytes", fail)
    assert upload(client, b, [("a.jpg", b"abc")]).status_code == 500
    assert not client.get("/maps").json()["maps"]
    assert not list(client.app.state.settings.maps_dir.glob("*/.tmp-*"))


def test_stream_aborts_before_tail(client):
    from starlette.requests import Request
    from app.uploads import multipart
    from fastapi import HTTPException
    import asyncio

    cfg = client.app.state.settings
    cfg.maps_max_file_bytes = 3
    chunks = iter([b'--part\r\nContent-Disposition: form-data; name="files"; filename="a.jpg"\r\n\r\n',
                   b"abcd" * 100])

    async def receive():
        chunk = next(chunks, None)
        assert chunk is not None, "parser requested the tail after exceeding the photo limit"
        return dict(type="http.request", body=chunk, more_body=True)

    async def check():
        request = Request({"type": "http", "headers": [(b"content-type", b"multipart/form-data; boundary=part")]}, receive)
        with pytest.raises(HTTPException) as exc:
            async with multipart(request, cfg):
                pytest.fail("oversized part accepted")
        assert exc.value.status_code == 413

    asyncio.run(check())


def test_recover_committed_photos_and_discard_uncommitted(tmp_path):
    cfg = settings(tmp_path)
    with TestClient(create_app(cfg), headers=AUTH) as c:
        b = bundle()
        b["files"] = ["a.jpg"]
        assert upload(c, b, [("a.jpg", b"data")]).status_code == 200
    c.app.state.engine.dispose()
    root = cfg.maps_dir / FM
    (root / "1").rename(root / ".tmp-committed")
    (root / ".tmp-failed").mkdir()
    (root / ".tmp-failed" / "partial").write_bytes(b"incomplete")
    with TestClient(create_app(cfg), headers=AUTH) as c:
        assert c.get(VERSIONS + "/1/files/a.jpg").content == b"data"
        assert not list(root.glob(".tmp-*"))


def test_alignment_override(tmp_path):
    import shutil

    cfg = settings(tmp_path)
    source = cfg.config_dir
    cfg.config_dir = tmp_path / "cfg"
    cfg.config_dir.mkdir()
    for name in ("evaluation.json", "npc_cache.json", "scenario.json"):
        shutil.copyfile(source / name, cfg.config_dir / name)
    mobile = cfg.config_dir / "mobile_runtime.json"
    mobile.write_text('{"alignment":{"min_baseline_m":1.0}}', encoding="utf8")
    with pytest.raises(ValueError, match="min_anchor_to_door_m"):
        create_app(cfg)
    alignment = {"min_baseline_m": 20, "min_anchor_to_door_m": 0.4}
    mobile.write_text(json.dumps({"alignment": alignment}), encoding="utf8")
    with TestClient(create_app(cfg), headers=AUTH) as c:
        assert c.get("/maps/authoring-kit").json()["settings"]["alignment"] == alignment
        assert c.post("/maps/validate", json=bundle()).json() == dict(schema_version=1, ok=True, issues=[])


def test_converter_failure_and_auth(client):
    def broken(raw):
        raise ValueError("스캔 형식 오류")

    client.app.state.convert_scan = broken
    r = client.post("/maps/draft", files={"scan": ("x", b"data")})
    assert r.status_code == 422 and r.json()["error"] == dict(code="invalid", message="스캔 형식 오류")
    client.headers.clear()
    for path in ("/maps", "/maps/authoring-kit", "/maps/editor", VERSIONS):
        assert client.get(path).status_code == 401
    for path in ("/maps", "/maps/validate", "/maps/draft"):
        assert client.post(path).status_code == 401
