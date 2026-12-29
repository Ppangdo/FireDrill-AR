"""Reference floor_map -> zone_graph conversion and reference checks (SPEC_MOBILE 4.3).

Mirror of unity/Assets/FireDrill/Core/FloorMap/FloorMapConverter.cs. Both must give the same
zone graph and report the same field paths. Issues are (path, code, level, message) tuples; map paths start
with "$", scenario paths with "scenario".

    uv run --project server python contracts/tools/ref_floor_map.py [floor_map.json]
"""
from __future__ import annotations

import json
import math
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
EXAMPLE = ROOT / "contracts" / "examples" / "floor_map.demo_3f.json"

ANCHOR_TOLERANCE_M = 1e-3  # A must be the origin and B must sit on +Z at baseline_m
DECIMALS = 4  # converted centre/width are rounded to 0.1 mm


def _r(v: float) -> float:
    v = round(v, DECIMALS)
    return 0.0 if v == 0 else v


def polygon_area(poly) -> float:
    """Signed shoelace area on [x, z]; positive = counter-clockwise seen from above."""
    s = 0.0
    for i in range(len(poly)):
        x1, z1 = poly[i]
        x2, z2 = poly[(i + 1) % len(poly)]
        s += x1 * z2 - x2 * z1
    return s / 2


def contains(poly, x: float, z: float) -> bool:
    """Even-odd containment; points on the boundary count as inside."""
    inside = False
    n = len(poly)
    for i in range(n):
        x1, z1 = poly[i]
        x2, z2 = poly[(i + 1) % n]
        cross = (x2 - x1) * (z - z1) - (z2 - z1) * (x - x1)
        if abs(cross) < 1e-9 and min(x1, x2) - 1e-9 <= x <= max(x1, x2) + 1e-9 and min(z1, z2) - 1e-9 <= z <= max(z1, z2) + 1e-9:
            return True
        if (z1 > z) != (z2 > z):
            xi = x1 + (z - z1) * (x2 - x1) / (z2 - z1)
            if x < xi:
                inside = not inside
    return inside


def zone_at(fm, x: float, z: float):
    for zone in fm["zones"]:
        if contains(zone["polygon"], x, z):
            return zone["id"]
    return None


Issue = tuple[str, str, str, str]


def _dupes(items, path: str, issues):
    seen = set()
    for i, it in enumerate(items):
        if it["id"] in seen:
            issues.append((f"{path}[{i}].id", "schema_invalid", "error", f'duplicate id "{it["id"]}"'))
        seen.add(it["id"])


