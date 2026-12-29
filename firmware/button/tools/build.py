import subprocess
from gen_defaults import BASE, generate
from flash import split


def main():
    generate()
    out = BASE / "build"
    target = out / "FireDrillButton.merged.bin"
    target.unlink(missing_ok=True)
    subprocess.run(["arduino-cli", "compile", "--fqbn", "esp32:esp32:XIAO_ESP32C3",
                    "--output-dir", str(out), str(BASE / "FireDrillButton")], check=True)
    merged = out / "FireDrillButton.ino.merged.bin"
    if merged.exists():
        merged.replace(target)
    if not target.is_file():
        raise SystemExit("Missing merged firmware")
    split(target.read_bytes())


if __name__ == "__main__":
    main()
