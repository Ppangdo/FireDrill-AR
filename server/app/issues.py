"""Translate reference issues and resolve editor selection IDs."""
import re

from .schemas import MapIssue

MESSAGES = {
    "edge_same_zone": "문 {target}의 양쪽 구역이 같습니다. 한쪽을 다른 구역으로 바꾸세요.",
    "edge_side_missing": "문 또는 통로의 양쪽 구역과 손잡이 방향을 확인하세요.",
    "no_exit": "출구 구역을 하나 이상 만드세요.",
    "anchor_near_door": "기준점과 문틀이 가깝습니다. 다른 문에서 정렬을 확인하세요.",
    "zone_unreachable": "첫 구역에서 이 구역으로 갈 수 없습니다. 연결을 확인하세요.",
    "no_exit_path": "이 구역에서 출구까지 갈 수 없습니다.",
    "edge_far_from_zones": "문이나 통로의 중심을 양쪽 구역 경계에 가깝게 옮기세요.",
    "zone_overlap": "다른 구역과 겹칩니다. 경계를 조정하세요.",
    "zone_type_unknown": "구역 종류를 선택하세요.",
    "door_handle_missing": "문 손잡이 위치를 지정하세요.",
    "baseline_short": "기준점 A와 B의 거리를 늘리세요.",
    "spawn_outside": "시작 위치를 구역 안으로 옮기세요.",
    "bundle_floor_mismatch": "맵과 시나리오의 건물 ID 및 기존 층의 건물 ID를 확인하세요.",
    "file_missing": "안내 사진이 빠졌습니다. 목록과 첨부 파일을 확인하세요.",
    "file_unlisted": "목록에 없는 사진이거나 두 번 첨부한 사진입니다.",
    "schema_invalid": "이 항목의 형식이나 참조 대상을 확인하세요.",
}


def target_at(bundle, path, message):
    value = bundle
    candidate = None
    for key, idx in re.findall(r"\.([^.[]+)|\[(\d+)\]", path):
        try:
            value = value[key] if key else value[int(idx)]
        except (IndexError, KeyError, TypeError, ValueError):
            break
        if isinstance(value, dict) and idx:
            item = value.get("id", value.get("target"))
            if isinstance(item, str) and item.startswith(("z_", "e_", "o_", "npc_", "c_")):
                candidate = item
    if path == "$.floor_map.npcs" and message.startswith('missing "'):
        candidate = message.split('"')[1]
    if ".initial_doors." in path:
        candidate = path.split(".initial_doors.")[-1]
    if not candidate and re.search(r"(blocked_edges\[\d+\]|\.edge|\.zone|\.origin_zone|\.return_zone|\.errand_object)$", path):
        candidate = value
    if isinstance(candidate, str) and re.fullmatch(r"(?:z|e|o|npc|c)_[a-z0-9_]+", candidate):
        return candidate
    return None


def issue(bundle, path, code, level="error", message=""):
    target = target_at(bundle, path, message)
    ko = MESSAGES[code].format(target=target or "") if code in MESSAGES else message
    return MapIssue(path=path, code=code, level=level, message_ko=ko, target=target)


def reference_issue(bundle, item):
    path, code, level, message = item
    if path.startswith("scenario."):
        path = "$.scenarios[0]" + path[len("scenario"):]
    else:
        path = "$.floor_map" + path[1:]
    return issue(bundle, path, code, level, message)

