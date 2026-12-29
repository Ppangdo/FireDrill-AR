"""Run the repository's three reference checks without starting the server."""
import json
import sys
from pathlib import Path

from ..issues import issue, reference_issue
from ..refs import bundle_validator
from ..settings import Settings
from .to_building import ref


def check(bundle):
    cfg = Settings(_env_file=None)
    validator = bundle_validator(cfg.contracts_tools_dir.parent / "schemas")
    errors = [issue(bundle, err.json_path, "schema_invalid").model_dump()
              for err in validator.iter_errors(bundle)]
    if errors:
        return errors
    fm = bundle["floor_map"]
    issues = ref.check(fm, cfg.alignment["min_baseline_m"], cfg.maps_edge_zone_snap_m,
                       cfg.maps_zone_overlap_m2)
    issues += ref.check_scenario(fm, bundle["scenarios"][0])
    issues += ref.anchor_clearance(fm, cfg.alignment["min_anchor_to_door_m"])
    return [reference_issue(bundle, item).model_dump() for item in issues]


if __name__ == "__main__":
    print(json.dumps(check(json.loads(Path(sys.argv[1]).read_text(encoding="utf8"))),
                     ensure_ascii=False, indent=2))
