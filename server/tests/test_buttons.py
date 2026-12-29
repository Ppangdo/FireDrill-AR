"""I5/I6/I11 integration tests with SQLite, fake clock and real ASGI sockets."""
import asyncio
import json
import time
from concurrent.futures import ThreadPoolExecutor
from threading import Barrier
from unittest.mock import Mock

import pytest
from starlette.websockets import WebSocketDisconnect
from fastapi.testclient import TestClient

from app.clock import FakeClock
from app.db import ButtonState, Press
from app.factory import create_app
from app.settings import Settings
from fixtures import bundle, settings, upload
from test_runs_v2 import FM, auth, error, row, session, start
from test_server import receive_until, status_msg

PAIR = f"/maps/{FM}/buttons/btn_a"
PRESS = "/buttons/btn_a/press"
TOKEN = {"X-Button-Token": "one"}
DATA = dict(schema_version=1, boot=1, seq=1, held_ms=600, battery_pct=None, fw="test")
DOOR = "e_301_door"


@pytest.fixture
def c(tmp_path):
    cfg = settings(tmp_path, ws_ping_interval_s=.05, button_tokens="btn_a:one,btn_b:two",
                   buttons_heartbeat_s=12)
    cfg.device_tokens = "a:tok-a,b:tok-b,desk:desk-key:web"
    with TestClient(create_app(cfg, clock=FakeClock()), headers=auth("a")) as client:
        assert upload(client, bundle()).status_code == 200
        yield client


def pair(c, target=DOOR, url=PAIR):
    result = c.put(url, json=dict(target_id=target, label="door"))
    assert result.json()["ok"]


def press(c, seq=1, **kw):
    response = c.post(PRESS, headers=TOKEN, json=DATA | dict(seq=seq) | kw)
    assert response.status_code == 200 and response.json()["accepted"]
    return response.json()


def phone(c, device="a"):
    return c.websocket_connect(f"/ws/device/{device}?token=tok-{device}")


def buttons(c):
    return c.get("/staff/buttons").json()["buttons"]


def floor(c):
    return c.get("/staff/runs/active").json()["maps"][0]


def used(ws):
    return receive_until(ws, "object_used")


def sync(ws):
    receive_until(ws, "ping")


def ack(ws, pid, result="applied", reason=None):
    ws.send_json(dict(type="object_used_ack", press_id=pid, result=result, reason=reason, t=4))
    sync(ws)


def test_pairs(c):
    assert press(c)["reason"] == "unpaired"
    for url, target, code in [(PAIR + "x", DOOR, "unknown_button"), (PAIR, "e_lobby", "unknown_target")]:
        error(c.put(url, json=dict(target_id=target, label="x")), 422, code)
    pair(c)
    url = f"/maps/{FM}/versions/latest"
    assert c.get(url).json()["buttons"][0]["target_id"] == DOOR
    pair(c, "o_document")
    data = c.get(url).json()
    assert data["floor_map"]["version"] == 1 and data["buttons"][0]["target_id"] == "o_document"
    changed = json.loads(json.dumps(bundle()).replace("o_document", "o_replaced"))
    assert upload(c, changed).status_code == 200
    assert c.get(url).json()["buttons"] == []
    assert not buttons(c)[0]["pairs"][0]["in_latest_version"]
    assert c.delete(PAIR).json()["ok"]
    error(c.delete(PAIR), 404, "not_found")


def test_tokens_and_schema(c):
    for token in ["", "two", "tok-a"]:
        error(c.post(PRESS, headers={"X-Button-Token": token}, content="{"), 401, "bad_token")
    error(c.get("/staff/buttons", headers={"X-Device-Token": "one"}), 401, "bad_token")
    for body in [{}, DATA | {"age_ms": None}, DATA | {"seq": True}, DATA | {"fw": "x"*33}]:
        error(c.post(PRESS, headers=TOKEN, json=body), 422, "invalid")
    c.headers.clear()
    assert c.get("/static/base.css").status_code == 200
    assert c.get("/static/staff.html").status_code == 404
    error(c.get("/staff/ui-config"), 401, "bad_token")


