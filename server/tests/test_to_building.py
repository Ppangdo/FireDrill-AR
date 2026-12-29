import json

import pytest
from jsonschema import validate

from app import refs
from app.mapdraft.check import check
from app.mapdraft.to_building import Frame, make_bundle, ref, reopen, to_building
from app.settings import CONFIG_DIR, REPO_DIR
from fixtures import bundle

CONTRACTS = REPO_DIR / "contracts"


def sample(kind):
    path = CONTRACTS / "examples" / f"floor_map_draft.min.{kind}.json"
    return json.loads(path.read_text(encoding="utf8"))


def test_frame():
    a, b = [3, 2, -4], [-1, 2, -1]
    frame = Frame(a, b)
    assert frame.forward(a) == [0, 0, 0]
    assert frame.forward(b) == [0, 0, 5]
    for p in ([1, 3, 5], [-2, 6]):
        assert frame.inverse(frame.forward(p)) == pytest.approx(p)
    assert frame.inverse([0.00001, 0]) != frame.inverse([0, 0])


def test_sample():
    result = to_building(sample("edited"))
    assert result == sample("bundle")
    assert to_building(reopen(result)) == result
    schemas = CONTRACTS / "schemas"
    refs.bundle_validator(schemas).validate(result)
    validate(result["editor_state"]["draft"],
             json.loads((schemas / "floor_map_draft.schema.json").read_text(encoding="utf8")))
    assert not check(result)
    fm = result["floor_map"]
    assert all(ref.polygon_area(z["polygon"]) > 0 for z in fm["zones"])
    assert fm["anchors"]["B"]["pos"] == [0, 0, fm["anchors"]["baseline_m"]]


def test_assemble():
    work = sample("edited")
    fm, state = work["floor_map"], work["editor_state"]
    guides = {k: {field: fm["anchors"][k][field] for field in ("note", "photo")} for k in "AB"}
    result = make_bundle(state["draft"], state["anchor_corners"], work["name"], fm["floor_map_id"],
                         fm["created_at"], guides, work["scenarios"][0], fm["objects"], fm["npcs"], fm["fire"])
    assert result == sample("bundle")
    assert work == sample("edited")


def test_bad_shape_is_reported():
    data = sample("bundle")
    data["floor_map"]["edges"][0]["handle"] = None
    assert any(i["code"] == "schema_invalid" and i["target"] == "e_scan_1" for i in check(data))


def test_demo():
    original = bundle()
    result = to_building(reopen(original))
    assert result == original
    graph = json.loads((CONFIG_DIR / "zone_graph.json").read_text(encoding="utf8"))
    assert ref.to_zone_graph(result["floor_map"]) == graph
