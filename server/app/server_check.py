"""I9 verification. Phone evaluations remain authoritative."""
import logging
from hashlib import sha256
from uuid import uuid4

from sqlmodel import Session, select

from . import refs, schemas as api
from .db import EvaluationRow, EventRow, FloorMapVersion, Run, TrainingSession

log = logging.getLogger("firedrill")


def differences(phone, result):
    grades = {item["id"]: item["grade"] for item in phone.items}
    actual = result["grades"]
    pairs = [("outcome", phone.outcome, result["outcome"]),
             ("total_pct", phone.total_pct, result["total_pct"])]
    pairs.extend((k, grades.get(k), actual.get(k)) for k in dict.fromkeys([*grades, *actual]))
    return [api.ServerCheckDiff(item=k, phone=a, server=b) for k, a, b in pairs if a != b]


class ServerChecks:
    def __init__(self, manager, cfg):
        self.manager = manager
        self.cfg = cfg
        directory = manager.settings.contracts_tools_dir
        _, self.ref = refs.load_tools(directory)
        self.digest = sha256((directory / "ref_eval.py").read_bytes()).hexdigest()[:12]

    def schedule(self, row, tasks):
        # Filling an interior gap does not change max(seq). Persist a unique
        # generation in the same transaction as each change to the inputs.
        row.server_check = dict(status="pending", diff=[], generation=uuid4().hex)
        tasks.add_task(self.run, row.run_id, row.server_check)

    def pending(self):
        with self.manager.lock, Session(self.manager.engine) as s:
            return s.exec(select(EvaluationRow.run_id, EvaluationRow.server_check).where(
                EvaluationRow.server_check["status"].as_string() == "pending")).all()

    def resume(self, jobs):
        for rid, ticket in jobs:
            self.run(rid, ticket)

    def run(self, rid, ticket):
        try:
            result = self.evaluate(rid, ticket)
        except Exception:
            log.warning("server check failed run_id=%s", rid)
            result = api.ServerCheck(status="error", diff=[], message="evaluation failed")
        if result is None:
            return
        with self.manager.write() as s:
            row = s.get(EvaluationRow, rid)
            if row.server_check == ticket:
                row.server_check = result.model_dump()

    def evaluate(self, rid, ticket):
        with self.manager.lock, Session(self.manager.engine) as s:
            phone = s.get(EvaluationRow, rid)
            if phone.server_check != ticket:
                return None
            run = s.get(Run, rid)
            owner = s.get(TrainingSession, run.session_id)
            version = None
            if owner.floor_map_id:
                version = s.get(FloorMapVersion, (owner.floor_map_id, owner.floor_map_version))
            events = [e.model_dump() for e in s.exec(
                select(EventRow).where(EventRow.run_id == rid).order_by(EventRow.seq))]

        meta = dict(floor_map_id=owner.floor_map_id, floor_map_version=owner.floor_map_version,
                    scenario_id=run.scenario_id)
        conflicts = sorted({k for e in events if e["type"] == "RUN_START"
                            for k, v in meta.items() if k in e["data"] and e["data"][k] != v})
        last = 0
        missing = []
        limit = self.manager.settings.reports_missing_seq_limit
        for event in events:
            # A single corrupt seq must not allocate billions of integers.
            stop = min(event["seq"], last + 1 + limit - len(missing))
            missing.extend(range(last + 1, stop))
            last = event["seq"]
        if not missing and not any(e["type"] == "RUN_END" for e in events):
            missing.append(last + 1)
        info = dict(checked_last_seq=last, missing_seq=missing, ref_eval=self.digest, meta_mismatch=conflicts)
        if missing:
            if last - len(events) > limit:
                info["missing_seq_truncated"] = True
            return api.ServerCheck(status="missing_events", diff=[], **info)

        if owner.floor_map_id:
            graph = self.ref.ZoneGraph(version.zone_graph)
            scenario = next(sc for sc in version.bundle["scenarios"] if sc["id"] == run.scenario_id)
            cfg = self.cfg
        else:
            graph, scenario, cfg = self.ref.default_inputs()
        diff = differences(phone, self.ref.evaluate(events, graph, scenario, cfg))
        return api.ServerCheck(status="mismatch" if diff else "match", diff=diff, **info)
