"""I9/I10 integration tests with the real reference evaluator and linked schemas."""
import json
import logging
import sqlite3
import time
from concurrent.futures import ThreadPoolExecutor
from datetime import datetime, timezone
from functools import cache
from threading import Event

import pytest
from fastapi.testclient import TestClient
from sqlmodel import Session

from app.clock import FakeClock
from app.db import EvaluationRow
from app.factory import create_app
from app.maps import Repository
from fixtures import bundle, settings
from test_buttons import ack, phone, used
from test_contracts_v2 import linked_validator
from test_runs_v2 import FM, auth, error, finish, session, start
from test_server import EVAL_CFG, evaluation, golden_events, new_run

validator = cache(linked_validator)


@pytest.fixture
def c(tmp_path):
    cfg = settings(tmp_path, reports_path_max_points=4, ws_ping_interval_s=.05)
    cfg.device_tokens = "a:tok-a,pc-01:tok-pc"
    clock = FakeClock(datetime(2026, 1, 1, tzinfo=timezone.utc))
    app = create_app(cfg, clock=clock)
    with TestClient(app, headers=auth("a")) as client:
        assert Repository(cfg, app.state.engine).process(bundle(), []).version == 1
        yield client


def create(c, code="2-1-7"):
    sid = session(c, participant_code=code).json()["session_id"]
    return start(c, sid=sid).json()["run_id"]


def get(c, key="", **params):
    response = c.get("/reports" + ("/" + key if key else ""), params=params)
    assert response.status_code == 200, response.text
    data = response.json()
    kind = "summary" if key == "summary" else "detail" if key else "list"
    validator("report_" + kind).validate(data)
    return data


def send(c, rid, events):
    r = c.post(f"/runs/{rid}/events", json={"events": events})
    assert r.status_code == 200 and r.json()["accepted"] == len(events), r.text


def submit(c, ev):
    r = c.post(f"/runs/{ev['run_id']}/finish", json=dict(outcome=ev["outcome"], evaluation=ev))
    assert r.status_code == 200, r.text


@pytest.mark.parametrize("name", ["model_run", "fail_run", "na_run", "button_run",
                                  "nocheck_run", "tracking_lost_run"])
def test_golden(c, name):
    rid = create(c)
    events = golden_events(name, rid)
    send(c, rid, events)
    ev = finish(c, rid, name)
    data = get(c, rid)
    check = data["server_check"]
    assert check["status"] == "match" and check["diff"] == []
    assert check["checked_last_seq"] == len(events) and len(check["ref_eval"]) == 12
    assert data["evaluation"] == ev
    assert data["items_meta"][0]["guideline"] == EVAL_CFG["items"][0]["text"]["guideline"]
    if name == "tracking_lost_run":
        assert data["run"]["abort"] == dict(by="system", reason="tracking_lost")
    if name == "model_run":
        samples = [[e["t"], *e["pos"][::2], e["zone"]] for e in events if e["type"] == "SAMPLE"]
        assert data["path"] == [samples[round(i * (len(samples) - 1) / 3)] for i in range(4)]
    row, = get(c)["reports"]
    assert row["server_check_status"] == "match"
    assert row["grades"] == {i["id"]: i["grade"] for i in ev["items"]}


def test_pinned_version_and_metadata(c, monkeypatch):
    rid = create(c)
    cfg = c.app.state.settings
    newer = bundle()
    newer["scenarios"][0]["title"] = "newer version"
    assert Repository(cfg, c.app.state.engine).process(newer, []).version == 2
    events = golden_events("model_run", rid)
    events[0]["data"]["floor_map_version"] = 2
    send(c, rid, events)
    ref = c.app.state.runs.checks.ref
    evaluate = ref.evaluate
    seen = []

    def capture(events, graph, scenario, cfg):
        seen.append(scenario)
        return evaluate(events, graph, scenario, cfg)

    monkeypatch.setattr(ref, "evaluate", capture)
    finish(c, rid)
    check = get(c, rid)["server_check"]
    assert check["meta_mismatch"] == ["floor_map_version"]
    assert check["status"] == "match"
    assert seen == bundle()["scenarios"]


