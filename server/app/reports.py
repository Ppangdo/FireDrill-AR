"""I10 report queries over the authoritative phone evaluations."""
import logging
import re
from collections import Counter, defaultdict
from datetime import datetime, timezone
from statistics import fmean
from typing import Literal

from fastapi import APIRouter, Depends, Query
from pydantic import ValidationError
from sqlalchemy import literal_column
from sqlmodel import Session, func, select

from . import buttons, schemas as api
from .db import EvaluationRow, EventRow, Press, ReportRow, Run, TrainingSession
from .runs import utc

ACTIONS = ("ALARM_PRESSED", "ELEVATOR_CALL", "PICKUP", "USE", "TOWEL_EQUIP",
           "TOWEL_WET", "HANDLE_CHECK", "EXTINGUISH")


def redact_query(record):
    # Uvicorn access records contain (client, method, path_with_query, protocol, status).
    if isinstance(record.args, tuple) and len(record.args) == 5:
        client, method, path, protocol, status = record.args
        if isinstance(path, str) and path.partition("?")[0].rstrip("/") in ("/reports", "/reports/summary"):
            record.args = client, method, path.partition("?")[0], protocol, status
    return True


def run_fields(run, owner):
    return dict(run_id=run.id, participant_code=owner.participant_code,
                floor_map_id=owner.floor_map_id, floor_map_version=owner.floor_map_version,
                scenario_id=run.scenario_id, attempt=run.attempt, closed_by=run.closed_by,
                started_at=utc(run.started_at).isoformat(),
                ended_at=utc(run.ended_at).isoformat() if run.ended_at else None)


def summarize(rows, basis, meta, now):
    students, maps = set(), set()
    outcomes = Counter()
    totals = []
    items = defaultdict(list)
    for run, owner, ev in rows:
        if basis == "latest" and owner.participant_code in students:
            continue
        students.add(owner.participant_code)
        if owner.floor_map_id:
            maps.add(owner.floor_map_id)
        outcomes[ev.outcome] += 1
        if ev.outcome == "aborted":
            continue
        totals.append(ev.total_pct)
        for item in ev.items:
            items[item["id"]].append(item)

    stats = []
    for field in meta:
        values = items[field.id]
        counts = Counter(v["grade"] for v in values)
        ratios = [v["points"] / v["max"] for v in values
                  if v["grade"] != "na" and v["max"] > 0 and v["points"] <= v["max"]]
        stats.append(api.ReportSummaryItem(
            id=field.id, graded_n=len(values) - counts["na"], na_n=counts["na"],
            avg_ratio=fmean(ratios) if ratios else None, good_n=counts["good"],
            normal_n=counts["normal"], poor_n=counts["poor"]))
    missed = sorted((i for i in stats if i.poor_n),
                    key=lambda i: (i.poor_n / i.graded_n, i.poor_n), reverse=True)
    return api.ReportSummaryResponse(
        server_time=now, basis=basis, student_count=len(students), run_count=sum(outcomes.values()),
        floor_map_ids=sorted(maps), outcomes={k: outcomes[k] for k in api.ReportOutcomes.model_fields},
        total_pct=dict(avg=fmean(totals) if totals else None, min=min(totals, default=None),
                       max=max(totals, default=None)),
        items_meta=meta, items=stats, most_missed=[i.id for i in missed])


def detail(s, run, manager, meta):
    now = manager.clock.now()
    owner = s.get(TrainingSession, run.session_id)
    ev = s.get(EvaluationRow, run.id)
    text = s.get(ReportRow, run.id)
    targets = {}
    log = []
    for p in s.exec(buttons.recent().where(Press.run_id == run.id, Press.routed.is_(True))):
        targets[p.press_id] = p.target_id
        record = buttons.record(p, now, manager.settings.buttons_ack_timeout_s)
        latency = (p.ack_mono - p.received_mono) / 1_000_000 if p.ack_mono is not None else None
        log.append(api.ReportButtonLogItem(**record.model_dump(), latency_ms=latency))

    path, inputs, abort = [], [], None
    for e in s.exec(select(EventRow).where(EventRow.run_id == run.id).order_by(EventRow.seq)):
        if e.type == "SAMPLE":
            path.append((e.t, e.pos[0], e.pos[2], e.zone))
        elif e.type == "ABORT":
            try:
                abort = api.ReportAbort(by=e.data.get("by"), reason=e.data.get("reason"))
            except ValidationError:
                abort = None
        elif e.type in ACTIONS and e.data.get("source") == "staff":
            pid = e.data.get("press_id")
            if isinstance(pid, str) and pid.startswith("p_"):
                inputs.append(api.ReportStaffInput(t=e.t, type=e.type, press_id=pid,
                                                   target_id=targets.get(pid)))
    limit = manager.settings.reports_path_max_points
    if len(path) > limit:
        path = [path[round(i * (len(path) - 1) / (limit - 1))] for i in range(limit)]
    check = ev.server_check if ev else None
    if check and check["status"] == "pending":
        check = api.ServerCheck(status="pending", diff=[])
    return api.ReportDetailResponse(
        server_time=now.isoformat(), items_meta=meta, path=path, staff_inputs=inputs, button_log=log,
        run=api.ReportRun(**run_fields(run, owner), session_id=run.session_id, device_id=owner.device,
                          state=run.state, outcome=ev.outcome if ev else None, abort=abort),
        evaluation=ev.model_dump(exclude={"server_check"}) if ev else None, server_check=check,
        report_text=api.ReportDetailText(**text.text, model=text.model,
                                         fallback_used=text.fallback_used) if text else None)


