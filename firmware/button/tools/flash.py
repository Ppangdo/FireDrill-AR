"""Flash a default C3 merged image without writing the NVS partition."""
import argparse
from pathlib import Path
import struct
import subprocess
import sys
import tempfile


def split(data):
    # ESP32-C3 Arduino default partition table. Refuse unknown layouts.
    for pos in range(0x8000, 0x9000, 32):
        magic, kind, subtype, start, size, label = struct.unpack_from("<HBBII16s", data, pos)
        if magic != 0x50AA:
            break
        if (kind, subtype, label.rstrip(b"\0")) == (1, 2, b"nvs"):
            end = start + size
            if start == 0x9000 and end == 0xe000 and len(data) > 0x10000:
                return [(0, data[:start]), (end, data[end:])]
    raise ValueError("Unexpected partition layout, refusing to overwrite NVS")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", required=True)
    parser.add_argument("--bin", required=True, type=Path)
    args = parser.parse_args()
    command = [sys.executable, "-m", "esptool", "--chip", "esp32c3",
               "--port", args.port, "write_flash"]
    with tempfile.TemporaryDirectory() as folder:
        for offset, segment in split(args.bin.read_bytes()):
            path = Path(folder) / f"{offset}.bin"
            path.write_bytes(segment)
            command.extend([hex(offset), str(path)])
        subprocess.run(command, check=True)


if __name__ == "__main__":
    main()
