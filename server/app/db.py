"""DB tables (명세서 9장). SQLModel + SQLite."""
from __future__ import annotations

import json
import logging
import sqlite3
from pathlib import Path
from datetime import datetime, timezone
from typing import Any

from sqlalchemy import JSON, Column, UniqueConstraint, inspect
from sqlalchemy.pool import StaticPool
from sqlmodel import Field, Session, SQLModel, create_engine

from .settings import Settings


def utcnow() -> datetime:
    return datetime.now(timezone.utc)


def json_col() -> Any:
    return Field(default=None, sa_column=Column(JSON))


class Building(SQLModel, table=True):
    __tablename__ = "buildings"
    id: str = Field(primary_key=True)
    name: str
    zone_graph: Any = json_col()
    version: int


class TrainingSession(SQLModel, table=True):
    __tablename__ = "sessions"
    id: str = Field(primary_key=True)
    building_id: str = Field(foreign_key="buildings.id")
    floor_map_id: str | None = None
    floor_map_version: int | None = None
    participant_code: str
    device: str
    started_at: datetime = Field(default_factory=utcnow)


class Run(SQLModel, table=True):
    __tablename__ = "runs"
    id: str = Field(primary_key=True)
    session_id: str = Field(foreign_key="sessions.id", index=True)
    scenario_id: str
    attempt: int
    state: str | None = None
    active_floor_map_id: str | None = None
    last_activity_at: datetime | None = None
    closed_by: str | None = None
    cancel_reason: str | None = None
    outcome: str | None = None
    started_at: datetime = Field(default_factory=utcnow)
    ended_at: datetime | None = None


class EventRow(SQLModel, table=True):
    __tablename__ = "events"
    run_id: str = Field(primary_key=True, foreign_key="runs.id")
    seq: int = Field(primary_key=True)
    t: float
    type: str
    zone: str | None = None
    pos: Any = json_col()
    head_ratio: float
    c_head: float
    fed: float
    zone_d: float
    layer_y: float
    data: Any = json_col()


class EvaluationRow(SQLModel, table=True):
    __tablename__ = "evaluations"
    run_id: str = Field(primary_key=True, foreign_key="runs.id")
    outcome: str
    total_pct: int
    elapsed_s: float
    items: Any = json_col()
    timeline: Any = json_col()
    server_check: Any = json_col()
    weak_zones: Any = json_col()


class ReportRow(SQLModel, table=True):
    __tablename__ = "reports"
    run_id: str = Field(primary_key=True, foreign_key="runs.id")
    model: str
    text: Any = json_col()
    latency_ms: int
    fallback_used: bool
    created_at: datetime = Field(default_factory=utcnow)


class LlmCall(SQLModel, table=True):
    __tablename__ = "llm_calls"
    id: int | None = Field(default=None, primary_key=True)
    kind: str  # npc | report
    model: str
    latency_ms: int
    input_tokens: int | None = None
    output_tokens: int | None = None
    ok: bool
    error: str | None = None
    created_at: datetime = Field(default_factory=utcnow)


class FloorMap(SQLModel, table=True):
    __tablename__ = "floor_maps"
    floor_map_id: str = Field(primary_key=True)
    building_id: str
    name: str
    latest_version: int
    created_at: datetime = Field(default_factory=utcnow)
    updated_at: datetime = Field(default_factory=utcnow)


class FloorMapVersion(SQLModel, table=True):
    __tablename__ = "floor_map_versions"
    floor_map_id: str = Field(primary_key=True)
    version: int = Field(primary_key=True)
    bundle: Any = json_col()
    zone_graph: Any = json_col()
    warnings: Any = json_col()
    created_at: datetime = Field(default_factory=utcnow)
    device: str
    bundle_sha256: str


class MapFile(SQLModel, table=True):
    __tablename__ = "map_files"
    floor_map_id: str = Field(primary_key=True)
    version: int = Field(primary_key=True)
    name: str = Field(primary_key=True)
    rel_path: str
    content_type: str
    size: int
    sha256: str


class ButtonPair(SQLModel, table=True):
    __tablename__ = "button_pairs"
    floor_map_id: str = Field(primary_key=True)
    button_id: str = Field(primary_key=True, index=True)
    target_id: str
    label: str
    updated_at: datetime = Field(default_factory=utcnow)


class ButtonState(SQLModel, table=True):
    __tablename__ = "button_state"
    button_id: str = Field(primary_key=True)
    boot: int | None = None
    boots: int = 0
    uptime_s: float | None = None
    prev_rtt_ms: float | None = None
    last_seen_at: datetime | None = None
    last_heartbeat_at: datetime | None = None
    last_routed_at: datetime | None = None
    battery_pct: float | None = None
    rssi: int | None = None
    fw: str | None = None


