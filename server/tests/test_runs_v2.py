"""I12 lifecycle and late I8/I9 delivery against real SQLite and WebSocket routes."""
from concurrent.futures import ThreadPoolExecutor
from datetime import timezone
from threading import Barrier, Event

import pytest
from fastapi.testclient import TestClient
from sqlmodel import Session, select

from app.clock import FakeClock
from app.db import EvaluationRow, Run, TrainingSession
from app.factory import create_app
from fixtures import bundle, settings, upload
from test_server import evaluation, golden_events, receive_until, status_msg

FM = "fm_demo_3f"
SC = bundle()["scenarios"][0]["id"]


def auth(device):
    return {"X-Device-Token": f"tok-{device}"}


@pytest.fixture
def client(tmp_path):
    cfg = settings(tmp_path, ws_ping_interval_s=0.05)
    cfg.device_tokens = "a:tok-a,b:tok-b"
    with TestClient(create_app(cfg, clock=FakeClock()), headers=auth("a")) as c:
        assert upload(c, bundle()).status_code == 200
        yield c


def session(c, device="a", **kw):
    data = dict(schema_version=2, floor_map_id=FM, floor_map_version=1,
                participant_code="02-03-07", device_id=device)
    return c.post("/sessions", headers=auth(device), json=data | kw)


def start(c, device="a", sid=None, scenario=SC):
    sid = sid or session(c, device).json()["session_id"]
    return c.post(f"/sessions/{sid}/runs", headers=auth(device), json=dict(scenario_id=scenario, attempt=1))


def row(c, rid, model=Run):
    with Session(c.app.state.engine) as s:
        return s.get(model, rid)


def finish(c, rid, name="model_run"):
    ev = evaluation(name, rid)
    res = c.post(f"/runs/{rid}/finish", json=dict(outcome=ev["outcome"], evaluation=ev))
    assert res.status_code == 200, res.text
    return ev


def events(c, rid, **meta):
    event = golden_events("model_run", rid)[0]
    assert event["type"] == "RUN_START"
    event["data"] = meta
    res = c.post(f"/runs/{rid}/events", json={"events": [event]})
    assert res.json() == dict(schema_version=1, accepted=1, last_seq=1)


def error(res, status, code):
    assert res.status_code == status and res.json()["error"]["code"] == code, res.text


def test_participant_and_version(client):
    c = client
    for code in ["02-03-07", " 02 - 03 - 07 "]:
        data = session(c, participant_code=code).json()
        sid = data["session_id"]
        assert data == dict(schema_version=2, session_id=sid, participant_code="2-3-7")
        assert row(c, sid, TrainingSession).participant_code == "2-3-7"
    assert session(c, participant_code="3-20-60").status_code == 200
    for code in ["0-1-1", "1-0-1", "1-1-0", "4-1-1", "1-21-1", "1-1-61", "Kim", "001-1-1"]:
        error(session(c, participant_code=code), 422, "invalid")
    for v in ["1", 1.0, True, 0]:
        error(session(c, floor_map_version=v), 422, "invalid")
    error(session(c, floor_map_version=2), 404, "not_found")
    error(session(c, device_id="b"), 422, "invalid")
    error(start(c, "b", sid), 422, "invalid")
    error(start(c, scenario="s_missing"), 422, "invalid")


def test_map_lock_replace_finish_twice(client):
    c = client
    first = start(c).json()["run_id"]
    assert upload(c, bundle()).status_code == 200
    sid = session(c, "b", floor_map_version=2).json()["session_id"]
    res = start(c, "b", sid)
    error(res, 409, "map_busy")
    assert res.json()["busy"] == dict(run_id=first, device_id="a", participant_code="2-3-7",
                                       started_at=c.app.state.runs.clock.now().isoformat())
    rid = start(c).json()["run_id"]
    old = row(c, first)
    assert old.state == "closed" and old.closed_by == "replaced" and old.ended_at
    finish(c, rid)
    ended = row(c, rid).ended_at
    assert ended and row(c, rid).state == "finished"
    c.app.state.runs.clock.advance(1)
    ev = finish(c, rid, "fail_run")
    assert row(c, rid).ended_at == ended and row(c, rid).outcome == ev["outcome"]
    assert row(c, rid, EvaluationRow).total_pct == ev["total_pct"]
    assert start(c, "b", sid).status_code == 200


def test_concurrent_start(client):
    ids = {d: session(client, d).json()["session_id"] for d in "ab"}
    barrier = Barrier(2)

    def race(d):
        barrier.wait(timeout=5)
        return start(client, d, ids[d])

    with ThreadPoolExecutor(2) as pool:
        ok, busy = sorted(pool.map(race, "ab"), key=lambda r: r.status_code)
    assert ok.status_code == 200
    error(busy, 409, "map_busy")
    assert busy.json()["busy"]["run_id"] == ok.json()["run_id"]
    with Session(client.app.state.engine) as s:
        assert len(s.exec(select(Run).where(Run.active_floor_map_id == FM)).all()) == 1


def test_cancel(client, caplog):
    c = client
    rid = start(c).json()["run_id"]
    url = f"/runs/{rid}/cancel"
    error(c.post(url, json={"reason": "x" * 33}), 422, "invalid")
    for _ in range(2):
        assert c.post(url, json={"reason": "reset"}).status_code == 200
    run = row(c, rid)
    assert run.state == "cancelled" and run.cancel_reason == "reset" and run.ended_at
    new = start(c, "b").json()["run_id"]
    events(c, rid)
    assert "RUN_START after cancel" in caplog.text and row(c, rid).state == "cancelled"
    events(c, new, scenario_id="wrong", floor_map_version=99, floor_map_id="fm_other")
    assert "meta_mismatch" in caplog.text and "2-3-7" not in caplog.text
    error(c.post(f"/runs/{new}/cancel", json={"reason": "reset"}), 409, "run_not_cancellable")
    assert row(c, new).active_floor_map_id == FM


