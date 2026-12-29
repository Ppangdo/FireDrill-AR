"""Phone diagnostic log contract (SPEC_MOBILE 8) and the walk accuracy summary (4.6, PLAN M2)."""
from __future__ import annotations

import csv
import json
import sys
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator

ROOT = Path(__file__).resolve().parents[2]
SCHEMA = ROOT / "contracts" / "schemas" / "diag_event.schema.json"
EXAMPLE = ROOT / "contracts" / "examples" / "diag.walk_check.jsonl"

sys.path.insert(0, str(ROOT / "scripts"))
import walk_accuracy_summary as was  # noqa: E402


@pytest.fixture(scope="module")
def validator():
    schema = json.loads(SCHEMA.read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    return Draft202012Validator(schema)


def errors(validator, line):
    return [f"{list(e.absolute_path)}: {e.message}" for e in validator.iter_errors(line)]


def test_example_log_matches_schema(validator):
    lines = was.load_diag(EXAMPLE)
    for line in lines:
        assert not errors(validator, line), (line["seq"], errors(validator, line))
    assert [line["seq"] for line in lines] == list(range(1, len(lines) + 1))


def test_phone_app_lines(validator):
    base = {"schema_version": 1, "session": "s", "seq": 1, "t_s": 1.0}
    phase = {"from": "align", "to": "student"}
    net = {"ws": False, "server": "offline", "error": "ws closed"}
    assert not errors(validator, base | {"type": "phase", "data": phase})
    assert not errors(validator, base | {"type": "net", "data": net})
    assert errors(validator, base | {"type": "phase", "data": phase | {"student": "2-3-7"}})  # D6
    assert errors(validator, base | {"type": "phase", "data": {"from": "align", "to": "nowhere"}})


def test_line_types_after_hand_removal(validator):
    base = {"schema_version": 1, "session": "s", "seq": 1, "t_s": 1.0}
    # v2 L4: camera hand tracking is gone, so are its diag lines.
    assert errors(validator, {**base, "type": "hand", "data": {}})
    assert errors(validator, {**base, "type": "hand_action", "data": {"kind": "grab", "target": "o_towel_1", "hold_s": 0}})
    track = {**base, "type": "track", "data": {"tracking": True, "reason": "tracking", "aligned": True, "regain_jump_m": 0.12}}
    assert not errors(validator, track)
    assert not errors(validator, {**track, "data": {**track["data"], "regain_jump_m": None}})
    fit = {**base, "type": "lens_fit", "data": {"start_mm": 63.0, "end_mm": 61.5, "took_s": 7.2}}
    assert not errors(validator, fit)
    assert errors(validator, {**fit, "data": {"start_mm": 63.0}}), "end and time are required"
    assert not errors(validator, {**base, "type": "wear", "data": {"step": "lens_fit"}})
    stop = {**base, "type": "abort", "data": {"source": "key", "result": "stop", "step": "done", "flow": "Fire"}}
    assert not errors(validator, stop)
    assert errors(validator, {**stop, "data": {**stop["data"], "result": "maybe"}})
    assert errors(validator, {**base, "type": "mark", "data": {"index": 1}}), "a mark carries the pose"
    assert errors(validator, {**base, "type": "unknown", "data": {}})


def test_walk_summary_and_marks():
    lines = was.load_diag(EXAMPLE)
    s = was.walk_summary(lines)
    assert s["walk_check"] is True
    assert s["walked_m"] == 24.7
    assert s["sample_gap_s"] == 0.5
    assert (s["alignments"], s["confirms"], s["jumps"], s["tracking_losses"]) == (1, 1, 1, 1)
    assert (s["fps_mean"], s["fps_min"], s["max_frame_ms"]) == (30.4, 28.9, 72.3), "the first sample has no fps"
    assert (s["fps_samples"], s["hitch_samples"]) == (9, 4), "samples with a frame over 50 ms"
    text = was.report(s, [], None)
    assert "화면 평균 30.4 fps" in text and "표본 4/9" in text and "통과 (기준 평균 ≥ 29.5 fps)" in text
    found = was.marks(lines)
    assert [m["mark"] for m in found] == [1, 2, 3]
    assert [m["since_confirm_m"] for m in found] == [0.0, 11.6, 23.3]
    assert was.mark_warnings(found) == []


def write_tape(path: Path, rows):
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream)
        writer.writerow(["mark", "target", "error_cm", "method", "note"])
        writer.writerows(rows)


def test_accuracy_nine_values(tmp_path):
    found = was.marks(was.load_diag(EXAMPLE))
    tape = tmp_path / "tape.csv"
    values = {1: [8, 12, 10], 2: [25, 31, 22], 3: [35, 28, 40]}
    write_tape(tape, [(m, t, v, "tape", "") for m, vs in values.items() for t, v in zip(["D1-L", "D2-H", "D3-R"], vs)])
    r = was.accuracy(found, was.load_tape(tape))
    assert r["overall"] == {"n": 9, "mean_cm": 23.4, "max_cm": 40.0}
    assert r["per_mark"][2] == {"n": 3, "mean_cm": 26.0, "max_cm": 31.0}
    assert r["after_alignment"]["mean_cm"] == 10.0
    assert r["after_walking"]["mean_cm"] == 30.2
    assert r["passed"] is True
    assert r["warnings"] == []

    write_tape(tape, [(m, "D1-L", v + 10, "tape", "") for m, vs in values.items() for v in vs])
    assert was.accuracy(found, was.load_tape(tape))["passed"] is False, "mean 33.4 cm"


def test_accuracy_flags_missing_values_and_realignment(tmp_path):
    found = was.marks(was.load_diag(EXAMPLE))
    found[2]["alignment"] = 2
    tape = tmp_path / "tape.csv"
    write_tape(tape, [(1, "D1-L", 5, "tape", ""), (2, "D1-L", 9, "tape", ""), (2, "D2-H", "", "tape", ""), (4, "D9", 3, "", "")])
    r = was.accuracy(found, was.load_tape(tape))
    assert r["overall"]["n"] == 3, "empty template rows are skipped"
    assert r["passed"] is False, "fewer than 9 values never pass"
    text = " ".join(r["warnings"])
    assert "다시 정렬" in text
    assert "[4]" in text
    assert "9개" in text


def test_template_and_cli(tmp_path, capsys):
    template = tmp_path / "t.csv"
    assert was.main([str(EXAMPLE), "--template", str(template)]) == 0
    rows = list(csv.DictReader(template.open(encoding="utf-8")))
    assert [int(r["mark"]) for r in rows] == [1, 1, 1, 2, 2, 2, 3, 3, 3]
    for i, r in enumerate(rows):
        r["target"], r["error_cm"] = f"T{i % 3}", "12.5"
    with template.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=was.TAPE_FIELDS)
        writer.writeheader()
        writer.writerows(rows)
    assert was.main([str(EXAMPLE), "--tape", str(template)]) == 0
    out = capsys.readouterr().out
    assert "평균 12.5 cm" in out and "통과" in out
    assert was.main([str(EXAMPLE), "--tape", str(template), "--limit-cm", "10"]) == 1
