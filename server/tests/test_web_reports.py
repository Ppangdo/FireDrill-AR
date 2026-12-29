"""Schema and navigation checks against the offline L6 report scenes."""
import json
from functools import cache

import pytest
from fastapi.testclient import TestClient

from app import schemas
from test_contracts_v2 import linked_validator
from web_fake.fake_api import FIXTURES, TOKEN, app

SCENES = ("class", "report_edge", "two_versions")
validator = cache(linked_validator)


@pytest.fixture
def client():
    with TestClient(app, headers={"X-Device-Token": TOKEN}) as c:
        yield c


def inside(point, polygon):
    x, z = point
    crossings = 0
    for (a, b), (c, d) in zip(polygon, polygon[1:] + polygon[:1]):
        if (b > z) != (d > z) and x < a + (z - b) * (c - a) / (d - b):
            crossings += 1
    return crossings % 2


@pytest.mark.parametrize("scene", SCENES)
def test_scene(client, scene):
    page = client.get("/staff/reports", params={"scene": scene})
    assert page.status_code == 200 and "reports.js" in page.text
    maps = client.get("/maps").json()
    schemas.MapListResponse.model_validate(maps)
    listing = client.get("/reports").json()
    validator("report_list").validate(listing)
    schemas.ReportListResponse.model_validate(listing)
    assert listing["reports"]
    for r in listing["reports"]:
        data = client.get("/reports/" + r["run_id"]).json()
        validator("report_detail").validate(data)
        schemas.ReportDetailResponse.model_validate(data)
        for field, value in data["run"].items():
            if field in r:
                assert r[field] == value
        ev = data["evaluation"]
        if ev:
            validator("evaluation_result").validate(ev)
            assert ev["total_pct"] == r["total_pct"]
            assert r["grades"] == {i["id"]: i["grade"] for i in ev["items"]}
        version = r["floor_map_version"]
        response = client.get(f"/maps/{r['floor_map_id']}/versions/{version}")
        if r["run_id"] == "missing_map":
            assert response.status_code == 404
            continue
        bundle = response.json()
        validator("map_bundle").validate(bundle)
        fm = bundle["floor_map"]
        assert fm["version"] == version and fm["floor_map_id"] == r["floor_map_id"]
        zones = {z["id"]: z["polygon"] for z in fm["zones"]}
        for _, x, z, zone in data["path"]:
            assert inside((x, z), zones[zone]), (r["run_id"], x, z, zone)
    for basis in ("latest", "all"):
        data = client.get("/reports/summary", params={"basis": basis}).json()
        validator("report_summary").validate(data)
        schemas.ReportSummaryResponse.model_validate(data)
        expected = json.loads((FIXTURES / scene / f"summary_{basis}.json").read_text(encoding="utf8"))
        assert data == {**expected, "server_time": data["server_time"]}


def test_filter(client):
    client.get("/staff/reports?scene=class")
    rows = client.get("/reports?participant=2-1-").json()["reports"]
    assert len(rows) == 5 and all(r["participant_code"].startswith("2-1-") for r in rows)
    assert len(client.get("/reports?participant=2-1-2").json()["reports"]) == 3
    assert client.get("/reports?participant=2-1").status_code == 422
    assert client.get("/reports?participant=2-10-").json()["reports"][0]["participant_code"] == "2-10-1"
    assert client.get("/reports", params={"from": rows[0]["started_at"], "to": rows[0]["started_at"]}).json()["reports"] == rows[:1]
    for basis, count in (("latest", 3), ("all", 5)):
        data = client.get("/reports/summary?participant=2-1-&basis=" + basis).json()
        assert data["run_count"] == count and data["student_count"] == 3
        assert len(data["floor_map_ids"]) == 2
    assert client.get("/reports/summary?floor_map_id=fm_school_3f").json()["run_count"] == 1
    assert client.get("/reports/not_here").status_code == 404


def test_edges(client):
    client.get("/staff/reports?scene=report_edge")
    rows = client.get("/reports").json()["reports"]
    assert {r["server_check_status"] for r in rows} == {None, "match", "pending", "mismatch", "missing_events", "error"}
    assert {r["closed_by"] for r in rows} == {None, "staff", "stale", "replaced"}
    late = client.get("/reports/late").json()
    assert len(late["staff_inputs"]) == 2 and late["evaluation"]
    assert {"ignored", "rejected"} <= {p["state"] for p in late["button_log"]}
    path = client.get("/reports/gap").json()["path"]
    gap = client.get("/staff/ui-config").json()["web"]["path_gap_s"]
    assert any(b[0] - a[0] > gap for a, b in zip(path, path[1:]))
    assert client.get("/reports/abort").json()["run"]["outcome"] == "aborted"
    assert client.get("/reports/active").json()["run"]["ended_at"] is None


def test_versions(client):
    client.get("/staff/reports?scene=two_versions")
    zones = [client.get(f"/maps/fm_demo_3f/versions/{v}").json()["floor_map"]["zones"] for v in (1, 2)]
    assert [z["polygon"] for z in zones[0]] != [z["polygon"] for z in zones[1]]


@pytest.mark.parametrize("file", ["reports.html", "reports.js", "reports_logic.js", "mapview.js",
                                  "reports.css", "common.js", "common.css", "labels_ko.js"])
def test_public(file):
    with TestClient(app) as c:
        response = c.get("/staff/reports" if file == "reports.html" else "/static/" + file)
        assert response.status_code == 200
        for forbidden in ("http://", "https://", "innerHTML"):
            assert forbidden not in response.text
        assert c.get("/reports?scene=class").status_code == 401


def test_errors_and_literal_code(client):
    client.get("/staff/reports?scene=class")
    assert any(r["participant_code"] == "<b>x</b>" for r in client.get("/reports").json()["reports"])
    for url in ("/reports?participant=2-1", "/reports?to=bad", "/reports/summary?basis=bad"):
        response = client.get(url)
        assert response.status_code == 422
        schemas.ErrorResponse.model_validate(response.json())
    assert client.get("/reports/other").json()["run"]["participant_code"] == "<b>x</b>"


def test_summary_excludes_aborted_points(client):
    client.get("/staff/reports?scene=report_edge")
    summary = client.get("/reports/summary?participant=2-3-8").json()
    assert summary["outcomes"]["aborted"] == 1
    assert summary["total_pct"] == {"avg": None, "min": None, "max": None}
    assert not any(i["graded_n"] for i in summary["items"])
