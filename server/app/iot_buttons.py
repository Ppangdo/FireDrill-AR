"""L2 IoT button API and server-to-client object-use relay."""
from __future__ import annotations

import asyncio
import secrets
import time
from datetime import datetime, timezone
from typing import Any

from fastapi import APIRouter, Depends, Header, HTTPException, Request
from pydantic import BaseModel, Field
from sqlmodel import Field as DbField, Session, SQLModel, select

from .devices import DeviceHub


class ButtonAssignment(SQLModel, table=True):
    __tablename__ = "button_assignments"
    button_id: str = DbField(primary_key=True)
    building_id: str
    map_id: str
    object_id: str
    device_id: str
    enabled: bool = True
    updated_at: datetime = DbField(default_factory=lambda: datetime.now(timezone.utc))


class HeartbeatBody(BaseModel):
    boot_id: str = Field(min_length=1, max_length=64)
    seq: int = Field(ge=0)
    battery_mv: int | None = Field(default=None, ge=0, le=6000)
    rssi: int | None = Field(default=None, ge=-127, le=0)


class PressBody(BaseModel):
    boot_id: str = Field(min_length=1, max_length=64)
    seq: int = Field(ge=1)
    age_ms: int = Field(ge=0)
    prev_rtt_ms: int | None = Field(default=None, ge=0)
    press_id: str = Field(min_length=1, max_length=64)


class ButtonRuntime:
    def __init__(self) -> None:
        self.last_seq: dict[str, tuple[str, int]] = {}
        self.last_press_at: dict[str, float] = {}
        self.last_heartbeat: dict[str, float] = {}
        self.pending: dict[str, asyncio.Future] = {}


def create_iot_router(settings: Any, engine: Any, hub: DeviceHub) -> APIRouter:
    router = APIRouter()
    runtime = ButtonRuntime()

    def button_auth(button_id: str, x_button_token: str | None = Header(default=None)) -> None:
        if not x_button_token or settings.button_tokens.get(x_button_token) != button_id:
            raise HTTPException(status_code=401, detail="invalid button token")

    def staff_auth(request: Request) -> None:
        token = request.headers.get("x-device-token") or request.query_params.get("token")
        if not token or token not in settings.tokens:
            raise HTTPException(status_code=401, detail="invalid staff token")

    @router.get("/staff/buttons", dependencies=[Depends(staff_auth)])
    def list_buttons():
        with Session(engine) as session:
            rows = session.exec(select(ButtonAssignment)).all()
        now = time.monotonic()
        return {"schema_version": 1, "buttons": [
            {"button_id": row.button_id, "building_id": row.building_id, "map_id": row.map_id,
             "object_id": row.object_id, "device_id": row.device_id, "enabled": row.enabled,
             "last_heartbeat_age_s": round(now - runtime.last_heartbeat[row.button_id], 1)
             if row.button_id in runtime.last_heartbeat else None}
            for row in rows
        ]}

    @router.put("/maps/{map_id}/buttons/{button_id}", dependencies=[Depends(staff_auth)])
    def assign_button(map_id: str, button_id: str, body: dict):
        required = ("building_id", "object_id", "device_id")
        if any(not isinstance(body.get(key), str) or not body[key].strip() for key in required):
            raise HTTPException(status_code=422, detail="building_id, object_id and device_id are required")
        with Session(engine) as session:
            row = session.get(ButtonAssignment, button_id)
            if row is None:
                row = ButtonAssignment(button_id=button_id, map_id=map_id, **{k: body[k] for k in required})
            else:
                row.map_id = map_id
                row.building_id = body["building_id"]
                row.object_id = body["object_id"]
                row.device_id = body["device_id"]
                row.enabled = True
                row.updated_at = datetime.now(timezone.utc)
            session.add(row)
            session.commit()
        return {"schema_version": 1, "ok": True, "button_id": button_id}

    @router.delete("/maps/{map_id}/buttons/{button_id}", dependencies=[Depends(staff_auth)])
    def unassign_button(map_id: str, button_id: str):
        with Session(engine) as session:
            row = session.get(ButtonAssignment, button_id)
            if row is None or row.map_id != map_id:
                raise HTTPException(status_code=404, detail="button assignment not found")
            session.delete(row)
            session.commit()
        return {"schema_version": 1, "ok": True}

    @router.post("/iot/buttons/{button_id}/heartbeat")
    def heartbeat(button_id: str, body: HeartbeatBody, _: None = Depends(button_auth)):
        runtime.last_heartbeat[button_id] = time.monotonic()
        current = runtime.last_seq.get(button_id)
        if current is None or current[0] != body.boot_id or body.seq >= current[1]:
            runtime.last_seq[button_id] = (body.boot_id, body.seq)
        return {"schema_version": 1, "ok": True, "server_time": datetime.now(timezone.utc).isoformat()}

    @router.post("/iot/buttons/{button_id}/press")
    async def press(button_id: str, body: PressBody, _: None = Depends(button_auth)):
        if body.age_ms > settings.button_max_press_age_ms:
            raise HTTPException(status_code=422, detail="stale button press")
        current = runtime.last_seq.get(button_id)
        if current and current[0] == body.boot_id and body.seq <= current[1]:
            return {"schema_version": 1, "accepted": False, "reason": "duplicate"}
        now = time.monotonic()
        last = runtime.last_press_at.get(button_id)
        if last is not None and now - last < settings.button_debounce_s:
            runtime.last_seq[button_id] = (body.boot_id, body.seq)
            return {"schema_version": 1, "accepted": False, "reason": "debounced"}
        with Session(engine) as session:
            assignment = session.get(ButtonAssignment, button_id)
        if assignment is None or not assignment.enabled:
            raise HTTPException(status_code=404, detail="button is not assigned")
        conn = hub.conns.get(assignment.device_id)
        if conn is None:
            raise HTTPException(status_code=503, detail="target device is offline")
        ack_key = f"{button_id}:{body.boot_id}:{body.seq}:{secrets.token_hex(4)}"
        future = asyncio.get_running_loop().create_future()
        runtime.pending[ack_key] = future
        try:
            await conn.send({"type": "object_used", "ack_id": ack_key, "button_id": button_id,
                             "map_id": assignment.map_id, "object_id": assignment.object_id,
                             "press_id": body.press_id})
            await asyncio.wait_for(future, timeout=settings.button_ack_timeout_s)
        except asyncio.TimeoutError:
            raise HTTPException(status_code=504, detail="client did not acknowledge object use")
        finally:
            runtime.pending.pop(ack_key, None)
        runtime.last_seq[button_id] = (body.boot_id, body.seq)
        runtime.last_press_at[button_id] = now
        return {"schema_version": 1, "accepted": True, "ack_id": ack_key}

    @router.get("/staff/ui-config", dependencies=[Depends(staff_auth)])
    def ui_config():
        return {"schema_version": 1, "button_debounce_s": settings.button_debounce_s,
                "button_heartbeat_s": settings.button_heartbeat_s,
                "button_max_press_age_ms": settings.button_max_press_age_ms,
                "button_ack_timeout_s": settings.button_ack_timeout_s,
                "button_max_latency_ms": settings.button_max_latency_ms}

    # Exposed to the existing device WebSocket receive loop.
    router.state = runtime
    return router


def acknowledge(runtime: ButtonRuntime, ack_id: str, accepted: bool = True) -> bool:
    future = runtime.pending.get(ack_id)
    if future is None or future.done():
        return False
    future.set_result(accepted)
    return True
