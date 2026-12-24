"""Phone wearable display and input settings (SPEC_MOBILE 5, 6, 9.2) validate against their schemas."""
from __future__ import annotations

import json
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator

ROOT = Path(__file__).resolve().parents[2]
SCHEMAS = ROOT / "contracts" / "schemas"
CONFIG = ROOT / "unity" / "Assets" / "FireDrill" / "Config"


def load(p: Path):
    return json.loads(p.read_text(encoding="utf-8"))


@pytest.mark.parametrize("name", ["mobile_lens", "mobile_input"])
def test_mobile_config_matches_schema(name):
    schema = load(SCHEMAS / f"{name}.schema.json")
    Draft202012Validator.check_schema(schema)
    errors = list(Draft202012Validator(schema).iter_errors(load(CONFIG / f"{name}.json")))
    assert not errors, "\n".join(f"{list(e.absolute_path)}: {e.message}" for e in errors)


def test_decided_input_values():
    # 11/24 decisions (SPEC_MOBILE 6): changing these needs a human decision. The hand handle check
    # (handle_check_radius_m, handle_hold_s) is gone in v2 (12/11: handles are IoT buttons, L4 5.5).
    cfg = load(CONFIG / "mobile_input.json")
    assert "handle_check_radius_m" not in cfg and "hand_interaction" not in cfg
    assert cfg["gaze_dwell_s"] == 1.5
