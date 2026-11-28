"""Score complete operator-labelled holds. Start a fresh trial for each physical placement."""
import argparse
import json
from collections import defaultdict
from pathlib import Path
from statistics import mean

CONFIG = Path(__file__).resolve().parents[1] / "unity/Assets/FireDrill/Config/hand_probe.json"


def summarize(rows, config):
    trials = defaultdict(list)
    labels = config["labelsCm"]
    for row in rows:
        if row["labelCm"] in labels:
            trials[row["labelCm"], row["session"], row["trial"]].append(row)
    for cm in labels:
        groups = [group for (label, _, _), group in trials.items() if label == cm]
        samples = [r for group in groups for r in group]
        positives = sum(any(r["fired"] for r in group) for group in groups)
        expected = cm <= 100 * config["handle_check_radius_m"]
        count = len(groups)
        correct = positives if expected else count - positives
        spans = [(group[-1]["timestampNs"] - group[0]["timestampNs"]) / 1e9 for group in groups]
        intervals = sum(len(group)-1 for group in groups)
        yield dict(label_cm=cm, trials=count, observations=len(samples),
                   success_rate=correct/count if count else None,
                   false_positive_rate=positives/count if count and not expected else None,
                   miss_rate=(count-positives)/count if count and expected else None,
                   missing_depth_rate=mean(not r["depthValid"] for r in samples) if samples else None,
                   result_hz=intervals/sum(spans) if sum(spans)>0 else None,
                   mean_latency_ms=mean(r["latencyMs"] for r in samples) if samples else None)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("jsonl", type=Path)
    args = parser.parse_args()
    with args.jsonl.open(encoding="utf-8-sig") as stream:
        for result in summarize((json.loads(line) for line in stream if line.strip()),
                                json.loads(CONFIG.read_text(encoding="utf-8-sig"))):
            print(json.dumps(result))