class Press(SQLModel, table=True):
    __tablename__ = "presses"
    __table_args__ = (UniqueConstraint("button_id", "boot", "seq"),)
    press_id: str = Field(primary_key=True)
    source: str
    button_id: str | None = Field(default=None, index=True)
    boot: int | None = None
    seq: int | None = None
    held_ms: int
    age_ms: int | None = None
    floor_map_id: str | None = Field(default=None, index=True)
    target_id: str | None = None
    run_id: str | None = Field(default=None, index=True)
    device_id: str | None = None
    received_at: datetime = Field(default_factory=utcnow)
    received_mono: int
    routed: bool
    reason: str | None = None
    detail: str | None = None
    sent_at: datetime | None = None
    sent_mono: int | None = None
    ack_at: datetime | None = None
    ack_mono: int | None = None
    ack_result: str | None = None
    ack_reason: str | None = None
    ack_t: float | None = None


class DbMeta(SQLModel, table=True):
    __tablename__ = "db_meta"
    key: str = Field(primary_key=True)
    value: str


SCHEMA_REV = 1


def migrate(engine):
    if engine.dialect.name != "sqlite":
        SQLModel.metadata.create_all(engine)
        return
    backup = None
    try:
        with engine.connect() as conn:
            sql = conn.exec_driver_sql
            tables = inspect(conn).get_table_names()
            rev = int(sql("SELECT value FROM db_meta WHERE key='schema_rev'").scalar() or 0) if "db_meta" in tables else 0
            if rev >= SCHEMA_REV:
                return
            path = engine.url.database
            if tables and path and path != ":memory:":
                backup = Path(f"{path}.bak-{rev}-{utcnow():%Y%m%d%H%M%S}")
                backup.touch(exist_ok=False)
                dest = sqlite3.connect(backup)
                try:
                    conn.connection.driver_connection.backup(dest)
                finally:
                    dest.close()
            conn.commit()
            sql("BEGIN IMMEDIATE")
            SQLModel.metadata.create_all(conn)
            additions = {
                "sessions": ["floor_map_id", "floor_map_version"],
                "runs": ["state", "active_floor_map_id", "last_activity_at", "closed_by", "cancel_reason"],
                "evaluations": ["server_check"],
            }
            for table, columns in additions.items():
                existing = {row[1] for row in sql(f"PRAGMA table_info({table})")}
                for name in columns:
                    if name not in existing:
                        kind = SQLModel.metadata.tables[table].c[name].type.compile(engine.dialect)
                        sql(f"ALTER TABLE {table} ADD COLUMN {name} {kind}")
            sql("""UPDATE runs SET state=CASE WHEN outcome IS NULL THEN 'closed' ELSE 'finished' END,
                   closed_by=CASE WHEN outcome IS NULL THEN 'stale' ELSE closed_by END WHERE state IS NULL""")
            sql("CREATE UNIQUE INDEX IF NOT EXISTS ix_runs_active_map ON runs(active_floor_map_id)")
            sql("INSERT OR REPLACE INTO db_meta(key,value) VALUES ('schema_rev',?)", (str(SCHEMA_REV),))
            conn.commit()
    except Exception:
        logging.exception("Database migration failed, backup=%s", backup)
        raise


def make_engine(settings: Settings):
    url = settings.resolved_database_url
    if url.startswith("sqlite"):
        kwargs: dict[str, Any] = {"connect_args": {"check_same_thread": False}}
        if url in ("sqlite://", "sqlite:///:memory:"):
            kwargs["poolclass"] = StaticPool
        return create_engine(url, **kwargs)
    return create_engine(url)


def init_db(engine, settings: Settings) -> None:
    migrate(engine)
    seed_buildings(engine, settings)


def seed_buildings(engine, settings: Settings) -> None:
    """Load Config/zone_graph.json into buildings (insert or update to the newest version)."""
    path = settings.config_dir / "zone_graph.json"
    if not path.exists():
        return
    zg = json.loads(path.read_text(encoding="utf-8"))
    with Session(engine) as s:
        row = s.get(Building, zg["building_id"])
        if row is None:
            row = Building(id=zg["building_id"], name=zg.get("name", zg["building_id"]),
                           zone_graph=zg, version=zg["version"])
        else:
            row.zone_graph, row.version = zg, zg["version"]
        s.add(row)
        s.commit()
