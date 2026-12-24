"""I2 draft contract and hand-built examples (L1 5.2)."""
import json
import sys
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator

CONTRACTS = Path(__file__).resolve().parents[2] / "contracts"
sys.path.insert(0, str(CONTRACTS / "tools"))
from ref_floor_map import polygon_area  # noqa: E402


def example(name="min"):
    path = CONTRACTS / "examples" / f"floor_map_draft.{name}.json"
    return json.loads(path.read_text(encoding="utf-8"))


@pytest.fixture(scope="module")
def validator():
    path = CONTRACTS / "schemas" / "floor_map_draft.schema.json"
    schema = json.loads(path.read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    return Draft202012Validator(schema)


def test_blank(validator):
    draft = example("blank")
    validator.validate(draft)
    assert draft["source"] == {"scanner": "manual", "file": "", "scanned_at": ""}
    for key in ("zones", "edges", "walls", "corners", "notes", "hints"):
        assert draft[key] == []


def test_unedited_scan(validator):
    draft = example()
    draft["zones"][0].update(type="unknown", name="")
    draft["edges"][0].update(to=None, confidence="low")
    draft["notes"][0].update(code="door_one_side", target="e_scan_1")
    draft["corners"] = [{"id": "c_1", "pos": [0, 0, 0]}]
    draft["edges"][1].update(handle=[9, 1, 2], side_from_handle="z_scan_2")
    validator.validate(draft)


@pytest.mark.parametrize("key", ["scanner", "file", "scanned_at"])
def test_source_required(validator, key):
    draft = example("blank")
    del draft["source"][key]
    assert not validator.is_valid(draft)


@pytest.mark.parametrize("path,value", [
    ("schema_version", 2),
    ("frame", "building"),
    ("anchors", {}),
    ("source.scanner", ""),
    ("source.extra", True),
    ("fire", {"origin_zone": "z_scan_1"}),
    ("objects", [{}]),
    ("npcs", [{}]),
    ("checks", [{}]),
    ("zones.0.id", "z_room"),
    ("zones.0.polygon", [[0, 0], [1, 1]]),
    ("zones.0.ceiling_h", 0),
    ("zones.0.extra", 1),
    ("edges.0.id", "e_scan_x"),
    ("edges.0.from", "w_1"),
    ("edges.0.to", "z_scan_1!"),
    ("edges.0.type", "stair"),
    ("edges.0.confidence", "normal"),
    ("edges.0.handle", [6, 1]),
    ("edges.0.side_from_handle", "e_scan_1"),
    ("edges.0.top_y", None),
    ("edges.0.scan_ref", []),
    ("walls.0.id", "w_a"),
    ("walls.0.zones", ["c_1"]),
    ("corners.0.id", "c_-1"),
    ("corners.0.pos", [0, 0]),
    ("corners.0.walls", ["w_1"]),
    ("hints.0.kind", "window"),
    ("notes.0.target", "o_1"),
])
def test_invalid_draft(validator, path, value):
    draft = example()
    *parents, key = path.split(".")
    node = draft
    for part in parents:
        node = node[int(part)] if isinstance(node, list) else node[part]
    node[key] = value
    assert not validator.is_valid(draft)


def on_boundary(point, zone):
    x, y, z = point
    if y != zone["floor_y"]:
        return False
    poly = zone["polygon"]
    for (a, b), (c, d) in zip(poly, poly[1:] + poly[:1]):
        if (x - a) * (d - b) != (z - b) * (c - a):
            continue
        if min(a, c) <= x <= max(a, c) and min(b, d) <= z <= max(b, d):
            return True
    return False


def test_min_geometry(validator):
    draft = example()
    validator.validate(draft)
    zones = {zone["id"]: zone for zone in draft["zones"]}
    walls = {wall["id"]: wall for wall in draft["walls"]}
    ids = [item["id"] for key in ("zones", "edges", "walls", "corners") for item in draft[key]]
    assert len(ids) == len(set(ids))
    assert draft["corners"] and draft["notes"] and draft["hints"]
    assert [zone["type"] for zone in zones.values()] == ["room", "corridor", "stair"]
    for zone in zones.values():
        assert polygon_area(zone["polygon"]) > 0

    assert [edge["type"] for edge in draft["edges"]] == ["door", "opening"]
    for edge, start, end in zip(draft["edges"], zones, list(zones)[1:]):
        assert (edge["from"], edge["to"]) == (start, end)
        assert edge["jamb_left"] != edge["jamb_right"]
        for zone_id in (start, end):
            for key in ("jamb_left", "jamb_right"):
                assert on_boundary(edge[key], zones[zone_id])

    for wall in walls.values():
        assert wall["a"] != wall["b"]
        for zone_id in wall["zones"]:
            assert on_boundary(wall["a"], zones[zone_id])
            assert on_boundary(wall["b"], zones[zone_id])
    for corner in draft["corners"]:
        for wall_id in corner["walls"]:
            wall = walls[wall_id]
            assert corner["zone"] in wall["zones"]
            assert corner["pos"] in (wall["a"], wall["b"])
    for note in draft["notes"]:
        assert note["target"] is None or note["target"] in ids
