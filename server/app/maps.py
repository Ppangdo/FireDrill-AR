"""I3 / I4 map repository."""
import hashlib
import json
import logging
import shutil
import uuid
from datetime import timezone
from threading import Lock

from fastapi import APIRouter, HTTPException, Request
from fastapi.responses import FileResponse, JSONResponse
from sqlalchemy.exc import IntegrityError
from sqlmodel import Session, select
from starlette.concurrency import run_in_threadpool
from starlette.datastructures import UploadFile

from . import authoring, refs, schemas as api
from .db import Building, ButtonPair, FloorMap, FloorMapVersion, MapFile, utcnow
from .issues import issue, reference_issue
from .settings import SERVER_DIR
from .uploads import bounded, decode, multipart


def iso(dt):
    return dt.replace(tzinfo=timezone.utc).isoformat()


def required(row):
    if row is None:
        raise HTTPException(404, "맵, 버전 또는 사진을 찾을 수 없습니다.")
    return row


def version_row(session, fm, v):
    if v == "latest":
        v = required(session.get(FloorMap, fm)).latest_version
    elif not v.isascii() or not v.isdigit() or len(v) > 18:
        raise HTTPException(404, "버전을 찾을 수 없습니다.")
    return required(session.get(FloorMapVersion, (fm, int(v))))


def button_targets(row):
    floor = row.bundle["floor_map"]
    return ({o["id"] for o in floor["objects"] if o["kind"] != "window"}
            | {e["id"] for e in floor["edges"] if e["type"] == "door" and e.get("handle") is not None})


def pairs(session, fm):
    return session.exec(select(ButtonPair).where(ButtonPair.floor_map_id == fm)
                        .order_by(ButtonPair.button_id)).all()


class Repository:
    def __init__(self, cfg, engine):
        self.cfg, self.engine = cfg, engine
        self.root = (SERVER_DIR / cfg.maps_dir).resolve()
        self.lock = Lock()
        self.ref, self.evaluator = refs.load_tools(cfg.contracts_tools_dir)
        self.validator = refs.bundle_validator(cfg.contracts_tools_dir.parent / "schemas")
        self.alignment = cfg.alignment
        self.recover_uploads()

    def recover_uploads(self):
        """A crash after commit but before rename leaves committed photos in staging.
        A generated storage name identifies the committed version without a second journal.
        """
        for tmp in self.root.glob("fm_*/.tmp-*"):
            if not tmp.is_dir() or tmp.resolve() != tmp:
                continue
            sample = next(tmp.iterdir(), None)
            if sample is not None:
                with Session(self.engine) as session:
                    version = session.exec(select(MapFile.version).where(
                        MapFile.floor_map_id == tmp.parent.name,
                        MapFile.rel_path.endswith("/" + sample.name, autoescape=True))).first()
                if version is not None:
                    final = tmp.parent / str(version)
                    if not final.exists():
                        tmp.rename(final)
                        continue
            shutil.rmtree(tmp)

    def validate(self, session, data, uploads=None):
        problems = [issue(data, err.json_path, "schema_invalid")
                    for err in self.validator.iter_errors(data)]
        if problems:
            return problems
        for key in ("buttons", "zone_graph"):
            if key in data:
                problems.append(issue(data, "$." + key, "schema_invalid"))
        if problems:
            return problems
        fm, names = data["floor_map"], data["files"]
        if len(names) > self.cfg.maps_max_files:
            raise HTTPException(413, "사진 수 제한을 넘었습니다.")
        checks = self.ref.check(fm, self.alignment["min_baseline_m"],
                                self.cfg.maps_edge_zone_snap_m, self.cfg.maps_zone_overlap_m2)
        checks += self.ref.check_scenario(fm, data["scenarios"][0])
        checks += self.ref.anchor_clearance(fm, self.alignment["min_anchor_to_door_m"])
        problems.extend(reference_issue(data, item) for item in checks if item[1] != "bundle_floor_mismatch")
        for key in ("A", "B"):
            photo = fm["anchors"][key]["photo"]
            if photo and photo not in names:
                problems.append(issue(data, f"$.floor_map.anchors.{key}.photo", "file_missing"))
        if uploads is not None:
            seen = set()
            for i, upload in enumerate(uploads):
                if upload.filename not in names or upload.filename in seen:
                    problems.append(issue(data, f"$.files[{i}]", "file_unlisted"))
                seen.add(upload.filename)
            for i, name in enumerate(names):
                if name not in seen:
                    problems.append(issue(data, f"$.files[{i}]", "file_missing"))
        problems.extend(reference_issue(data, item) for item in checks if item[1] == "bundle_floor_mismatch")
        old = session.get(FloorMap, fm["floor_map_id"])
        if old and old.building_id != fm["building_id"]:
            problems.append(issue(data, "$.floor_map.building_id", "bundle_floor_mismatch"))
        return problems

    def process(self, data, uploads=None):
        # One server worker. Serialize allocation through publication, including SQLite in memory.
        with self.lock:
            for attempt in range(2):
                with Session(self.engine) as session:
                    problems = self.validate(session, data, uploads)
                    ok = all(p.level == "warn" for p in problems)
                    if uploads is None:
                        return api.MapValidateResponse(ok=ok, issues=problems)
                    if not ok:
                        body = api.MapInvalidResponse(
                            error=api.ErrorBody(code="map_invalid", message="맵 검사 오류를 수정하세요."),
                            issues=problems)
                        return JSONResponse(body.model_dump(), status_code=422)
                    try:
                        return self.save(session, data, uploads, problems)
                    except IntegrityError:
                        if attempt:
                            raise
                    except OSError:
                        logging.exception("Map storage failed")
                        raise HTTPException(500, "맵을 저장할 수 없습니다.") from None

    def save(self, session, data, uploads, warnings):
        fm = data["floor_map"]
        key, building = fm["floor_map_id"], fm["building_id"]
        row = session.get(FloorMap, key)
        now = utcnow()
        if row is None:
            row = FloorMap(floor_map_id=key, building_id=building, latest_version=0, created_at=now)
        version = row.latest_version + 1
        row.name, row.latest_version, row.updated_at = data["name"], version, now
        fm.update(version=version, created_at=now.isoformat())
        graph = self.ref.to_zone_graph(fm)
        if session.get(Building, building) is None:
            session.add(Building(id=building, name=building, zone_graph=graph, version=version))
        session.add(row)
        digest = hashlib.sha256(json.dumps(data, sort_keys=True, ensure_ascii=False).encode()).hexdigest()
        session.add(FloorMapVersion(floor_map_id=key, version=version, bundle=data, zone_graph=graph,
                                    warnings=[p.model_dump() for p in warnings], created_at=now,
                                    device=fm["device"], bundle_sha256=digest))
        parent = self.root / key
        if parent.resolve().parent != self.root:
            raise OSError("unsafe map directory")
        tmp = parent / (".tmp-" + uuid.uuid4().hex)
        final = parent / str(version)
        tmp.mkdir(parents=True)
        try:
            if final.exists():
                # The DB hands out this number, so the folder belongs to a DB that was replaced. Keep it aside.
                final.rename(parent / f"{version}.orphan-{uuid.uuid4().hex}")
            for upload in uploads:
                # Keep user names exclusively in SQL. Even Windows devices and case aliases are safe.
                stored = uuid.uuid4().hex
                upload.file.seek(0)
                content = upload.file.read()
                (tmp / stored).write_bytes(content)
                session.add(MapFile(floor_map_id=key, version=version, name=upload.filename,
                                    rel_path=(final / stored).relative_to(self.root).as_posix(),
                                    content_type="image/png" if upload.filename.endswith(".png") else "image/jpeg",
                                    size=len(content), sha256=hashlib.sha256(content).hexdigest()))
            session.commit()
        except Exception:
            shutil.rmtree(tmp, ignore_errors=True)
            raise
        tmp.rename(final)
        return api.MapSaveResponse(floor_map_id=key, version=version)