def test_stale_late_delivery(client):
    c = client
    rid = start(c).json()["run_id"]
    m = c.app.state.runs
    m.clock.advance(m.settings.runs_stale_s)
    m.sweep()
    assert row(c, rid).state == "active"
    m.clock.advance(1)
    m.sweep()
    ended = row(c, rid).ended_at
    assert ended and row(c, rid).closed_by == "stale"
    new = start(c, "b").json()["run_id"]
    with c.websocket_connect("/ws/device/a?token=tok-a") as ws:
        ws.send_json(status_msg(run_id=rid, phase="training"))
        assert receive_until(ws, "abort") == dict(type="abort", by="system", reason="network")
    m.clock.advance(5)
    events(c, rid)
    ev = finish(c, rid)
    old = row(c, rid)
    assert old.state == "closed" and old.closed_by == "stale" and old.ended_at == ended
    assert old.active_floor_map_id is None and old.outcome == ev["outcome"]
    assert row(c, rid, EvaluationRow).total_pct == ev["total_pct"]
    assert row(c, new).active_floor_map_id == FM
    error(start(c), 409, "map_busy")


def test_activity_and_staff(client):
    c = client
    rid = start(c).json()["run_id"]
    m = c.app.state.runs
    with c.websocket_connect("/ws/device/a?token=tok-a") as ws:
        m.clock.advance(50)
        ws.send_json(status_msg(run_id=None, phase="put_on", t=999999))
        for _ in range(20):
            receive_until(ws, "ping")
            if c.app.state.hub.states["a"].status:
                break
        assert c.get("/staff/devices").json()["devices"][0]["status"]["phase"] == "put_on"
        assert c.post("/staff/abort/a").status_code == 200
        assert receive_until(ws, "abort") == dict(type="abort", by="staff", reason="staff_request")
    for action in [lambda: events(c, rid), lambda: m.record_ack("a")]:
        m.clock.advance(50)
        m.sweep()
        assert row(c, rid).state == "active"
        action()
    m.clock.advance(50)
    m.sweep()
    assert row(c, rid).state == "active"
    url = f"/staff/runs/{rid}/close"
    assert c.post(url).json() == dict(schema_version=1, ok=True, run_id=rid, closed_by="staff")
    error(c.post(url), 409, "run_not_active")
    assert row(c, rid).ended_at and row(c, rid).closed_by == "staff"
    assert start(c, "b").status_code == 200


def test_close_connected(client):
    c = client
    rid = start(c).json()["run_id"]
    with c.websocket_connect("/ws/device/a?token=tok-a") as ws:
        assert c.post(f"/staff/runs/{rid}/close").status_code == 200
        assert receive_until(ws, "abort") == dict(type="abort", by="staff", reason="staff_request")
    assert start(c, "b").status_code == 200


def test_restart(tmp_path):
    cfg = settings(tmp_path)
    cfg.device_tokens = "a:tok-a,b:tok-b"
    with TestClient(create_app(cfg, clock=FakeClock()), headers=auth("a")) as c:
        assert upload(c, bundle()).status_code == 200
        rid = start(c).json()["run_id"]
        m = c.app.state.runs
        m.clock.advance(45)
        m.status("a", rid)
        m.sweep()
        assert row(c, rid).last_activity_at.replace(tzinfo=timezone.utc) == m.clock.now()
    m.engine.dispose()
    m.clock.advance(40)
    with TestClient(create_app(m.settings, clock=m.clock), headers=auth("b")) as other:
        error(start(other, "b"), 409, "map_busy")
        assert row(other, rid).state == "active"
        m.clock.advance(21)
        other.app.state.runs.sweep()
        assert row(other, rid).closed_by == "stale"


def test_stale_config(tmp_path):
    with pytest.raises(ValueError, match="network.lost_abort_s"):
        create_app(settings(tmp_path, runs_stale_s=30))


def test_v1_no_lease(client):
    c = client
    phone = start(c).json()["run_id"]
    sid = c.post("/sessions", json=dict(building_id="demo_3f", participant_code="PC", device_id="a")).json()["session_id"]
    rid = start(c, sid=sid).json()["run_id"]
    assert row(c, rid).active_floor_map_id is None and row(c, rid).state == "active"
    assert row(c, phone).active_floor_map_id == FM
    finish(c, rid)
    assert row(c, rid).state == "finished" and row(c, rid).ended_at


def test_periodic_reap_and_flush(tmp_path, monkeypatch):
    cfg = settings(tmp_path, runs_reap_interval_s=0.05, runs_activity_flush_s=0.05)
    cfg.device_tokens = "a:tok-a"
    app = create_app(cfg, clock=FakeClock())
    m = app.state.runs
    flushed, closed = Event(), Event()
    original = m.sweep

    with TestClient(app, headers=auth("a")) as c:
        assert upload(c, bundle()).status_code == 200
        rid = start(c).json()["run_id"]
        m.clock.advance(20)
        m.status("a", None)
        expected = m.clock.now()

        def observe(**kwargs):
            original(**kwargs)
            run = row(c, rid)
            if run.last_activity_at.replace(tzinfo=timezone.utc) == expected:
                flushed.set()
            if run.closed_by == "stale":
                closed.set()

        monkeypatch.setattr(m, "sweep", observe)
        assert flushed.wait(5)
        m.clock.advance(cfg.runs_stale_s + 1)
        assert closed.wait(5)
        assert row(c, rid).active_floor_map_id is None
