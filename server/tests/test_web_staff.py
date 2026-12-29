"""I4/I11 fixtures and state transitions for the browser's staff scenes."""
import json
from datetime import timedelta
from pathlib import Path

import pytest
from fastapi.testclient import TestClient

from app import refs, schemas
from web_fake import fake_api, staff_scenes

FM = "fm_demo_3f"
BUNDLES = refs.bundle_validator(Path(__file__).resolve().parents[2] / "contracts" / "schemas")
MODELS = {
    "runs_active": ("/staff/runs/active", schemas.StaffActiveRunsResponse),
    "buttons": ("/staff/buttons", schemas.StaffButtonsResponse),
    "devices": ("/staff/devices", schemas.StaffDevicesResponse),
    "maps": ("/maps", schemas.MapListResponse),
}


@pytest.fixture
def client():
    staff_scenes.states.clear()
    with TestClient(fake_api.app, headers={"X-Device-Token": fake_api.TOKEN}) as c:
        yield c
    staff_scenes.states.clear()


@pytest.mark.parametrize("scene", ["idle", "running", "alerts", "busy", "install", "offline", "old_server"])
def test_contracts(client, scene):
    assert client.get("/staff", params={"scene": scene}).status_code == 200
    schemas.StaffUiConfigResponse.model_validate(client.get("/staff/ui-config").json())
    folder = fake_api.FIXTURES / scene
    for name, (path, model) in MODELS.items():
        reply = client.get(path)
        if scene == "old_server" and name != "devices":
            assert reply.status_code == 404
            continue
        model.model_validate_json((folder / f"{name}.json").read_bytes())
        assert reply.status_code == 200
        model.model_validate(reply.json())
    for file in folder.glob("map_*.json"):
        bundle = json.loads(file.read_text(encoding="utf8"))
        BUNDLES.validate(bundle)
        floor = bundle["floor_map"]
        response = client.get(f"/maps/{floor['floor_map_id']}/versions/{floor['version']}")
        assert response.json() == bundle
        assert "zone_graph" in bundle and "buttons" in bundle


@pytest.mark.parametrize("asset", ["staff.js", "staff_logic.js", "staff.css", "common.js", "common.css", "labels_ko.js"])
def test_public(client, asset):
    client.headers.clear()
    r = client.get("/static/" + asset)
    assert r.status_code == 200
    assert "http://" not in r.text and "https://" not in r.text
    assert "innerHTML" not in r.text


def test_page(client):
    page = client.get("/staff?token=fake-token&scene=idle")
    assert page.status_code == 200
    assert "교관 화면" in page.text and "비상 중단" in page.text
    assert "/static/staff.js" in page.text and "/static/staff.css" in page.text
    assert "http://" not in page.text and "https://" not in page.text
    assert "fake-token" not in page.text
    assert all(not m["active_run"] for m in client.get("/staff/runs/active").json()["maps"])
    buttons = client.get("/staff/buttons").json()["buttons"]
    assert len(buttons) == 4 and sum(bool(b["pairs"]) for b in buttons) == 3


def test_bad_token(client):
    client.get("/staff?scene=bad_token")
    reply = client.get("/staff/ui-config")
    assert reply.status_code == 401
    assert schemas.ErrorResponse.model_validate(reply.json()).error.code == "bad_token"
    assert reply.json() == fake_api.load("bad_token", "error")


def test_close(client):
    client.get("/staff?scene=busy")
    path = "/staff/runs/run_1/close"
    result = schemas.CloseRunResponse.model_validate(client.post(path).json())
    assert result.ok and result.closed_by == "staff"
    assert client.post(path).status_code == 409
    assert client.post("/staff/runs/absent/close").status_code == 404
    maps = client.get("/staff/runs/active").json()["maps"]
    assert maps[0]["active_run"] is None and maps[1]["active_run"]