def test_late_and_diff_v1(c):
    rid = new_run(c)
    events = golden_events("model_run", rid)
    missing = events.pop(2)
    send(c, rid, events)
    ev = finish(c, rid)
    data = get(c, rid)
    assert data["run"]["floor_map_id"] is None
    assert get(c)["reports"][0]["floor_map_version"] is None
    assert get(c, floor_map_id=FM)["reports"] == []
    assert data["server_check"]["status"] == "missing_events"
    assert data["server_check"]["missing_seq"] == [3]
    send(c, rid, [missing])
    assert get(c, rid)["server_check"]["status"] == "match"
    ev["items"][0]["grade"] = "poor"
    submit(c, ev)
    check = get(c, rid)["server_check"]
    assert check["status"] == "mismatch"
    assert check["diff"] == [dict(item="alert", phone="poor", server="good")]
    ev.update(outcome="failed", total_pct=1)
    submit(c, ev)
    assert get(c, rid)["server_check"]["diff"][:2] == [
        dict(item="outcome", phone="failed", server="escaped"),
        dict(item="total_pct", phone=1, server=100)]
    response = c.post(f"/runs/{rid}/report", json={"evaluation": ev}).json()
    assert get(c, rid)["report_text"] == dict(response["report"], model=response["model"],
                                               fallback_used=response["fallback_used"])


def test_error_and_privacy(c, monkeypatch, caplog):
    def fail(*args):
        raise RuntimeError("C:/private/student Kim 2-1-17")

    caplog.set_level(logging.INFO, logger="uvicorn.access")
    monkeypatch.setattr(c.app.state.runs.checks.ref, "evaluate", fail)
    rid = create(c, "2-1-17")
    events = golden_events("model_run", rid)
    events[0]["data"].update(floor_map_version=55, name="Kim")
    send(c, rid, events)
    finish(c, rid)
    result = get(c, rid)["server_check"]
    assert result["status"] == "error"
    logging.getLogger("uvicorn.access").info('%s - "%s %s HTTP/%s" %d',
        "client", "GET", "/reports?participant=2-1-17", "1.1", 200)
    assert rid in caplog.text
    for secret in ("private", "Kim", "2-1-17"):
        assert secret not in str(result) + caplog.text


def test_response_precedes_check_and_old_result_cannot_win(c, monkeypatch):
    rid = create(c)
    events = golden_events("model_run", rid)
    send(c, rid, events[:-1])
    checks = c.app.state.runs.checks
    original = checks.evaluate
    sent, paused, release = Event(), Event(), Event()

    async def observe(scope, receive, send):
        async def capture(message):
            await send(message)
            if message["type"] == "http.response.body" and not message.get("more_body"):
                sent.set()
        await c.app(scope, receive, capture)

    def delay(*args):
        result = original(*args)
        if result.status == "missing_events":
            if sent.is_set():
                paused.set()
            release.wait(5)
        return result

    monkeypatch.setattr(checks, "evaluate", delay)
    with ThreadPoolExecutor(1) as pool:
        job = pool.submit(finish, TestClient(observe, headers=auth("a")), rid)
        try:
            assert paused.wait(3)
            assert get(c, rid)["server_check"] == dict(status="pending", diff=[])
            send(c, rid, events[-1:])
            assert get(c, rid)["server_check"]["status"] == "match"
        finally:
            release.set()
        job.result()
    assert get(c, rid)["server_check"]["status"] == "match"


def test_resume(c):
    rid = create(c)
    send(c, rid, golden_events("model_run", rid))
    finish(c, rid)
    with Session(c.app.state.engine) as s:
        s.get(EvaluationRow, rid).server_check = dict(status="pending", diff=[])
        s.commit()
    with TestClient(create_app(c.app.state.settings), headers=auth("a")) as restarted:
        until = time.monotonic() + 3
        while time.monotonic() < until:
            if get(restarted, rid)["server_check"]["status"] == "match":
                return
            time.sleep(.02)
        pytest.fail("pending check did not resume")


def test_filters_and_closed(c):
    first = create(c)
    c.app.state.runs.clock.advance(10)
    second = create(c, "2-10-7")
    c.app.state.runs.clock.advance(10)
    third = create(c, "2-1-17")
    assert [r["run_id"] for r in get(c, participant="2-")["reports"]] == [third, second, first]
    assert [r["run_id"] for r in get(c, participant="02-01-")["reports"]] == [third, first]
    assert get(c, participant="2-1-7")["reports"][0]["run_id"] == first
    dates = {"from": "2026-01-01T09:00:09+09:00", "to": "2025-12-31T19:00:11-05:00"}
    row, = get(c, **dates)["reports"]
    assert row["run_id"] == second and row["closed_by"] == "replaced"
    assert all(row[key] is None for key in ("grades", "server_check_status", "outcome", "total_pct"))
    assert get(c, second)["run"]["state"] == "closed"
    finish(c, second)
    assert get(c, second)["run"]["closed_by"] == "replaced"
    assert get(c, third)["evaluation"] is get(c, third)["server_check"] is None
    for bad in ["", "2", "2-1", "2--", "2-1-7-", "2-0-", "Kim"]:
        error(c.get("/reports", params={"participant": bad}), 422, "invalid")
    error(c.get("/reports?from=no"), 422, "invalid")
    error(c.get("/reports/summary?basis=first"), 422, "invalid")
    assert c.post(f"/runs/{third}/cancel", json={"reason": "test"}).status_code == 200
    error(c.get(f"/reports/{third}"), 404, "not_found")
    assert len(get(c)["reports"]) == 2
    for path in ("", "/summary", "/" + first):
        error(c.get("/reports" + path, headers={"X-Device-Token": "bad"}), 401, "bad_token")