def router(cfg, engine, auth):
    repo = Repository(cfg, engine)
    routes = APIRouter(prefix="/maps", dependencies=auth)
    authoring.register(routes, cfg)

    @routes.post("/validate", response_model=api.MapValidateResponse)
    async def validate(request: Request):
        raw = bytearray()
        async for chunk in bounded(request, cfg.maps_max_bundle_bytes):
            raw.extend(chunk)
        return await run_in_threadpool(repo.process, decode(raw))

    @routes.post("", response_model=api.MapSaveResponse)
    async def save(request: Request):
        async with multipart(request, cfg) as form:
            text = form.get("bundle")
            files = form.getlist("files")
            if (not isinstance(text, str) or set(form) - {"files", "bundle"}
                    or any(not isinstance(f, UploadFile) for f in files)):
                raise HTTPException(422, "bundle과 files를 확인하세요.")
            return await run_in_threadpool(repo.process, decode(text), files)

    @routes.get("")
    def listing() -> api.MapListResponse:
        with Session(engine) as s:
            rows = s.exec(select(FloorMap).order_by(FloorMap.floor_map_id))
            return api.MapListResponse(server_time=utcnow().isoformat(), maps=[
                api.MapListItem(floor_map_id=r.floor_map_id, building_id=r.building_id, name=r.name,
                                latest_version=r.latest_version, updated_at=iso(r.updated_at)) for r in rows])

    @routes.get("/{fm}/versions")
    def versions(fm: str) -> api.MapVersionsResponse:
        with Session(engine) as s:
            required(s.get(FloorMap, fm))
            rows = s.exec(select(FloorMapVersion).where(FloorMapVersion.floor_map_id == fm)
                          .order_by(FloorMapVersion.version.desc()))
            return api.MapVersionsResponse(server_time=utcnow().isoformat(), versions=[
                api.MapVersionItem(version=r.version, created_at=iso(r.created_at), device=r.device,
                                   scenario_ids=[sc["id"] for sc in r.bundle["scenarios"]]) for r in rows])

    @routes.get("/{fm}/buttons")
    def buttons(fm: str) -> api.MapButtonsResponse:
        with Session(engine) as s:
            required(s.get(FloorMap, fm))
            return api.MapButtonsResponse(server_time=utcnow().isoformat(), buttons=[
                api.MapButtonPair(button_id=p.button_id, target_id=p.target_id, label=p.label,
                                  updated_at=iso(p.updated_at)) for p in pairs(s, fm)])

    @routes.get("/{fm}/versions/{v}")
    def download(fm: str, v: str):
        with Session(engine) as s:
            row = version_row(s, fm, v)
            targets = button_targets(row)
            current = [dict(button_id=p.button_id, target_id=p.target_id, label=p.label)
                       for p in pairs(s, fm) if p.target_id in targets]
            return {**row.bundle, "zone_graph": row.zone_graph, "buttons": current}

    @routes.get("/{fm}/versions/{v}/files/{name}")
    def photo(fm: str, v: str, name: str):
        with repo.lock, Session(engine) as s:
            row = version_row(s, fm, v)
            file = required(s.get(MapFile, (fm, row.version, name)))
            path = (repo.root / file.rel_path).resolve()
            if not path.is_relative_to(repo.root) or not path.is_file():
                raise HTTPException(404, "사진을 찾을 수 없습니다.")
            return FileResponse(path, media_type=file.content_type, headers={"ETag": f'"{file.sha256}"'})

    return routes

