"""v2 stage 0 (docs/v2/INTERFACES.md v1.2): the new contract shapes accept the examples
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
    bad(r, {"schema_version": 1, "accepted": False, "routed": False, "press_id": "p_2", "reason": "too_old"})  # v1.2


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


def press(**kw) -> dict:
    """I11 press record (INTERFACES v1.2)."""
    p = {"press_id": "p_1", "source": "staff", "button_id": None, "target_id": "o_ext_1",
         "received_at": "2026-12-13T10:01:00Z", "routed": True, "reason": None,
         "ack": {"result": "applied", "reason": None, "t": 30.5},
         "ack_received_at": "2026-12-13T10:01:00.2Z", "state": "applied"}
    p.update(kw)
    return p


ITEM_META = {"id": "door_check", "name": "문 손잡이 확인", "weight": 10, "mvp": True, "rule_ref": "FIRE-04",
             "guideline": "문을 열기 전 손등으로 손잡이를 만져 봅니다."}


def detail() -> dict:
    evaluation = {"schema_version": 1, "run_id": "r1", "outcome": "escaped", "total_pct": 82, "elapsed_s": 200.0,
                  "items": [{"id": "door_check", "grade": "good", "points": 10, "max": 10,
                             "evidence": {"checked": 1, "opened": 1, "hot_opened": 0}, "rule_ref": "FIRE-04"}],
                  "timeline": [{"t": 1.0, "c_head": 0.0, "zone": "z_lab_302"}], "weak_zones": []}
    return {
        "schema_version": 1, "server_time": "2026-12-13T10:05:00Z",
        "run": {"run_id": "r1", "session_id": "s1", "participant_code": "2-3-7", "device_id": "phone-02",
                "floor_map_id": "fm_demo_3f", "floor_map_version": 2, "scenario_id": "s_demo_fire", "attempt": 1,
                "started_at": "2026-12-13T10:00:00Z", "ended_at": "2026-12-13T10:04:00Z", "state": "closed",
                "outcome": "aborted", "abort": {"by": "staff", "reason": "staff_request"}, "closed_by": "staff"},
        "evaluation": evaluation,
        "items_meta": [dict(ITEM_META)],
        "report_text": {"summary": "요약", "items": [{"id": "door_check", "good": "g", "improve": "", "guideline": "l"}],
                        "model": "fake", "fallback_used": False},
        "path": [[1.0, 6.0, 13.0, "z_lab_302"], [2.0, 6.1, 13.2, None]],
        "staff_inputs": [{"t": 30.5, "type": "TOWEL_EQUIP", "target_id": "o_towel", "press_id": "p_1"}],
        "button_log": [
            dict(press(), latency_ms=180),
            dict(press(press_id="p_2", source="button", button_id="btn_door_lab", target_id="e_lab_corr",
                       routed=False, reason="debounced", ack=None, ack_received_at=None, state="none"), latency_ms=None),
            dict(press(press_id="p_3", source="button", button_id="btn_spare", target_id=None, routed=False,
                       reason="unpaired", ack=None, ack_received_at=None, state="none"), latency_ms=None)],
        "server_check": {"status": "mismatch", "diff": [{"item": "total_pct", "phone": 82, "server": 76},
                                                        {"item": "door_check", "phone": "good", "server": "poor"}]},
    }


def test_report_detail():
    v = linked_validator("report_detail")
    ok(v, detail())
    d = detail()
    d.update(evaluation=None, report_text=None, server_check=None)
    d["run"].update(abort=None, outcome=None, ended_at=None, state="active", closed_by=None)
    ok(v, d)
    d = detail()
    d["run"]["abort"] = {"by": "staff", "reason": None}      # v1 ABORT has no reason
    d["server_check"] = {"status": "pending", "diff": []}
    ok(v, d)


@pytest.mark.parametrize("change", [
    lambda d: d["run"].pop("session_id"),
    lambda d: d["run"].update(state="cancelled"),
    lambda d: d["run"].update(total_pct=82),                        # not a run field in v1.2
    lambda d: d["items_meta"][0].pop("guideline"),
    lambda d: d["report_text"].pop("model"),
    lambda d: d["staff_inputs"][0].update(target="o_towel"),        # v1.2: target_id
    lambda d: d["button_log"][0].update(state="lost"),
    lambda d: d["button_log"][0].pop("ack_received_at"),
    lambda d: d["button_log"][0]["ack"].update(at="2026-12-13T10:01:00Z"),  # v1.2: ack_received_at, not ack.at
    lambda d: d["button_log"][0].pop("latency_ms"),
    lambda d: d["server_check"].update(status="unknown"),
    lambda d: d["server_check"]["diff"].append({"path": "items[3].grade", "phone": "good", "server": "poor"}),
    lambda d: d["path"].append([1.0, 2.0, "z_a"]),
    lambda d: d["evaluation"].pop("outcome"),
])
def test_report_detail_rejects(change):
    d = detail()
    change(d)
    bad(linked_validator("report_detail"), d)


def summary() -> dict:
    return {"schema_version": 1, "server_time": "2026-12-13T10:05:00Z", "basis": "latest",
            "student_count": 28, "run_count": 28, "floor_map_ids": ["fm_3f"],
            "outcomes": {"escaped": 20, "rescued": 1, "failed": 3, "timeout": 2, "aborted": 2},
            "total_pct": {"avg": 68.4, "min": 20, "max": 100},
            "items_meta": [dict(ITEM_META)],
            "items": [{"id": "door_check", "graded_n": 24, "na_n": 2, "avg_ratio": 0.42,
                       "good_n": 8, "normal_n": 4, "poor_n": 12}],
            "most_missed": ["door_check", "nose_mouth"]}                         # INTERFACES v1.2 I10 example


def test_report_summary():
    v = linked_validator("report_summary")
    ok(v, summary())
    ok(v, dict(summary(), student_count=0, run_count=0, floor_map_ids=[],
               total_pct={"avg": None, "min": None, "max": None}, items=[], most_missed=[]))
    bad(v, dict(summary(), basis="first"))
    bad(v, dict(summary(), outcomes={"escaped": 1}))
    s = summary()
    s.pop("student_count")
    bad(v, dict(s, participants=28))                                            # v1.2 names, not L2's old ones
    s = summary()
    s["items"][0]["good"] = s["items"][0].pop("good_n")
    bad(v, s)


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


SMOKE_MODELS = {"smoke_prepare": api.WsSmokePrepare, "smoke_stop": api.WsSmokeStop, "smoke_ready": api.WsSmokeReady,
                "smoke_state": api.WsSmokeState, "fire_input": api.WsFireInput}


def test_ws_smoke_examples():
    """I15: the example messages use every message type and cover the whole demo floor."""
    messages = json.loads((ROOT / "contracts/examples/smoke_messages.json").read_text(encoding="utf-8"))
    graph = json.loads((ROOT / "unity/Assets/FireDrill/Config/zone_graph.json").read_text(encoding="utf-8"))
    assert {m["type"] for m in messages} == set(SMOKE_MODELS)
    for m in messages:
        assert SMOKE_MODELS[m["type"]].model_validate(m).model_dump() == m
        if m["type"] == "smoke_state":
            assert set(m["zones"]) == {z["id"] for z in graph["zones"]}
        if m["type"] == "fire_input":
            assert set(m["doors"]) == {e["id"] for e in graph["edges"] if e["type"] == "door"}


@pytest.mark.parametrize("kind, bad", [
    ("smoke_ready", {"ready": True, "reason": "busy"}),
    ("smoke_ready", {"ready": False, "reason": None}),
    ("smoke_ready", {"ready": False, "reason": "tired"}),
    ("smoke_state", {"zones": {}}),
    ("smoke_state", {"zones": {"corridor": {"d": 0, "layer_y": 2.6, "temp_c": 20}}}),
    ("smoke_state", {"zones": {"z_a": {"d": 1.2, "layer_y": 2.6, "temp_c": 20}}}),
    ("smoke_state", {"zones": {"z_a": {"d": 0.2, "layer_y": 2.6}}}),
    ("smoke_state", {"zones": {"z_a": {"d": 0.2, "layer_y": 2.6, "temp_c": float("nan")}}}),
    ("smoke_state", {"fire_t": None}),
    ("fire_input", {"fire_t": None, "running": True}),
    ("fire_input", {"fire_t": -1}),
    ("fire_input", {"doors": {"z_a": True}}),
])
def test_ws_smoke_rejects(kind, bad):
    base = {"smoke_ready": {"run_id": "r1", "ready": True, "reason": None},
            "smoke_state": {"run_id": "r1", "fire_t": 1.0, "zones": {"z_a": {"d": 0, "layer_y": 2.6, "temp_c": 20}}},
            "fire_input": {"run_id": "r1", "fire_t": 1.0, "running": True, "doors": {"e_a": False}, "extinguished": False}}[kind]
    SMOKE_MODELS[kind].model_validate(base)
    with pytest.raises(pydantic.ValidationError):
        SMOKE_MODELS[kind].model_validate({**base, **bad})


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


# ---- I11 staff screens (INTERFACES v1.2) --------------------------------------

def test_press_record_is_the_same_shape_in_python_and_json_schema():
    for doc in [press(), press(source="button", button_id="btn_spare", target_id=None, routed=False,
                               reason="unpaired", ack=None, ack_received_at=None, state="none")]:
        api.PressRecord.model_validate(doc)
        ok(sub("report_detail", "press"), doc)
    with pytest.raises(pydantic.ValidationError):
        api.PressRecord.model_validate(press(state="lost"))


def test_staff_runs_active():
    run = {"run_id": "r1", "session_id": "s1", "participant_code": "2-3-15", "device_id": "phone-01",
           "device_connected": True, "phase": "training", "floor_map_version": 4, "scenario_id": "s_day",
           "attempt": 1, "started_at": "t", "last_activity_age_s": 1.5}
    api.StaffActiveRunsResponse.model_validate({"server_time": "t", "maps": [
        {"floor_map_id": "fm_3f", "name": "본관 3층", "latest_version": 4, "active_run": run, "presses": [press()]},
        {"floor_map_id": "fm_4f", "name": "본관 4층", "latest_version": 1, "active_run": None,
         "presses": [press(routed=False, reason="no_active_run", ack=None, ack_received_at=None, state="none")]}]})
    with pytest.raises(pydantic.ValidationError):  # presses belong to the map
        api.ActiveRun.model_validate(dict(run, presses=[]))


def test_staff_buttons_and_ui_config():
    api.StaffButtonsResponse.model_validate({"server_time": "t", "buttons": [
        {"button_id": "btn_ext1", "last_seen_at": "t", "boot": 12, "uptime_s": 3600, "battery_pct": 87, "rssi": -55,
         "fw": "1.0.2", "last_press": press(), "pairs": [
             {"floor_map_id": "fm_3f", "target_id": "o_ext_1", "label": "소화기1", "in_latest_version": True}]},
        {"button_id": "btn_new", "last_seen_at": None, "boot": None, "uptime_s": None, "battery_pct": None,
         "rssi": None, "fw": None, "last_press": None, "pairs": []}]})
    api.StaffUiConfigResponse.model_validate({"server_time": "t", "web": {"staff_poll_s": 1},
                                              "buttons": {"ack_timeout_s": 2.0}})


def test_press_response_accepted_is_always_true():
    with pytest.raises(pydantic.ValidationError):
        api.ButtonPressResponse(accepted=False, routed=False, press_id="p_1", reason="too_old")


def test_press_response_without_none_matches_schema():
    v = sub("button_press", "response")
    ok(v, api.ButtonPressResponse(routed=True, press_id="p_1").model_dump(exclude_none=True))
    ok(v, api.ButtonPressResponse(routed=False, press_id="p_1", reason="unpaired").model_dump(exclude_none=True))
    bad(v, api.ButtonPressResponse(routed=True, press_id="p_1").model_dump())  # "reason": null is not in the contract


@pytest.mark.parametrize("routed, reason", [(True, "too_old"), (False, None)])
def test_staff_press_reason_iff_not_routed(routed, reason):
    with pytest.raises(pydantic.ValidationError):
        api.StaffPressResponse(server_time="t", routed=routed, press_id="p_1", reason=reason)


def test_participant_range_lives_in_mobile_runtime():
    """INTERFACES v1.2 #19: one place for phone and server (values: decision X5)."""
    mobile = load(CONFIG / "mobile_runtime.json")
    assert mobile["participant"] == {"max_grade": 3, "max_class": 20, "max_number": 60}