def test_concurrent_duplicate_and_restart(c):
    pair(c)
    start(c)
    barrier = Barrier(2)

    def send():
        barrier.wait()
        return press(c)

    with phone(c) as ws, ThreadPoolExecutor(2) as pool:
        a, b = [f.result() for f in [pool.submit(send), pool.submit(send)]]
        assert a == b == press(c, age_ms=9999)
        assert used(ws)["press_id"] == a["press_id"]
        c.app.state.runs.clock.advance(1)
        new = press(c, boot=2)
        assert new["press_id"] != a["press_id"] and used(ws)["press_id"] == new["press_id"]
    with TestClient(create_app(c.app.state.settings)) as again:
        assert press(again) == a


def test_offline_retry(c):
    pair(c)
    start(c)
    first = press(c)
    assert first["reason"] == "device_offline"
    with phone(c) as ws:
        assert first == press(c)
        assert used_after_press(c, ws, 2)["press_id"] != first["press_id"]


def used_after_press(c, ws, seq):
    response = press(c, seq)
    assert response["routed"]
    msg = used(ws)
    assert msg["press_id"] == response["press_id"]
    return msg


@pytest.mark.parametrize("hang", [False, True])
def test_failed_send(c, monkeypatch, hang):
    pair(c)
    start(c)
    with phone(c) as ws:
        async def broken(payload):
            if hang:
                await asyncio.sleep(5)
            raise OSError()

        monkeypatch.setattr(c.app.state.hub.conns["a"], "send", broken)
        before = time.monotonic()
        assert press(c)["reason"] == "device_offline"
        assert time.monotonic() - before < 1
        assert "a" not in c.app.state.hub.conns
        # The phone must see the socket close: it only connects again after that.
        with pytest.raises(WebSocketDisconnect):
            while True:
                ws.receive_json()
    c.app.state.runs.clock.advance(2)
    with phone(c) as ws:
        used_after_press(c, ws, 2)


def test_age_debounce(c):
    pair(c)
    start(c)
    with phone(c) as ws:
        assert press(c, age_ms=3001)["reason"] == "too_old"
        assert press(c, 2, age_ms=3000)["routed"]
        used(ws)
        for seq in range(3, 7):
            c.app.state.runs.clock.advance(.2)
            assert press(c, seq)["reason"] == "debounced"
        c.app.state.runs.clock.advance(.2)
        used_after_press(c, ws, 7)


def test_heartbeat(c):
    def beat(boot):
        data = dict(schema_version=1, boot=boot, uptime_s=23, rssi=-60, fw="a", battery_pct=50)
        return c.post("/buttons/btn_a/heartbeat", headers=TOKEN, json=data).json()

    pair(c)
    assert beat(1) == dict(schema_version=1, ok=True, heartbeat_s=12, stay_awake=False)
    start(c)
    assert beat(2)["stay_awake"]
    assert row(c, "btn_a", ButtonState).boots == 1
    assert buttons(c)[0]["rssi"] == -60
    c.delete(PAIR)
    assert not beat(2)["stay_awake"]
    c.app.state.settings.buttons_stay_awake_always = True
    assert beat(2)["stay_awake"]


@pytest.mark.parametrize("result,reason", [("applied", None), ("ignored", "paused"), ("rejected", "no_towel")])
def test_relay(c, result, reason):
    pair(c)
    assert press(c)["reason"] == "no_active_run"
    assert floor(c)["presses"][0]["state"] == "none"
    rid = start(c).json()["run_id"]
    with phone(c) as ws:
        msg = used_after_press(c, ws, 2)
        assert msg == dict(type="object_used", press_id=msg["press_id"], target_id=DOOR, run_id=rid,
                           source="button", held_s=.6, server_time=c.app.state.runs.clock.now().isoformat())
        assert buttons(c)[0]["last_press"]["state"] == "pending"
        ack(ws, msg["press_id"], result, reason)
        last = buttons(c)[0]["last_press"]
        assert last["state"] == result and last["ack"] == dict(result=result, reason=reason, t=4)
        assert last["ack_received_at"] and last == floor(c)["presses"][0]


