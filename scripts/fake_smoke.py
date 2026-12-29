"""I15 test calculator. Run with --server http://localhost:8000 --device smoke_pc --token TOKEN."""
import argparse
import json
import time
from urllib.request import Request, urlopen

from fake_phone import api_models as api, connect


class Simulation:
    def __init__(self, prepare, zones):
        self.prepare = prepare
        self.zones = {z["id"]: api.SmokeZone(d=0.2, layer_y=z["ceiling_h"] / 2, temp_c=30)
                      for z in zones}
        self.input = None
        self.last = -1
        self.due = 0

    def update(self, data, now):
        self.input = data
        self.received = now

    def tick(self, now, send):
        data = self.input
        if not data or not data.running or now - self.received >= self.prepare.input_timeout_s:
            return None
        target = data.fire_t + (now - self.received)
        if now >= self.due and target > self.last:
            send(**api.WsSmokeState(run_id=data.run_id, fire_t=target, zones=self.zones).model_dump())
            self.last = target
            self.due = now + self.prepare.state_interval_s
        return max(self.due - now, self.last - target, 0.0)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for name in ("server", "device", "token"):
        parser.add_argument("--" + name, required=True)
    args = parser.parse_args()
    runs = {}

    def receive(msg, send):
        rid = msg["run_id"]
        if msg["type"] == "smoke_stop":
            runs.pop(rid, None)
        elif msg["type"] == "smoke_prepare":
            prep = api.WsSmokePrepare.model_validate(msg)
            path = f"/maps/{prep.floor_map_id}/versions/{prep.floor_map_version}"
            send(**api.WsSmokeReady(run_id=rid, ready=False, reason="preparing").model_dump())
            try:
                request = Request(args.server.rstrip("/") + path, headers={"X-Device-Token": args.token})
                with urlopen(request, timeout=5) as response:
                    runs[rid] = Simulation(prep, json.load(response)["floor_map"]["zones"])
            except (OSError, ValueError, KeyError, TypeError):
                send(**api.WsSmokeReady(run_id=rid, ready=False, reason="map_failed").model_dump())
                return
            send(**api.WsSmokeReady(run_id=rid, ready=True, reason=None).model_dump())
        elif msg["type"] == "fire_input" and rid in runs:
            runs[rid].update(api.WsFireInput.model_validate(msg), time.monotonic())
        print(msg["type"], rid, flush=True)

    def tick(send):
        waits = [sim.tick(time.monotonic(), send) for sim in runs.values()]
        return min((w for w in waits if w is not None), default=None)

    connect(args, "smoke", lambda send: None, receive, tick)


if __name__ == "__main__":
    main()
