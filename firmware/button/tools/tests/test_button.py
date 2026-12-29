from collections import deque
import json
from pathlib import Path
import random
import socket
import time
from contextlib import contextmanager
import shutil
import struct
import subprocess
import sys
import threading

import pytest
from jsonschema import Draft202012Validator

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
from gen_defaults import BASE, ROOT, DEFAULTS, generate
from button_sim import Button, D, transport
from button_config import configure
from fake_server import Handler, State, ThreadingHTTPServer
from flash import split

sys.path.insert(0, str(ROOT / "server"))
KEY = "btn_a"
KEYS = {KEY: "example-only"}


class Clock:
    ms = 0

    def __call__(self):
        return self.ms


def response(status):
    if status == 0:
        raise TimeoutError
    return status, {"accepted": True, "schema_version": 1, "routed": True, "press_id": "p_example"}


def test_b4_loss():
    clock = Clock()
    server = State(KEYS, now=lambda: clock.ms/1000)
    rng = random.Random(42)
    lost = set(rng.sample(range(1, 201), 60))
    attempts = []

    def post(kind, body):
        reply = server.process(KEY, KEYS[KEY], kind, body)
        attempts.append(body.copy())
        if body["seq"] in lost:
            lost.remove(body["seq"])
            clock.ms += D["http_timeout_ms"]
            raise TimeoutError
        return reply

    b = Button(post, clock)
    for _ in range(200):
        b.press()
        b.tick()
        if b.queue:
            b.tick()
        assert not b.queue
        clock.ms += 1100
    assert len(attempts) == 260 and len(server.seen) == 200
    assert all(r["routed"] for r in server.seen.values())
    assert sum(a["age_ms"] == D["http_timeout_ms"] for a in attempts) == 60
    assert not any(t[0]=="drop" for t in b.trace)


def test_b4_http_random_loss(monkeypatch):
    # Drop after processing, including on retries.
    import fake_server
    monkeypatch.setattr(fake_server, "random", random.Random(42))
    clock = Clock()
    with ThreadingHTTPServer(("127.0.0.1", 0), Handler) as server:
        server.state = State(KEYS, now=lambda: clock.ms/1000, drop_response=0.3)
        thread = threading.Thread(target=server.serve_forever, args=(0.01,), daemon=True)
        thread.start()
        try:
            post = transport(f"http://127.0.0.1:{server.server_port}", KEY, KEYS[KEY])
            b = Button(post, clock)
            for _ in range(200):
                b.press()
                while b.queue:
                    clock.ms = max(clock.ms, b.due)
                    b.tick()
                clock.ms += 1000
            assert len(server.state.seen) == 200
            assert len({r["press_id"] for r in server.state.seen.values()}) == 200
            assert all(r["routed"] for r in server.state.seen.values())
            assert len(b.trace) > 200 and all(e[0]=="send" for e in b.trace)
        finally:
            server.shutdown()
            thread.join()


def test_b5_b6():
    clock = Clock()
    server = State(KEYS, now=lambda: clock.ms/1000)
    b = Button(lambda k, x: server.process(KEY, KEYS[KEY], k, x), clock)
    for i in range(10):
        clock.ms = i*100
        b.press()
        status, reply = b.tick()
        assert status == 200 and reply.get("reason") == ("debounced" if i else None)
    b.reboot()
    clock.ms += 100
    b.press()
    assert b.tick()[1]["routed"]
    assert list(server.seen) == [(KEY,1,i) for i in range(1,11)] + [(KEY,2,1)]


def test_b7_and_overflow():
    b = Button(lambda *_: response(200), Clock())
    b.press(10000)
    assert b.queue[0][1] == D["max_hold_ms"]
    for _ in range(D["press_queue_max"]-1):
        assert b.press()
    assert not b.press()
    while b.queue:
        b.tick()
    assert [t[2] for t in b.trace if t[0]=="send"] == list(range(1,9))
    assert b.trace[0] == ("drop",1,9,0)


@pytest.mark.parametrize("status", [401,403,404,422,409,429,500,503,599,0])
def test_status(status):
    b = Button(lambda *_: response(status), Clock())
    b.press()
    b.tick()
    assert bool(b.queue) == (status in (409,429,0) or status>=500)
    if not b.queue:
        assert b.trace[-1][0]=="drop"


def test_backoff_age_and_rtt():
    clock = Clock()
    bodies = []

    def post(kind, body):
        bodies.append(body)
        clock.ms += 10
        return 200, {}

    b = Button(post, clock)
    b.press()
    for due in [0,10,170,480,1090,2100,3110]:
        assert b.due == due
        clock.ms = due
        b.tick()
    clock.ms = 4001
    b.tick()
    assert b.trace[-1] == ("drop",1,1,4001)
    assert [x["age_ms"] for x in bodies] == [0,10,170,480,1090,2100,3110]
    assert "prev_rtt_ms" not in bodies[0] and bodies[1]["prev_rtt_ms"]==10
    assert {(x["boot"],x["seq"]) for x in bodies} == {(1,1)}


def test_heartbeat():
    clock = Clock()
    replies = deque([(200,dict(ok=True,heartbeat_s=2.5,stay_awake=True)),
                     (200,dict(ok=True)), (503,{}), (200,dict(ok=True,stay_awake=False))])
    b = Button(lambda *_: replies.popleft(), clock)
    for i in range(4):
        b.heartbeat()
        assert b.next_beat == clock.ms + 2500
        assert b.awake == (i<3)
        clock.ms = b.next_beat
    assert not b.queue and not replies


