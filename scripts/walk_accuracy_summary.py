"""Walk accuracy check (SPEC_MOBILE 4.6, PLAN M2) from the phone's diagnostic log and the tape measurements.

On the phone: menu > "보행 정확도 (M2 측정)". Align A/B, wear, confirm the door outline, then record a mark
(short VOL+) right after the alignment, at the corridor end and back at the start. At every mark a helper tapes the
distance between 3 outline corners or handle dots (not used for the alignment) and the real ones.

    adb pull /sdcard/Android/data/com.firedrill.mobile/files/diag out/diag
    python scripts/walk_accuracy_summary.py out/diag/<session>.jsonl --template out/diag/<session>.tape.csv
    (fill in error_cm, one row per mark and target)
    python scripts/walk_accuracy_summary.py out/diag/<session>.jsonl --tape out/diag/<session>.tape.csv

Pass: mean of the 9 values <= 30 cm (decided 11/24). The report also gives the maximum, the mean per mark, and right
after the alignment (registration and alignment quality) apart from after walking (tracking drift), as 4.6 asks.
"""
from __future__ import annotations

import argparse
import csv
import json
import statistics
from pathlib import Path

LIMIT_CM = 30.0  # SPEC_MOBILE 4.6 [확정, 계획서]: mean error of the 9 values
FPS_MIN = 29.5  # SPEC_MOBILE 1, 11 [결정 11/24, 12/07]: keep the camera's 30 fps. The screen is locked to it,
#                 so the mean sits just under 30 (S26: 29.96)
HITCH_MS = 50.0  # a frame longer than 1.5 frames at 30 fps is a visible hitch
TAPE_FIELDS = ["mark", "target", "error_cm", "method", "note"]


def load_diag(path: Path) -> list[dict]:
    lines = []
    with path.open(encoding="utf-8-sig") as stream:
        for n, raw in enumerate(stream, 1):
            if not raw.strip():
                continue
            try:
                lines.append(json.loads(raw))
            except json.JSONDecodeError as e:
                # The app may be killed mid-line: keep what was written before it.
                raise SystemExit(f"{path}:{n}: not JSON ({e}). Remove the broken last line and retry.") from e
    return lines


def of_type(lines: list[dict], kind: str) -> list[dict]:
    return [line for line in lines if line["type"] == kind]


def walk_summary(lines: list[dict]) -> dict:
    """Session, duration, distance, tracking losses and jumps, alignments, sample spacing."""
    session = next((line["data"] for line in lines if line["type"] == "session"), {})
    samples = of_type(lines, "sample")
    gaps = [b["t_s"] - a["t_s"] for a, b in zip(samples, samples[1:])]
    walked = max((line["data"].get("walked_m", 0.0) for line in lines if isinstance(line.get("data"), dict)), default=0.0)
    aligns = of_type(lines, "align")
    fps = [s["data"]["fps"] for s in samples if "fps" in s["data"]]
    slowest = [s["data"]["max_frame_ms"] for s in samples if "max_frame_ms" in s["data"]]
    return {
        "session": lines[0]["session"] if lines else None,
        "building_id": session.get("building_id"),
        "wearable": session.get("wearable"),
        "walk_check": session.get("walk_check"),
        "duration_s": round(lines[-1]["t_s"] - lines[0]["t_s"], 1) if lines else 0.0,
        "walked_m": round(walked, 2),
        "samples": len(samples),
        "sample_gap_s": round(statistics.median(gaps), 3) if gaps else None,
        "tracking_losses": sum(1 for t in of_type(lines, "track") if not t["data"]["tracking"]),
        "jumps": len(of_type(lines, "jump")),
        "alignments": sum(1 for a in aligns if a["data"]["ok"]),
        "rejected_alignments": sum(1 for a in aligns if not a["data"]["ok"]),
        "door_check_rejects": len(of_type(lines, "reject")),
        "confirms": len(of_type(lines, "confirm")),
        "fps_mean": round(statistics.fmean(fps), 1) if fps else None,
        "fps_min": min(fps) if fps else None,
        "max_frame_ms": max(slowest) if slowest else None,
        "fps_samples": len(fps),
        "hitch_samples": sum(1 for ms in slowest if ms > HITCH_MS),
    }


def marks(lines: list[dict]) -> list[dict]:
    out = []
    for line in of_type(lines, "mark"):
        d = line["data"]
        out.append({
            "mark": d["index"], "t_s": line["t_s"], "alignment": d["alignment"], "tracking": d["tracking"],
            "since_confirm_m": d["since_confirm_m"], "since_confirm_s": d["since_confirm_s"],
            "walked_m": d["walked_m"], "cam": d["cam"],
        })
    return out


def mark_warnings(found: list[dict]) -> list[str]:
    warnings = []
    if len(found) < 3:
        warnings.append(f"기록이 {len(found)}개입니다. 4.6은 정렬 직후·복도 끝·출발점 3시점을 잽니다.")
    generations = sorted({m["alignment"] for m in found})
    if len(generations) > 1:
        warnings.append(f"기록 사이에 다시 정렬했습니다(정렬 {generations}). 이동 후 오차는 같은 정렬 안에서만 비교합니다.")
    return warnings


def write_template(found: list[dict], path: Path, per_mark: int = 3) -> None:
    with path.open("w", encoding="utf-8", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=TAPE_FIELDS)
        writer.writeheader()
        for m in found:
            for _ in range(per_mark):
                writer.writerow({"mark": m["mark"], "target": "", "error_cm": "", "method": "tape", "note": ""})


