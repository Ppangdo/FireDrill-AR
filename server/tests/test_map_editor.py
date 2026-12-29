import json
import shutil
import subprocess
from pathlib import Path

import pytest
from fastapi.testclient import TestClient
from jsonschema import validate

from app.factory import create_app
from app.schemas import MapValidateResponse
from app.settings import REPO_DIR
from editor_fixture import PUBLIC, fixture, template_doors
from fixtures import settings, upload
from app.mapdraft.to_building import reopen, to_building

JS = Path(__file__).with_name("js")


@pytest.fixture
def node():
    path = shutil.which("node")
    if not path:
        pytest.skip("Node.js가 설치되어 있지 않습니다")
    probe = subprocess.run([path, "--version"], capture_output=True)
    if probe.returncode:
        pytest.skip("Node.js 실행 불가 " + probe.stderr.decode(errors="replace"))
    return path


def test_javascript(node):
    subprocess.run([node, "--test", *map(str, JS.glob("*.test.mjs"))], check=True)


def test_offline_kit_matches_contracts():
    assert json.loads((PUBLIC / "fake.json").read_bytes()) == fixture()
    assert (PUBLIC / "template_doors.js").read_text(encoding="utf8") == template_doors()


def test_issue_fixture():
    name = "maps_validate.sample.json"
    sample = REPO_DIR / "contracts/examples" / name
    static = REPO_DIR / "server/app/static/public/map_editor" / name
    assert MapValidateResponse.model_validate_json(sample.read_bytes()).model_dump() == json.loads(static.read_bytes())


def test_editor(tmp_path):
    with TestClient(create_app(settings(tmp_path))) as c:
        assert c.get("/maps/editor").status_code == 401
        page = c.get("/maps/editor?token=token")
        assert page.status_code == 200 and "text/html" in page.headers["content-type"]
        assert "/static/map_editor/" in page.text
        for file in ("plan.js", "template_doors.js", "fake.json", "maps_validate.sample.json", "model.js", "geom.js", "api.js", "api_fake.js", "editor.js", "editor.css"):
            assert c.get("/static/map_editor/" + file).status_code == 200


def test_reference_upload(tmp_path):
    path = REPO_DIR / "contracts/examples/floor_map_draft.min.edited.json"
    drawn = to_building(json.loads(path.read_text(encoding="utf8")))
    with TestClient(create_app(settings(tmp_path)), headers={"X-Device-Token": "token"}) as c:
        kit = c.get("/maps/authoring-kit").json()
        editor = kit["settings"]["editor"]
        schema = REPO_DIR / "contracts/schemas/floor_map.schema.json"
        kinds = json.loads(schema.read_text(encoding="utf8"))["$defs"]["object"]["properties"]["kind"]["enum"]
        assert set(editor["object_default_y_m"]) == set(editor["object_movable"]) == set(kinds)
        assert c.post("/maps/validate", json=drawn).json()["ok"]
        drawn["files"] = ["a.jpg"]
        drawn["floor_map"]["anchors"]["A"]["photo"] = "a.jpg"
        failed = upload(c, drawn)
        assert failed.status_code == 422 and failed.json()["issues"][0]["code"] == "file_missing"
        for version in (1, 2):
            response = upload(c, drawn, [("a.jpg", b"image")])
            assert response.status_code == 200
            assert response.json()["version"] == version
        saved = c.get("/maps/fm_school_3f/versions/latest").json()
        assert saved["floor_map"]["version"] == 2
        assert c.get("/maps/fm_school_3f/versions/2/files/a.jpg").content == b"image"
        saved.pop("zone_graph")
        saved.pop("buttons")
        assert to_building(reopen(saved)) == saved


def test_draw_upload_reopen(node, tmp_path):
    with TestClient(create_app(settings(tmp_path)), headers={"X-Device-Token": "token"}) as c:
        kit = c.get("/maps/authoring-kit").json()

        def model(bundle=None):
            data = json.dumps(dict(kit=kit, bundle=bundle)).encode()
            return json.loads(subprocess.check_output([node, str(JS / "bridge.mjs")], input=data))

        drawn = model()
        schema = REPO_DIR / "contracts/schemas/floor_map_draft.schema.json"
        validate(drawn["editor_state"]["draft"], json.loads(schema.read_text(encoding="utf8")))
        result = c.post("/maps/validate", json=drawn).json()
        assert result["ok"], result
        response = upload(c, drawn)
        assert response.status_code == 200, response.text
        saved = c.get("/maps/fm_school_1f/versions/latest").json()
        for key in ("buttons", "zone_graph"):
            saved.pop(key)
        assert model(saved) == saved
        drawn["floor_map"]["created_at"] = saved["floor_map"]["created_at"]
        assert saved == drawn
