"""ASGI entry point.

Run (repo root):
    uv run --project server python -m uvicorn app.main:app --app-dir server --host 0.0.0.0 --port 8000 --ws wsproto
"""
import logging
import re

from .factory import create_app

logging.basicConfig(level=logging.INFO, format="%(asctime)s %(levelname)s %(name)s: %(message)s")

class HideQueryToken(logging.Filter):
    """Uvicorn logs the request target for both HTTP and WS handshakes."""

    def filter(self, record):
        if isinstance(record.args, tuple):
            record.args = tuple(
                re.sub(r"([?&]token=)[^&\s]*", r"\1[hidden]", arg, flags=re.I)
                if isinstance(arg, str) else arg for arg in record.args
            )
        return True


for name in ("uvicorn.access", "uvicorn.error"):
    logging.getLogger(name).addFilter(HideQueryToken())

app = create_app()
