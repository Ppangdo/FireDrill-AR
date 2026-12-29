"""I15 relay over ASGI, with the I12 fake clock and real map uploads."""
import asyncio
import json
import threading
import time

import anyio
import pytest
from fastapi.testclient import TestClient
from starlette.websockets import WebSocketDisconnect

from app.clock import FakeClock
from app.factory import create_app
from app.settings import REPO_DIR
from fixtures import bundle, settings, upload
from test_buttons import pair, phone, press
from test_runs_v2 import FM, auth, finish, row, session, start

EXAMPLES = json.loads((REPO_DIR / "contracts/examples/smoke_messages.json").read_text())
CALC = "/ws/smoke/pc?token=calc"


@pytest.fixture
def c(tmp_path):
    cfg = settings(tmp_path, button_tokens="btn_a:one")
    cfg.device_tokens = "a:tok-a,b:tok-b,pc:calc:smoke,desk:viewer:web"
    with TestClient(create_app(cfg, clock=FakeClock()), headers=auth("a")) as client:
        assert upload(client, bundle()).status_code == 200
        yield client


def msg(i, rid, **kw):
    return EXAMPLES[i] | dict(run_id=rid) | kw


def recv(ws):
    async def bounded():
        with anyio.fail_after(4):
            return await ws._send_rx.receive()

    while True:
        frame = ws.portal.call(bounded)
        data = json.loads(frame["text"])
        if data["type"] != "ping":
            return data


def test_tokens(tmp_path):
    cfg = settings(tmp_path)
    cfg.device_tokens = "a:tok-a,pc:calc:smoke"
    with TestClient(create_app(cfg), headers=auth("a")) as client:
        devices = client.get("/staff/devices").json()["devices"]
        assert [d["kind"] for d in devices] == ["phone", "smoke"]
        for url in ["/ws/device/pc?token=calc", "/ws/smoke/a?token=tok-a", "/ws/smoke/pc?token=tok-a"]:
            with pytest.raises(WebSocketDisconnect), client.websocket_connect(url):
                pytest.fail("accepted wrong token")
        with phone(client), client.websocket_connect(CALC):
            assert all(d["connected"] for d in client.get("/staff/devices").json()["devices"])
            assert upload(client, bundle()).is_success
            assert client.get(f"/maps/{FM}/versions/1", headers={"X-Device-Token": "calc"}).is_success


def test_reconnect(c):
    with phone(c) as p:
        rid = start(c).json()["run_id"]
        offline = msg(1, rid, reason="no_calculator")
        assert recv(p) == offline
        p.send_json(msg(4, rid))
        with c.websocket_connect(CALC) as calc:
            assert recv(calc) == msg(0, rid)
            assert recv(calc) == msg(4, rid)
            calc.send_json(msg(2, rid))
            calc.send_json(msg(5, rid))
            assert recv(p) == msg(2, rid)
            assert recv(p) == msg(5, rid)
        assert recv(p) == offline
    with phone(c) as p, c.websocket_connect(CALC) as calc:
        assert recv(p) == offline
        assert recv(p) == msg(5, rid)
        assert recv(calc) == msg(0, rid)
        assert recv(calc) == msg(4, rid)
        with c.websocket_connect(CALC) as new:
            with pytest.raises(WebSocketDisconnect):
                calc.receive_json()
            assert recv(new) == msg(0, rid)
            assert recv(new) == msg(4, rid)
            new.send_json(msg(2, rid))
            assert recv(p) == msg(2, rid)


