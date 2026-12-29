"""I11 scenes. Only the in-memory copy changes while the fake server runs."""
import json
from datetime import datetime, timedelta
from uuid import uuid4

from fastapi import APIRouter, Request

from app import schemas as api
from .fake_api import FIXTURES, Settings, error, load, now, scene_of

router = APIRouter()
states = {}
settings = Settings(_env_file=None)


def shifted(value, delta):
    if isinstance(value, list):
        return [shifted(v, delta) for v in value]
    if isinstance(value, dict):
        return {k: shifted(v, delta) for k, v in value.items()}
    if isinstance(value, str) and value.startswith("2026-"):
        return (datetime.fromisoformat(value) + delta).isoformat()
    return value


class Scene:
    def __init__(self, name):
        self.name = name
        self.start = now()
        self.closed = set()
        self.step = 0
        self.data = {}
        for key in ("devices", "buttons", "runs_active"):
            path = FIXTURES / name / f"{key}.json"
            if path.exists():
                raw = json.loads(path.read_text(encoding="utf-8"))
                self.data[key] = shifted(raw, self.start - datetime.fromisoformat(raw["server_time"]))
        self.maps = {m["floor_map_id"]: m for m in self.data.get("runs_active", {}).get("maps", [])}
        self.devices = {d["device_id"]: d for d in self.data.get("devices", {}).get("devices", [])}
        self.buttons = {b["button_id"]: b for b in self.data.get("buttons", {}).get("buttons", [])}
        self.live = [b for b in self.buttons.values() if b["last_seen_at"] and
                     (self.start - datetime.fromisoformat(b["last_seen_at"])).total_seconds()
                     <= settings.web["button_silent_s"]]

    def valid(self, fm, version, target):
        bundle = load(self.name, f"map_{fm}_{version}")
        if not bundle:
            return False
        floor = bundle["floor_map"]
        return (any(o["id"] == target and o["kind"] != "window" for o in floor["objects"])
                or any(e["id"] == target and e["type"] == "door" and e.get("handle") for e in floor["edges"]))

    def record(self, row, target, reason, stamp, button=None):
        press = api.PressRecord(
            press_id="p_" + uuid4().hex, source="button" if button else "staff",
            button_id=button and button["button_id"], target_id=target, received_at=stamp.isoformat(),
            routed=not reason, reason=reason, ack=None, ack_received_at=None,
            state="none" if reason else "pending",
        ).model_dump()
        if row:
            row["presses"].insert(0, press)
            del row["presses"][settings.web_recent_presses_n:]
        if button:
            button.update(last_press=press, last_seen_at=stamp.isoformat(), boot=1)
        return press

    def tick(self, stamp):
        elapsed = (stamp - self.start).total_seconds()
        for b in self.live:
            b["last_seen_at"] = stamp.isoformat()
        if self.name == "install":
            order = ("btn_ext", "btn_free", "btn_alarm", "btn_door")
            while self.step < int(elapsed // 3):
                button = self.buttons[order[self.step % len(order)]]
                self.step += 1
                pair = next(iter(button["pairs"]), None)
                row = self.maps[pair["floor_map_id"]] if pair else None
                self.record(row, pair and pair["target_id"], "no_active_run" if pair else "unpaired",
                            self.start + timedelta(seconds=self.step * 3), button)
        for row in self.maps.values():
            run = row["active_run"]
            if self.name == "busy" and run and run["device_connected"]:
                phases = ("align", "student", "put_on", "lens_fit", "standing", "door_check", "briefing", "training")
                status = self.devices[run["device_id"]]["status"]
                run["phase"] = status["phase"] = phases[int(elapsed // 3) % len(phases)]
            for press in row["presses"]:
                if press["state"] != "pending":
                    continue
                ack_at = datetime.fromisoformat(press["received_at"]) + timedelta(
                    seconds=settings.buttons_ack_timeout_s / 2)
                if stamp >= ack_at:
                    press.update(state="applied", ack_received_at=ack_at.isoformat(),
                                 ack=api.PressAck(result="applied", reason=None, t=elapsed).model_dump())
        return self.name == "offline" and 4 <= elapsed % 14 < 9


def scene(request):
    name = scene_of(request)
    if name not in states:
        states[name] = Scene(name)
    return states[name]


def snapshot(request, key):
    state = scene(request)
    stamp = now()
    if state.tick(stamp):
        return error(503, "invalid", "서버 연결 끊김")
    if key not in state.data:
        return error(404, "not_found", "서버가 아직 지원하지 않습니다")
    return {**state.data[key], "server_time": stamp.isoformat()}


@router.get("/staff/runs/active", response_model=api.StaffActiveRunsResponse)
async def active(request: Request):
    return snapshot(request, "runs_active")


@router.get("/staff/devices", response_model=api.StaffDevicesResponse)
async def devices(request: Request):
    return snapshot(request, "devices")


@router.get("/staff/buttons", response_model=api.StaffButtonsResponse)
async def buttons(request: Request):
    return snapshot(request, "buttons")


@router.post("/staff/abort/{device}")
async def abort(request: Request, device: str):
    state = scene(request)
    phone = state.devices.get(device)
    if not phone or not phone["connected"] or phone["kind"] != "phone":
        return error(404, "not_found", "기기가 연결돼 있지 않습니다")
    phone["status"].update(state="Aborted", phase="end", run_id=None)
    for row in state.maps.values():
        if row["active_run"] and row["active_run"]["device_id"] == device:
            state.closed.add(row["active_run"]["run_id"])
            row["active_run"] = None
    return api.OkResponse()


@router.post("/staff/runs/{rid}/close")
async def close(request: Request, rid: str):
    state = scene(request)
    if rid in state.closed:
        return error(409, "run_not_active", "이미 끝난 훈련입니다")
    for row in state.maps.values():
        run = row["active_run"]
        if run and run["run_id"] == rid:
            state.closed.add(rid)
            row["active_run"] = None
            state.devices[run["device_id"]]["status"].update(run_id=None, state="Aborted", phase="end")
            return api.CloseRunResponse(ok=True, run_id=rid, closed_by="staff")
    return error(404, "not_found", "훈련이 없습니다")


@router.post("/staff/press", response_model_exclude_none=True, response_model=api.StaffPressResponse)
async def press(request: Request, body: api.StaffPressRequest):
    state = scene(request)
    row = state.maps.get(body.floor_map_id)
    if not row:
        return error(404, "not_found", "맵이 없습니다")
    run = row["active_run"]
    version = run["floor_map_version"] if run else row["latest_version"]
    if not state.valid(body.floor_map_id, version, body.target_id):
        return error(422, "unknown_target", "이 맵 버전에 없는 대상입니다")
    reason = "no_active_run" if not run else None if run["device_connected"] else "device_offline"
    stamp = now()
    item = state.record(row, body.target_id, reason, stamp)
    return api.StaffPressResponse(server_time=stamp.isoformat(), press_id=item["press_id"],
                                  routed=item["routed"], reason=reason)


def change_pair(state, fm, bid, body):
    if fm not in state.maps:
        return error(404, "not_found", "맵이 없습니다")
    if bid not in state.buttons:
        return error(422 if body else 404, "unknown_button" if body else "not_found", "버튼이 없습니다")
    pairs = state.buttons[bid]["pairs"]
    kept = [p for p in pairs if p["floor_map_id"] != fm]
    if body:
        if not state.valid(fm, state.maps[fm]["latest_version"], body.target_id):
            return error(422, "unknown_target", "최신 버전에 없는 대상입니다")
        kept.append(api.StaffButtonPair(floor_map_id=fm, target_id=body.target_id,
                                        label=body.label, in_latest_version=True).model_dump())
    elif len(kept) == len(pairs):
        return error(404, "not_found", "짝이 없습니다")
    pairs[:] = kept
    return api.OkResponse()


@router.put("/maps/{fm}/buttons/{bid}")
async def pair(request: Request, fm: str, bid: str, body: api.ButtonPairRequest):
    return change_pair(scene(request), fm, bid, body)


@router.delete("/maps/{fm}/buttons/{bid}")
async def unpair(request: Request, fm: str, bid: str):
    return change_pair(scene(request), fm, bid, None)
