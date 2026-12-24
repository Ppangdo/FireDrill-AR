import sqlite3

import pytest
from fastapi.testclient import TestClient
from sqlmodel import Session

from app.db import EventRow, Run, SCHEMA_REV
from app.factory import create_app
from fixtures import bundle, settings, upload


def test_migrate_twice(tmp_path):
    cfg = settings(tmp_path)
    path = tmp_path / "maps.db"
    db = sqlite3.connect(path)
    db.executescript("""
        CREATE TABLE sessions(id TEXT PRIMARY KEY, building_id TEXT, participant_code TEXT,
                              device TEXT, started_at DATETIME);
        CREATE TABLE runs(id TEXT PRIMARY KEY, session_id TEXT, scenario_id TEXT, attempt INTEGER,
                          outcome TEXT, started_at DATETIME, ended_at DATETIME);
        CREATE TABLE evaluations(run_id TEXT PRIMARY KEY, outcome TEXT, total_pct INTEGER, elapsed_s FLOAT,
                                items JSON, timeline JSON, weak_zones JSON);
        CREATE TABLE events(run_id TEXT, seq INTEGER, t FLOAT, type TEXT, zone TEXT, pos JSON,
                            head_ratio FLOAT, c_head FLOAT, fed FLOAT, zone_d FLOAT, layer_y FLOAT,
                            data JSON, PRIMARY KEY(run_id,seq));
        INSERT INTO sessions VALUES ('s','demo_3f','P','test','2026-01-01');
        INSERT INTO runs VALUES ('r','s','s_test',1,NULL,'2026-01-01',NULL);
        INSERT INTO runs VALUES ('f','s','s_test',2,'escaped','2026-01-01','2026-01-02');
        INSERT INTO events(run_id,seq,type,data) VALUES ('r',1,'start','{"saved":true}');
    """)
    db.close()
    for i in (1, 2):
        app = create_app(cfg)
        with TestClient(app, headers={"X-Device-Token": "token"}) as client:
            assert upload(client, bundle()).json()["version"] == i
            with Session(app.state.engine) as session:
                old = session.get(Run, "r")
                assert (old.state, old.closed_by, old.active_floor_map_id) == ("closed", "stale", None)
                assert session.get(Run, "f").state == "finished"
                assert session.get(EventRow, ("r", 1)).data == {"saved": True}
        app.state.engine.dispose()
    backup, = tmp_path.glob("maps.db.bak-0-*")
    saved = sqlite3.connect(backup)
    assert "state" not in {r[1] for r in saved.execute("PRAGMA table_info(runs)")}
    assert saved.execute("SELECT count(*) FROM runs").fetchone() == (2,)
    saved.close()
    db = sqlite3.connect(path)
    assert db.execute("SELECT value FROM db_meta WHERE key='schema_rev'").fetchone() == (str(SCHEMA_REV),)
    assert {"floor_map_id", "floor_map_version"} <= {r[1] for r in db.execute("PRAGMA table_info(sessions)")}
    assert "server_check" in {r[1] for r in db.execute("PRAGMA table_info(evaluations)")}
    with pytest.raises(sqlite3.IntegrityError):
        db.execute("UPDATE runs SET active_floor_map_id='fm_busy'")
    db.rollback()
    for i in range(2):
        db.execute("INSERT INTO presses(press_id,source,held_ms,received_at,received_mono,routed) "
                   "VALUES (?, 'staff', 0, CURRENT_TIMESTAMP, 1, 0)", (str(i),))
    with pytest.raises(sqlite3.IntegrityError):
        db.execute("UPDATE presses SET button_id='btn_1',boot=1,seq=1")
    db.close()

