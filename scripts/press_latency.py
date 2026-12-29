"""Read live SQLite measurements without modifying the server database."""
import argparse
import math
import sqlite3
from pathlib import Path
from statistics import median


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--db", type=Path, default=Path(__file__).resolve().parents[1] / "server/firedrill.db")
    parser.add_argument("--button")
    args = parser.parse_args()
    db = sqlite3.connect(args.db.resolve().as_uri() + "?mode=ro", uri=True)
    samples = {name: [] for name in ("A", "B", "A+B", "C estimate", "A+B+C estimate")}
    rows = db.execute("""
        SELECT received_mono, sent_mono, ack_mono, age_ms, prev_rtt_ms
        FROM presses JOIN button_state USING (button_id)
        WHERE source='button' AND routed=1 AND (? IS NULL OR button_id=?)
    """, (args.button, args.button))
    for received, sent, ack, age, rtt in rows:
        if sent is None or sent < received:
            continue
        samples["A"].append((sent - received) / 1e6)
        if age is not None and rtt is not None:
            samples["C estimate"].append(age + rtt / 2)
        if ack is None or ack < sent:
            continue
        samples["B"].append((ack - sent) / 1e6)
        total = (ack - received) / 1e6
        samples["A+B"].append(total)
        if age is not None and rtt is not None:
            samples["A+B+C estimate"].append(total + age + rtt / 2)
    db.close()
    print("ms. C uses the latest available RTT per button. Missing values excluded.")
    for name, values in samples.items():
        values.sort()
        n = len(values)
        print(name, "n=", n, (f"median={median(values):.3f} p95={values[math.ceil(.95*n)-1]:.3f} "
                             f"max={values[-1]:.3f}") if n else "n/a")


if __name__ == "__main__":
    main()
