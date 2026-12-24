"""L1 integration points. Install a synchronous app.state.convert_scan(bytes) hook."""
import json

from fastapi import HTTPException, Request
from fastapi.responses import FileResponse
from starlette.concurrency import run_in_threadpool
from starlette.datastructures import UploadFile

from . import schemas as api
from .db import utcnow
from .settings import SERVER_DIR
from .uploads import multipart


def register(router, cfg):
    @router.get("/authoring-kit")
    def kit() -> api.MapAuthoringKitResponse:
        path = (SERVER_DIR / cfg.maps_scenario_template_path if cfg.maps_scenario_template_path
                else cfg.config_dir / "scenario.json")
        public = ("edge_zone_snap_m", "zone_overlap_m2", "max_bundle_bytes",
                  "max_scan_bytes", "max_file_bytes", "max_files")
        return api.MapAuthoringKitResponse(
            server_time=utcnow().isoformat(),
            scenario_template=json.loads(path.read_text(encoding="utf8")),
            settings=api.AuthoringSettings(scan=cfg.scan, editor=cfg.editor, alignment=cfg.alignment,
                                           maps={k: getattr(cfg, "maps_" + k) for k in public}))

    @router.get("/editor")
    def editor():
        path = cfg.static_dir / "map_editor" / "index.html"
        if not path.is_file():
            raise HTTPException(404, "편집기가 아직 설치되지 않았습니다.")
        return FileResponse(path)

    @router.post("/draft")
    async def draft(request: Request):
        async with multipart(request, cfg, scan=True) as form:
            upload = next(iter(form.values()), None)
            if not isinstance(upload, UploadFile):
                raise HTTPException(422, "스캔 파일을 첨부하세요.")
            converter = getattr(request.app.state, "convert_scan", None)
            if converter is None:
                raise HTTPException(422, "스캔 변환기가 아직 설치되지 않았습니다.")
            data = await upload.read()
            try:
                return await run_in_threadpool(converter, data)
            except Exception as exc:
                raise HTTPException(422, str(exc)) from exc