# ---- I10: the Python models and the JSON Schemas are the same shape -----------

def _list_doc() -> dict:
    return {"schema_version": 1, "server_time": "t", "reports": [
        report_item(),
        report_item(run_id="r2", floor_map_id=None, floor_map_version=None, ended_at=None, outcome=None,
                    total_pct=None, grades=None, server_check_status=None, closed_by="stale")]}


@pytest.mark.parametrize("name, model, doc", [
    ("report_list", "ReportListResponse", _list_doc()),
    ("report_detail", "ReportDetailResponse", detail()),
    ("report_detail", "ReportDetailResponse", dict(detail(), evaluation=None, report_text=None, server_check=None)),
    ("report_summary", "ReportSummaryResponse", summary()),
])
def test_report_examples_pass_schema_and_model(name, model, doc):
    ok(linked_validator(name), doc)
    getattr(api, model).model_validate(doc)


@pytest.mark.parametrize("change", [
    lambda d: d["run"].pop("session_id"),
    lambda d: d["run"].update(state="cancelled"),
    lambda d: d["run"].update(total_pct=82),
    lambda d: d["items_meta"][0].pop("guideline"),
    lambda d: d["report_text"].pop("model"),
    lambda d: d["staff_inputs"][0].update(target="o_towel"),
    lambda d: d["button_log"][0].update(state="lost"),
    lambda d: d["button_log"][0].pop("ack_received_at"),
    lambda d: d["button_log"][0].pop("latency_ms"),
    lambda d: d["server_check"].update(status="unknown"),
    lambda d: d["path"].append([1.0, 2.0, "z_a"]),
])
def test_report_detail_model_rejects_what_the_schema_rejects(change):
    d = detail()
    change(d)
    bad(linked_validator("report_detail"), d)
    with pytest.raises(pydantic.ValidationError):
        api.ReportDetailResponse.model_validate(d)


