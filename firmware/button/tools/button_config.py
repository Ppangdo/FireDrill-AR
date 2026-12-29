import argparse
import json
import os
import re
import time

from gen_defaults import BASE, DEFAULTS, ROOT


def tokens():
    value = os.getenv("BUTTON_TOKENS")
    env = ROOT / "server/.env"
    if value is None and env.exists():
        for line in env.read_text("utf8").splitlines():
            key, _, raw = line.partition("=")
            if key.strip() == "BUTTON_TOKENS":
                value = raw.split(" #")[0].strip().strip("'\"")
    return dict(pair.strip().split(":", 1) for pair in (value or "").split(",") if ":" in pair)


def configure(port, button, token, site):
    fields = {"button_id": button, "token": token}
    for key in ("server_url", "wifi_ssid", "wifi_pass", "static_ip", "gateway", "netmask"):
        fields[key] = site.get(key, "")
    if not re.fullmatch("btn_[a-z0-9_]+", button) or not token:
        raise ValueError
    if any("\n" in v or "\r" in v or "\0" in v for v in fields.values()):
        raise ValueError
    if not fields["server_url"].startswith("http://") or not fields["wifi_ssid"]:
        raise ValueError
    fields["server_url"] = fields["server_url"].rstrip("/")

    def send(line):
        port.write((line + "\n").encode())
        deadline = time.monotonic() + DEFAULTS["button.wifi_connect_timeout_s"] + 5
        while time.monotonic() < deadline:
            reply = port.readline().decode(errors="replace").strip()
            if reply == "ok" or reply.startswith("ok "):
                return reply
            if reply.startswith("err"):
                break
        raise RuntimeError

    send("setup")
    for key, value in fields.items():
        send(f"set {key} {value}")
    send("save")
    reply = send("test")
    match = re.fullmatch(r"ok (\d{3}) (-?\d+) (\d+)", reply)
    if not match:
        raise RuntimeError
    status, rssi, elapsed = map(int, match.groups())
    print(f"HTTP {status}, RSSI {rssi} dBm, {elapsed} ms")
    if rssi < DEFAULTS["button.rssi_warn_dbm"]:
        print("Weak signal")
    if not 200 <= status < 300:
        raise RuntimeError
    send("reboot")


def main():
    import serial
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", required=True)
    parser.add_argument("--button-id", required=True)
    args = parser.parse_args()
    try:
        site = json.loads((BASE / "config/site.local.json").read_text("utf8"))
        with serial.Serial(args.port, DEFAULTS["button.serial_baud"], timeout=1) as port:
            time.sleep(2)
            port.reset_input_buffer()
            configure(port, args.button_id, tokens()[args.button_id], site)
    except Exception:
        raise SystemExit("Configuration failed. Check site, token and serial connection.") from None


if __name__ == "__main__":
    main()