def test_ack_owner_late_duplicate(c, monkeypatch):
    pair(c)
    start(c)
    runs = c.app.state.runs
    spy = Mock(wraps=runs.record_ack)
    monkeypatch.setattr(runs, "record_ack", spy)
    with phone(c) as ws, phone(c, "b") as other:
        pid = used_after_press(c, ws, 1)["press_id"]
        runs.clock.advance(3)
        ack(other, pid)
        ack(ws, "p_unknown")
        assert floor(c)["presses"][0]["state"] == "timeout"
        spy.assert_not_called()
        ack(ws, pid)
        ack(ws, pid, "ignored", "paused")
        assert floor(c)["presses"][0]["state"] == "applied"
        spy.assert_called_once_with("a")
        assert floor(c)["active_run"]["last_activity_age_s"] == 0


def test_substitute_and_version(c):
    def staff(target):
        return c.post("/staff/press", json=dict(floor_map_id=FM, target_id=target))

    assert staff(DOOR).json()["reason"] == "no_active_run"
    start(c)
    changed = json.loads(json.dumps(bundle()).replace("o_document", "o_replaced"))
    assert upload(c, changed).status_code == 200
    pair(c, "o_replaced")
    error(staff("o_replaced"), 422, "unknown_target")
    with phone(c) as ws:
        response = press(c)
        assert response["reason"] == "unpaired"
        assert row(c, response["press_id"], Press).detail == "target_not_in_version"
        assert staff("o_document").json()["routed"]
        msg = used(ws)
        assert msg["source"] == "staff" and msg["held_s"] is None
        assert staff("o_document").json()["reason"] == "debounced"
        assert staff(DOOR).json()["routed"]
        assert used(ws)["target_id"] == DOOR


def test_staff(c):
    assert not floor(c)["active_run"] and len(buttons(c)) == 2
    assert buttons(c)[1]["last_seen_at"] is None
    cfg = c.get("/staff/ui-config", headers={"X-Device-Token": "desk-key"}).json()
    assert cfg["web"]["button_silent_s"] == 36 and cfg["web"]["staff_poll_s"] == 1
    assert len(cfg["web"]) == 17 and cfg["buttons"] == {"ack_timeout_s": 2}
    rid = start(c).json()["run_id"]
    with phone(c) as ws:
        ws.send_json(status_msg(run_id=rid, phase="training"))
        sync(ws)
        data = c.get("/staff/devices").json()
        assert data["server_time"]
        a, b, web = data["devices"]
        assert a["kind"] == b["kind"] == "phone" and web["kind"] == "web"
        assert a["status"]["phase"] == floor(c)["active_run"]["phase"] == "training"


def test_ambiguous(c):
    second = bundle()
    fm = second["floor_map"]["floor_map_id"] = "fm_other"
    assert upload(c, second).status_code == 200
    pair(c)
    pair(c, url=f"/maps/{fm}/buttons/btn_a")
    start(c)
    sid = session(c, "b", floor_map_id=fm).json()["session_id"]
    assert start(c, "b", sid).status_code == 200
    assert press(c)["reason"] == "ambiguous"


def test_immediate_ack_and_unlocked_database(c, monkeypatch):
    pair(c)
    start(c)
    hub = c.app.state.hub
    original = hub.send
    sent = []

    async def deliver(device, payload):
        assert not c.app.state.runs.lock.locked()
        result = await original(device, payload)
        sent.append(payload)
        await asyncio.sleep(.08)  # keep send open while the phone replies
        return result

    monkeypatch.setattr(hub, "send", deliver)
    with phone(c) as ws, ThreadPoolExecutor(2) as pool:
        first = pool.submit(press, c)
        msg = used(ws)
        second = pool.submit(press, c)
        ws.send_json(dict(type="object_used_ack", press_id=msg["press_id"], result="applied", t=1))
        assert first.result() == second.result()
        sync(ws)
        for _ in range(10):
            if buttons(c)[0]["last_press"]["state"] == "applied":
                break
            sync(ws)
        assert buttons(c)[0]["last_press"]["state"] == "applied"
        assert sent == [msg]

def test_web_suffix_and_token_collision():
    cfg = Settings(_env_file=None, device_tokens="phone:web,staff:desk:web", button_tokens="btn_a:web")
    assert cfg.tokens == {"web": "phone", "desk": "staff"}
    assert cfg.web_devices == {"staff"}
    with pytest.raises(ValueError, match="BUTTON_TOKENS"):
        _ = cfg.buttons