@pytest.mark.parametrize("why", ["finished", "cancelled", "staff", "replaced", "stale"])
def test_stop(c, why):
    with c.websocket_connect(CALC) as calc, phone(c) as p:
        rid = start(c).json()["run_id"]
        assert recv(calc) == msg(0, rid)
        if why == "finished":
            finish(c, rid)
        elif why == "cancelled":
            assert c.post(f"/runs/{rid}/cancel", json={"reason": "retry"}).is_success
        elif why == "staff":
            assert c.post(f"/staff/runs/{rid}/close").is_success
            assert recv(p)["type"] == "abort"
        elif why == "replaced":
            other = start(c).json()["run_id"]
        else:
            manager = c.app.state.runs
            manager.clock.advance(50)
            p.send_json(msg(4, rid))
            assert recv(calc) == msg(4, rid)
            wait_for(lambda: rid in manager.pending)
            manager.clock.advance(20)
            manager.sweep()
            assert row(c, rid).state == "active"
            manager.clock.advance(50)
            manager.sweep()
        assert recv(calc) == msg(6, rid)
        p.send_json(msg(4, rid))
        calc.send_json(msg(2, rid))
        if why != "replaced":
            other = start(c).json()["run_id"]
        assert recv(calc) == msg(0, other)
        p.send_json(msg(3, other))
        calc.send_json(msg(1, other))
        assert recv(calc) == msg(3, other)
        assert recv(p) == msg(1, other)


def wait_for(predicate):
    deadline = time.monotonic() + 3
    while not predicate():
        assert time.monotonic() < deadline
        time.sleep(.005)


def test_invalid_and_two_maps(c, caplog):
    assert upload(c, json.loads(json.dumps(bundle()).replace(FM, "fm_other"))).is_success
    with c.websocket_connect(CALC) as calc, phone(c) as p, phone(c, "b") as b:
        a = start(c).json()["run_id"]
        sid = session(c, "b", floor_map_id="fm_other").json()["session_id"]
        other = start(c, "b", sid).json()["run_id"]
        assert recv(calc) == msg(0, a)
        assert recv(calc) == msg(0, other, floor_map_id="fm_other")
        b.send_json(msg(4, a))
        b.send_json(msg(4, other, running="yes"))
        b.send_json(msg(3, other))
        assert recv(calc) == msg(3, other)
        zones = msg(5, a)["zones"]
        key = next(iter(zones))
        calc.send_text("{")
        calc.send_bytes(b"bad")
        for bad in [msg(2, a, reason="busy"), msg(2, a, extra="secret"), {"type": []},
                    msg(5, a, zones={k: v for k, v in zones.items() if k != key}),
                    msg(5, a, zones=zones | {"z_extra": zones[key]}),
                    msg(5, a, zones=zones | {key: zones[key] | {"d": 2}})]:
            calc.send_json(bad)
        calc.send_json(msg(1, other, reason="busy"))
        calc.send_json(msg(2, a))
        assert recv(b) == msg(1, other, reason="busy")
        assert recv(p) == msg(2, a)
        assert "secret" not in caplog.text
        assert 1 <= caplog.text.count("ignored invalid") <= 2


def test_slow_phone(c, monkeypatch):
    pair(c)
    with c.websocket_connect(CALC) as calc, phone(c) as p:
        rid = start(c).json()["run_id"]
        assert recv(calc) == msg(0, rid)
        ws = c.app.state.hub.conns["a"].ws
        original = ws.send_json
        blocked, release = threading.Event(), threading.Event()

        async def slow(data):
            if data["type"] == "smoke_state":
                blocked.set()
                while not release.is_set():
                    await asyncio.sleep(.005)
            await original(data)

        monkeypatch.setattr(ws, "send_json", slow)
        calc.send_json(msg(5, rid, fire_t=0))
        assert blocked.wait(2)
        for i in range(1, 21):
            calc.send_json(msg(5, rid, fire_t=i))
        wait_for(lambda: c.app.state.runs.smoke.entries[rid].state.fire_t == 20)
        before = time.monotonic()
        assert press(c)["routed"]
        assert recv(p)["type"] == "object_used"
        assert c.post("/staff/abort/a").is_success
        assert recv(p)["type"] == "abort"
        assert time.monotonic() - before < .5
        release.set()
        assert recv(p) == msg(5, rid, fire_t=0)
        assert recv(p) == msg(5, rid, fire_t=20)


def test_v1(c):
    with c.websocket_connect(CALC) as calc, phone(c) as p:
        sid = c.post("/sessions", json=dict(schema_version=1, building_id="demo_3f",
                     participant_code="P01", device_id="a")).json()["session_id"]
        old = start(c, sid=sid).json()["run_id"]
        finish(c, old)
        rid = start(c).json()["run_id"]
        assert recv(calc) == msg(0, rid)
        calc.send_json(msg(2, rid))
        assert recv(p) == msg(2, rid)


