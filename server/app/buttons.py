"""I5 inputs, I6 delivery and I11 staff views."""
import asyncio
import hmac
import json
import logging
from uuid import uuid4
from weakref import WeakValueDictionary

from fastapi import APIRouter, HTTPException, Request
from jsonschema import Draft202012Validator
from sqlalchemy import literal_column
from sqlmodel import Session, select

from . import schemas as api
from .db import ButtonPair, ButtonState, FloorMap, Press, Run, TrainingSession
from .maps import button_targets, iso, required, version_row
from .runs import active, utc
from .settings import BUTTON_SEND_TIMEOUT_S

log = logging.getLogger("firedrill")


def current(s, fm):
    return s.exec(active().where(Run.active_floor_map_id == fm)).first()


def signal(s, key, body, now):
    state = s.get(ButtonState, key) or ButtonState(button_id=key)
    if state.boot is not None and state.boot != body.boot:
        state.boots += 1
        state.uptime_s = state.rssi = None
    state.boot, state.last_seen_at = body.boot, now
    state.fw, state.battery_pct = body.fw, body.battery_pct
    s.add(state)
    return state


def record(p, now, timeout):
    if not p:
        return None
    ack = None
    state = "none"
    if p.ack_result:
        state = p.ack_result
        ack = api.PressAck(result=state, reason=p.ack_reason, t=p.ack_t)
    elif p.routed:
        state = "timeout" if (now - utc(p.sent_at)).total_seconds() >= timeout else "pending"
    return api.PressRecord(press_id=p.press_id, source=p.source, button_id=p.button_id,
                           target_id=p.target_id, received_at=iso(p.received_at), routed=p.routed,
                           reason=p.reason, ack=ack, ack_received_at=iso(p.ack_at) if p.ack_at else None,
                           state=state)


# SQLite rowid breaks ties when multiple signals share the same clock tick.
def recent():
    return select(Press).order_by(Press.received_at.desc(), literal_column("rowid").desc())


