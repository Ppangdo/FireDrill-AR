"""I2 scan frame <-> I3 building frame. Inputs are never mutated."""
from copy import deepcopy
from math import atan2, degrees, hypot

from ..refs import load_tools
from ..settings import REPO_DIR

ref, _ = load_tools(REPO_DIR / "contracts/tools")


class Frame:
    def __init__(self, a, b, decimals=ref.DECIMALS):
        self.x, self.y, self.z = a
        dx, dz = b[0] - self.x, b[2] - self.z
        self.length = hypot(dx, dz)
        if not self.length:
            raise ValueError("A와 B가 같은 위치입니다")
        self.c, self.s = dz / self.length, dx / self.length
        self.angle = degrees(atan2(dx, dz))
        self.decimals = decimals

    def number(self, value):
        return round(value, self.decimals)

    def forward(self, p):
        x, z = p[0] - self.x, p[-1] - self.z
        result = [self.c*x - self.s*z, self.s*x + self.c*z]
        if len(p) == 3:
            result.insert(1, p[1] - self.y)
        return list(map(self.number, result))

    def inverse(self, p):
        x, z = p[0], p[-1]
        result = [self.x + self.c*x + self.s*z, self.z - self.s*x + self.c*z]
        if len(p) == 3:
            result.insert(1, p[1] + self.y)
        return result

    def convert(self, fm, scenario, inverse=False):
        fm, sc = deepcopy((fm, scenario))
        point = self.inverse if inverse else self.forward
        for zone in fm["zones"]:
            zone["polygon"] = list(map(point, zone["polygon"]))
            if zone.get("spawn"):
                zone["spawn"] = point(zone["spawn"])
        for edge in fm["edges"]:
            for key in ("jamb_left", "jamb_right", "handle"):
                if edge.get(key):
                    edge[key] = point(edge[key])
            if edge.get("top_y") is not None:
                y = edge["top_y"]
                edge["top_y"] = y + self.y if inverse else self.number(y - self.y)
        for item in [*fm["objects"], *fm["npcs"], fm["fire"]]:
            if item and item.get("pos"):
                item["pos"] = point(item["pos"])
        for key in ("player_spawn", "retry_spawn"):
            if key in sc:
                spawn = sc[key]
                spawn["pos"] = point(spawn["pos"])
                yaw = spawn["yaw"]
                spawn["yaw"] = yaw + self.angle if inverse else self.number(yaw - self.angle)
        for npc in sc["npcs"]:
            npc["spawn"] = point(npc["spawn"])
        return fm, sc


def frame(state):
    corners = {c["id"]: c["pos"] for c in state["draft"]["corners"]}
    return Frame(*(corners[state["anchor_corners"][k]] for k in "AB"))


def to_building(work):
    """Build one upload from scan-space edits, without leaking UI or I4 fields."""
    result = deepcopy(work)
    if "editor_state" in work:
        basis = frame(work["editor_state"])
        fm, sc = basis.convert(work["floor_map"], work["scenarios"][0])
        for key in ("walls", "corners", "hints", "notes", "frame", "source"):
            fm.pop(key, None)
        for item in [*fm["zones"], *fm["edges"]]:
            for key in ("floor_y", "scan_ref", "label_hint", "confidence"):
                item.pop(key, None)
        length = basis.number(basis.length)
        fm["anchors"]["baseline_m"] = length
        for key, z in (("A", 0), ("B", length)):
            fm["anchors"][key]["pos"] = [0, 0, z]
        result.update(floor_map=fm, scenarios=[sc])
    return {k: result[k] for k in ("schema_version", "name", "files", "floor_map",
                                    "scenarios", "editor_state") if k in result}


def make_bundle(draft, anchor_corners, name, floor_map_id, created_at, guides,
                scenario, objects, npcs, fire):
    """Assemble a new work item from an edited I2 draft and scan-space placements."""
    source = draft["source"]
    anchors = {key: dict(pos=[0, 0, 0], **guides[key]) for key in "AB"}
    files = list(dict.fromkeys(a["photo"] for a in anchors.values() if a["photo"]))
    fm = dict(schema_version=1, version=1, building_id=draft["building_id"],
              floor_map_id=floor_map_id, created_at=created_at,
              device=f"{source.get('device') or source['scanner']} via web-editor",
              anchors=anchors, zones=draft["zones"], edges=draft["edges"],
              objects=objects, npcs=npcs, fire=fire, checks=[])
    sc = {k: v for k, v in scenario.items() if k not in ("tutorial", "tuning_targets")}
    sc["building_id"] = fm["building_id"]
    return to_building(dict(schema_version=1, name=name, files=files, floor_map=fm,
                            scenarios=[sc], editor_state=dict(draft=draft, anchor_corners=anchor_corners)))


def reopen(bundle):
    work = deepcopy(bundle)
    if "editor_state" in work:
        basis = frame(work["editor_state"])
        fm, sc = basis.convert(work["floor_map"], work["scenarios"][0], inverse=True)
        work.update(floor_map=fm, scenarios=[sc])
    return work
