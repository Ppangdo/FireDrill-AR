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