def load_tape(path: Path) -> list[dict]:
    rows = []
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for n, row in enumerate(csv.DictReader(stream), 2):
            if not (row.get("error_cm") or "").strip():
                continue  # template row not measured
            try:
                rows.append({"mark": int(row["mark"]), "target": (row.get("target") or "").strip(),
                             "error_cm": float(row["error_cm"])})
            except (KeyError, ValueError) as e:
                raise SystemExit(f"{path}:{n}: needs mark (number) and error_cm (cm): {row}") from e
    return rows


def _stats(values: list[float]) -> dict:
    return {"n": len(values), "mean_cm": round(statistics.fmean(values), 1) if values else None,
            "max_cm": max(values) if values else None}


def accuracy(found: list[dict], tape: list[dict], limit_cm: float = LIMIT_CM) -> dict:
    """4.6: all values, mean per mark, right after the alignment (first mark) vs after walking (later marks)."""
    known = {m["mark"] for m in found}
    unknown = sorted({r["mark"] for r in tape} - known)
    first = min(known) if known else None
    by_mark = {}
    for r in tape:
        by_mark.setdefault(r["mark"], []).append(r["error_cm"])
    values = [r["error_cm"] for r in tape]
    overall = _stats(values)
    warnings = mark_warnings(found)
    if unknown:
        warnings.append(f"로그에 없는 기록 번호가 줄자 표에 있습니다: {unknown}")
    if len(values) != 9:
        warnings.append(f"값이 {len(values)}개입니다. 4.6 판정은 3곳 × 3시점 = 9개입니다.")
    targets = {}
    for r in tape:
        if r["target"]:
            targets.setdefault(r["target"], set()).add(r["mark"])
    uneven = sorted(t for t, ms in targets.items() if ms != (known & {r["mark"] for r in tape}))
    if uneven:
        warnings.append(f"모든 시점에서 재지 않은 대상: {uneven}")
    return {
        "overall": overall,
        "per_mark": {m: _stats(v) for m, v in sorted(by_mark.items())},
        "after_alignment": _stats(by_mark.get(first, [])),
        "after_walking": _stats([v for m, vs in by_mark.items() if m != first for v in vs]),
        "limit_cm": limit_cm,
        "passed": overall["mean_cm"] is not None and overall["mean_cm"] <= limit_cm and len(values) >= 9,
        "warnings": warnings,
    }


def report(summary: dict, found: list[dict], result: dict | None) -> str:
    out = [f"세션 {summary['session']} ({summary['building_id']}) 착용={summary['wearable']} "
           f"측정모드={summary['walk_check']}",
           f"  {summary['duration_s']}초, {summary['walked_m']} m 걸음, 표본 {summary['samples']}개"
           f"(간격 중앙값 {summary['sample_gap_s']}초), 추적 상실 {summary['tracking_losses']}회, "
           f"위치 점프 {summary['jumps']}회, 정렬 {summary['alignments']}회(거부 {summary['rejected_alignments']}, "
           f"문틀 불일치 {summary['door_check_rejects']})"]
    if summary["fps_mean"] is not None:
        ok = "통과" if summary["fps_mean"] >= FPS_MIN else "미달"
        out.append(f"  화면 평균 {summary['fps_mean']} fps (최저 표본 {summary['fps_min']}, 가장 긴 프레임 "
                   f"{summary['max_frame_ms']} ms, {HITCH_MS:g} ms 넘는 프레임이 있던 표본 "
                   f"{summary['hitch_samples']}/{summary['fps_samples']}) → {ok} (기준 평균 ≥ {FPS_MIN:g} fps)")
    for m in found:
        out.append(f"  기록 {m['mark']}: t={m['t_s']}초, 정렬 #{m['alignment']}, 정렬 뒤 {m['since_confirm_m']} m · "
                   f"{m['since_confirm_s']}초, 카메라(건물) {m['cam']}")
    if result is None:
        out.extend("  ! " + w for w in mark_warnings(found))
        return "\n".join(out)
    o = result["overall"]
    out.append(f"오차 {o['n']}개: 평균 {o['mean_cm']} cm, 최대 {o['max_cm']} cm → "
               + ("통과" if result["passed"] else "미통과") + f" (기준 평균 ≤ {result['limit_cm']:g} cm)")
    for m, s in result["per_mark"].items():
        out.append(f"  기록 {m}: {s['n']}개, 평균 {s['mean_cm']} cm, 최대 {s['max_cm']} cm")
    a, w = result["after_alignment"], result["after_walking"]
    out.append(f"  정렬 직후(등록·정렬 품질): 평균 {a['mean_cm']} cm / 이동 후(추적 누적): 평균 {w['mean_cm']} cm")
    out.extend("  ! " + x for x in result["warnings"])
    return "\n".join(out)


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("diag", type=Path, help="diag/<session>.jsonl pulled from the phone")
    parser.add_argument("--tape", type=Path, help="CSV mark,target,error_cm[,method,note]")
    parser.add_argument("--template", type=Path, help="write an empty tape CSV (3 rows per mark) and stop")
    parser.add_argument("--limit-cm", type=float, default=LIMIT_CM)
    parser.add_argument("--json", action="store_true", help="print the numbers as JSON")
    args = parser.parse_args(argv)
    lines = load_diag(args.diag)
    found = marks(lines)
    if args.template:
        write_template(found, args.template)
        print(f"{args.template}: {len(found)}개 기록 × 3행. error_cm을 채운 뒤 --tape로 다시 실행하세요.")
        return 0
    summary = walk_summary(lines)
    result = accuracy(found, load_tape(args.tape), args.limit_cm) if args.tape else None
    if args.json:
        print(json.dumps({"walk": summary, "marks": found, "accuracy": result}, ensure_ascii=False, indent=2))
    else:
        print(report(summary, found, result))
    return 0 if result is None or result["passed"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
