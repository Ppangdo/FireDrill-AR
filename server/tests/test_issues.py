import pytest

from app.issues import MESSAGES, issue


@pytest.mark.parametrize("path, words", [
    ("$.name", "이름"), ("$.floor_map.building_id", "건물 영문 이름"), ("$.floor_map.fire", "불 위치"),
    ("$.scenarios[0]", "출발점"), ("$.scenarios[0].fire.origin_zone", "불 위치"), ("$.scenarios[0].id", "시나리오 영문 이름"),
    ("$.floor_map.edges[0].top_y", "문 위 높이"), ("$.scenarios[0].door_events[0].edge", "문 사건"),
])
def test_schema_message_names_the_field(path, words):
    assert words in issue({}, path, "schema_invalid").message_ko


def test_other_paths_keep_the_general_message():
    assert issue({}, "$.floor_map.device", "schema_invalid").message_ko == MESSAGES["schema_invalid"]