def test_fake_http(tmp_path):
    with ThreadingHTTPServer(("127.0.0.1",0),Handler) as server:
        server.state = State(KEYS,folder=tmp_path,stay_awake=True)
        thread = threading.Thread(target=server.serve_forever, args=(0.01,), daemon=True)
        thread.start()
        try:
            url = f"http://127.0.0.1:{server.server_port}"
            post = transport(url,KEY,KEYS[KEY])
            b = Button(post)
            assert b.heartbeat()[0]==200 and b.awake
            b.press()
            assert b.tick()[1]["routed"]
            assert post("press",{})[0]==422
            assert transport(url,KEY,"wrong")("press",{})[0]==401
            server.state.faults["drop_response"] = 1
            b.press()
            assert b.tick()[0]==0
            server.state.faults.clear()
            assert b.tick()[1]==server.state.seen[KEY,1,2]
            assert len(server.state.seen)==2
            assert KEYS[KEY] not in next(tmp_path.glob("*.csv")).read_text()
        finally:
            server.shutdown()
            thread.join()


@contextmanager
def live_server(app):
    import uvicorn

    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        config = uvicorn.Config(app, log_config=None, access_log=False, ws="wsproto")
        server = uvicorn.Server(config)
        thread = threading.Thread(target=server.run, kwargs={"sockets": [sock]}, daemon=True)
        thread.start()
        try:
            deadline = time.monotonic() + 5
            while not server.started:
                assert thread.is_alive() and time.monotonic() < deadline
                time.sleep(0.01)
            yield f"http://127.0.0.1:{sock.getsockname()[1]}"
        finally:
            server.should_exit = True
            thread.join(5)
            assert not thread.is_alive()


def test_real_i5(tmp_path):
    from app.factory import create_app
    from app.settings import Settings

    settings = Settings(_env_file=None, database_url=f"sqlite:///{(tmp_path/'db.sqlite').as_posix()}",
                        maps_dir=tmp_path/"maps", device_tokens="test:example",
                        button_tokens=f"{KEY}:{KEYS[KEY]}", llm_mode="fake")
    fake = State(KEYS,paired=False)
    with live_server(create_app(settings)) as url:
        send = transport(url, KEY, KEYS[KEY])
        def post(kind, body):
            schema = fake.schemas[kind]
            Draft202012Validator(schema).validate(body)
            actual, data = send(kind, body)
            Draft202012Validator(schema["$defs"]["response"]).validate(data)
            status, expected = fake.process(KEY,KEYS[KEY],kind,body)
            assert status == actual == 200
            assert {**expected,"press_id":None} == {**data,"press_id":None}
            return status,data

        clock = Clock()
        b = Button(post,clock)
        b.heartbeat()
        b.press(600)
        first = b.tick()[1]
        assert first["reason"]=="unpaired"
        b.seq = 0
        b.press(600)
        assert b.tick()[1]==first
        b.press()
        clock.ms = 4000
        assert b.tick()[1]["reason"]=="too_old"
        b.reboot()
        b.press()
        assert b.tick()[1]["press_id"]!=first["press_id"]


def test_defaults(tmp_path):
    path = tmp_path/"defaults_gen.h"
    generate(path,"123abcd")
    text = path.read_text()
    assert "fdbtn-1.0.0+123abcd" in text
    for key in DEFAULTS:
        assert f'over.{key}"' in text
    assert "uint32_t max_hold_ms = 3000;" in text
    assert "retry_backoff_ms[5] = {0, 150, 300, 600, 1000}" in text
    assert b"\r" not in path.read_bytes()


@pytest.mark.parametrize("fail", [False, True])
def test_config_secrets(capsys,fail):
    class Port:
        def write(self, data):
            self.command = data.split()[0]
        def readline(self):
            if self.command == b"test":
                return b"err fake-password fake-token" if fail else b"ok 200 -80 10"
            return b"ok"

    port = Port()
    def setup():
        configure(port,KEY,"fake-token",dict(wifi_pass="fake-password", server_url="http://test", wifi_ssid="test"))
    if fail:
        with pytest.raises(RuntimeError):
            setup()
    else:
        setup()
        assert port.command == b"reboot"
    captured = capsys.readouterr()
    for secret in ("fake-password","fake-token"):
        assert secret not in captured.out+captured.err


def test_flash_preserves_nvs():
    data = bytearray(0x11000)
    with pytest.raises(ValueError):
        split(data)
    struct.pack_into("<HBBII16s",data,0x8000,0x50aa,1,2,0x9000,0x5000,b"nvs")
    assert split(data)==[(0,data[:0x9000]),(0xe000,data[0xe000:])]


def scenario():
    clock = Clock()
    b = Button(lambda *_: response(status),clock)
    for clock.ms, action, status in json.loads((HERE/"faults.json").read_text()):
        if action<0:
            b.reboot()
        elif action:
            b.press()
        b.tick()
    assert not b.queue
    return b.trace


def test_faults():
    trace = scenario()
    assert [e[3] for e in trace if e[2]==1 and e[1]==1]==[0,0,150,450,1050]
    assert [e[2] for e in trace if e[0]=="drop"]==[2,3,4]
    assert trace[-1]==("send",2,1,5400)


@pytest.mark.skipif(not shutil.which("g++"), reason="g++ unavailable, B7 switch and B14 run on Ubuntu CI")
def test_b14_host(tmp_path):
    generate(tmp_path/"defaults_gen.h","123abcd")
    exe = tmp_path/"host"
    src = BASE/"FireDrillButton/src"
    subprocess.run(["g++","-std=c++17","-Wall","-Wextra","-Werror","-I",str(tmp_path),
                    "-I",str(src),str(HERE/"host.cpp"),"-o",str(exe)],check=True)
    output = subprocess.check_output([exe,HERE/"faults.json"],text=True)
    assert output.splitlines()==[" ".join(map(str,e)) for e in scenario()]