class Buttons:
    def __init__(self, runs, hub, error_type):
        self.error_type = error_type
        self.runs, self.hub = runs, hub
        self.cfg, self.clock = runs.settings, runs.clock
        self.tokens = self.cfg.buttons
        self.locks = WeakValueDictionary()
        self.inflight = {}
        root = self.cfg.contracts_tools_dir.parent / "schemas"
        self.validators = {
            name: Draft202012Validator(json.loads((root / f"button_{name}.schema.json").read_text("utf8")))
            for name in ("press", "heartbeat")
        }

    async def body(self, request, key, name, model):
        token = request.headers.get("x-button-token", "")
        if key not in self.tokens or not hmac.compare_digest(token.encode(), self.tokens[key].encode()):
            raise HTTPException(401, "invalid button token")
        try:
            data = await request.json()
            error = next(self.validators[name].iter_errors(data), None)
            if error:
                raise HTTPException(422, f"invalid body at {error.json_path}")
            return model.model_validate(data, strict=True)
        except ValueError:
            raise HTTPException(422, "invalid button body") from None

    def heartbeat(self, key, body):
        with self.runs.write() as s:
            st = signal(s, key, body, self.clock.now())
            st.last_heartbeat_at = st.last_seen_at
            st.uptime_s, st.rssi = body.uptime_s, body.rssi
            awake = self.cfg.buttons_stay_awake_always or s.exec(active().join(
                ButtonPair, ButtonPair.floor_map_id == Run.active_floor_map_id
            ).where(ButtonPair.button_id == key)).first() is not None
            return api.ButtonHeartbeatResponse(ok=True, heartbeat_s=self.cfg.buttons_heartbeat_s,
                                               stay_awake=awake)

    def debounce(self, p, last):
        return last is not None and (p.received_at - utc(last)).total_seconds() < self.cfg.buttons_debounce_s

    def prepare(self, p, body):
        with self.runs.write() as s:
            if p.button_id:
                old = s.exec(select(Press).where(Press.button_id == p.button_id,
                                                 Press.boot == body.boot, Press.seq == body.seq)).first()
                if old:
                    s.expunge(old)
                    return old
                st = signal(s, p.button_id, body, p.received_at)
                st.prev_rtt_ms = body.prev_rtt_ms
                if (body.age_ms or 0) > self.cfg.buttons_max_press_age_ms:
                    p.reason = "too_old"
                elif self.debounce(p, st.last_routed_at):
                    p.reason = "debounced"
                pairs = s.exec(select(ButtonPair).where(ButtonPair.button_id == p.button_id)).all()
                if len(pairs) == 1:
                    p.floor_map_id, p.target_id = pairs[0].floor_map_id, pairs[0].target_id
                if p.reason:
                    return
                choices = [(pair, run) for pair in pairs if (run := current(s, pair.floor_map_id))]
                if not choices:
                    p.reason = "no_active_run" if pairs else "unpaired"
                    return
                if len(choices) > 1:
                    p.reason = "ambiguous"
                    return
                pair, run = choices[0]
                p.floor_map_id, p.target_id = pair.floor_map_id, pair.target_id
            else:
                run = current(s, p.floor_map_id)
            version = "latest"
            if run:
                session = s.get(TrainingSession, run.session_id)
                p.run_id, p.device_id = run.id, session.device
                version = str(session.floor_map_version)
            if p.target_id not in button_targets(version_row(s, p.floor_map_id, version)):
                if not p.button_id:
                    raise self.invalid("unknown_target")
                p.reason, p.detail = "unpaired", "target_not_in_version"
            elif not run:
                p.reason = "no_active_run"
            elif not p.button_id:
                last = s.exec(recent().where(Press.source == "staff", Press.routed,
                                             Press.floor_map_id == p.floor_map_id,
                                             Press.target_id == p.target_id)).first()
                if last and self.debounce(p, last.received_at):
                    p.reason = "debounced"

    def save(self, p):
        with self.runs.write() as s:
            if p.routed and p.button_id:
                s.get(ButtonState, p.button_id).last_routed_at = p.received_at
            s.add(p)
            s.flush()
            s.expunge(p)

    async def deliver(self, p):
        msg = api.WsObjectUsed(run_id=p.run_id, press_id=p.press_id, target_id=p.target_id,
                               source=p.source, held_s=p.held_ms / 1000 if p.button_id else None,
                               server_time=iso(p.received_at))
        sent, mono = self.clock.now(), self.clock.mono()
        try:
            async with asyncio.timeout(BUTTON_SEND_TIMEOUT_S):
                p.routed = await self.hub.send(p.device_id, msg.model_dump())
        except Exception:
            p.routed = False
        if p.routed:
            p.sent_at, p.sent_mono = sent, mono
        else:
            p.reason = "device_offline"
            log.info("delivery failed for device %s", p.device_id)

    async def press(self, body, key=None):
        now, mono = self.clock.now(), self.clock.mono()
        p = Press(press_id="p_" + uuid4().hex[:16], source="button" if key else "staff",
                  received_at=now, received_mono=mono, button_id=key, routed=False,
                  held_ms=body.held_ms if key else 0)
        if key:
            p.boot, p.seq, p.age_ms = body.boot, body.seq, body.age_ms
        else:
            p.floor_map_id, p.target_id = body.floor_map_id, body.target_id
        # Serialize only the debounce domain. No SQL transaction spans socket I/O.
        domain = key or (p.floor_map_id, p.target_id)
        async with self.locks.setdefault(domain, asyncio.Lock()):
            old = await asyncio.to_thread(self.prepare, p, body)
            if old:
                p = old
            else:
                done = self.inflight[p.press_id] = asyncio.Event()
                try:
                    if not p.reason:
                        await self.deliver(p)
                    await asyncio.to_thread(self.save, p)
                finally:
                    self.inflight.pop(p.press_id)
                    done.set()
        fields = dict(press_id=p.press_id, routed=p.routed, reason=p.reason)
        if key:
            return api.ButtonPressResponse(**fields)
        return api.StaffPressResponse(server_time=iso(now), **fields)

    async def ack(self, device, msg):
        now, mono = self.clock.now(), self.clock.mono()
        # A fast phone can reply before the delivery result commits.
        if done := self.inflight.get(msg.press_id):
            await done.wait()
        await asyncio.to_thread(self.store_ack, device, msg, now, mono)

    def store_ack(self, device, msg, now, mono):
        with self.runs.write() as s:
            p = s.get(Press, msg.press_id)
            if not p or not p.routed or p.device_id != device or p.ack_result:
                log.info("ignored ack from %s", device)
                return
            p.ack_at, p.ack_mono = now, mono
            p.ack_result, p.ack_reason, p.ack_t = msg.result, msg.reason, msg.t
        self.runs.record_ack(device)

    def staff_buttons(self) -> api.StaffButtonsResponse:
        with self.runs.lock, Session(self.runs.engine) as s:
            now = self.clock.now()
            groups = {k: [] for k in self.tokens}
            targets = {}
            for pair in s.exec(select(ButtonPair).order_by(ButtonPair.floor_map_id)):
                fm = pair.floor_map_id
                if fm not in targets:
                    targets[fm] = button_targets(version_row(s, fm, "latest"))
                groups.setdefault(pair.button_id, []).append(api.StaffButtonPair(
                    floor_map_id=fm, target_id=pair.target_id, label=pair.label,
                    in_latest_version=pair.target_id in targets[fm]))
            rows = []
            for key in sorted(groups):
                st = s.get(ButtonState, key) or ButtonState(button_id=key)
                last = s.exec(recent().where(Press.button_id == key).limit(1)).first()
                rows.append(api.StaffButton(
                    button_id=key, pairs=groups[key], boot=st.boot, uptime_s=st.uptime_s,
                    battery_pct=st.battery_pct, fw=st.fw, rssi=st.rssi,
                    last_seen_at=iso(st.last_seen_at) if st.last_seen_at else None,
                    last_press=record(last, now, self.cfg.buttons_ack_timeout_s)))
            return api.StaffButtonsResponse(server_time=iso(now), buttons=rows)

    def staff_runs(self) -> api.StaffActiveRunsResponse:
        with self.runs.lock, Session(self.runs.engine) as s:
            now = self.clock.now()
            rows = []
            for floor in s.exec(select(FloorMap).order_by(FloorMap.floor_map_id)):
                fm = floor.floor_map_id
                info = None
                if run := current(s, fm):
                    session = s.get(TrainingSession, run.session_id)
                    device = session.device
                    st = self.hub.states.get(device)
                    status = st.status if st else None
                    info = api.ActiveRun(
                        run_id=run.id, session_id=session.id, participant_code=session.participant_code,
                        device_id=device, device_connected=device in self.hub.conns,
                        phase=status.phase if status and status.run_id in (None, run.id) else None,
                        floor_map_version=session.floor_map_version, scenario_id=run.scenario_id,
                        attempt=run.attempt, started_at=iso(run.started_at),
                        last_activity_age_s=max(0, (now - self.runs.latest(run)).total_seconds()))
                presses = s.exec(recent().where(Press.floor_map_id == fm).limit(self.cfg.web_recent_presses_n))
                rows.append(api.StaffMapRow(
                    floor_map_id=fm, name=floor.name, latest_version=floor.latest_version, active_run=info,
                    presses=[record(p, now, self.cfg.buttons_ack_timeout_s) for p in presses]))
            return api.StaffActiveRunsResponse(server_time=iso(now), maps=rows)

    def invalid(self, code):
        error = self.error_type(422, code)
        error.code = code
        return error

    def router(self, auth):
        routes = APIRouter()
        staff = APIRouter(dependencies=auth)

        @routes.post("/buttons/{button_id}/press", response_model_exclude_none=True)
        async def press(button_id: str, request: Request) -> api.ButtonPressResponse:
            body = await self.body(request, button_id, "press", api.ButtonPressRequest)
            return await self.press(body, button_id)

        @routes.post("/buttons/{button_id}/heartbeat")
        async def heartbeat(button_id: str, request: Request) -> api.ButtonHeartbeatResponse:
            body = await self.body(request, button_id, "heartbeat", api.ButtonHeartbeatRequest)
            return await asyncio.to_thread(self.heartbeat, button_id, body)

        @staff.put("/maps/{fm}/buttons/{button_id}")
        def pair(fm: str, button_id: str, body: api.ButtonPairRequest) -> api.OkResponse:
            with self.runs.write() as s:
                row = version_row(s, fm, "latest")
                if button_id not in self.tokens:
                    raise self.invalid("unknown_button")
                if body.target_id not in button_targets(row):
                    raise self.invalid("unknown_target")
                s.merge(ButtonPair(floor_map_id=fm, button_id=button_id, target_id=body.target_id,
                                   label=body.label, updated_at=self.clock.now()))
            return api.OkResponse()

        @staff.delete("/maps/{fm}/buttons/{button_id}")
        def unpair(fm: str, button_id: str) -> api.OkResponse:
            with self.runs.write() as s:
                s.delete(required(s.get(ButtonPair, (fm, button_id))))
            return api.OkResponse()

        @staff.post("/staff/press", response_model_exclude_none=True)
        async def substitute(body: api.StaffPressRequest) -> api.StaffPressResponse:
            return await self.press(body)

        @staff.get("/staff/ui-config")
        def config() -> api.StaffUiConfigResponse:
            return api.StaffUiConfigResponse(server_time=iso(self.clock.now()), web=self.cfg.web,
                                            buttons=api.UiConfigButtons(ack_timeout_s=self.cfg.buttons_ack_timeout_s))

        staff.get("/staff/buttons")(self.staff_buttons)
        staff.get("/staff/runs/active")(self.staff_runs)
        routes.include_router(staff)
        return routes
