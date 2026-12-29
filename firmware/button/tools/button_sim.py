"""I5 reference sender. Times in monotonic milliseconds."""
import argparse
from collections import deque
from concurrent.futures import ThreadPoolExecutor
from http.client import HTTPConnection, HTTPException
import json
from pathlib import Path
import re
import time
from urllib.parse import urlsplit

from button_config import tokens
from gen_defaults import DEFAULTS, ROOT

D = {k.split(".")[1]: v for k, v in DEFAULTS.items()}


def clock():
    return time.monotonic_ns() // 1_000_000


def transport(server, button, token):
    url = urlsplit(server)
    if url.scheme != "http" or not re.fullmatch("btn_[a-z0-9_]+", button):
        raise ValueError("Invalid server or button")

    def post(kind, body):
        conn = HTTPConnection(url.hostname, url.port, timeout=D["http_timeout_ms"]/1000)
        try:
            conn.request("POST", f"/buttons/{button}/{kind}", json.dumps(body),
                         {"X-Button-Token": token, "Content-Type": "application/json"})
            response = conn.getresponse()
            try:
                obj = json.loads(response.read())
            except ValueError:
                obj = {}
            return response.status, obj if isinstance(obj, dict) else {}
        finally:
            conn.close()
    return post


class Button:
    def __init__(self, post, now=clock, boot=1, battery=None, rssi=None):
        self.post, self.now, self.boot = post, now, boot
        self.battery, self.rssi = battery, rssi
        self.trace = []
        self.reset()

    def reset(self):
        self.start = self.due = self.next_beat = self.now()
        self.seq = self.step = 0
        self.queue = deque()
        self.rtt = None
        self.interval = D["heartbeat_s"]
        self.awake = False

    def reboot(self):
        self.boot += 1
        self.reset()

    def press(self, held=0, released=None):
        self.seq += 1
        if len(self.queue) >= D["press_queue_max"]:
            self.trace.append(("drop", self.boot, self.seq, self.now()))
            return False
        self.queue.append((self.seq, min(held, D["max_hold_ms"]),
                           self.now() if released is None else released))
        return True

    def request(self, kind, **fields):
        body = dict(schema_version=1, boot=self.boot, battery_pct=self.battery,
                    fw="fdbtn-sim", **fields)
        before = self.now()
        try:
            status, data = self.post(kind, body)
        except (OSError, HTTPException):
            return 0, {}
        if status > 0:
            self.rtt = self.now() - before
        return status, data

    def heartbeat(self):
        status, data = self.request("heartbeat", uptime_s=(self.now()-self.start)//1000,
                                    rssi=self.rssi)
        if 200 <= status < 300 and data.get("ok") is True:
            interval = data.get("heartbeat_s")
            if type(interval) in (float, int) and interval > 0:
                self.interval = interval
            if type(data.get("stay_awake")) is bool:
                self.awake = data["stay_awake"]
        self.next_beat = self.now() + round(1000*self.interval)
        return status, data

    def tick(self):
        if not self.queue:
            return
        seq, held, released = self.queue[0]
        now = self.now()
        reply = None
        if now - released > D["max_press_age_ms"]:
            result = "drop"
        elif now < self.due:
            return
        else:
            self.trace.append(("send", self.boot, seq, now))
            status, data = self.request("press", seq=seq, held_ms=held, age_ms=now-released,
                                        **({} if self.rtt is None else {"prev_rtt_ms": self.rtt}))
            reply = status, data
            if 200 <= status < 300 and type(data.get("accepted")) is bool:
                result = "ok"
            elif 400 <= status < 500 and status not in (409, 429):
                result = "drop"
            else:
                table = D["retry_backoff_ms"]
                self.due = self.now() + table[min(self.step, len(table)-1)]
                self.step += 1
                return status, data
        if result == "drop":
            self.trace.append(("drop", self.boot, seq, self.now()))
        self.queue.popleft()
        self.due = self.step = 0
        return reply


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--server", required=True)
    parser.add_argument("--button")
    parser.add_argument("--token")
    commands = parser.add_subparsers(dest="cmd", required=True)
    press = commands.add_parser("press")
    press.add_argument("--held-ms", type=int, default=600)
    press.add_argument("--repeat", type=int, default=1)
    press.add_argument("--interval", type=float, default=1.5)
    press.add_argument("--dup", action="store_true")
    beat = commands.add_parser("heartbeat")
    beat.add_argument("--battery", type=int)
    beat.add_argument("--rssi", type=int)
    commands.add_parser("reboot")
    commands.add_parser("run").add_argument("--buttons", type=Path, required=True)
    args = parser.parse_args()
    if args.cmd == "press" and (args.repeat < 1 or args.interval < 0 or args.held_ms < 0):
        parser.error("invalid press options")
    keys = tokens()
    if args.cmd != "run" and not args.button:
        parser.error("--button required")

    def run(key):
        token = args.token or keys.get(key)
        if not token:
            raise SystemExit("Missing button credentials")
        post = transport(args.server, key, token)
        path = ROOT / "out/button-test" / (key + ".json")
        path.parent.mkdir(parents=True, exist_ok=True)
        state = json.loads(path.read_text()) if path.exists() else {}
        b = Button(post, boot=state.get("boot", time.time_ns()//1_000_000))
        b.seq = state.get("seq", 0)
        started = state.get("started", time.time_ns()//1_000_000)
        b.start = clock() - max(0, time.time_ns()//1_000_000 - started)
        if args.cmd == "reboot":
            b.reboot()
            started = time.time_ns()//1_000_000

        def save():
            path.write_text(json.dumps(dict(boot=b.boot, seq=b.seq, started=started)))
        save()
        if args.cmd == "reboot":
            print(key, b.boot)
        elif args.cmd == "run":
            while True:
                print(key, b.heartbeat()[0], b.interval, b.awake, flush=True)
                time.sleep(b.interval)
        elif args.cmd == "heartbeat":
            b.battery, b.rssi = args.battery, args.rssi
            print(key, b.heartbeat()[0], b.interval, b.awake)
            if b.rssi is not None and b.rssi < D["rssi_warn_dbm"]:
                print("Weak signal")
        else:
            due = clock()
            remaining = args.repeat
            while remaining or b.queue:
                while remaining and clock() >= due:
                    b.press(args.held_ms, due)
                    save()
                    due += round(args.interval*1000)
                    remaining -= 1
                if b.queue:
                    head = b.queue[0]
                    response = b.tick()
                    if response:
                        print(key, "seq", head[0], "HTTP", response[0],
                              "routed", response[1].get("routed") is True)
                        if args.dup and 200 <= response[0] < 300:
                            b.queue.appendleft(head)
                            duplicate = b.tick()
                            print("duplicate", duplicate[0] if duplicate else "expired")
                time.sleep(D["poll_ms"]/1000)
            for event in b.trace:
                if event[0] == "drop":
                    print(event)

    if args.cmd == "run":
        ids = json.loads(args.buttons.read_text("utf8"))
        with ThreadPoolExecutor(len(ids)) as pool:
            list(pool.map(run, ids))
    else:
        run(args.button)


if __name__ == "__main__":
    main()
