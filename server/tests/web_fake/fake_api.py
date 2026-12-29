"""Fake API for the staff and report pages (L6 section 8). Reads no .env and talks to no real server.

uv run --project server python -m uvicorn web_fake.fake_api:app --app-dir server/tests --port 8010
http://127.0.0.1:8010/staff?token=fake-token&scene=alerts      /staff/reports?token=fake-token&scene=class

A scene is a folder fixtures/<scene>/ with JSON files:
  maps.json, map_<floor_map_id>_<version>.json                      (I4)
  runs_active.json, devices.json, buttons.json                      (I11, staff_scenes.py moves the times)
  reports.json, report_<run_id>.json, summary_latest.json, summary_all.json   (I10)
A missing file is a 404, as on an older server.
"""
import json
import sys
from datetime import datetime, timezone
from pathlib import Path

from fastapi import FastAPI, Request
from fastapi.responses import FileResponse, JSONResponse, Response
from fastapi.staticfiles import StaticFiles

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1]))

from app.settings import Settings  # noqa: E402

FIXTURES = HERE / "fixtures"
STATIC = HERE.parents[1] / "app" / "static"
TOKEN = "fake-token"


def now():
    return datetime.now(timezone.utc)


def error(status, code, message):
    return JSONResponse({"error": {"code": code, "message": message}}, status)


def scene_of(request):
    name = request.query_params.get("scene") or request.cookies.get("scene") or "idle"
    return name if (FIXTURES / name).is_dir() else "idle"


def load(scene, name):
    path = FIXTURES / scene / f"{name}.json"
    if not path.is_file():
        return None
    data = json.loads(path.read_text(encoding="utf-8"))
    if "server_time" in data:
        data["server_time"] = now().isoformat()
    return data


def fixture(request, name):
    data = load(scene_of(request), name)
    if data is None and name.startswith("map_"):
        return error(404, "not_found", "맵, 버전 또는 사진을 찾을 수 없습니다.")
    return error(404, "missing", f"no {name} in this scene") if data is None else data


app = FastAPI()
app.mount("/static", StaticFiles(directory=STATIC / "public"))


@app.middleware("http")
async def token(request: Request, call_next):
    if not request.url.path.startswith("/static/"):
        given = request.headers.get("x-device-token") or request.query_params.get("token")
        page = request.url.path in ("/staff", "/staff/reports")
        if scene_of(request) == "bad_token" and not page or not page and given != TOKEN:
            return error(401, "bad_token", "missing or unknown X-Device-Token")
    return await call_next(request)


def page(request, name):
    response = FileResponse(STATIC / name, media_type="text/html; charset=utf-8")
    if "scene" in request.query_params:
        response.set_cookie("scene", scene_of(request))
    return response


@app.get("/staff")
def staff_page(request: Request):
    return page(request, "staff.html")


@app.get("/staff/reports")
def reports_page(request: Request):
    return page(request, "reports.html")


@app.get("/staff/ui-config")
def ui_config():
    cfg = Settings(_env_file=None)
    return {"schema_version": 1, "server_time": now().isoformat(), "web": cfg.web,
            "buttons": {"ack_timeout_s": cfg.buttons_ack_timeout_s}}


@app.get("/maps")
def maps(request: Request):
    return fixture(request, "maps")


@app.get("/maps/{fm}/versions/{version}")
def floor_map(request: Request, fm: str, version: str):
    return fixture(request, f"map_{fm}_{version}")


@app.get("/runs/{rid}/export")
def export(rid: str):
    return Response("run_id,seq\n", media_type="text/csv")


from . import report_scenes, staff_scenes  # noqa: E402

app.include_router(staff_scenes.router)
app.include_router(report_scenes.router)