def _legacy_checks(fm) -> list[Issue]:
    """Reference checks inside one floor map. Empty list = can be converted and saved."""
    issues: list[Issue] = []
    zones = {z["id"] for z in fm["zones"]}
    edges = {e["id"] for e in fm["edges"]}
    objects = {o["id"] for o in fm["objects"]}
    for key in ("zones", "edges", "objects", "npcs"):
        _dupes(fm[key], f"$.{key}", issues)

    a, b, base = fm["anchors"]["A"]["pos"], fm["anchors"]["B"]["pos"], fm["anchors"]["baseline_m"]
    if any(abs(v) > ANCHOR_TOLERANCE_M for v in a):
        issues.append(("$.anchors.A.pos", "schema_invalid", "error", "A is the origin and must be [0, 0, 0]"))
    if abs(b[0]) > ANCHOR_TOLERANCE_M or abs(b[1]) > ANCHOR_TOLERANCE_M or abs(b[2] - base) > ANCHOR_TOLERANCE_M:
        issues.append(("$.anchors.B.pos", "schema_invalid", "error", f"B must be [0, 0, baseline_m={base}]"))

    for i, z in enumerate(fm["zones"]):
        if polygon_area(z["polygon"]) <= 0:
            issues.append((f"$.zones[{i}].polygon", "schema_invalid", "error", "must be counter-clockwise seen from above (positive area)"))
    if not any(z["type"] == "exit" for z in fm["zones"]):
        issues.append(("$.zones", "no_exit", "error", "needs at least one zone of type exit"))

    for i, e in enumerate(fm["edges"]):
        p = f"$.edges[{i}]"
        for side in ("from", "to"):
            if e[side] not in zones:
                issues.append((f"{p}.{side}", "edge_side_missing", "error", f'unknown zone "{e[side]}"'))
        if e["from"] == e["to"]:
            issues.append((f"{p}.to", "edge_same_zone", "error", "an edge must join two different zones"))
        sfh = e.get("side_from_handle")
        if sfh is not None and sfh not in (e["from"], e["to"]):
            issues.append((f"{p}.side_from_handle", "edge_side_missing", "error", f'"{sfh}" is not one of the edge\'s zones'))
        l, r = e["jamb_left"], e["jamb_right"]
        if math.hypot(r[0] - l[0], r[2] - l[2]) <= 0:
            issues.append((f"{p}.jamb_right", "schema_invalid", "error", "must differ from jamb_left on the floor"))
        top = e.get("top_y")
        if top is not None and top <= max(l[1], r[1]):
            issues.append((f"{p}.top_y", "schema_invalid", "error", "must be above both jamb points"))

    for i, o in enumerate(fm["objects"]):
        if o["zone"] not in zones:
            issues.append((f"$.objects[{i}].zone", "schema_invalid", "error", f'unknown zone "{o["zone"]}"'))
    for i, n in enumerate(fm["npcs"]):
        if n["zone"] not in zones:
            issues.append((f"$.npcs[{i}].zone", "schema_invalid", "error", f'unknown zone "{n["zone"]}"'))
    if fm["fire"]["origin_zone"] not in zones:
        issues.append(("$.fire.origin_zone", "schema_invalid", "error", f'unknown zone "{fm["fire"]["origin_zone"]}"'))
    known = zones | edges | objects
    for i, c in enumerate(fm["checks"]):
        if c["target"] not in known:
            issues.append((f"$.checks[{i}].target", "schema_invalid", "error", f'unknown id "{c["target"]}"'))
    return issues


def _segments(poly):
    return zip(poly, poly[1:] + poly[:1])


def _distance(x, z, poly):
    def distance(a, b):
        dx, dz = b[0] - a[0], b[1] - a[1]
        length2 = dx * dx + dz * dz
        t = ((x - a[0]) * dx + (z - a[1]) * dz) / length2 if length2 else 0
        t = max(0, min(1, t))
        return math.hypot(x - a[0] - t * dx, z - a[1] - t * dz)
    return min(distance(a, b) for a, b in _segments(poly))


def _overlap(a, b):
    """Vertical slabs split at vertices and crossings. Within a slab the
    intersection length is linear, even for concave simple polygons."""
    for axis in (0, 1):
        u, v = [p[axis] for p in a], [p[axis] for p in b]
        if max(min(u), min(v)) >= min(max(u), max(v)):
            return 0

    def lines(poly):
        for (x, z), (u, v) in _segments(poly):
            if x != u:
                slope = (v - z) / (u - x)
                yield min(x, u), max(x, u), slope, z - slope * x

    left, right = list(lines(a)), list(lines(b))
    cuts = {x for x, _ in a + b}
    for lo, hi, m, c in left:
        for l2, h2, n, d in right:
            if m != n:
                x = (d - c) / (m - n)
                if max(lo, l2) < x < min(hi, h2):
                    cuts.add(x)

    def spans(lines, x):
        zs = sorted(m * x + c for lo, hi, m, c in lines if lo < x < hi)
        return list(zip(zs[::2], zs[1::2]))

    area = 0
    cuts = sorted(cuts)
    for lo, hi in zip(cuts, cuts[1:]):
        x = (lo + hi) / 2
        first, second = spans(left, x), spans(right, x)
        area += (hi - lo) * sum(max(0, min(v, t) - max(u, s))
                                for u, v in first for s, t in second)
    return area


