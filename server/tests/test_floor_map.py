"""floor_map contract (SPEC_MOBILE 4.3): schema, reference checks, conversion to zone_graph.

The example map is the PC demo building written as an instructor would register it, so its
conversion must reproduce Config/zone_graph.json exactly (the C# converter has the same test)."""
from __future__ import annotations

import copy
import json
import math
import sys
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator

ROOT = Path(__file__).resolve().parents[2]
SCHEMAS = ROOT / "contracts" / "schemas"
CONFIG = ROOT / "unity" / "Assets" / "FireDrill" / "Config"
EXAMPLE = ROOT / "contracts" / "examples" / "floor_map.demo_3f.json"
# A floor as the phone registers it: rooms one wall thickness apart, door centres inside the walls (Unity
# FloorMapScenarioTests and the mobile PlayMode test train on it).
SAMPLE = ROOT / "contracts" / "examples" / "floor_map.sample_floor.json"

sys.path.insert(0, str(ROOT / "contracts" / "tools"))
import ref_floor_map as rfm  # noqa: E402


def load(p: Path):
    return json.loads(p.read_text(encoding="utf-8"))


def schema(name: str) -> Draft202012Validator:
    s = load(SCHEMAS / f"{name}.schema.json")
    Draft202012Validator.check_schema(s)
    return Draft202012Validator(s)


def errors(v: Draft202012Validator, doc) -> list[str]:
    return [f"{list(e.absolute_path)}: {e.message}" for e in v.iter_errors(doc)]


@pytest.fixture()
def fm():
    return load(EXAMPLE)


@pytest.fixture(scope="module")
def scenario():
    return load(CONFIG / "scenario.json")


def paths(issues) -> list[str]:
    return [p for p, _, _, _ in issues]


def test_example_matches_schema(fm):
    assert not errors(schema("floor_map"), fm)


def test_example_has_no_reference_issues(fm, scenario):
    assert rfm.check(fm) == []
    assert rfm.check_scenario(fm, scenario) == []


def test_conversion_reproduces_demo_zone_graph(fm):
    zg = rfm.to_zone_graph(fm)
    assert not errors(schema("zone_graph"), zg)
    expected = load(CONFIG / "zone_graph.json")

    def same(a, b, where):
        if isinstance(a, (int, float)) and isinstance(b, (int, float)) and not isinstance(a, bool):
            assert math.isclose(a, b, abs_tol=1e-6), f"{where}: {a} != {b}"
        elif isinstance(a, dict):
            assert set(a) == set(b), f"{where}: keys {sorted(a)} != {sorted(b)}"
            for k in a:
                same(a[k], b[k], f"{where}.{k}")
        elif isinstance(a, list):
            assert len(a) == len(b), f"{where}: length {len(a)} != {len(b)}"
            for i, (x, y) in enumerate(zip(a, b)):
                same(x, y, f"{where}[{i}]")
        else:
            assert a == b, f"{where}: {a!r} != {b!r}"

    same(zg, expected, "$")


def test_sample_floor_is_valid_and_converts():
    fm = load(SAMPLE)
    assert not errors(schema("floor_map"), fm)
    assert rfm.check(fm) == []
    zg = rfm.to_zone_graph(fm)
    assert not errors(schema("zone_graph"), zg)
    # The door centre is the jamb midpoint, inside the 0.2 m wall: off both room outlines.
    door = next(e for e in zg["edges"] if e["id"] == "e_door_1")
    assert door["center"] == [2.1, 2.45] and door["wall_axis"] == "z" and math.isclose(door["width"], 0.9)
    assert rfm.zone_at(fm, 2.1, 2.45) is None
    assert rfm.anchor_clearance(fm, 1.0) == []  # every doorway can serve as the independent check after A/B


def test_door_needs_handle_top_and_state(fm):
    v = schema("floor_map")
    door = fm["edges"][0]
    for key in ("handle", "top_y", "door_open"):
        broken = copy.deepcopy(fm)
        del broken["edges"][0][key]
        assert errors(v, broken), f"door without {key} must fail"
    broken = copy.deepcopy(fm)
    broken["edges"][0]["handle"] = None
    assert errors(v, broken), "door handle must not be null"
    assert door["type"] == "door"
    opening = next(e for e in fm["edges"] if e["type"] == "opening")
    assert opening["handle"] is None and opening["top_y"] is None


def test_unknown_fields_and_ids_fail_schema(fm):
    v = schema("floor_map")
    broken = copy.deepcopy(fm)
    broken["objects"][0]["colour"] = "red"
    assert errors(v, broken)
    broken = copy.deepcopy(fm)
    broken["npcs"][0]["id"] = "minji"
    assert errors(v, broken)


