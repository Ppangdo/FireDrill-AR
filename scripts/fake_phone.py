"""Create a v2 run and acknowledge object_used messages without a Unity engine."""
import argparse
import json
import select
import socket
import ssl
import sys
import time
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlsplit
from urllib.request import Request, urlopen

from wsproto import WSConnection, ConnectionType
from wsproto import events


sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "server"))
from app import schemas as api_models


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("server", "device", "token", "map", "participant"):
        parser.add_argument("--" + arg, required=True)
    parser.add_argument("--smoke", action="store_true", help="send fire_input and print smoke replies")
    parser.add_argument("--input-interval", type=float, default=1.0)
    args = parser.parse_args()
    if not 0 < args.input_interval < float("inf"):
        parser.error("input interval must be positive")
    base = args.server.rstrip("/")
    headers = {"X-Device-Token": args.token, "Content-Type": "application/json"}

    def api(path, body=None):
        req = Request(base + path, json.dumps(body).encode() if body else None, headers)
        with urlopen(req, timeout=5) as response:
            return json.load(response)

    bundle = api(f"/maps/{args.map}/versions/latest")
    sid = api("/sessions", dict(schema_version=2, floor_map_id=args.map,
              floor_map_version=bundle["floor_map"]["version"], participant_code=args.participant,
              device_id=args.device))["session_id"]
    seen = {}
    rid = start = ignition = None
    next_input = 0
    doors = {e["id"]: e.get("door_open", False) for e in bundle["floor_map"]["edges"] if e["type"] == "door"}

    def opened(send):
        nonlocal rid, start
        rid = api(f"/sessions/{sid}/runs", dict(
            scenario_id=bundle["scenarios"][0]["id"], attempt=1))["run_id"]
        start = time.monotonic()
        print("run", rid, flush=True)

    def tick(send):
        nonlocal next_input
        if not args.smoke or ignition is None:
            return None
        now = time.monotonic()
        if now >= next_input:
            send(**api_models.WsFireInput(run_id=rid, running=True, fire_t=now - ignition,
                                          doors=doors, extinguished=False).model_dump())
            next_input = now + args.input_interval
        return max(0, next_input - time.monotonic())

    def receive(msg, send):
        nonlocal ignition
        elapsed = time.monotonic() - start
        if args.smoke and msg["type"].startswith("smoke_"):
            print(msg, flush=True)
            if msg["type"] == "smoke_ready" and msg["run_id"] == rid and msg["ready"] and ignition is None:
                ignition = time.monotonic()
        if msg["type"] == "ping":
            send(type="status", run_id=rid, state="Running", phase="training", t=elapsed,
                 zone=None, fed=0, stage=0)
        elif msg["type"] == "abort":
            return False
        elif msg["type"] == "object_used":
            received = datetime.now(timezone.utc).isoformat()
            pid = msg["press_id"]
            result = dict(result="applied", t=elapsed) if msg["run_id"] == rid else dict(
                result="ignored", reason="other_run", t=None)
            send(type="object_used_ack", press_id=pid, **seen.setdefault(pid, result))
            print(received, msg, flush=True)

    connect(args, "device", opened, receive, tick)


def connect(args, role, opened, receive, tick):
    url = urlsplit(args.server.rstrip("/"))
    secure = url.scheme == "https"
    conn = WSConnection(ConnectionType.CLIENT)
    sock = socket.create_connection((url.hostname, url.port or (443 if secure else 80)), timeout=5)
    if secure:
        sock = ssl.create_default_context().wrap_socket(sock, server_hostname=url.hostname)
    with sock:
        sock.sendall(conn.send(events.Request(host=url.netloc, target=url.path + f"/ws/{role}/" + args.device,
                     extra_headers=[(b"x-device-token", args.token.encode())])))
        fragments = []

        def send(**data):
            sock.sendall(conn.send(events.TextMessage(data=json.dumps(data))))

        connected = False
        while True:
            timeout = tick(send) if connected else None
            if timeout is not None and not (secure and sock.pending()):
                if not select.select([sock], [], [], timeout)[0]:
                    continue
            chunk = sock.recv(65536)
            if not chunk:
                return
            conn.receive_data(chunk)
            for event in conn.events():
                if isinstance(event, events.AcceptConnection):
                    sock.settimeout(None)
                    connected = True
                    opened(send)
                elif isinstance(event, events.RejectConnection):
                    raise SystemExit("WebSocket rejected")
                elif isinstance(event, events.Ping):
                    sock.sendall(conn.send(event.response()))
                elif isinstance(event, events.CloseConnection):
                    return
                elif isinstance(event, events.TextMessage):
                    fragments.append(event.data)
                    if not event.message_finished:
                        continue
                    msg = json.loads("".join(fragments))
                    fragments.clear()
                    if receive(msg, send) is False:
                        return


if __name__ == "__main__":
    main()