def check(fm, min_baseline_m=0, edge_zone_snap_m=math.inf, zone_overlap_m2=0) -> list[Issue]:
    issues = _legacy_checks(fm)
    zones = {z["id"]: z["polygon"] for z in fm["zones"]}
    adj = {key: set() for key in zones}
    exits = {z["id"] for z in fm["zones"] if z["type"] == "exit"}
    if fm["anchors"]["baseline_m"] < min_baseline_m:
        issues.append(("$.anchors.baseline_m", "baseline_short", "error", "baseline is too short"))
    for i, e in enumerate(fm["edges"]):
        path = f"$.edges[{i}]"
        if e["type"] == "door" and e.get("handle") is None:
            issues.append((path + ".handle", "door_handle_missing", "error", "door needs a handle"))
        u, v = e["from"], e["to"]
        if u in zones and v in zones and u != v:
            adj[u].add(v)
            adj[v].add(u)
            l, r = e["jamb_left"], e["jamb_right"]
            x, z = (l[0] + r[0]) / 2, (l[2] + r[2]) / 2
            if any(_distance(x, z, zones[k]) > edge_zone_snap_m for k in (u, v)):
                issues.append((path, "edge_far_from_zones", "error", "edge centre too far from zone boundary"))

    def reachable(start):
        seen, stack = set(start), list(start)
        while stack:
            for nxt in adj[stack.pop()] - seen:
                stack.append(nxt)
                seen.add(nxt)
        return seen

    connected = reachable([next(iter(zones))]) if zones else set()
    safe = reachable(exits)
    for i, zone in enumerate(fm["zones"]):
        path, poly = f"$.zones[{i}]", zone["polygon"]
        if zone["type"] not in ("room", "corridor", "stair", "elevator_lobby", "exit", "refuge"):
            issues.append((path + ".type", "zone_type_unknown", "error", "unknown zone type"))
        if zone["id"] not in connected:
            issues.append((path, "zone_unreachable", "error", "unreachable from first zone"))
        if exits and zone["id"] not in safe:
            issues.append((path, "no_exit_path", "error", "no path to an exit"))
        if "spawn" in zone and not contains(poly, zone["spawn"][0], zone["spawn"][2]):
            issues.append((path + ".spawn", "spawn_outside", "error", "spawn outside zone"))
        for other in fm["zones"][:i]:
            if _overlap(poly, other["polygon"]) > zone_overlap_m2:
                issues.append((path + ".polygon", "zone_overlap", "error", f'overlaps {other["id"]}'))
    return issues


def check_scenario(fm, scenario) -> list[Issue]:
    """Everything the scenario needs must exist in the map (SPEC_MOBILE 4.3)."""
    issues: list[Issue] = []
    zones = {z["id"] for z in fm["zones"]}
    edges = {e["id"] for e in fm["edges"]}
    objects = {o["id"] for o in fm["objects"]}
    npcs = {n["id"] for n in fm["npcs"]}
    openings = {e["id"] for e in fm["edges"] if e["type"] != "door"}

    def zone(path, zid):
        if zid not in zones:
            issues.append((path, "schema_invalid", "error", f'unknown zone "{zid}"'))

    def edge(path, eid):
        if eid not in edges:
            issues.append((path, "schema_invalid", "error", f'unknown edge "{eid}"'))

    def door(path, eid):
        edge(path, eid)
        if eid in openings:
            issues.append((path, "schema_invalid", "error", f'"{eid}" is an opening, not a door'))

    if scenario["building_id"] != fm["building_id"]:
        issues.append(("scenario.building_id", "bundle_floor_mismatch", "error", f'"{scenario["building_id"]}" is not the map building "{fm["building_id"]}"'))
    for key in ("player_spawn", "retry_spawn"):
        if key in scenario:
            pos = scenario[key]["pos"]
            if zone_at(fm, pos[0], pos[2]) is None:
                issues.append((f"scenario.{key}.pos", "spawn_outside", "error", "is not inside any zone"))
    origin = scenario["fire"]["origin_zone"]
    zone("scenario.fire.origin_zone", origin)
    if fm["fire"]["origin_zone"] != origin:
        issues.append(("$.fire.origin_zone", "schema_invalid", "error", f'"{fm["fire"]["origin_zone"]}" differs from scenario.fire.origin_zone "{origin}"'))
    for eid in scenario["initial_doors"]:
        door(f"scenario.initial_doors.{eid}", eid)
    for i, eid in enumerate(scenario["blocked_edges"]):
        edge(f"scenario.blocked_edges[{i}]", eid)
    for i, ev in enumerate(scenario.get("door_events", [])):
        door(f"scenario.door_events[{i}].edge", ev["edge"])
    for i, n in enumerate(scenario["npcs"]):
        if "home_zone" in n:
            zone(f"scenario.npcs[{i}].home_zone", n["home_zone"])
        if zone_at(fm, n["spawn"][0], n["spawn"][2]) is None:
            issues.append((f"scenario.npcs[{i}].spawn", "spawn_outside", "error", "is not inside any zone"))
        if n["id"] not in npcs:
            issues.append(("$.npcs", "schema_invalid", "error", f'missing "{n["id"]}" required by scenario.npcs[{i}]'))
    for i, t in enumerate(scenario.get("tuning_targets", [])):
        zone(f"scenario.tuning_targets[{i}].zone", t["zone"])
    tut = scenario.get("tutorial")
    if tut:
        if tut["errand_object"] not in objects:
            issues.append(("scenario.tutorial.errand_object", "schema_invalid", "error", f'unknown object "{tut["errand_object"]}"'))
        zone("scenario.tutorial.return_zone", tut["return_zone"])
    return issues


