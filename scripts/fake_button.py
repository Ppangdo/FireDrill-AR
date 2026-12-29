"""Send test presses and optional heartbeats to a live FireDrill server."""
import argparse
import json
import time
from urllib.request import Request, urlopen


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("server", "button", "token"):
        parser.add_argument("--" + arg, required=True)
    parser.add_argument("--repeat", type=int, default=1)
    parser.add_argument("--interval", type=float, default=1.5)
    parser.add_argument("--heartbeat", action="store_true")
    parser.add_argument("--boot", type=int, default=time.time_ns() // 1_000_000)
    parser.add_argument("--held-ms", type=int, default=600)
    args = parser.parse_args()
    base = args.server.rstrip("/") + "/buttons/" + args.button + "/"
    common = dict(schema_version=1, boot=args.boot, fw="fake", battery_pct=None)
    start = time.monotonic()
    rtt = None

    def send(path, **fields):
        nonlocal rtt
        req = Request(base + path, json.dumps(common | fields).encode(),
                      {"Content-Type": "application/json", "X-Button-Token": args.token})
        before = time.monotonic()
        with urlopen(req, timeout=5) as response:
            data = json.load(response)
        rtt = round((time.monotonic() - before) * 1000)
        print(path, data, "RTT ms", rtt, flush=True)
        return data

    next_beat = start
    for seq in range(1, args.repeat + 1):
        due = time.monotonic() + (args.interval if seq > 1 else 0)
        while args.heartbeat and next_beat <= due:
            time.sleep(max(0, next_beat - time.monotonic()))
            reply = send("heartbeat", uptime_s=int(time.monotonic() - start), rssi=None)
            next_beat = time.monotonic() + reply["heartbeat_s"]
        time.sleep(max(0, due - time.monotonic()))
        send("press", seq=seq, held_ms=args.held_ms, age_ms=0,
             **({"prev_rtt_ms": rtt} if rtt is not None else {}))


if __name__ == "__main__":
    main()