@pytest.mark.parametrize("mutate, path", [
    (lambda m: m["edges"][0].__setitem__("from", "z_nope"), "$.edges[0].from"),
    (lambda m: m["edges"][0].__setitem__("side_from_handle", "z_lab_302"), "$.edges[0].side_from_handle"),
    (lambda m: m["edges"][0].__setitem__("top_y", -0.1), "$.edges[0].top_y"),
    (lambda m: m["objects"][2].__setitem__("zone", "z_nope"), "$.objects[2].zone"),
    (lambda m: m["npcs"][1].__setitem__("zone", "z_nope"), "$.npcs[1].zone"),
    (lambda m: m["fire"].__setitem__("origin_zone", "z_nope"), "$.fire.origin_zone"),
    (lambda m: m["checks"][0].__setitem__("target", "e_nope"), "$.checks[0].target"),
    (lambda m: m["zones"][1].__setitem__("polygon", list(reversed(m["zones"][1]["polygon"]))), "$.zones[1].polygon"),
    (lambda m: m["zones"][2].__setitem__("id", "z_corr_s"), "$.zones[2].id"),
    (lambda m: m["anchors"]["B"].__setitem__("pos", [0, 0, 19]), "$.anchors.B.pos"),
])
def test_broken_reference_reports_field_path(fm, mutate, path):
    mutate(fm)
    assert path in paths(rfm.check(fm))
    with pytest.raises(ValueError, match=path.replace("[", r"\[").replace("]", r"\]").replace("$", r"\$")):
        rfm.to_zone_graph(fm)


def test_scenario_needs_everything_it_references(fm, scenario):
    fm["objects"] = [o for o in fm["objects"] if o["id"] != "o_document"]
    fm["edges"] = [e for e in fm["edges"] if e["id"] != "e_303_door"]
    fm["npcs"] = [n for n in fm["npcs"] if n["id"] != "npc_junho"]
    got = paths(rfm.check_scenario(fm, scenario))
    assert "scenario.tutorial.errand_object" in got
    assert "scenario.initial_doors.e_303_door" in got
    assert "scenario.door_events[0].edge" in got
    assert "$.npcs" in got


def test_scenario_the_engine_would_refuse(fm, scenario):
    """Same rules as TrainingLifecycle.Check on the phone: caught when the map is saved, not in front of a student."""
    opening = next(e["id"] for e in fm["edges"] if e["type"] == "opening")
    scenario["door_events"][0]["edge"] = opening
    scenario["initial_doors"][opening] = "closed"
    scenario["npcs"][0]["spawn"] = [500, 0, 500]
    scenario["blocked_edges"] = [opening]  # an opening can be blocked
    got = [i[:2] for i in rfm.check_scenario(fm, scenario)]
    assert sorted(got) == sorted([("scenario.door_events[0].edge", "schema_invalid"),
                                  (f"scenario.initial_doors.{opening}", "schema_invalid"),
                                  ("scenario.npcs[0].spawn", "spawn_outside")])


def test_scenario_fire_zone_must_match(fm, scenario):
    fm["fire"]["origin_zone"] = "z_room_301"
    assert "$.fire.origin_zone" in paths(rfm.check_scenario(fm, scenario))


def test_anchor_clearance_lists_doors_next_to_anchors(fm):
    near = paths(rfm.anchor_clearance(fm, 1.0))
    assert "$.edges[6].jamb_left" in near  # e_stair_b, 0.4 m from A
    assert not any(p.startswith("$.edges[0]") for p in near)  # e_301_door stays independent


def test_i3_boundaries(fm, scenario):
    def codes(**kw):
        return {code for _, code, level, _ in rfm.check(fm, **kw) if level == "error"}

    assert "baseline_short" not in codes(min_baseline_m=20)
    assert "baseline_short" in codes(min_baseline_m=20.01)
    assert not rfm.anchor_clearance(fm, 0.4)
    assert rfm.anchor_clearance(fm, 0.401)
    edge = fm["edges"][0]
    edge["jamb_left"][0] = edge["jamb_right"][0] = 2.25
    assert "edge_far_from_zones" not in codes(edge_zone_snap_m=0.25)
    assert "edge_far_from_zones" in codes(edge_zone_snap_m=0.249)
    edge["handle"] = None
    fm["zones"][1]["type"] = "unknown"
    assert {"door_handle_missing", "zone_type_unknown"} <= codes()
    fm["zones"][1]["polygon"] = [[0, 7.5], [2, 7.5], [2, 16], [0, 16]]
    assert "zone_overlap" not in codes(zone_overlap_m2=1)
    assert "zone_overlap" in codes(zone_overlap_m2=0.999)
    sc = copy.deepcopy(scenario)
    sc["player_spawn"]["pos"] = [0, 10, 0]
    # on the zone border counts as inside (the changed zone 1 above leaves an NPC outside, that is another issue)
    assert "scenario.player_spawn.pos" not in paths(rfm.check_scenario(fm, sc))


def test_concave_overlap():
    a = [[0, 0], [3, 0], [3, 1], [1, 1], [1, 3], [0, 3]]
    assert rfm._overlap(a, [[1, 1], [2, 1], [2, 2], [1, 2]]) == 0
    assert rfm._overlap(a, [[0, 0], [3, 0], [0, 3]]) == pytest.approx(4)