def anchor_clearance(fm, min_anchor_to_door: float) -> list[Issue]:
    """Edges whose jamb points lie within min_anchor_to_door of A or B (horizontal).
    Such an edge only repeats the alignment, so it cannot serve as an independent check."""
    base = fm["anchors"]["baseline_m"]
    near = []
    for i, e in enumerate(fm["edges"]):
        for side in ("jamb_left", "jamb_right"):
            x, _, z = e[side]
            d = min(math.hypot(x, z), math.hypot(x, z - base))
            if d < min_anchor_to_door:
                near.append((f"$.edges[{i}].{side}", "anchor_near_door", "warn", f"{d:.2f} m from an anchor (< {min_anchor_to_door} m)"))
    return near


def to_zone_graph(fm) -> dict:
    """center = jamb midpoint [x, z], width = horizontal jamb distance, wall_axis = nearer axis of the jambs."""
    issues = _legacy_checks(fm)
    if issues:
        raise ValueError("; ".join(f"{p}: {m}" for p, _, _, m in issues))
    zones = []
    for z in fm["zones"]:
        out = {k: z[k] for k in ("id", "type", "name", "polygon", "ceiling_h")}
        if "spawn" in z:
            out["spawn"] = z["spawn"]
        out["objects"] = [{"id": o["id"], "kind": o["kind"], "pos": o["pos"]} for o in fm["objects"] if o["zone"] == z["id"]]
        zones.append(out)
    edges = []
    for e in fm["edges"]:
        l, r = e["jamb_left"], e["jamb_right"]
        dx, dz = r[0] - l[0], r[2] - l[2]
        out = {
            "id": e["id"], "from": e["from"], "to": e["to"], "type": e["type"],
            "width": _r(math.hypot(dx, dz)),
            "center": [_r((l[0] + r[0]) / 2), _r((l[2] + r[2]) / 2)],
            "wall_axis": "x" if abs(dx) >= abs(dz) else "z",
        }
        if "door_open" in e:
            out["door_open"] = e["door_open"]
        out["handle"] = e.get("handle")
        if "side_from_handle" in e:
            out["side_from_handle"] = e["side_from_handle"]
        edges.append(out)
    return {
        "schema_version": 1,
        "building_id": fm["building_id"],
        "version": fm["version"],
        "anchors": {"A": fm["anchors"]["A"]["pos"], "B": fm["anchors"]["B"]["pos"]},
        "zones": zones,
        "edges": edges,
    }


if __name__ == "__main__":
    path = Path(sys.argv[1]) if len(sys.argv) > 1 else EXAMPLE
    print(json.dumps(to_zone_graph(json.loads(path.read_text(encoding="utf-8"))), ensure_ascii=False, indent=2))
