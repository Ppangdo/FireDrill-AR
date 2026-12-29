"""FireDrill-AR server (명세서 9장, 14.6): storage, LLM relay, emergency abort. Nothing else.

`create_app` builds an app from Settings; `app.main` holds the instance uvicorn serves.
"""
from __future__ import annotations

import asyncio
import contextlib
import csv
import hmac
import io
import json
import logging
from datetime import datetime, timezone
from typing import Any

from fastapi import Depends, FastAPI, Request, WebSocket, WebSocketDisconnect
from fastapi.staticfiles import StaticFiles
from fastapi.exceptions import RequestValidationError
from fastapi.responses import FileResponse, JSONResponse, Response
from sqlmodel import Session, select
from starlette.exceptions import HTTPException as StarletteHTTPException

from . import buttons, maps, reports, runs, schemas as api, server_check
from .db import FloorMap, Building, EventRow, ReportRow, Run, init_db, make_engine, utcnow
from .devices import DeviceHub
from .llm import LlmBackend, LlmRelay
from .settings import Settings

log = logging.getLogger("firedrill")

_AUTO: Any = object()

STATUS_CODES = {413: "too_large", 401: "bad_token", 404: "not_found", 422: "invalid", 502: "llm_error", 504: "llm_timeout"}


class ApiError(Exception):
    def __init__(self, status: int, message: str):
        self.status, self.code, self.message = status, STATUS_CODES.get(status, "invalid"), message


def error_response(status: int, code: str, message: str) -> JSONResponse:
    body = api.ErrorResponse(error=api.ErrorBody(code=code, message=message))
    return JSONResponse(body.model_dump(), status_code=status)


def _load_json(path) -> dict:
    return json.loads(path.read_text(encoding="utf-8"))


