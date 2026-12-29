"""I15. Only the ASGI loop mutates relay state. SQLite writers post committed transitions."""
import asyncio
import contextlib
import json
import logging
import time
from dataclasses import dataclass

from fastapi import WebSocket

from . import schemas as api


@dataclass
class Entry:
    prepare: api.WsSmokePrepare
    device: str
    zones: set[str]
    ready: api.WsSmokeReady | None = None
    state: api.WsSmokeState | None = None
    fire: api.WsFireInput | None = None


class Outbox:
    """One writer per socket. Replacing a pending snapshot preserves its FIFO position."""

    def __init__(self, ws, failed):
        self.ws = ws
        self.failed = failed
        self.pending = {}
        self.task = None

    def put(self, msg):
        if msg is None:
            return
        self.pending[msg.run_id, msg.type] = msg
        if self.task is None or self.task.done():
            self.task = asyncio.create_task(self.drain())

    def cancel(self):
        self.pending.clear()
        if self.task:
            self.task.cancel()
            self.task = None

    async def drain(self):
        try:
            while self.pending:
                msg = self.pending.pop(next(iter(self.pending)))
                await self.ws.send_json(msg.model_dump())
                await asyncio.sleep(0)
        except Exception:
            self.failed()


async def close_socket(ws, code, reason):
    with contextlib.suppress(Exception):
        await ws.close(code=code, reason=reason)


class SmokeRelay:
    def __init__(self, manager):
        self.manager = manager
        self.cfg = manager.settings
        self.entries = {}
        self.phones = {}
        self.calc = self.calc_id = None
        self.next_warning = {}

    def invalid(self, device):
        """At most one line per device and second: a broken sender repeats itself several times a second."""
        now = time.monotonic()
        if now >= self.next_warning.get(device, 0):
            logging.getLogger("firedrill").warning("ignored invalid or unrelated WebSocket message from %s", device)
            self.next_warning[device] = now + 1

    def snapshot(self, rows):
        for row in rows:
            if row["device_id"] in self.cfg.smoke_devices:
                row.update(kind="smoke", connected=row["device_id"] == self.calc_id)
        return rows

    def entry(self, rid, owner, scenario, bundle):
        prepare = api.WsSmokePrepare(
            run_id=rid, floor_map_id=owner.floor_map_id, floor_map_version=owner.floor_map_version,
            scenario_id=scenario, state_interval_s=self.cfg.smoke_state_interval_s,
            input_timeout_s=self.cfg.smoke_input_timeout_s)
        return Entry(prepare, owner.device, {z["id"] for z in bundle["floor_map"]["zones"]})

    def start(self, entry):
        self.entries[entry.prepare.run_id] = entry
        if self.calc:
            self.calc.put(entry.prepare)
        else:
            self.offline(entry)

    def stop(self, rid):
        entry = self.entries.pop(rid, None)
        if entry is None:
            return
        if entry.device in self.phones:
            # I12 permits only one active run per phone. Cancel even a blocked write.
            self.phones[entry.device].cancel()
        if self.calc:
            self.calc.pending.pop((rid, "fire_input"), None)
            self.calc.put(api.WsSmokeStop(run_id=rid))

    def offline(self, entry):
        entry.ready = api.WsSmokeReady(run_id=entry.prepare.run_id, ready=False, reason="no_calculator")
        if entry.device in self.phones:
            self.phones[entry.device].put(entry.ready)

    def attach(self, device, conn):
        if device in self.phones:
            self.phones[device].cancel()
        hub = conn.ws.app.state.hub
        # Each smoke write is a complete ASGI text frame. Never hold the control
        # channel lock across transport backpressure (object_used, abort, ping).
        box = self.phones[device] = Outbox(conn.ws, lambda: hub.drop(device, conn))
        for entry in self.entries.values():
            if entry.device == device:
                box.put(entry.ready)
                box.put(entry.state)

    def detach(self, device, conn):
        box = self.phones.get(device)
        if box and box.ws is conn.ws:
            self.phones.pop(device).cancel()

    async def input(self, device, conn, msg):
        entry = self.entries.get(msg.run_id)
        box = self.phones.get(device)
        if not entry or entry.device != device or not box or box.ws is not conn.ws:
            return self.invalid(device)
        entry.fire = msg
        if self.calc:
            self.calc.put(msg)
        await asyncio.to_thread(self.manager.fire_activity, msg.run_id, self.manager.clock.now())

    def output(self, raw):
        data = json.loads(raw)
        if not isinstance(data, dict):
            return self.invalid(self.calc_id)
        model = {"smoke_ready": api.WsSmokeReady, "smoke_state": api.WsSmokeState}.get(data.get("type"))
        if not model:
            return self.invalid(self.calc_id)
        msg = model.model_validate(data, strict=True)
        entry = self.entries.get(msg.run_id)
        if not entry:
            return self.invalid(self.calc_id)
        if isinstance(msg, api.WsSmokeState):
            if msg.zones.keys() != entry.zones:
                return self.invalid(self.calc_id)
            entry.state = msg
        else:
            if msg.reason == "no_calculator":
                return self.invalid(self.calc_id)
            entry.ready = msg
        if entry.device in self.phones:
            self.phones[entry.device].put(msg)

    def disconnect(self, box):
        if self.calc is box:
            self.calc = self.calc_id = None
            box.cancel()
            for entry in self.entries.values():
                self.offline(entry)

    async def websocket(self, ws: WebSocket, device_id: str):
        token = ws.query_params.get("token") or ws.headers.get("x-device-token")
        if not self.cfg.websocket_allowed(device_id, token, smoke=True):
            await ws.close(code=1008, reason="bad_token")
            return
        await ws.accept()
        old = self.calc

        def failed():
            self.disconnect(box)
            # Wake the receive loop even if only the write side failed.
            asyncio.create_task(close_socket(ws, 1011, "send_failed"))

        box = Outbox(ws, failed)
        self.calc, self.calc_id = box, device_id
        for entry in self.entries.values():
            box.put(entry.prepare)
            box.put(entry.fire)
        try:
            if old:
                old.cancel()
                asyncio.create_task(close_socket(old.ws, 1000, "replaced"))
            while self.calc is box:
                frame = await ws.receive()
                if frame["type"] == "websocket.disconnect" or self.calc is not box:
                    break
                try:
                    self.output(frame.get("text") or "")
                except (TypeError, ValueError, RecursionError):
                    self.invalid(self.calc_id)
        finally:
            self.disconnect(box)
