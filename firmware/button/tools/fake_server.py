"""Standalone I5 server. Simulates a paired button and an online phone."""
import argparse
import csv
from datetime import datetime, timezone
import hmac
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import random
import re
import threading
import time

from button_config import tokens
from gen_defaults import ROOT, DEFAULTS

PAGE = b"""<body style="background:black"><script>
let last;
setInterval(async()=>{
 const n=await (await fetch('/count',{cache:'no-store'})).text();
 if(last!==undefined && last!==n){
   document.body.style.background='white';
   setTimeout(()=>document.body.style.background='black',200);
 }
 last=n;
},30);
</script>"""


def error(code):
    return {"error": {"code": code, "message": code}}


def valid(schema, body):
    # Only the type, bounds and const vocabulary used by the two I5 request schemas.
    if not isinstance(body, dict) or not set(schema["required"]) <= body.keys():
        return False
    for name, value in body.items():
        spec = schema["properties"].get(name)
        if spec is None:
            return False
        if "oneOf" in spec:
            if value is None:
                continue
            spec = spec["oneOf"][0]
        if spec.get("type") == "string":
            if not isinstance(value, str) or len(value) > spec["maxLength"]:
                return False
        elif type(value) is not int or value < spec.get("minimum", value) or value > spec.get("maximum", value):
            return False
        if value != spec.get("const", value):
            return False
    return True


class State:
    def __init__(self, keys, *, now=time.monotonic, stay_awake=False, debounce_s=1,
                 max_age=3000, paired=True, folder=None, **faults):
        self.keys, self.now, self.start = keys, now, now()
        self.awake, self.debounce, self.max_age = stay_awake, debounce_s, max_age
        self.paired, self.folder, self.faults = paired, folder, faults
        self.seen, self.last = {}, {}
        self.lock = threading.Lock()
        self.schemas = {k: json.loads((ROOT / f"contracts/schemas/button_{k}.schema.json").read_text("utf8"))
                        for k in ("press", "heartbeat")}

    def process(self, key, token, kind, body):
        with self.lock:
            now = self.now()
            duplicate = False
            if key not in self.keys or not hmac.compare_digest(token.encode(), self.keys[key].encode()):
                status, reply = 401, error("bad_token")
            elif not valid(self.schemas[kind], body):
                status, reply = 422, error("invalid")
            elif random.random() < self.faults.get("rate", 0):
                status, reply = self.faults["status"], error("invalid")
            elif kind == "heartbeat":
                status, reply = 200, dict(schema_version=1, ok=True, stay_awake=self.awake,
                                          heartbeat_s=DEFAULTS["buttons.heartbeat_s"])
            else:
                ident = (key, body["boot"], body["seq"])
                duplicate = ident in self.seen
                if not duplicate:
                    reason = None
                    if body.get("age_ms", 0) > self.max_age:
                        reason = "too_old"
                    elif key in self.last and now-self.last[key] < self.debounce:
                        reason = "debounced"
                    elif not self.paired:
                        reason = "unpaired"
                    else:
                        self.last[key] = now
                    reply = dict(schema_version=1, accepted=True, routed=reason is None,
                                 press_id=f"p_{len(self.seen)+1:016x}")
                    if reason:
                        reply["reason"] = reason
                    self.seen[ident] = reply
                status, reply = 200, self.seen[ident]
            if self.folder:
                self.folder.mkdir(exist_ok=True, parents=True)
                stamp = datetime.now(timezone.utc)
                path = self.folder / f"{stamp.date()}.csv"
                with path.open("a", newline="", encoding="utf8") as stream:
                    writer = csv.writer(stream)
                    names = ("boot", "seq", "age_ms", "held_ms")
                    if not stream.tell():
                        writer.writerow(["received_at", "button_id", *names, "duplicate", "status", "response"])
                    fields = body if status not in (401, 422) else {}
                    writer.writerow([stamp.isoformat(), key, *(fields.get(n) for n in names),
                                     duplicate, status, json.dumps(reply)])
            return status, reply


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def respond(self, status, data, mime="application/json"):
        try:
            self.send_response(status)
            self.send_header("Content-Type", mime)
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)
        except OSError:
            pass

    def do_GET(self):
        if self.path == "/count":
            self.respond(200, str(len(self.server.state.seen)).encode())
        else:
            self.respond(200, PAGE, "text/html")

    def do_POST(self):
        state = self.server.state
        f = state.faults
        elapsed = state.now()-state.start
        if f.get("down_after", float("inf")) <= elapsed < f.get("up_after", float("inf")):
            return
        match = re.fullmatch(r"/buttons/(btn_[a-z0-9_]+)/(press|heartbeat)", self.path)
        if not match:
            return self.respond(404, json.dumps(error("not_found")).encode())
        try:
            size = int(self.headers.get("Content-Length", 0))
            body = json.loads(self.rfile.read(size)) if 0 < size <= 65536 else None
        except ValueError:
            body = None
        status, reply = state.process(match[1], self.headers.get("X-Button-Token", ""), match[2], body)
        if random.random() < f.get("drop_response", 0):
            return
        time.sleep(f.get("delay_ms", 0)/1000)
        self.respond(status, json.dumps(reply).encode())


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=8100)
    parser.add_argument("--stay-awake", action="store_true")
    parser.add_argument("--status", type=int, default=503)
    for flag in ("delay-ms", "rate", "drop-response", "down-after", "up-after", "debounce-s"):
        parser.add_argument("--"+flag, type=float, default=argparse.SUPPRESS)
    options = vars(parser.parse_args())
    with ThreadingHTTPServer(("", options.pop("port")), Handler) as server:
        server.state = State(tokens(), folder=ROOT / "out/button-test", **options)
        server.serve_forever()


if __name__ == "__main__":
    main()