def create_app(settings: Settings | None = None, llm_backend: LlmBackend | None = _AUTO,
               *, clock=None) -> FastAPI:
    settings = settings or Settings()
    engine = make_engine(settings)
    init_db(engine, settings)
    eval_cfg = _load_json(settings.config_dir / "evaluation.json")
    npc_cache = _load_json(settings.config_dir / "npc_cache.json")
    relay = (LlmRelay.for_mode(settings, engine, eval_cfg, npc_cache) if llm_backend is _AUTO
             else LlmRelay(settings, engine, llm_backend, eval_cfg, npc_cache))
    hub = DeviceHub()
    if settings.llm_mode == "claude" and relay.mode == "off":
        log.warning("LLM_MODE=claude but ANTHROPIC_API_KEY is empty: using fallback responses only")

    manager = runs.RunManager(engine, settings, clock)
    manager.checks = server_check.ServerChecks(manager, eval_cfg)
    app = FastAPI(title="FireDrill-AR server", version="2", lifespan=manager.lifespan)
    smoke = manager.smoke
    app.websocket("/ws/smoke/{device_id}")(smoke.websocket)
    app.state.runs = manager
    app.state.settings, app.state.engine, app.state.relay, app.state.hub = settings, engine, relay, hub

    # ---- errors: always {"error": {"code", "message"}} ----------------------

    @app.exception_handler(ApiError)
    async def _api_error(_: Request, e: ApiError):
        return error_response(e.status, e.code, e.message)

    @app.exception_handler(StarletteHTTPException)
    async def _http_error(_: Request, e: StarletteHTTPException):
        return error_response(e.status_code, STATUS_CODES.get(e.status_code, "invalid"), str(e.detail))

    @app.exception_handler(RequestValidationError)
    async def _validation_error(_: Request, e: RequestValidationError):
        first = e.errors()[0] if e.errors() else {}
        where = ".".join(str(p) for p in first.get("loc", ()))
        return error_response(422, "invalid", f"{where}: {first.get('msg', 'invalid request')}")

    # ---- auth ---------------------------------------------------------------

    def device_token(request: Request) -> str:
        """X-Device-Token header (or ?token= for the staff page opened in a phone browser)."""
        token = request.headers.get("x-device-token") or request.query_params.get("token")
        for known, device in settings.tokens.items():
            if token and hmac.compare_digest(token.encode(), known.encode()):
                return device
        raise ApiError(401, "missing or unknown X-Device-Token")

    auth = [Depends(device_token)]
    app.include_router(reports.router(manager, auth, eval_cfg, ApiError))
    app.include_router(maps.router(settings, engine, auth))

    signals = buttons.Buttons(manager, hub, ApiError)
    app.include_router(signals.router(auth))
    app.mount("/static", StaticFiles(directory=settings.static_dir / "public"))

    def get_run(s: Session, rid: str) -> Run:
        run = s.get(Run, rid)
        if run is None:
            raise ApiError(404, f"run {rid} not found")
        return run

    def same_run(rid: str, other: str, what: str) -> None:
        if other != rid:
            raise ApiError(422, f"{what} run_id {other} does not match path run {rid}")

    app.include_router(runs.router(manager, device_token, get_run, same_run, ApiError))

    # ---- REST (14.6) --------------------------------------------------------

    @app.get("/health", response_model=api.HealthResponse, dependencies=auth)
    def health():
        return api.HealthResponse(ok=True, llm=relay.mode,
                                  server_time=datetime.now(timezone.utc).isoformat(timespec="seconds"))

    @app.get("/buildings/{building_id}/zone-graph", dependencies=auth)
    def zone_graph(building_id: str):
        with Session(engine) as s:
            b = s.get(Building, building_id)
            if b is None:
                raise ApiError(404, f"building {building_id} not found")
            return JSONResponse(b.zone_graph)

    @app.post("/runs/{rid}/report", response_model=api.ReportResponse, dependencies=auth)
    async def report(rid: str, body: api.ReportRequest):
        same_run(rid, body.evaluation.run_id, "evaluation")
        with Session(engine) as s:
            get_run(s, rid)
        res = await relay.report(body.evaluation)
        with Session(engine) as s:
            row = s.get(ReportRow, rid) or ReportRow(run_id=rid, model="", latency_ms=0, fallback_used=True)
            row.model, row.text, row.latency_ms, row.fallback_used = (res.model, res.report.model_dump(),
                                                                      res.latency_ms, res.fallback_used)
            row.created_at = utcnow()
            s.add(row)
            s.commit()
        return res

    @app.post("/npc/react", response_model=api.NpcReactResponse, dependencies=auth)
    async def npc_react(body: api.NpcReactRequest):
        return await relay.npc_react(body)

    @app.get("/runs/{rid}/export", dependencies=auth)
    def export_run(rid: str):
        with Session(engine) as s:
            get_run(s, rid)
            rows = s.exec(select(EventRow).where(EventRow.run_id == rid).order_by(EventRow.seq)).all()
        buf = io.StringIO()
        w = csv.writer(buf, lineterminator="\n")
        w.writerow(["run_id", "seq", "t", "type", "zone", "x", "y", "z", "head_ratio", "c_head", "fed",
                    "zone_d", "layer_y", "data"])
        for r in rows:
            x, y, z = r.pos
            w.writerow([r.run_id, r.seq, r.t, r.type, r.zone or "", x, y, z, r.head_ratio, r.c_head, r.fed,
                        r.zone_d, r.layer_y, json.dumps(r.data or {}, ensure_ascii=False, sort_keys=True)])
        # BOM so Excel opens the Korean text correctly
        return Response(("﻿" + buf.getvalue()).encode("utf-8"), media_type="text/csv; charset=utf-8",
                        headers={"Content-Disposition": f'attachment; filename="run_{rid}.csv"'})

    # ---- staff (요원 화면) ---------------------------------------------------

    @app.get("/staff", dependencies=auth)
    def staff_page():
        return FileResponse(settings.static_dir / "staff.html", media_type="text/html; charset=utf-8")

    @app.get("/staff/reports", dependencies=auth)
    def reports_page():
        return FileResponse(settings.static_dir / "reports.html", media_type="text/html; charset=utf-8")

    @app.get("/staff/devices", dependencies=auth)
    def staff_devices():
        known = list(settings.tokens.values())
        # Preserve the exact PC-only response until v2 is configured or used.
        with Session(engine) as s:
            if (not settings.buttons and not settings.web_devices and not settings.smoke_devices
                    and not any(st.status and st.status.phase for st in list(hub.states.values()))
                    and not s.exec(select(FloorMap.floor_map_id).limit(1)).first()):
                return {"schema_version": 1, "devices": hub.snapshot(known)}
        return api.StaffDevicesResponse(schema_version=1, server_time=manager.clock.now().isoformat(),
                                        devices=smoke.snapshot(hub.snapshot(known, settings.web_devices))).model_dump(
                                            exclude_unset=True)

    @app.post("/staff/abort/{device_id}", response_model=api.OkResponse, dependencies=auth)
    async def staff_abort(device_id: str):
        state = hub.states.get(device_id)
        phone = (state and state.status and state.status.phase) or await asyncio.to_thread(
            manager.has_active_device, device_id)
        if not await hub.abort(device_id, by="staff", reason="staff_request" if phone else None):
            raise ApiError(404, f"device {device_id} is not connected")
        log.warning("abort sent to %s", device_id)
        return api.OkResponse()

    # ---- WebSocket ----------------------------------------------------------

    @app.websocket("/ws/device/{device_id}")
    async def device_ws(ws: WebSocket, device_id: str):
        token = ws.query_params.get("token") or ws.headers.get("x-device-token")
        if not settings.websocket_allowed(device_id, token):
            await ws.close(code=1008, reason="bad_token")
            return
        await ws.accept()
        conn = hub.attach(device_id, ws)
        smoke.attach(device_id, conn)
        pinger = asyncio.create_task(hub.ping_loop(conn, settings.ws_ping_interval_s))
        try:
            while True:
                frame = await ws.receive()
                if frame["type"] == "websocket.disconnect":
                    break
                raw = frame.get("text") or ""
                try:
                    msg = json.loads(raw)
                    if isinstance(msg, dict) and msg.get("type") == "fire_input":
                        await smoke.input(device_id, conn, api.WsFireInput.model_validate(msg, strict=True))
                    elif isinstance(msg, dict) and msg.get("type") == "object_used_ack":
                        await signals.ack(device_id, api.WsObjectUsedAck.model_validate(msg))
                    elif isinstance(msg, dict) and msg.get("type") == "status":
                        status = api.WsStatus.model_validate(msg)
                        closed = await asyncio.to_thread(manager.status, device_id, status.run_id)
                        hub.update(device_id, status)
                        if closed:
                            await conn.send(api.WsAbort(by="system", reason="network").model_dump())
                    else:
                        smoke.invalid(device_id)
                except (ValueError, RecursionError):
                    smoke.invalid(device_id)
        except WebSocketDisconnect:
            pass
        finally:
            smoke.detach(device_id, conn)
            pinger.cancel()
            with contextlib.suppress(asyncio.CancelledError, Exception):
                await pinger
            hub.detach(device_id, conn)

    return app

