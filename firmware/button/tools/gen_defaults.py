import json
import subprocess
from pathlib import Path

BASE = Path(__file__).resolve().parents[1]
ROOT = BASE.parents[1]
SOURCE = BASE / "config/button_defaults.json"
HEADER = BASE / "FireDrillButton/src/defaults_gen.h"
DEFAULTS = json.loads(SOURCE.read_text("utf8"))


def generate(path=HEADER, revision=None):
    if revision is None:
        revision = subprocess.check_output(
            ["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()[:7]
    lines = ["#pragma once", "#include <stdint.h>",
             f'inline constexpr char FW[] = "fdbtn-1.0.0+{revision}";',
             "struct Defaults {"]
    setters = []
    for key, value in DEFAULTS.items():
        name = key.split(".")[1]
        if isinstance(value, list):
            shape = f"[{len(value)}]" + ("[2]" if isinstance(value[0], list) else "")
            literal = json.dumps(value).replace("[", "{").replace("]", "}")
            lines.append(f"  uint32_t {name}{shape} = {literal};")
            setters.append(f'  if (!readTable(doc["over.{key}"], d.{name})) return false;')
        else:
            kind = "float" if isinstance(value, float) else ("int" if value < 0 else "uint32_t")
            lines.append(f"  {kind} {name} = {value};")
            setters.append(f'  if (!readValue(doc["over.{key}"], d.{name})) return false;')
    lines.extend(["};", "#ifdef BUTTON_OVERRIDES",
                  "inline bool knownOverride(const char *key) {",
                  *(f'  if (strcmp(key,"over.{key}")==0) return true;' for key in DEFAULTS),
                  "  return false;", "}",
                  "inline bool overrides(JsonDocument &doc, Defaults &d) {",
                  *setters, "  return true;", "}", "#endif"])
    path.write_text("\n".join(lines) + "\n", encoding="utf8", newline="\n")


if __name__ == "__main__":
    generate()