def test_abort_old_server(client):
    client.get("/staff?scene=old_server")
    assert schemas.OkResponse.model_validate(client.post("/staff/abort/phone_1").json()).ok
    assert client.get("/staff/devices").json()["devices"][0]["status"]["state"] == "Aborted"
    assert client.post("/staff/abort/absent").status_code == 404


def test_press_and_ack(client, monkeypatch):
    client.get("/staff?scene=running")
    stamp = fake_api.now()
    monkeypatch.setattr(staff_scenes, "now", lambda: stamp)
    body = {"floor_map_id": FM, "target_id": "o_faucet_302"}
    result = schemas.StaffPressResponse.model_validate(client.post("/staff/press", json=body).json())
    assert result.routed
    path = "/staff/runs/active"
    press = client.get(path).json()["maps"][0]["presses"][0]
    assert press["press_id"] == result.press_id and press["state"] == "pending"
    stamp += timedelta(seconds=staff_scenes.settings.buttons_ack_timeout_s)
    press = client.get(path).json()["maps"][0]["presses"][0]
    assert press["press_id"] == result.press_id and press["ack"]["result"] == "applied"
    assert client.post("/staff/press", json={**body, "target_id": "e_corr_sm"}).status_code == 422
    client.get("/staff?scene=alerts")
    assert client.post("/staff/press", json=body).json()["reason"] == "device_offline"
    client.get("/staff?scene=idle")
    assert client.post("/staff/press", json=body).json()["reason"] == "no_active_run"


def test_press_uses_active_version_and_pairing_uses_latest(client):
    client.get("/staff?scene=running")
    path = f"/maps/{FM}/buttons/btn_free"
    for target, press_status, pair_status in [
        ("o_ext_corr_s", 200, 422), ("o_ext_replaced", 422, 200)
    ]:
        press = client.post("/staff/press", json={"floor_map_id": FM, "target_id": target})
        pair = client.put(path, json={"target_id": target, "label": "새 소화기"})
        assert press.status_code == press_status and pair.status_code == pair_status


def test_pairing(client):
    client.get("/staff?scene=idle")
    path = f"/maps/{FM}/buttons/btn_free"
    before = client.get("/maps").json()["maps"]
    for target in ("o_ext_corr_s", "e_302_door"):
        body = {"target_id": target, "label": "시험"}
        assert schemas.OkResponse.model_validate(client.put(path, json=body).json()).ok
        pairs = client.get("/staff/buttons").json()["buttons"][-1]["pairs"]
        assert pairs == [dict(**body, floor_map_id=FM, in_latest_version=True)]
    assert client.put(path, json={**body, "target_id": "e_corr_sm"}).status_code == 422
    assert client.put(path + "_missing", json=body).status_code == 422
    assert schemas.OkResponse.model_validate(client.delete(path).json()).ok
    assert not client.get("/staff/buttons").json()["buttons"][-1]["pairs"]
    assert client.delete(path).status_code == 404
    assert client.get("/maps").json()["maps"] == before


def test_time_scenes(client, monkeypatch):
    stamp = fake_api.now()
    monkeypatch.setattr(staff_scenes, "now", lambda: stamp)
    client.get("/staff?scene=install")
    assert not any(b["last_press"] for b in client.get("/staff/buttons").json()["buttons"])
    stamp += timedelta(seconds=12)
    buttons = client.get("/staff/buttons").json()["buttons"]
    assert [b["last_press"]["reason"] for b in buttons] == ["no_active_run"] * 3 + ["unpaired"]
    client.get("/staff?scene=busy")
    assert client.get("/staff/devices").json()["devices"][1]["status"]["phase"] == "align"
    stamp += timedelta(seconds=6)
    assert client.get("/staff/devices").json()["devices"][1]["status"]["phase"] == "put_on"
    client.get("/staff?scene=offline")
    assert client.get("/staff/devices").status_code == 200
    stamp += timedelta(seconds=5)
    assert client.get("/staff/devices").status_code == 503
    stamp += timedelta(seconds=5)
    assert client.get("/staff/devices").status_code == 200
