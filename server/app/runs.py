"""I12 map leases and run lifecycle, I8/I9 ingestion."""
from __future__ import annotations

import asyncio
import json
import logging
import threading
import uuid
from contextlib import asynccontextmanager, contextmanager
from datetime import timezone

from fastapi import APIRouter, BackgroundTasks, Depends, Request
from fastapi.responses import JSONResponse
from sqlmodel import Session, func, select

from . import schemas as api
from .smoke import SmokeRelay
from .clock import Clock
from .db import Building, EvaluationRow, EventRow, FloorMapVersion, Run, TrainingSession
from .settings import CANCEL_REASON_MAX, CONFIG_DIR

log = logging.getLogger("firedrill")


def utc(value):
    # SQLite strips the timezone from UTC datetime columns.
    return value.replace(tzinfo=timezone.utc) if value.tzinfo is None else value


def active():
    return select(Run).where(Run.active_floor_map_id.is_not(None))


def for_device(device):
    return active().join(TrainingSession).where(TrainingSession.device == device)


class RunManager:
    def __init__(self, engine, settings, clock=None):
        self.engine = engine
        self.settings = settings
        self.clock = clock or Clock()
        self.lock = threading.Lock()
        self.pending = {}
        self.smoke = SmokeRelay(self)
        self.last_flush = self.clock.now()

        def config(name):
            path = settings.config_dir / name
            # Partial config overrides (e.g. editor-only alignment fixtures).
            if not path.exists():
                path = CONFIG_DIR / name
            return json.loads(path.read_text(encoding="utf8"))

        if settings.runs_stale_s <= config("runtime.json")["network"]["lost_abort_s"]:
            raise ValueError("runs.stale_s must exceed network.lost_abort_s")
        participant = config("mobile_runtime.json").get("participant")
        if participant is None:
            participant = json.loads((CONFIG_DIR / "mobile_runtime.json").read_text(encoding="utf8"))["participant"]
        self.limits = tuple(participant[k] for k in ("max_grade", "max_class", "max_number"))

    @contextmanager
    def write(self):
        # Serialize the activity cache with transitions (including StaticPool).
        # Reserve the SQLite writer before reading, also across connections.
        with self.lock, Session(self.engine) as s:
            s.connection().exec_driver_sql("BEGIN IMMEDIATE")
            yield s
            if s.in_transaction():
                s.commit()
            # Enqueue in commit order while writers are serialized. No socket I/O here.
            for callback, arg in s.info.get("smoke", ()):
                self.smoke.loop.call_soon_threadsafe(callback, arg)

    def fire_activity(self, rid, now):
        with self.lock:
            self.pending[rid] = max(now, self.pending.get(rid, now))

    def touch(self, run):
        if run.active_floor_map_id:
            self.pending[run.id] = max(self.latest(run), self.clock.now())

    def latest(self, run):
        saved = utc(run.last_activity_at or run.started_at)
        return max(saved, self.pending.get(run.id, saved))

    def end(self, s, run, state, by=None):
        if run.active_floor_map_id:
            s.info.setdefault("smoke", []).append((self.smoke.stop, run.id))
        run.last_activity_at = self.latest(run)
        run.state, run.closed_by = state, by
        run.ended_at = self.clock.now()
        run.active_floor_map_id = None

    def has_active_device(self, device):
        with self.lock, Session(self.engine) as s:
            return s.exec(for_device(device)).first() is not None

    def record_ack(self, device_id):
        """Call after validating an object_used_ack from this device."""
        self.status(device_id, None)

    def status(self, device, rid):
        with self.lock, Session(self.engine) as s:
            if rid:
                run = s.get(Run, rid)
                if not run or s.get(TrainingSession, run.session_id).device != device:
                    return False
                self.touch(run)
                return run.state == "closed"
            for run in s.exec(for_device(device)):
                self.touch(run)
            return False

    def sweep(self, *, flush=False, reap=True):
        with self.write() as s:
            now = self.clock.now()
            flush |= (now - self.last_flush).total_seconds() >= self.settings.runs_activity_flush_s
            for run in s.exec(active()):
                last = self.latest(run)
                if reap and (now - last).total_seconds() > self.settings.runs_stale_s:
                    self.end(s, run, "closed", "stale")
                elif flush and run.id in self.pending:
                    run.last_activity_at = last
            if flush:
                s.commit()
                self.pending.clear()
                self.last_flush = now

    def restore_smoke(self):
        with Session(self.engine) as s:
            entries = []
            for run in s.exec(active()):
                owner = s.get(TrainingSession, run.session_id)
                version = s.get(FloorMapVersion, (owner.floor_map_id, owner.floor_map_version))
                entries.append(self.smoke.entry(run.id, owner, run.scenario_id, version.bundle))
            return entries

    async def periodic(self, interval, reap):
        while True:
            await asyncio.sleep(interval)
            try:
                await asyncio.to_thread(self.sweep, reap=reap, flush=not reap)
            except Exception:
                log.exception("run maintenance failed")

    @asynccontextmanager
    async def lifespan(self, app):
        self.smoke.loop = asyncio.get_running_loop()
        self.smoke.entries.clear()
        await asyncio.to_thread(self.sweep)
        for entry in await asyncio.to_thread(self.restore_smoke):
            self.smoke.start(entry)
        jobs = await asyncio.to_thread(self.checks.pending)
        tasks = [asyncio.create_task(asyncio.to_thread(self.checks.resume, jobs)),
                 asyncio.create_task(self.periodic(self.settings.runs_reap_interval_s, True)),
                 asyncio.create_task(self.periodic(self.settings.runs_activity_flush_s, False))]
        try:
            yield
        finally:
            for task in tasks:
                task.cancel()
            await asyncio.gather(*tasks, return_exceptions=True)
            await asyncio.to_thread(self.sweep, flush=True, reap=False)