def router(manager, auth, cfg, ApiError):
    routes = APIRouter(prefix="/reports", dependencies=auth)
    logging.getLogger("uvicorn.access").addFilter(redact_query)
    meta = [api.ReportItemMeta(id=i["id"], name=i["name"], weight=i["weight"], mvp=i["mvp"],
                               rule_ref=i["rule_ref"], guideline=i["text"]["guideline"])
            for i in cfg["items"]]

    def filtered(participant: str | None = None, floor_map_id: str | None = None,
                 since: str | None = Query(None, alias="from"), to: str | None = None):
        query = (select(Run, TrainingSession, EvaluationRow)
                 .join(TrainingSession, TrainingSession.id == Run.session_id)
                 .outerjoin(EvaluationRow, EvaluationRow.run_id == Run.id)
                 .where(Run.state != "cancelled")
                 .order_by(Run.started_at.desc(), literal_column("runs.rowid").desc()))
        if participant is not None:
            if not re.fullmatch(r"[0-9]{1,2}-(?:[0-9]{1,2}-(?:[0-9]{1,2})?)?", participant):
                raise ApiError(422, "invalid participant")
            parts = [int(x) for x in participant.split("-") if x]
            if any(not 1 <= n <= limit for n, limit in zip(parts, manager.limits)):
                raise ApiError(422, "participant out of range")
            code = "-".join(map(str, parts))
            col = TrainingSession.participant_code
            query = query.where(col == code if len(parts) == 3 else col.startswith(code + "-"))
        if floor_map_id is not None:
            query = query.where(TrainingSession.floor_map_id == floor_map_id)
        for value, lower in ((since, True), (to, False)):
            if value is not None:
                try:
                    stamp = utc(datetime.fromisoformat(value)).astimezone(timezone.utc)
                except (ValueError, OverflowError):
                    raise ApiError(422, "invalid ISO 8601 date") from None
                query = query.where(Run.started_at >= stamp if lower else Run.started_at <= stamp)
        return query

    @routes.get("")
    def listing(query=Depends(filtered)) -> api.ReportListResponse:
        count = (select(func.count()).select_from(EventRow).where(
            EventRow.run_id == Run.id, EventRow.type.in_(ACTIONS),
            EventRow.data["source"].as_string() == "staff").correlate(Run).scalar_subquery())
        with manager.lock, Session(manager.engine) as s:
            reports = [api.ReportListItem(
                **run_fields(run, owner), staff_input_count=n,
                outcome=ev.outcome if ev else None, total_pct=ev.total_pct if ev else None,
                grades={i["id"]: i["grade"] for i in ev.items} if ev else None,
                server_check_status=ev.server_check["status"] if ev and ev.server_check else None)
                for run, owner, ev, n in s.exec(query.add_columns(count))]
        return api.ReportListResponse(server_time=manager.clock.now().isoformat(), reports=reports)

    @routes.get("/summary")
    def summary(query=Depends(filtered), basis: Literal["latest", "all"] = "latest") -> api.ReportSummaryResponse:
        with manager.lock, Session(manager.engine) as s:
            rows = s.exec(query.where(EvaluationRow.run_id.is_not(None))).all()
        return summarize(rows, basis, meta, manager.clock.now().isoformat())

    @routes.get("/{run_id}")
    def report(run_id: str) -> api.ReportDetailResponse:
        with manager.lock, Session(manager.engine) as s:
            run = s.get(Run, run_id)
            if not run or run.state == "cancelled":
                raise ApiError(404, "run not found")
            return detail(s, run, manager, meta)

    return routes
