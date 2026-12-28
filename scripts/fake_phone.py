"""Create a v2 run and acknowledge object_used messages without a Unity engine."""
import argparse
import json
import socket
import ssl
import time
from datetime import datetime, timezone
from urllib.parse import urlsplit
from urllib.request import Request, urlopen

from wsproto import WSConnection, ConnectionType
from wsproto import events


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("server", "device", "token", "map", "participant"):
        parser.add_argument("--" + arg, required=True)
    args = parser.parse_args()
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
    url = urlsplit(base)
    secure = url.scheme == "https"
    conn = WSConnection(ConnectionType.CLIENT)
    sock = socket.create_connection((url.hostname, url.port or (443 if secure else 80)), timeout=5)
    if secure:
        sock = ssl.create_default_context().wrap_socket(sock, server_hostname=url.hostname)
    with sock:
        sock.sendall(conn.send(events.Request(host=url.netloc, target=url.path + "/ws/device/" + args.device,
                     extra_headers=[(b"x-device-token", args.token.encode())])))
        fragments = []
        seen = {}

        def send(**data):
            sock.sendall(conn.send(events.TextMessage(data=json.dumps(data))))

        while True:
            chunk = sock.recv(65536)
            if not chunk:
                return
            conn.receive_data(chunk)
            for event in conn.events():
                if isinstance(event, events.AcceptConnection):
                    sock.settimeout(None)
                    rid = api(f"/sessions/{sid}/runs", dict(
                        scenario_id=bundle["scenarios"][0]["id"], attempt=1))["run_id"]
                    start = time.monotonic()
                    print("run", rid, flush=True)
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
                    elapsed = time.monotonic() - start
                    if msg["type"] == "ping":
                        send(type="status", run_id=rid, state="Running", phase="training", t=elapsed,
                             zone=None, fed=0, stage=0)
                    elif msg["type"] == "abort":
                        return
                    elif msg["type"] == "object_used":
                        received = datetime.now(timezone.utc).isoformat()
                        pid = msg["press_id"]
                        result = dict(result="applied", t=elapsed) if msg["run_id"] == rid else dict(
                            result="ignored", reason="other_run", t=None)
                        send(type="object_used_ack", press_id=pid, **seen.setdefault(pid, result))
                        print(received, msg, flush=True)


if __name__ == "__main__":
    main()