def test_report_button_log_reuses_press_record():
    assert issubclass(api.ReportButtonLogItem, api.PressRecord)


# ---- I3 authoring-kit, I4/I11 map buttons, I11 device kind --------------------

def test_authoring_kit_response():
    doc = {"server_time": "t", "scenario_template": {},
           "settings": {"scan": {}, "editor": {}, "alignment": {"min_baseline_m": 2.0}, "maps": {"max_file_bytes": 1}}}
    api.MapAuthoringKitResponse.model_validate(doc)
    with pytest.raises(pydantic.ValidationError):
        api.MapAuthoringKitResponse.model_validate(dict(doc, settings={"maps": {}}))


def test_map_buttons_response():
    pair = {"button_id": "btn_ext1", "target_id": "o_ext_1", "label": "소화기1", "updated_at": "t"}
    api.MapButtonsResponse.model_validate({"server_time": "t", "buttons": [pair]})
    with pytest.raises(pydantic.ValidationError):
        api.MapButtonsResponse.model_validate({"server_time": "t", "buttons": [dict(pair, button_id="ext1")]})


def test_staff_devices_kind():
    item = {"device_id": "phone-01", "kind": "phone", "connected": False, "status": None, "status_age_s": None}
    api.StaffDevicesResponse.model_validate({"server_time": "t", "devices": [item, dict(item, kind="web")]})
    with pytest.raises(pydantic.ValidationError):
        api.StaffDevicesResponse.model_validate({"server_time": "t", "devices": [dict(item, kind="tablet")]})


# ---- I12 / D6 student number: one regex in schemas.py and in JSON Schema ------

def test_participant_code_regex_is_the_same_in_python_and_json_schema():
    defs = load(SCHEMAS / "participant_code.schema.json")["$defs"]
    assert defs["input"]["pattern"] == api.PARTICIPANT_CODE_INPUT
    assert defs["stored"]["pattern"] == api.PARTICIPANT_CODE


@pytest.mark.parametrize("code, valid", [("2-3-7", True), (" 02 - 3 - 07 ", True), ("2-3", False),
                                         ("2-3-777", False), ("a-3-7", False), ("", False)])
def test_participant_code_input_schema(code, valid):
    (ok if valid else bad)(validator("participant_code"), code)
