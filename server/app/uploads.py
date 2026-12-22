"""Enforce per-part limits before Starlette spools the next piece."""
from contextlib import asynccontextmanager
import json
import math

from fastapi import HTTPException
from starlette.formparsers import MultiPartException, MultiPartParser


async def bounded(request, limit):
    size = 0
    async for chunk in request.stream():
        size += len(chunk)
        if size > limit:
            raise HTTPException(413, "요청 크기 제한을 넘었습니다.")
        yield chunk


def decode(data):
    def finite(value):
        number = float(value)
        if not math.isfinite(number):
            raise ValueError
        return number

    try:
        return json.loads(data, parse_float=finite, parse_constant=finite)
    except (ValueError, RecursionError):
        raise HTTPException(422, "JSON 형식을 확인하세요.") from None


class LimitedParser(MultiPartParser):
    def __init__(self, request, cfg, scan):
        self.limit = cfg.maps_max_scan_bytes if scan else cfg.maps_max_file_bytes
        count = 1 if scan else cfg.maps_max_files
        total = self.limit * count + cfg.maps_multipart_overhead_bytes
        if not scan:
            total += cfg.maps_max_bundle_bytes
        super().__init__(request.headers, bounded(request, total), max_files=count,
                         max_fields=0 if scan else 1, max_part_size=cfg.maps_max_bundle_bytes)
        self.complete = False

    def on_part_begin(self):
        super().on_part_begin()
        self.size = 0

    def on_part_data(self, data, start, end):
        self.size += end - start
        if self.size > (self.limit if self._current_part.file else self.max_part_size):
            raise HTTPException(413, "파일 또는 묶음 크기 제한을 넘었습니다.")
        super().on_part_data(data, start, end)

    def on_end(self):
        self.complete = True


@asynccontextmanager
async def multipart(request, cfg, scan=False):
    if request.headers.get("content-type", "").split(";")[0].lower() != "multipart/form-data":
        raise HTTPException(422, "multipart/form-data가 필요합니다.")
    parser = LimitedParser(request, cfg, scan)
    try:
        form = await parser.parse()
    except MultiPartException as exc:
        status = 413 if exc.message.startswith("Too many files") else 422
        raise HTTPException(status, "첨부 파일 수나 형식을 확인하세요.") from exc
    if not parser.complete:
        await form.close()
        for file in parser._files_to_close_on_error:
            file.close()
        raise HTTPException(422, "업로드가 끝나지 않았습니다.")
    try:
        yield form
    finally:
        await form.close()