def test_restart(c):
    rid = start(c).json()["run_id"]
    with phone(c) as p, c.websocket_connect(CALC) as calc:
        assert recv(calc) == msg(0, rid)
        p.send_json(msg(4, rid))
        assert recv(calc) == msg(4, rid)
    with TestClient(create_app(c.app.state.settings, clock=FakeClock()), headers=auth("a")) as fresh:
        with fresh.websocket_connect(CALC) as calc, phone(fresh) as p:
            assert recv(calc) == msg(0, rid)
            p.send_json(msg(3, rid))
            assert recv(calc) == msg(3, rid)


def test_slow_calculator(c, monkeypatch):
    with c.websocket_connect(CALC) as calc, phone(c) as p:
        rid = start(c).json()["run_id"]
        assert recv(calc) == msg(0, rid)
        relay = c.app.state.runs.smoke
        original = relay.calc.ws.send_json
        release = threading.Event()

        async def slow(data):
            while not release.is_set():
                await asyncio.sleep(.005)
            await original(data)

        monkeypatch.setattr(relay.calc.ws, "send_json", slow)
        p.send_json(msg(4, rid, fire_t=1))
        wait_for(lambda: relay.entries[rid].fire and not relay.calc.pending)
        for i in range(2, 11):
            p.send_json(msg(4, rid, fire_t=i))
        wait_for(lambda: relay.entries[rid].fire.fire_t == 10)
        release.set()
        assert recv(calc) == msg(4, rid, fire_t=1)
        assert recv(calc) == msg(4, rid, fire_t=10)


def test_fake_clock(monkeypatch):
    monkeypatch.syspath_prepend(str(REPO_DIR / "scripts"))
    from fake_smoke import Simulation, api

    sim = Simulation(api.WsSmokePrepare.model_validate(EXAMPLES[0]), bundle()["floor_map"]["zones"])
    sent = []

    def tick(now):
        sim.tick(now, lambda **data: sent.append(data["fire_t"]))

    def update(t, running, now):
        sim.update(api.WsFireInput.model_validate(EXAMPLES[4] | dict(fire_t=t, running=running)), now)

    update(None, False, 0)
    tick(0)
    update(1, True, 1)
    tick(1)
    tick(1.25)
    tick(1.5)
    update(1.5, False, 1.5)
    tick(8)
    update(1.5, True, 9)
    tick(9.5)
    tick(12)
    update(8, True, 13)
    tick(13)
    assert sent == [1, 1.5, 2, 8]


def test_stop_discards_blocked_and_pending_state(c, monkeypatch):
    with c.websocket_connect(CALC) as calc, phone(c) as p:
        rid = start(c).json()["run_id"]
        assert recv(calc) == msg(0, rid)
        ws = c.app.state.hub.conns["a"].ws
        original = ws.send_json
        blocked, cancelled = threading.Event(), threading.Event()

        async def stalled(data):
            if data.get("run_id") == rid and data["type"] == "smoke_state":
                blocked.set()
                try:
                    await asyncio.sleep(10)
                except asyncio.CancelledError:
                    cancelled.set()
                    raise
            await original(data)

        monkeypatch.setattr(ws, "send_json", stalled)
        calc.send_json(msg(5, rid))
        assert blocked.wait(2)
        calc.send_json(msg(5, rid, fire_t=20))
        wait_for(lambda: c.app.state.runs.smoke.entries[rid].state.fire_t == 20)
        new = start(c).json()["run_id"]
        assert recv(calc) == msg(6, rid)
        assert cancelled.wait(2)
        assert recv(calc) == msg(0, new)
        calc.send_json(msg(5, rid, fire_t=30))
        calc.send_json(msg(2, new))
        assert recv(p) == msg(2, new)
        with phone(c) as again:
            assert recv(again) == msg(2, new)
            calc.send_json(msg(5, new))
            assert recv(again) == msg(5, new)