def conflict(code):
    result = api.ErrorResponse(error=api.ErrorBody(code=code, message=code))
    return JSONResponse(result.model_dump(), status_code=409)


def router(manager, device_token, get_run, same_run, ApiError):
    app = APIRouter(dependencies=[Depends(device_token)])

    @app.post("/sessions", response_model=api.CreateSessionResponse, response_model_exclude_none=True)
    async def create_session(request: Request, body: api.CreateSessionBody, device=Depends(device_token)):
        if isinstance(body, api.CreateSessionRequestV2):
            # The contract model coerces "1", true and 1.0 to integers.
            if type((await request.json())["floor_map_version"]) is not int:
                raise ApiError(422, "floor_map_version must be an integer")
            if body.device_id != device:
                raise ApiError(422, "device_id does not match token")
        return await asyncio.to_thread(save_session, body)

    def save_session(body):
        sid = uuid.uuid4()
        code = body.participant_code
        key = version = None
        with manager.write() as s:
            if isinstance(body, api.CreateSessionRequestV2):
                key, version = body.floor_map_id, body.floor_map_version
                row = s.get(FloorMapVersion, (key, version))
                if row is None:
                    raise ApiError(404, "map version not found")
                building = row.bundle["floor_map"]["building_id"]
                numbers = [int(x) for x in code.split("-")]
                if not all(1 <= n <= limit for n, limit in zip(numbers, manager.limits)):
                    raise ApiError(422, "participant_code out of range")
                code = "-".join(map(str, numbers))
            else:
                building = body.building_id
                if s.get(Building, building) is None:
                    raise ApiError(404, f"building {building} not found")
            s.add(TrainingSession(id=str(sid), building_id=building, device=body.device_id,
                                  started_at=manager.clock.now(), participant_code=code,
                                  floor_map_id=key, floor_map_version=version))
        return api.CreateSessionResponse(schema_version=body.schema_version, session_id=sid,
                                         participant_code=code if key else None)

    @app.post("/sessions/{sid}/runs", response_model=api.CreateRunResponse)
    def create_run(sid: str, body: api.CreateRunRequest, device=Depends(device_token)):
        with manager.write() as s:
            session = s.get(TrainingSession, sid)
            if session is None:
                raise ApiError(404, f"session {sid} not found")
            key = session.floor_map_id
            if key:
                if session.device != device:
                    raise ApiError(422, "session device does not match token")
                version = s.get(FloorMapVersion, (key, session.floor_map_version))
                if version is None:
                    raise ApiError(404, "map version not found")
                if not any(sc["id"] == body.scenario_id for sc in version.bundle["scenarios"]):
                    raise ApiError(422, "scenario_id not in map version")
                for old in s.exec(for_device(device)):
                    manager.end(s, old, "closed", "replaced")
                s.flush()
                other = s.exec(active().where(Run.active_floor_map_id == key)).first()
                if other:
                    owner = s.get(TrainingSession, other.session_id)
                    busy = api.MapBusy(run_id=other.id, device_id=owner.device,
                                       participant_code=owner.participant_code,
                                       started_at=utc(other.started_at).isoformat())
                    error = api.ErrorBody(code="map_busy", message=f"{key} is in use")
                    return JSONResponse(api.MapBusyResponse(error=error, busy=busy).model_dump(), 409)
            rid = uuid.uuid4()
            if key:
                entry = manager.smoke.entry(str(rid), session, body.scenario_id, version.bundle)
                s.info.setdefault("smoke", []).append((manager.smoke.start, entry))
            now = manager.clock.now()
            s.add(Run(id=str(rid), session_id=sid, scenario_id=body.scenario_id, attempt=body.attempt,
                      state="active", active_floor_map_id=key, started_at=now, last_activity_at=now))
        return api.CreateRunResponse(run_id=rid)

    @app.post("/runs/{rid}/cancel", response_model=api.OkResponse)
    def cancel(rid: str, body: api.CancelRunRequest):
        if len(body.reason) > CANCEL_REASON_MAX:
            raise ApiError(422, "cancel reason too long")
        with manager.write() as s:
            run = get_run(s, rid)
            if run.state == "cancelled":
                return api.OkResponse()
            if run.state != "active" or s.exec(select(EventRow.seq).where(
                    EventRow.run_id == rid, EventRow.type == "RUN_START")).first() is not None:
                return conflict("run_not_cancellable")
            manager.end(s, run, "cancelled")
            run.cancel_reason = body.reason
        return api.OkResponse()

    @app.post("/staff/runs/{rid}/close", response_model=api.CloseRunResponse)
    async def close(rid: str, request: Request):
        result = await asyncio.to_thread(close_active, rid)
        if isinstance(result, JSONResponse):
            return result
        try:
            await request.app.state.hub.abort(result, reason="staff_request")
        except Exception:
            # The lease has already been released even if the socket died.
            log.warning("staff close delivery failed run_id=%s", rid)
        return api.CloseRunResponse(ok=True, run_id=rid, closed_by="staff")

    def close_active(rid):
        with manager.write() as s:
            run = get_run(s, rid)
            if run.state != "active":
                return conflict("run_not_active")
            manager.end(s, run, "closed", "staff")
            return s.get(TrainingSession, run.session_id).device

    @app.post("/runs/{rid}/events", response_model=api.PostEventsResponse)
    def post_events(rid: str, body: api.PostEventsRequest, tasks: BackgroundTasks):
        with manager.write() as s:
            run = get_run(s, rid)
            for e in body.events:
                same_run(rid, e.run_id, f"event seq {e.seq}")
            seqs = [e.seq for e in body.events]
            existing = set(s.exec(select(EventRow.seq).where(EventRow.run_id == rid,
                                                             EventRow.seq.in_(seqs))).all()) if seqs else set()
            accepted = 0
            for e in body.events:  # (run_id, seq) already stored or repeated in this batch -> ignored
                if e.seq in existing:
                    continue
                existing.add(e.seq)
                if e.type == "RUN_START":
                    if run.state == "cancelled":
                        log.warning("RUN_START after cancel run_id=%s", rid)
                    session = s.get(TrainingSession, run.session_id)
                    expected = dict(floor_map_id=session.floor_map_id,
                                    floor_map_version=session.floor_map_version,
                                    scenario_id=run.scenario_id)
                    if session.floor_map_id and any(k in e.data and e.data[k] != v
                                                    for k, v in expected.items()):
                        log.warning("RUN_START meta_mismatch run_id=%s", rid)
                s.add(EventRow(run_id=rid, seq=e.seq, t=e.t, type=e.type, zone=e.zone, pos=list(e.pos),
                               head_ratio=e.head_ratio, c_head=e.c_head, fed=e.fed, zone_d=e.zone_d,
                               layer_y=e.layer_y, data=e.data))
                accepted += 1
            s.flush()
            manager.touch(run)
            if accepted and (row := s.get(EvaluationRow, rid)) is not None:
                manager.checks.schedule(row, tasks)
            last = s.exec(select(func.max(EventRow.seq)).where(EventRow.run_id == rid)).one()
        return api.PostEventsResponse(accepted=accepted, last_seq=last or 0)

    @app.post("/runs/{rid}/finish", response_model=api.OkResponse)
    def finish_run(rid: str, body: api.FinishRunRequest, tasks: BackgroundTasks):
        ev = body.evaluation
        same_run(rid, ev.run_id, "evaluation")
        if ev.outcome != body.outcome:
            raise ApiError(422, f"outcome {body.outcome} does not match evaluation.outcome {ev.outcome}")
        with manager.write() as s:
            run = get_run(s, rid)
            run.outcome = body.outcome
            if run.state == "active":
                manager.touch(run)
                manager.end(s, run, "finished")
            row = s.get(EvaluationRow, rid) or EvaluationRow(run_id=rid, outcome=ev.outcome, total_pct=0,
                                                             elapsed_s=0)
            row.outcome, row.total_pct, row.elapsed_s = ev.outcome, ev.total_pct, ev.elapsed_s
            row.items = [i.model_dump() for i in ev.items]
            row.timeline = [p.model_dump() for p in ev.timeline]
            row.weak_zones = list(ev.weak_zones)
            s.add(run)
            manager.checks.schedule(row, tasks)
            s.add(row)
        return api.OkResponse()

    return app
