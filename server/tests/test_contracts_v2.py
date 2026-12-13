"""v2 stage 0 (docs/v2/INTERFACES.md v1.1): the new contract shapes accept the examples
in INTERFACES and reject what INTERFACES rules out. The v1 contracts keep passing in
test_contracts.py and test_server.py."""
from __future__ import annotations

import json
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator

ROOT = Path(__file__).resolve().parents[2]
SCHEMAS = ROOT / "contracts" / "schemas"


def validator(name: str) -> Draft202012Validator:
    schema = json.loads((SCHEMAS / f"{name}.schema.json").read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    return Draft202012Validator(schema)


def ok(v: Draft202012Validator, doc) -> None:
    errors = [f"{list(e.absolute_path)}: {e.message}" for e in v.iter_errors(doc)]
    assert not errors, "\n".join(errors)


def bad(v: Draft202012Validator, doc) -> None:
    assert any(True for _ in v.iter_errors(doc)), "expected a schema error"


# ---- I8 log_event: optional v2 fields in data --------------------------------

def event(type_: str, data: dict) -> dict:
    return {"run_id": "r1", "seq": 1, "t": 1.0, "type": type_, "zone": None, "pos": [0, 1.6, 0],
            "head_ratio": 1, "c_head": 0, "fed": 0, "zone_d": 0, "layer_y": 3, "data": data}


def test_log_v2_fields_accepted():
    v = validator("log_event")
    ok(v, event("RUN_START", {"scenario_id": "s_demo_fire", "attempt": 1, "floor_map_id": "fm_demo_3f",
                              "floor_map_version": 2, "checkable_edges": ["e_lab_corr"]}))
    ok(v, event("PICKUP", {"item": "extinguisher", "object": "o_ext_1", "essential": True, "source": "button",
                           "press_id": "p_1", "dist_m": 0.8, "held_s": 0.6, "server_time": "2026-12-13T10:00:00Z"}))
    ok(v, event("HANDLE_CHECK", {"edge": "e_lab_corr", "hot": False, "source": "staff", "press_id": "p_2",
                                 "dist_m": 1.2, "server_time": "2026-12-13T10:00:00Z"}))
    ok(v, event("USE", {"object": "o_faucet", "source": "local", "dist_m": 0.4}))
    ok(v, event("DOOR_OPEN", {"edge": "e_lab_corr", "hot": False, "checked_before": True, "source": "local",
                              "checkable": False}))
    for by, reason in [("trainee", "trainee_request"), ("staff", "staff_request"),
                       ("system", "network"), ("system", "tracking_lost")]:
        ok(v, event("ABORT", {"by": by, "reason": reason}))


def test_log_v1_events_still_pass():
    v = validator("log_event")
    ok(v, event("RUN_START", {"scenario_id": "s_demo_fire", "attempt": 1}))
    ok(v, event("DOOR_OPEN", {"edge": "e_lab_corr", "hot": False, "checked_before": False}))
    ok(v, event("ABORT", {"by": "staff"}))


@pytest.mark.parametrize("type_,data", [
    ("PICKUP", {"item": "towel", "object": "o_towel", "essential": True, "source": "button"}),  # no press_id
    ("PICKUP", {"item": "towel", "object": "o_towel", "essential": True, "source": "iot"}),
    ("USE", {"object": "o_faucet", "dist_m": -1}),
    ("DOOR_OPEN", {"edge": "e_x", "hot": False, "checked_before": True, "source": "button"}),
    ("RUN_START", {"scenario_id": "s", "attempt": 1, "floor_map_version": 0}),
    ("RUN_START", {"scenario_id": "s", "attempt": 1, "checkable_edges": ["o_door"]}),
    ("ABORT", {"by": "player"}),
    ("ABORT", {"by": "system", "reason": "timeout"}),
])
def test_log_v2_fields_rejected(type_, data):
    bad(validator("log_event"), event(type_, data))


# ---- I3, I4 map_bundle, map_issue ---------------------------------------------

import sys  # noqa: E402

from referencing import Registry, Resource  # noqa: E402

sys.path.insert(0, str(ROOT / "contracts" / "tools"))
import ref_floor_map  # noqa: E402

CONFIG = ROOT / "unity" / "Assets" / "FireDrill" / "Config"
EXAMPLES = ROOT / "contracts" / "examples"


def load(p: Path):
    return json.loads(p.read_text(encoding="utf-8"))


def linked_validator(name: str) -> Draft202012Validator:
    """Validator that resolves $ref to the other files in contracts/schemas."""
    registry = Registry().with_resources(
        (p.name, Resource.from_contents(load(p))) for p in SCHEMAS.glob("*.schema.json"))
    schema = load(SCHEMAS / f"{name}.schema.json")
    Draft202012Validator.check_schema(schema)
    return Draft202012Validator(schema, registry=registry)


def bundle() -> dict:
    scenario = load(CONFIG / "scenario.json")
    scenario.update(title="낮 화재 (실습실)", lighting={"mode": "night", "camera_brightness": 0.4})
    return {"schema_version": 1, "name": "본관 3층", "floor_map": load(EXAMPLES / "floor_map.demo_3f.json"),
            "scenarios": [scenario], "files": ["a.jpg", "b.png"],
            "editor_state": {"draft": {}, "anchor_corners": {"A": "c_1", "B": "c_7"}}}


def test_map_bundle_upload_and_download():
    v = linked_validator("map_bundle")
    up = bundle()
    ok(v, up)
    down = dict(up, zone_graph=ref_floor_map.to_zone_graph(up["floor_map"]),
                buttons=[{"button_id": "btn_ext1", "target_id": "o_ext_1", "label": "소화기1"},
                         {"button_id": "btn_door_lab", "target_id": "e_lab_corr", "label": "실습실 문"}])
    ok(v, down)


@pytest.mark.parametrize("change", [
    lambda b: b.update(scenarios=[]),
    lambda b: b.update(scenarios=b["scenarios"] * 2),            # X1: exactly one
    lambda b: b.update(files=["a.gif"]),
    lambda b: b["scenarios"][0].update(lighting={"mode": "dusk"}),
    lambda b: b.update(buttons=[{"button_id": "ext1", "target_id": "o_ext_1", "label": "x"}]),
    lambda b: b.update(buttons=[{"button_id": "btn_a", "target_id": "o_ext_1", "label": "x" * 21}]),
    lambda b: b["editor_state"].update(anchor_corners={"A": "c_1", "B": "z_2"}),
    lambda b: b["floor_map"]["anchors"].pop("B"),
])
def test_map_bundle_rejects(change):
    b = bundle()
    change(b)
    bad(linked_validator("map_bundle"), b)


def test_map_issue():
    v = validator("map_issue")
    ok(v, {"path": "$.floor_map.edges[3].to", "code": "edge_same_zone", "level": "error",
           "message_ko": "문 양쪽이 같은 구역입니다", "target": "e_lab_corr"})
    ok(v, {"path": "$.files[2]", "code": "file_unlisted", "level": "warn", "message_ko": "목록에 없는 파일", "target": None})
    bad(v, {"path": "$", "code": "no_such_code", "level": "error", "message_ko": "x", "target": None})
    bad(v, {"path": "$", "code": "no_exit", "level": "info", "message_ko": "x", "target": None})
    bad(v, {"path": "$", "code": "no_exit", "level": "error", "message_ko": "x"})  # target is always present


def test_map_issue_codes_listed_in_readme():
    readme = (ROOT / "contracts" / "README.md").read_text(encoding="utf-8")
    for code in validator("map_issue").schema["properties"]["code"]["enum"]:
        assert f"`{code}`" in readme, code


# ---- I5 button_press, button_heartbeat ----------------------------------------

def sub(name: str, ref: str) -> Draft202012Validator:
    """Validator for $defs/<ref> of a schema file."""
    schema = load(SCHEMAS / f"{name}.schema.json")
    return Draft202012Validator({**schema["$defs"][ref], "$defs": schema["$defs"]})


def test_button_press():
    v = validator("button_press")
    ok(v, {"schema_version": 1, "boot": 42, "seq": 7, "held_ms": 640, "age_ms": 35, "prev_rtt_ms": 48,
           "battery_pct": 83, "fw": "fdbtn-1.0.0+a1b2c3d"})                       # L3 5.1 example
    ok(v, {"schema_version": 1, "boot": 1, "seq": 1, "held_ms": 0, "battery_pct": None, "fw": "x"})
    bad(v, {"schema_version": 1, "boot": 0, "seq": 1, "held_ms": 0, "battery_pct": 1, "fw": "x"})
    bad(v, {"schema_version": 1, "boot_id": "a", "seq": 1, "held_ms": 0, "battery_pct": 1, "fw": "x"})
    bad(v, {"schema_version": 1, "boot": 1, "seq": 1, "held_ms": 0, "battery_pct": 1, "fw": "x", "press_id": "p_1"})
    r = sub("button_press", "response")
    ok(r, {"schema_version": 1, "accepted": True, "routed": True, "press_id": "p_1"})
    for reason in ["unpaired", "no_active_run", "debounced", "device_offline", "too_old", "ambiguous"]:
        ok(r, {"schema_version": 1, "accepted": True, "routed": False, "press_id": "p_2", "reason": reason})
    bad(r, {"schema_version": 1, "accepted": True, "routed": False, "press_id": "p_2"})
    bad(r, {"schema_version": 1, "accepted": True, "routed": True, "press_id": "p_2", "reason": "too_old"})


def test_button_heartbeat():
    v = validator("button_heartbeat")
    ok(v, {"schema_version": 1, "boot": 42, "uptime_s": 3600, "battery_pct": 83, "rssi": -58,
           "fw": "fdbtn-1.0.0+a1b2c3d"})                                            # L3 5.2 example
    bad(v, {"schema_version": 1, "boot": 42, "uptime_s": 3600, "battery_mv": 3900, "rssi": -58, "fw": "x"})
    r = sub("button_heartbeat", "response")
    ok(r, {"schema_version": 1, "ok": True, "heartbeat_s": 30, "stay_awake": False})
    bad(r, {"schema_version": 1, "ok": True, "heartbeat_s": 30})


# ---- I10 report_list, report_detail, report_summary -------------------------

def report_item(**kw) -> dict:
    item = {"run_id": "r1", "participant_code": "2-3-7", "floor_map_id": "fm_demo_3f", "floor_map_version": 2,
            "scenario_id": "s_demo_fire", "attempt": 1, "started_at": "2026-12-13T10:00:00Z",
            "ended_at": "2026-12-13T10:04:00Z", "outcome": "escaped", "total_pct": 82,
            "grades": {"door_check": "good", "extinguish": "na"}, "staff_input_count": 1,
            "server_check_status": "match", "closed_by": None}
    item.update(kw)
    return item


def test_report_list():
    v = linked_validator("report_list")
    ok(v, {"schema_version": 1, "server_time": "2026-12-13T10:05:00Z", "reports": [
        report_item(),
        report_item(run_id="r2", floor_map_id=None, floor_map_version=None, ended_at=None, outcome=None,
                    total_pct=None, grades=None, server_check_status=None, closed_by="stale"),
        report_item(run_id="r3", server_check_status="pending")]})
    bad(v, {"schema_version": 1, "server_time": "x", "reports": [report_item(closed_by="cancelled")]})
    bad(v, {"schema_version": 1, "server_time": "x", "reports": [report_item(extra=1)]})
    item = report_item()
    item.pop("closed_by")
    bad(v, {"schema_version": 1, "server_time": "x", "reports": [item]})


def detail() -> dict:
    evaluation = {"schema_version": 1, "run_id": "r1", "outcome": "escaped", "total_pct": 82, "elapsed_s": 200.0,
                  "items": [{"id": "door_check", "grade": "good", "points": 10, "max": 10,
                             "evidence": {"checked": 1, "opened": 1, "hot_opened": 0}, "rule_ref": "FIRE-04"}],
                  "timeline": [{"t": 1.0, "c_head": 0.0, "zone": "z_lab_302"}], "weak_zones": []}
    return {
        "schema_version": 1, "server_time": "2026-12-13T10:05:00Z",
        "run": report_item(session_id="s1", device_id="phone-02", state="closed", closed_by="staff",
                           abort={"by": "staff", "reason": "staff_request"}),
        "evaluation": evaluation,
        "items_meta": [{"id": "door_check", "name": "문 손잡이 확인", "rule_ref": "FIRE-04",
                        "text": {"good": "g", "improve": "i", "guideline": "l"}}],
        "report_text": {"summary": "요약", "items": [{"id": "door_check", "good": "g", "improve": "", "guideline": "l"}],
                        "fallback_used": False},
        "path": [[1.0, 6.0, 13.0, "z_lab_302"], [2.0, 6.1, 13.2, None]],
        "staff_inputs": [{"t": 30.5, "type": "PICKUP", "target": "o_ext_1", "press_id": "p_1"}],
        "button_log": [
            {"press_id": "p_1", "source": "staff", "button_id": None, "target_id": "o_ext_1",
             "received_at": "2026-12-13T10:01:00Z", "routed": True, "reason": None,
             "ack": {"at": "2026-12-13T10:01:00.2Z", "result": "applied", "reason": None, "t": 30.5},
             "state": "applied", "latency_ms": 180},
            {"press_id": "p_2", "source": "button", "button_id": "btn_door_lab", "target_id": "e_lab_corr",
             "received_at": "2026-12-13T10:02:00Z", "routed": False, "reason": "debounced", "ack": None,
             "state": "none", "latency_ms": None}],
        "server_check": {"status": "mismatch", "diff": [{"item": "total_pct", "phone": 82, "server": 76}],
                         "missing_seq": [], "checked_last_seq": 412, "ref_eval": "0123456789ab", "meta_mismatch": []},
    }


def test_report_detail():
    v = linked_validator("report_detail")
    ok(v, detail())
    d = detail()
    d.update(evaluation=None, report_text=None, server_check=None)
    d["run"]["abort"] = None
    ok(v, d)
    d = detail()
    d["run"]["abort"] = {"by": "staff", "reason": None}      # v1 ABORT has no reason
    ok(v, d)


@pytest.mark.parametrize("change", [
    lambda d: d["run"].pop("session_id"),
    lambda d: d["run"].update(state="cancelled"),
    lambda d: d["run"].update(unknown=1),
    lambda d: d["button_log"][0].update(state="lost"),
    lambda d: d["button_log"][0]["ack"].update(result="ok"),
    lambda d: d["server_check"].update(status="unknown"),
    lambda d: d["path"].append([1.0, 2.0, "z_a"]),
    lambda d: d["evaluation"].pop("outcome"),
])
def test_report_detail_rejects(change):
    d = detail()
    change(d)
    bad(linked_validator("report_detail"), d)


def test_report_summary():
    v = validator("report_summary")
    s = {"schema_version": 1, "server_time": "2026-12-13T10:05:00Z", "basis": "latest",
         "runs": 28, "participants": 28,
         "outcomes": {"escaped": 20, "rescued": 3, "failed": 2, "timeout": 1, "aborted": 2},
         "total_pct": {"mean": 71.4, "min": 12, "max": 100},
         "items": [{"id": "door_check", "mean_ratio": 0.55, "graded_n": 26, "na_n": 2, "good": 10, "normal": 4, "poor": 12}],
         "most_missed": ["door_check", "nose_mouth", "alert"]}                     # L2 4.6 example
    ok(v, s)
    ok(v, dict(s, runs=0, participants=0, total_pct={"mean": None, "min": None, "max": None}, items=[], most_missed=[]))
    bad(v, dict(s, basis="first"))
    bad(v, dict(s, outcomes={"escaped": 1}))


# ---- schemas.py models (I5, I6, I11, I12, errors) -----------------------------

import pydantic  # noqa: E402

from app import schemas as api  # noqa: E402


def test_session_v1_and_v2():
    ta = pydantic.TypeAdapter(api.CreateSessionBody)
    v1 = ta.validate_python({"schema_version": 1, "building_id": "demo_3f", "participant_code": "M01", "device_id": "pc-01"})
    assert isinstance(v1, api.CreateSessionRequest)
    v2 = ta.validate_python({"schema_version": 2, "floor_map_id": "fm_demo_3f", "floor_map_version": 3,
                             "participant_code": " 2 - 03 - 7 ", "device_id": "phone-02"})
    assert isinstance(v2, api.CreateSessionRequestV2)
    for code in ["2-3", "2-3-7-1", "a-b-c", "123-1-1"]:
        with pytest.raises(pydantic.ValidationError):
            api.CreateSessionRequestV2(schema_version=2, floor_map_id="fm_a", floor_map_version=1,
                                       participant_code=code, device_id="d")
    api.CreateSessionResponse(session_id="00000000-0000-0000-0000-000000000001")
    api.CreateSessionResponse(session_id="00000000-0000-0000-0000-000000000001", participant_code="2-3-7")
    with pytest.raises(pydantic.ValidationError):
        api.CreateSessionResponse(session_id="00000000-0000-0000-0000-000000000001", participant_code="2-03-7 ")


def test_button_models_match_schemas():
    press = {"schema_version": 1, "boot": 42, "seq": 7, "held_ms": 640, "age_ms": 35, "prev_rtt_ms": 48,
             "battery_pct": 83, "fw": "fdbtn-1.0.0+a1b2c3d"}
    api.ButtonPressRequest.model_validate(press)
    ok(validator("button_press"), press)
    api.ButtonPressResponse(accepted=True, routed=True, press_id="p_1")
    api.ButtonPressResponse(accepted=True, routed=False, press_id="p_1", reason="ambiguous")
    with pytest.raises(pydantic.ValidationError):
        api.ButtonPressResponse(accepted=True, routed=False, press_id="p_1")
    hb = {"schema_version": 1, "boot": 42, "uptime_s": 3600, "battery_pct": None, "rssi": None, "fw": "x"}
    api.ButtonHeartbeatRequest.model_validate(hb)
    ok(validator("button_heartbeat"), hb)
    api.ButtonHeartbeatResponse(ok=True, heartbeat_s=30, stay_awake=True)


def test_ws_object_used_and_ack():
    api.WsObjectUsed.model_validate({"type": "object_used", "run_id": "r1", "press_id": "p_1", "target_id": "o_ext_1",
                                     "source": "button", "held_s": 0.6, "server_time": "2026-12-13T10:00:00Z"})
    api.WsObjectUsed.model_validate({"type": "object_used", "run_id": "r1", "press_id": "p_2", "target_id": "e_lab_corr",
                                     "source": "staff", "held_s": None, "server_time": "2026-12-13T10:00:00Z"})
    api.WsObjectUsedAck.model_validate({"type": "object_used_ack", "press_id": "p_1", "result": "applied", "t": 12.3})
    api.WsObjectUsedAck.model_validate({"type": "object_used_ack", "press_id": "p_1", "result": "ignored",
                                        "reason": "not_training", "t": None})
    api.WsObjectUsedAck.model_validate({"type": "object_used_ack", "press_id": "p_1", "result": "rejected",
                                        "reason": "no_towel", "t": 40.0})
    for bad_ack in [{"result": "applied", "reason": "no_towel"}, {"result": "ignored", "reason": "no_towel"},
                    {"result": "rejected", "reason": "paused_x"}, {"result": "done"}]:
        with pytest.raises(pydantic.ValidationError):
            api.WsObjectUsedAck.model_validate({"type": "object_used_ack", "press_id": "p_1", "t": 1.0, **bad_ack})


def test_ws_v1_messages_unchanged():
    assert api.WsAbort(by="staff").model_dump(exclude_none=True) == {"type": "abort", "by": "staff"}
    api.WsAbort(by="system", reason="network")
    api.WsStatus.model_validate({"type": "status", "run_id": None, "state": "Boot", "t": 0, "zone": None, "fed": 0, "stage": 0})
    api.WsStatus.model_validate({"type": "status", "run_id": "r1", "state": "Fire", "t": 3, "zone": None, "fed": 0,
                                 "stage": 0, "phase": "tracking_hold"})
    with pytest.raises(pydantic.ValidationError):
        api.WsStatus.model_validate({"type": "status", "run_id": None, "state": "Boot", "t": 0, "zone": None,
                                     "fed": 0, "stage": 0, "phase": "walking"})


def test_error_and_staff_models():
    for code in ["map_busy", "map_invalid", "too_large", "unknown_button", "unknown_target",
                 "run_not_cancellable", "run_not_active"]:
        api.ErrorResponse(error=api.ErrorBody(code=code, message="x"))
    api.MapBusyResponse.model_validate({"error": {"code": "map_busy", "message": "m"}, "busy": {
        "run_id": "r1", "device_id": "phone-02", "participant_code": "2-3-15", "started_at": "2026-12-13T10:00:00Z"}})
    issue = {"path": "$.files[2]", "code": "file_unlisted", "level": "warn", "message_ko": "x", "target": None}
    api.MapInvalidResponse.model_validate({"error": {"code": "map_invalid", "message": "m"}, "issues": [issue]})
    ok(validator("map_issue"), issue)
    api.MapValidateResponse(ok=True, issues=[])
    api.StaffPressRequest(floor_map_id="fm_demo_3f", target_id="o_ext_1")
    api.StaffPressResponse(server_time="t", routed=False, press_id="p_1", reason="no_active_run")
    api.ButtonPairRequest(target_id="e_lab_corr", label="실습실 문")
    with pytest.raises(pydantic.ValidationError):
        api.ButtonPairRequest(target_id="z_lab", label="x")
    api.CloseRunResponse(ok=True, run_id="r1", closed_by="staff")
    api.CancelRunRequest(reason="student_changed")
