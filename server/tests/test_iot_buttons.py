from __future__ import annotations

from fastapi.testclient import TestClient

from app.factory import create_app
from app.settings import Settings

STAFF = {"X-Device-Token": "staff-token"}
BUTTON = {"X-Button-Token": "button-secret"}


def make_client(tmp_path):
    settings = Settings(
        _env_file=None,
        database_url=f"sqlite:///{(tmp_path / 'iot.db').as_posix()}",
        llm_mode="fake",
        device_tokens="pc-01:pc-token,staff:staff-token",
        button_tokens_raw="button-01:button-secret",
        ws_ping_interval_s=0.05,
    )
    return TestClient(create_app(settings))


def test_button_auth_and_assignment(tmp_path):
    with make_client(tmp_path) as client:
        bad = client.post("/iot/buttons/button-01/heartbeat",
                          json={"boot_id": "b1", "seq": 0})
        assert bad.status_code == 401

        response = client.put(
            "/maps/demo_3f/buttons/button-01",
            headers=STAFF,
            json={"building_id": "demo_3f", "object_id": "o_alarm_3f", "device_id": "pc-01"},
        )
        assert response.status_code == 200
        assert client.get("/staff/buttons", headers=STAFF).json()["buttons"][0]["object_id"] == "o_alarm_3f"

        heartbeat = client.post(
            "/iot/buttons/button-01/heartbeat", headers=BUTTON,
            json={"boot_id": "b1", "seq": 0, "battery_mv": 3900, "rssi": -48},
        )
        assert heartbeat.status_code == 200
        assert heartbeat.json()["ok"] is True


def test_button_press_rejects_stale_and_unassigned(tmp_path):
    with make_client(tmp_path) as client:
        body = {"boot_id": "b1", "seq": 1, "age_ms": 3001, "press_id": "p1"}
        stale = client.post("/iot/buttons/button-01/press", headers=BUTTON, json=body)
        assert stale.status_code == 422

        body["age_ms"] = 0
        missing = client.post("/iot/buttons/button-01/press", headers=BUTTON, json=body)
        assert missing.status_code == 404


def test_button_assignment_can_be_removed(tmp_path):
    with make_client(tmp_path) as client:
        payload = {"building_id": "demo_3f", "object_id": "o_alarm_3f", "device_id": "pc-01"}
        assert client.put("/maps/demo_3f/buttons/button-01", headers=STAFF, json=payload).status_code == 200
        assert client.delete("/maps/demo_3f/buttons/button-01", headers=STAFF).status_code == 200
        assert client.get("/staff/buttons", headers=STAFF).json()["buttons"] == []