def test_staff_and_latency(c):
    rid = create(c)
    with phone(c) as ws:
        def substitute(target):
            r = c.post("/staff/press", json={"floor_map_id": FM, "target_id": target})
            assert r.json()["routed"]
            return used(ws)["press_id"]

        pid = substitute("o_document")
        c.app.state.runs.clock.advance(.31)
        ack(ws, pid)
        other = substitute("e_301_door")
    event = golden_events("button_run", rid)[0]
    event.update(type="TOWEL_EQUIP", data=dict(source="staff", press_id=pid))
    send(c, rid, [event])
    data = get(c, rid)
    assert data["staff_inputs"] == [dict(type="TOWEL_EQUIP", t=event["t"],
                                         target_id="o_document", press_id=pid)]
    assert get(c)["reports"][0]["staff_input_count"] == 1
    assert {p["press_id"]: p["latency_ms"] for p in data["button_log"]} == {pid: 310, other: None}


def test_summary(c):
    empty = get(c, "summary")
    assert empty["run_count"] == 0 and empty["total_pct"] == dict(avg=None, min=None, max=None)
    assert all(i["avg_ratio"] is None for i in empty["items"])
    for code, score, grades in [("2-1-1", 10, ["good", "good", "good"]),
                                ("2-1-1", 60, ["poor", "na", "poor"]),
                                ("2-1-2", 90, ["normal", "poor", "poor"])]:
        ev = evaluation("model_run", create(c, code))
        ev["total_pct"] = score
        for i, grade in zip(ev["items"], grades):
            i.update(grade=grade, points=i["max"] * EVAL_CFG["grade_ratio"].get(grade, 0))
        submit(c, ev)
    finish(c, create(c, "2-1-3"), "tracking_lost_run")
    create(c, "2-1-1")
    data = get(c, "summary", participant="2-1-", floor_map_id=FM)
    assert data["student_count"] == data["run_count"] == 3
    assert data["floor_map_ids"] == [FM] and data["outcomes"]["aborted"] == 1
    assert data["total_pct"] == dict(avg=75, min=60, max=90)
    assert data["items"][0]["avg_ratio"] == .25
    assert data["items"][1]["na_n"] == data["items"][1]["graded_n"] == 1
    assert data["most_missed"] == ["no_elevator", "evac_delay", "alert"]
    all_runs = get(c, "summary", basis="all")
    assert all_runs["student_count"] == 3 and all_runs["run_count"] == 4
    assert all_runs["total_pct"]["avg"] == pytest.approx(160 / 3)
    assert get(c, "summary", participant="2-1-3")["total_pct"]["avg"] is None


def test_old_db(tmp_path):
    cfg = settings(tmp_path)
    db = sqlite3.connect(tmp_path / "maps.db")
    db.executescript("""
        CREATE TABLE sessions(id TEXT PRIMARY KEY, building_id TEXT, participant_code TEXT,
                              device TEXT, started_at DATETIME);
        CREATE TABLE runs(id TEXT PRIMARY KEY, session_id TEXT, scenario_id TEXT, attempt INTEGER,
                          outcome TEXT, started_at DATETIME, ended_at DATETIME);
        CREATE TABLE evaluations(run_id TEXT PRIMARY KEY, outcome TEXT, total_pct INTEGER,
                                elapsed_s FLOAT, items JSON, timeline JSON, weak_zones JSON);
        INSERT INTO sessions VALUES ('s','demo_3f','P01','pc','2026-01-01');
        INSERT INTO runs VALUES ('r','s','s_demo_fire',1,NULL,'2026-01-01',NULL);
    """)
    ev = evaluation("model_run", "f")
    db.execute("INSERT INTO runs VALUES ('f','s','s_demo_fire',2,'escaped','2026-01-02','2026-01-03')")
    db.execute("INSERT INTO evaluations VALUES ('f','escaped',100,100,?,?,?)",
               tuple(json.dumps(ev[key]) for key in ("items", "timeline", "weak_zones")))
    db.commit()
    db.close()
    with TestClient(create_app(cfg), headers={"X-Device-Token": "token"}) as client:
        assert get(client)["reports"][0]["participant_code"] == "P01"
        assert get(client, "f")["evaluation"] == ev
        assert get(client, "r")["run"]["closed_by"] == "stale"
    assert len(list(tmp_path.glob("maps.db.bak-0-*"))) == 1
