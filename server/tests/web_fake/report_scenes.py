"""I10 scenes. Shift the recording dates together so the default period stays useful."""
import re
from datetime import datetime, timezone
from types import SimpleNamespace

from fastapi import APIRouter, Request

from app.reports import summarize
from app.schemas import ReportItemMeta
from .fake_api import error, load, now, scene_of

router = APIRouter(prefix="/reports")
SCENE_TIME = now().replace(microsecond=0)


def stamp(value):
    dt = datetime.fromisoformat(value)
    return dt if dt.tzinfo else dt.replace(tzinfo=timezone.utc)


def recording(request):
    scene = scene_of(request)
    listing = load(scene, "reports")
    if not listing:
        return None, None
    last = stamp(listing["reports"][0]["ended_at"] or listing["reports"][0]["started_at"])
    shift = SCENE_TIME - last
    for row in listing["reports"]:
        for key in ("started_at", "ended_at"):
            if row[key]:
                row[key] = (stamp(row[key]) + shift).isoformat()
    return listing, shift


def filtered(request):
    listing, _ = recording(request)
    if not listing:
        return error(404, "missing", "레포트 목록이 없습니다")
    q = request.query_params
    prefix = q.get("participant")
    if prefix is not None and not re.fullmatch(r"[0-9]{1,2}-(?:[0-9]{1,2}-(?:[0-9]{1,2})?)?", prefix):
        return error(422, "invalid", "학번 형식이 맞지 않습니다")
    try:
        first, last = (stamp(q[k]) if k in q else None for k in ("from", "to"))
    except ValueError:
        return error(422, "invalid", "날짜 형식이 맞지 않습니다")

    def match(row):
        code = row["participant_code"]
        if prefix and not (code.startswith(prefix) if prefix.endswith("-") else code == prefix):
            return False
        t = stamp(row["started_at"])
        return (not q.get("floor_map_id") or row["floor_map_id"] == q["floor_map_id"]) and (
            not first or t >= first) and (not last or t <= last)

    listing["reports"] = list(filter(match, listing["reports"]))
    return listing


@router.get("")
def reports(request: Request):
    return filtered(request)


@router.get("/summary")
def summary(request: Request, basis: str = "latest"):
    listing = filtered(request)
    if not isinstance(listing, dict):
        return listing
    if basis not in ("latest", "all"):
        return error(422, "invalid", "요약 기준이 맞지 않습니다")
    scene = scene_of(request)
    template = load(scene, "summary_" + basis)
    meta = [ReportItemMeta(**item) for item in template["items_meta"]]
    rows = []
    for row in listing["reports"]:
        ev = load(scene, "report_" + row["run_id"])["evaluation"]
        if ev:
            rows.append((None, SimpleNamespace(**row), SimpleNamespace(**ev)))
    return summarize(rows, basis, meta, listing["server_time"])


@router.get("/{run_id}")
def detail(request: Request, run_id: str):
    listing, shift = recording(request)
    row = next((r for r in listing["reports"] if r["run_id"] == run_id), None) if listing else None
    if not row:
        return error(404, "not_found", "훈련 기록을 찾을 수 없습니다")
    data = load(scene_of(request), "report_" + run_id)
    data["run"].update(started_at=row["started_at"], ended_at=row["ended_at"])
    for press in data["button_log"]:
        for key in ("received_at", "ack_received_at"):
            if press[key]:
                press[key] = (stamp(press[key]) + shift).isoformat()
    return data
