"""Connected devices (명세서 14.6 WebSocket): latest status per device, abort delivery, ping."""
from __future__ import annotations

import asyncio
import contextlib
import time
from dataclasses import dataclass, field

from fastapi import WebSocket

from .schemas import WsAbort, WsPing, WsStatus


@dataclass
class DeviceConn:
    ws: WebSocket
    lock: asyncio.Lock = field(default_factory=asyncio.Lock)

    async def send(self, payload: dict) -> None:
        async with self.lock:
            await self.ws.send_json(payload)


@dataclass
class DeviceState:
    status: WsStatus | None = None
    status_at: float | None = None  # monotonic
    connected_at: float | None = None
    disconnected_at: float | None = None


class DeviceHub:
    def __init__(self) -> None:
        self.conns: dict[str, DeviceConn] = {}
        self.states: dict[str, DeviceState] = {}
        self.closing: set[asyncio.Task] = set()

    def attach(self, device_id: str, ws: WebSocket) -> DeviceConn:
        conn = DeviceConn(ws)
        self.conns[device_id] = conn  # a reconnect replaces the old socket
        st = self.states.setdefault(device_id, DeviceState())
        st.connected_at, st.disconnected_at = time.monotonic(), None
        return conn

    def detach(self, device_id: str, conn: DeviceConn) -> None:
        if self.conns.get(device_id) is conn:
            del self.conns[device_id]
            self.states[device_id].disconnected_at = time.monotonic()

    def drop(self, device_id: str, conn: DeviceConn) -> None:
        """A failed send: forget the socket and close it, so the device notices and connects again.
        Closing may wait on the same stalled socket, so nobody waits for it here."""
        self.detach(device_id, conn)
        task = asyncio.create_task(self.close(conn))
        self.closing.add(task)
        task.add_done_callback(self.closing.discard)

    async def close(self, conn: DeviceConn) -> None:
        with contextlib.suppress(Exception):
            await conn.ws.close(code=1011, reason="send_failed")

    def update(self, device_id: str, status: WsStatus) -> None:
        st = self.states.setdefault(device_id, DeviceState())
        st.status, st.status_at = status, time.monotonic()

    async def send(self, device_id: str, payload: dict) -> bool:
        conn = self.conns.get(device_id)
        if conn is None:
            return False
        try:
            await conn.send(payload)
            return True
        except asyncio.CancelledError:
            self.drop(device_id, conn)
            raise
        except Exception:
            self.drop(device_id, conn)
            return False

    async def abort(self, device_id: str, by: str = "staff", reason: str | None = None) -> bool:
        conn = self.conns.get(device_id)
        if conn is None:
            return False
        await conn.send(WsAbort(by=by, reason=reason).model_dump(exclude_none=True))  # v1 message unchanged
        return True

    async def ping_loop(self, conn: DeviceConn, interval_s: float) -> None:
        payload = WsPing().model_dump()
        while True:
            await asyncio.sleep(interval_s)
            await conn.send(payload)

    def snapshot(self, known_devices: list[str], web_devices=None) -> list[dict]:
        now = time.monotonic()
        out = []
        for device_id in sorted(set(known_devices) | set(self.states)):
            st = self.states.get(device_id, DeviceState())
            out.append({
                "device_id": device_id,
                "connected": device_id in self.conns,
                "status": st.status.model_dump(exclude={"phase"} if st.status.phase is None else None) if st.status else None,
                "status_age_s": round(now - st.status_at, 1) if st.status_at is not None else None,
            })
            if web_devices is not None:
                out[-1]["kind"] = "web" if device_id in web_devices else "phone"
        return out
