# 계층 사이 인터페이스 (확정안 v1.4)

계층 L1~L6은 이 문서의 경계로만 맞닿는다. 이 문서와 계층 명세서가 다르면 **이 문서가 맞다**.

- **12/11 초안 → 확정안 v1**: 계층 명세서 6개의 "인터페이스 변경 요청" 64건을 모아 정했다. 요청마다 어떻게 처리했는지는 맨 끝 "요청 처리 결과"에 있다.
- **12/12 v1.1**: 계층 명세서를 v1에 맞춘 뒤 L2·L5·L6에 남은 작은 차이 13건을 정했다. 맨 끝 "v1.1에서 정한 것"에 있다.
- **12/17 v1.2**: 계층 명세서끼리 같은 응답을 다르게 적은 곳과 빈 곳 21건을 정하고, 계층 명세서 본문도 같이 고쳤다. 맨 끝 "v1.2에서 정한 것"에 있다.
- **12/28 v1.3**: 문 상태 확인을 손잡이 버튼에서 "문 앞에서 기다리기"로 바꿨다(D3). 맨 끝 "v1.3에서 정한 것"에 있다.
- **12/29 v1.4**: 연기를 서버 PC가 계산하고 폰은 받은 값을 그린다(D9). 새 경계 I15. 맨 끝 "v1.4에서 정한 것"에 있다.
- **사람 승인 전**이다. 승인되면 계약 파일(`contracts/schemas/`, `Core/Contracts/`, `Runtime/Contracts/`, `server/app/schemas.py`)로 옮기고, 이 문서는 그 파일들의 설명이 된다.
- "있음"은 지금 저장소 코드에 있는 것이고, "새로"는 만들 것이다.
- 수치는 코드에 쓰지 않는다. 설정 키 이름만 적고, 키 목록은 맨 끝 표에 있다.

## 0. 한눈에

```
 [외부 스캔기] --I1--> L1 맵 제작 --I3--> L2 서버 <--I5-- L3 IoT 버튼
                        (I2 내부)   <-I4-   |  ^  ^
                                            |  |  +--I10, I11-- L6 웹 화면
                                    I4, I6  |  | I8, I9, I12
                                            v  |
                                          L4 폰 앱 --I7, I13, I14--> L5 훈련 핵심
                                                   <--I8, I9, I14---

 [연기 계산기 (L5, 서버 PC)] <--I15--> L2 서버 <--I15--> L4 폰 앱 --I15--> L5 훈련 핵심
```

| 경계 | 만드는 쪽 → 받는 쪽 | 전송 | 형식 정의 (승인 후 계약 파일) | 상태 |
| --- | --- | --- | --- | --- |
| I1 스캔 파일 | 스캔기 → L1 | 파일 | 기존 RoomPlan 앱의 내보내기 파일 (L1이 앱 선정, X4) | 새로 |
| I2 맵 초안 | L1 변환기 → L1 편집기 | JSON | `floor_map_draft.schema.json` | 새로 |
| I3 맵 올리기·검사 | L1 → L2 | HTTP | `map_bundle.schema.json`, `map_issue` | 새로 |
| I4 맵 목록·내려받기 | L2 → L1, L4, L6 | HTTP | `map_bundle.schema.json` + `buttons` | 새로 |
| I5 버튼 신호 | L3 → L2 | HTTP | `button_press.schema.json`, `button_heartbeat.schema.json` | 새로 |
| I6 기물 작동 | L2 ↔ L4 | WebSocket | `WsObjectUsed`, `WsObjectUsedAck` | 새로 (연결은 있음) |
| I7 의도 | L4 → L5 | C# | `Intent`, `IInteractionSource` | 있음, 칸 추가 |
| I8 이벤트 로그 | L5 → L4 → L2 | C# / HTTP | `log_event.schema.json` | 있음, 선택 칸 추가 |
| I9 평가 결과 | L5 → L4 → L2 | C# / HTTP | `evaluation_result.schema.json` | 있음 |
| I10 레포트 조회 | L2 → L6 | HTTP | `report_list`, `report_detail`, `report_summary` | 새로 |
| I11 교관 명령·상태 | L6 ↔ L2 | HTTP | `server/app/schemas.py` | 일부 있음 |
| I12 훈련 세션 | L4 ↔ L2 | HTTP + WebSocket | `server/app/schemas.py` | 있음, 바뀜 |
| I13 공간·몸·분사 | L4 → L5 | C# | `ISpaceProvider`, `IPlayerRig`, `IContinuousSprayInput` | 있음 |
| I14 훈련 수명 | L4 ↔ L5 | C# | `ITrainingLifecycle`, `RunContext` | 새로 |
| I15 연기 값 | 연기 계산기(L5) ↔ L2 ↔ L4 → L5 | WebSocket / C# | `WsSmokePrepare`, `WsSmokeStop`, `WsSmokeReady`, `WsSmokeState`, `WsFireInput`, `ISmokeSource` | 새로 (v1.4) |

## 공통 규칙

- **ID**:
  - 기존 형식: 구역 `z_`, 문·통로 `e_`, 기물 `o_`, NPC `npc_`, 맵 `fm_`, 시나리오 `s_`
  - 새 형식: 버튼 `btn_[a-z0-9_]+`, 누름 `p_…`(서버가 만듦), 바닥 모서리 `c_…`(I2)
- **좌표**:
  - 기본은 건물 좌표다. 단위는 m이고, Unity 왼손 좌표에 y가 위다. A가 원점이고 B는 +Z 위에 있다.
  - I2만 "스캔 좌표"를 쓴다. 스캔 좌표는 스캔기 좌표를 **건물 좌표와 같은 손잡이(왼손, y 위)로 뒤집은 것**이다. 뒤집기는 L1 변환기가 한다.
- **시각**:
  - 훈련 안의 시각은 run 시작부터 잰 초(`t`)다.
  - 장치 사이의 시각은 서버 시각(ISO 8601)이다.
  - 버튼의 시계는 믿지 않는다. 버튼은 길이(ms)만 보낸다.
  - 화면이 "n초 전"을 낼 때도 서버 시각을 쓴다. 그래서 응답마다 `server_time`을 넣는다.
- **인증**:
  - 폰과 웹 화면은 기존 기기 토큰(`DEVICE_TOKENS`)을 쓴다.
  - 버튼은 `BUTTON_TOKENS`(`btn_id:token,...`)을 쓴다. 토큰이 경로의 버튼 것이 아니면 401 `bad_token`이다.
  - `/static/*`은 토큰 없이 내준다. 데이터가 없기 때문이다.
- **오류**:
  - 형식은 기존 `ErrorResponse {error: {code, message}}`다.
  - `ErrorBody.code`에 `map_busy`, `map_invalid`, `too_large`, `unknown_button`, `unknown_target`, `run_not_cancellable`, `run_not_active`를 더한다.
- **스키마 버전**: 모든 JSON에 `schema_version`을 둔다. 칸을 바꾸면 올린다.
- **기존 PC 데모와 함께 산다**: 새 칸은 될 수 있는 대로 **선택 칸**으로 둔다. 기존 표준 로그 3종과 PC 데모 요청(v1)은 그대로 통과해야 한다.

---

## I1 스캔 파일 (스캔기 → L1)

- **기종·형식 (D1)**: Apple RoomPlan(iOS 17 이상)의 여러 방 스캔 결과인 `CapturedStructure`를 JSON으로 저장한 파일이다. LiDAR가 있는 iPhone Pro(12 Pro 이후) 또는 iPad Pro로 찍는다.
- **스캔 앱 (X4)**: LiDAR 기기는 있고 Mac은 없다. 그래서 스캔 앱을 직접 빌드하지 않는다. App Store의 기존 앱 중 RoomPlan으로 찍고 방 구조(벽·문·통로, 여러 방을 한 좌표계로)를 파일(JSON 또는 USDZ)로 내보내는 것을 고른다. 고른 앱의 내보내기 형식이 곧 I1이다. 앱 선정은 L1 몫이다(미정).
  - USDZ만 내보내는 앱이면 변환기가 USD를 읽어야 한다. 개발 PC에서 쓸 수 있는 읽기 방법(휠이 있는 패키지)까지 확인해야 한다.
  - 조건에 맞는 앱이 없으면 편집기에서 평면도를 손으로 그리는 길(시연용)로 간다.
- **스캔 규칙**: 방마다 스캔을 끝내도 AR 세션을 끊지 않는다. 그래야 모든 방이 한 좌표계에 놓인다. 긴 복도는 구간을 나눠 스캔한다.
- **변환기가 반드시 얻어야 하는 것**: 단위 m, 한 좌표계, 벽 선분, 방 윤곽, 문·통로(위치, 폭, 높이, 문짝 유무), 바닥 높이.
- **아직 모르는 것**: JSON의 실제 키 이름, `dimensions`의 각 값, `transform`의 원점. 첫 실제 스캔 표본으로 확정한다(L1 U2·U3).

## I2 맵 초안 (L1 변환기 → L1 편집기)

새 스키마 `floor_map_draft.schema.json`을 둔다. `floor_map`과 같은 모양이고, 다른 점은 다음과 같다.

| 칸 | 초안에서 |
| --- | --- |
| `frame` | `"scan"` (스캔 좌표) |
| `anchors` | 없음 |
| `zones[].type` | `"unknown"` 허용. `name`은 비어도 됨. 더하는 칸: `floor_y`, `scan_ref`, `label_hint` |
| `edges[]` | `from/to`는 변환기가 기하로 정함. 바깥 문은 `to: null` 허용. `handle`, `side_from_handle`은 비어도 됨. 더하는 칸: `scan_ref`, `confidence` |
| `walls[]` | 벽 선분 (새로) |
| `corners[]` | 바닥 모서리 후보 `{id: "c_…", pos}`. A·B는 이 목록에서만 고른다 (새로) |
| `hints[]`, `notes[]` | 참고 표시, 변환 알림 (새로) |
| `objects`, `npcs`, `checks` | 빈 목록 |
| `fire` | `null` |
| `source` | `{scanner, file, scanned_at}`. 스캔 없이 손으로 그리면 `scanner`는 `"manual"`, 나머지 둘은 빈 문자열 |

- 편집기는 A·B를 고르는 순간 모든 좌표를 건물 좌표로 바꾼다. 바꿀 때는 수평 회전과 평행 이동만 쓰고, 크기는 바꾸지 않는다.
- A·B 거리는 `alignment.min_baseline_m` 이상이어야 한다.

## I3 맵 올리기·검사 (L1 → L2)

**맵 묶음** `map_bundle.schema.json`:

```
{
  "schema_version": 1,
  "name": "본관 3층",                                // 목록 표시 이름
  "floor_map": { ...floor_map.schema.json... },
  "scenarios": [ { ...scenario.schema.json... } ],    // v1은 정확히 1개
  "files": ["a.jpg", "b.jpg"],                        // anchors 안내 사진
  "editor_state": { "draft": {...I2...}, "anchor_corners": {"A": "c_…", "B": "c_…"} }  // 선택, 서버는 보관만
}
```

- **v1 묶음의 시나리오는 1개다.** 지금 `check_scenario`는 맵의 불 구역과 시나리오의 불 구역이 같아야 통과한다. 그래서 여러 시나리오를 두려면 불·NPC 위치의 정본을 시나리오로 옮겨야 한다. 이 변경은 v2로 미룬다(결정 X1).
- **시나리오에 선택 칸 두 개를 더한다.**
  - `title`: 한국어 표시 이름
  - `lighting: {mode: "day" | "night", camera_brightness}`: 없으면 폰 설정 `night.*`를 쓴다
- **`floor_map`에서 바뀌는 점**:
  - `anchors`의 키는 `A`/`B`다. 폰이 `a`/`b`로 쓰던 원인은 `FireDrillJson`의 snake_case 변환이고, L4가 `[JsonProperty("A")]`로 고친다. 예전 파일도 그대로 읽힌다.
  - `created_at`은 서버가 저장 시각으로 덮어쓴다.
  - `device`의 뜻은 "맵을 만든 기기"다. `"<스캔 기기> via web-editor"`를 허용한다.
  - `version`은 서버가 정한다. 클라이언트가 보낸 값은 무시한다.

**API**
| 요청 | 하는 일 | 응답 |
| --- | --- | --- |
| `POST /maps/draft` (multipart 스캔 파일) | I1 → I2 변환. 저장하지 않음. 안의 코드는 L1 | I2 초안 |
| `GET /maps/authoring-kit` | 편집기에 시나리오 템플릿과 설정 값을 줌 | `{schema_version, scenario_template, settings: {scan.*, editor.*, alignment.*, maps.*}}` |
| `GET /maps/editor` | 편집기 정적 페이지 (L1) | HTML |
| `POST /maps/validate` | 묶음 검사만 | `{ok, issues[]}` |
| `POST /maps` (multipart `bundle` + 사진) | 검사 통과 시 새 버전 저장 | `{floor_map_id, version}` 또는 422 `map_invalid` + `issues[]` |

**검사 결과 `issues[]`**: `{path, code, level, message_ko, target}`
- `level`:
  - `"error"`가 하나라도 있으면 저장하지 않는다.
  - `"warn"`만 있으면 저장한다. 예를 들어 `anchor_near_door`가 그렇다.
- `target`: 특정 대상의 문제이면 늘 채운다. 편집기는 이 값으로 맵 위에 문제 위치를 표시한다.
- **검사 함수는 하나다.**
  - `contracts/tools/ref_floor_map.py`의 `check`, `check_scenario`, `anchor_clearance`가 `(path, code, level, message)`를 돌려주도록 바꾼다.
  - 서버는 이 함수를 부르고, 편집기는 `/maps/validate`를 부른다.
  - C# `FloorMapConverter`도 같은 `code`를 낸다.
  - code 목록은 `contracts/README.md`에 고정한다.
- **code 목록 (v1)**:
  - 기존 검사: `edge_same_zone`, `edge_side_missing`, `no_exit`, `anchor_near_door`
  - 새 검사: `zone_unreachable`, `no_exit_path`, `edge_far_from_zones`, `zone_overlap`, `zone_type_unknown`, `door_handle_missing`, `baseline_short`, `spawn_outside`
  - 묶음 검사: `bundle_floor_mismatch`, `file_missing`, `file_unlisted`(목록에 없는 파일이 올라옴)
  - 스키마 위반: `schema_invalid` (`path`에 위반 위치)
- **크기 상한**은 서버 키 `maps.max_scan_bytes`(스캔 파일), `maps.max_file_bytes`(사진) 하나씩만 둔다. 편집기는 `/maps/authoring-kit`의 `settings.maps`로 받는다.
- **검사 순서 (L2)**: 스키마 → `ref_floor_map` 함수들 → 묶음과 사진 → 같은 층인지.

## I4 맵 목록·내려받기 (L2 → L1, L4, L6)

| 요청 | 응답 |
| --- | --- |
| `GET /maps` | `{server_time, maps: [{floor_map_id, building_id, name, latest_version, updated_at}]}` |
| `GET /maps/{fm}/versions` | `{server_time, versions: [{version, created_at, device, scenario_ids}]}` |
| `GET /maps/{fm}/versions/{v}` (`v`=`latest` 허용) | 아래 묶음 |
| `GET /maps/{fm}/versions/{v}/files/{name}` | 안내 사진 |
| `GET /maps/{fm}/buttons` | 그 맵의 버튼 짝 표 전체 (I11) |

```
{
  "schema_version": 1, "name": "...",
  "floor_map": {...}, "scenarios": [...],
  "files": ["a.jpg", "b.jpg"],   // 안내 사진 이름. .../files/{name}으로 받는다
  "zone_graph": {...},            // 서버가 ref_floor_map.to_zone_graph로 만든 것
  "buttons": [ {"button_id": "btn_ext1", "target_id": "o_ext_1", "label": "소화기1"} ],
  "editor_state": {...}           // 있으면. 폰은 무시
}
```

- `buttons`는 버튼 짝 표에서 **그 버전에 있는 대상만** 골라 붙인 것이다.
- **zone_graph 확인**: 폰은 Core로 `zone_graph`를 직접 변환해 묶음의 것과 비교한다. 다르면 **훈련을 시작하지 않는다**(L4).
- 폰은 마지막으로 받은 묶음을 저장해 둔다. 그래서 서버 없이도 정렬까지는 된다. 훈련 시작(I12)에는 서버가 필요하다.

## I5 버튼 신호 (L3 → L2)

버튼은 서버에 HTTP로 직접 보낸다. 브로커는 두지 않는다. 망은 훈련용 공유기 하나다(D4).

| 요청 | 본문 | 응답 |
| --- | --- | --- |
| `POST /buttons/{button_id}/press` | `{schema_version, boot, seq, held_ms, age_ms?, prev_rtt_ms?, battery_pct, fw}` | `{accepted, routed, press_id, reason?}` |
| `POST /buttons/{button_id}/heartbeat` | `{schema_version, boot, uptime_s, battery_pct, rssi, fw}` | `{ok, heartbeat_s, stay_awake}` |

- **`boot`**: 켤 때마다 1씩 오르는 번호다(버튼 저장소에 보관). `seq`는 부팅 뒤 누를 때마다 1씩 오른다.
- **중복**: 키는 `(button_id, boot, seq)`다. 같은 키가 다시 오면 처음 응답을 그대로 돌려준다.
- **`held_ms`**: 누르고 있던 시간이다. 버튼은 `held_ms`가 `button.max_hold_ms`에 닿으면 떼지 않아도 보낸다.
- **`age_ms`**: 뗀 순간(또는 누름 상한 도달)부터 이번 전송까지 걸린 길이다. 재전송하면 그만큼 늘어난다.
  - 서버는 `age_ms`가 `buttons.max_press_age_ms`를 넘은 누름을 넘기지 않는다(`reason: too_old`).
- **`prev_rtt_ms`**: 직전 요청을 보내고 응답을 받기까지 걸린 시간이다. 지연 측정에만 쓴다.
- **`battery_pct`**는 0~100, **`rssi`**는 dBm 정수다. 잴 수 없으면 `null`을 보낸다.
- **응답을 주는 때**: 서버는 폰에 WS를 보낸 뒤 바로 응답한다. **폰의 ack를 기다리지 않는다.** ack 결과는 교관 화면(I11)과 레포트(I10)로만 본다.
- **`accepted`**: 2xx 응답이면 늘 `true`다(받아서 기록했다는 뜻). 폰에 넘겼는지는 `routed`로 본다. 짝 없음, run 없음, 폰 끊김도 HTTP 오류가 아니라 200 `routed: false` + `reason`이다.
- **다시 보내기**: 시간 초과, 연결 실패, 409, 429, 5xx일 때만 같은 `boot`·`seq`로 다시 보낸다. 그 밖의 4xx는 다시 보내지 않는다.
- **연타**: 같은 버튼에서 마지막으로 **넘긴** 누름부터 `buttons.debounce_s` 안에 다시 오면 받기만 하고 넘기지 않는다(`reason: debounced`).
- **`routed: false`의 `reason`**: `unpaired`(짝 없음), `no_active_run`(진행 중 run 없음), `debounced`, `device_offline`(run은 있는데 폰 연결 끊김), `too_old`, `ambiguous`(한 버튼이 두 맵에 묶였고 두 맵 모두 훈련 중이라 보낼 곳을 못 고름).
- **heartbeat**:
  - 응답의 `heartbeat_s`와 `stay_awake`로 서버가 버튼 동작을 바꾼다. 펌웨어를 다시 올릴 필요가 없다.
  - `stay_awake`를 언제 true로 할지는 서버가 정한다(L2). 훈련 중에는 버튼이 깊은 잠에 들지 않게 한다.
- **지연 목표**:
  - 잴 구간은 **뗀 순간(또는 누름 상한 도달) → 폰 반영(ack)**이고, 목표는 `buttons.max_latency_ms` 이하다.
  - 재는 방법은 L2 8절이다. 서버 안, 서버→폰→ack, 버튼 쪽(`age_ms`, `prev_rtt_ms`)으로 나누고, 240fps 영상으로 확인한다.

## I6 기물 작동 (L2 ↔ L4)

기존 WebSocket `/ws/device/{device_id}`에 두 메시지를 더한다.

```
서버 → 폰
{ "type": "object_used", "run_id": "...", "press_id": "p_...", "target_id": "o_ext_1",
  "source": "button" | "staff", "held_s": 0.6 | null, "server_time": "..." }

폰 → 서버
{ "type": "object_used_ack", "press_id": "p_...",
  "result": "applied" | "ignored" | "rejected", "reason": "...", "t": 12.3 | null }
```

- **서버가 ack를 받은 시각**은 `ack_received_at`으로 남긴다(아래 I11 "조작 기록 `press`").
- **보낼 곳**: 버튼 짝 표로 `(floor_map_id, target_id)`를 찾는다. 그 맵에서 진행 중인 run의 기기로만 보낸다. 한 맵에는 진행 중인 run이 하나뿐이다(I12).
- **`held_s`**: 버튼이면 `held_ms / 1000`이고, 대신 누르기면 `null`이다. `null`은 "누르고 있기 조건을 이미 채웠다"는 뜻이다(I7).
- **ack**:
  - 폰은 의도를 엔진에 넣고 그 결과(I14 `IntentHandled`)를 받은 **뒤에** ack를 보낸다. 그래서 ack 시각이 "폰 반영"의 위쪽 한계가 된다.
  - `result`와 `reason`은 다음 중 하나다.
    - `applied`: 반영됨. `reason`은 없다.
    - `ignored`: 폰이 엔진에 넣지 않음. `reason`은 `not_training`(PreFire·Fire가 아님), `paused`, `other_run`, `unknown_target`.
    - `rejected`: 엔진이 받았지만 반영하지 않음. L5가 이유를 준다(예: `no_towel`, `already_done`).
  - `t`는 처리한 훈련 시각이다. run 밖이면 `null`이다.
  - 같은 `press_id`가 다시 오면 처리하지 않고 처음 ack를 다시 보낸다.
  - **누름 하나가 의도 둘을 내는 경우(수건)**: 두 의도의 `IntentHandled`를 모두 받은 뒤 ack를 한 번만 보낸다. 하나라도 반영되면 `applied`이고 `t`는 반영된 의도의 값이다. 둘 다 거절되면 `rejected`이고 `reason`은 마지막 의도의 것이다.
- 서버는 `object_used`를 다시 보내지 않는다. ack가 `buttons.ack_timeout_s` 안에 오지 않으면 교관 화면에 "ack 안 옴"으로 보이고, 교관이 대신 누를지 정한다.

## I7 의도 (L4 → L5)

`Runtime/Contracts/PlatformContracts.cs`의 `Intent`에 칸을 더한다.

```
enum InputSource { Local, Button, Staff }
enum AbortBy { Trainee, Staff, System }
enum AbortReason { TraineeRequest, StaffRequest, Network, TrackingLost }

readonly struct Intent {
  IntentKind Kind; string TargetId;
  float? HoldSeconds;        // Local: 기존대로. Button: I6 held_s. Staff: null = 조건 충족
  InputSource Source;        // 기본 Local
  string PressId;            // Button·Staff
  string ServerTime;         // Button·Staff
  AbortBy? By; AbortReason? Reason;   // Kind == Abort 일 때
}
```

- **출처와 검사**: 출처가 `Button`·`Staff`인 의도에는 L5가 거리 검사(`InRange`)와 줍기 대기(`pc.pickup_s`)를 하지 않는다. 대신 머리와 대상 사이 수평 거리를 `data.dist_m`에 남긴다.
- **누르고 있기 검사**: 출처별로 L5가 한다. Button은 `HoldSeconds`를 수도(`pc.faucet_hold_s`), 손잡이(`interact.button_handle_min_hold_s`) 설정과 비교한다. Staff(`null`)는 통과다. 그래서 L4는 L5의 시간 설정을 몰라도 된다.
- **같은 누름 거르기**: L5의 중복 키는 `(PressId, Kind)`다. `PressId`만 보면 수건의 `Grab` 뒤에 오는 `TowelToggle`이 `duplicate`로 버려진다.
- **기물 종류 → 의도** (L4 입력 어댑터가 바꾸고, L5는 아래 이벤트를 낸다):

| 대상 | 버튼 한 번 | 남는 이벤트 (I8) | L5가 지킬 점 |
| --- | --- | --- | --- |
| `alarm` | `Use(o_)` | ALARM_PRESSED | |
| `elevator_button` | `Use(o_)` | ELEVATOR_CALL | |
| `extinguisher` | `Grab(o_)` | PICKUP. 분사는 I13 | 다른 기물을 들어 소화기가 가방으로 가도 분사한다(`items.spray_from_any_slot`) |
| `towel` | `Grab(o_)` 뒤 `TowelToggle` | PICKUP, TOWEL_EQUIP | 버튼의 Grab은 대기를 걸지 않아 `TowelToggle`이 버려지지 않는다. 버튼의 `TowelToggle`은 **켜기만** 한다(두 번째 누름이 벗기지 않음) |
| `faucet` | `Use(o_, HoldSeconds=held_s)` | TOWEL_WET (수건을 들고 있을 때) | 수건이 없으면 `rejected: no_towel` |
| `phone`, `document`, `bag` | `Grab(o_)` | PICKUP. essential은 `runtime.json`의 kind별 값 | |
| 문 (`e_`) | 버튼 없음. 문 앞에서 기다리면 L5가 위치로 판단한다(I8). 교관 대신 누르기만 `HandleCheck(e_, HoldSeconds=null)` | HANDLE_CHECK | |
| `window` | 쓰지 않음 (범위 밖). 버튼 짝과 대신 누르기 대상에서도 뺀다(422 `unknown_target`) | — | |

- **볼륨 키와 시선 선택(있음)으로 내는 의도**: `TalkTo`(NPC), `Drop`, `Abort(By=Trainee, Reason=TraineeRequest)`.
- **서버 중단(WS `abort`)**: L4가 `Abort(By=Staff 또는 System, Reason=WS reason)`로 바꿔 넣는다. 지금처럼 `GameFlow.Abort("staff")`를 바로 부르지 않는다. 그래서 학생 중단이 `staff`로 잘못 남는 문제(L5 4.6)가 사라진다.
- **쓰지 않는 의도**: `ToggleDoor`. 실제 문은 열어 둔다. 문을 지나간 것은 L5가 위치로 판단한다(I8 DOOR_OPEN). 폰의 "통과 → ToggleDoor" 변환은 없앤다.

## I8 이벤트 로그 (L5 → L4 → L2)

있는 `log_event.schema.json`과 `POST /runs/{rid}/events`를 쓴다. 기존 규칙도 그대로다: `seq`는 1부터 빠짐없이 오르고, 서버는 `last_seq`를 돌려주고, 폰은 그 다음부터 다시 보낸다.

**새 칸은 모두 `data` 안의 선택 칸이다.** 없으면 예전 뜻으로 읽는다. 그래서 기존 표준 로그 3종의 기대값은 바뀌지 않는다.

| 이벤트 | 더하는 `data` 칸 |
| --- | --- |
| RUN_START | `floor_map_id`, `floor_map_version`, `scenario_id`, `checkable_edges`(상태를 확인할 수 있는 문 목록. v1.3부터 맵의 모든 문). 학생 번호는 넣지 않는다(D6) |
| 조작 이벤트(ALARM_PRESSED, ELEVATOR_CALL, PICKUP, USE, TOWEL_EQUIP, TOWEL_WET, HANDLE_CHECK, EXTINGUISH) | `source`(`local`/`button`/`staff`), `press_id`, `dist_m`, `held_s`(button), `server_time`(button·staff) |
| DOOR_OPEN | `source: "local"`, `checkable`(없으면 true로 읽음) |
| ABORT | `by`(`trainee`/`staff`/`system`), `reason`(`trainee_request`/`staff_request`/`network`/`tracking_lost`) |

- **DOOR_OPEN 조건**:
  - 머리가 문틀을 지나가는 순간 그 문이 엔진에서 **닫혀 있으면** 남긴다. run마다 한 번만 남긴다.
  - 불에 터져 열린 문이나 NPC가 연 문을 지나갈 때는 남기지 않는다.
  - 통과 판단은 Core `DoorCrossingDetector`(있음)가 한다.
- **HANDLE_CHECK 조건 (v1.3)**:
  - 닫힌 AR 문 앞에서 기다리면 L5가 남긴다. 문 중심에서 `doors.wait.radius_m` 안에 있고, 머리가 `doors.wait.max_move_m` 넘게 움직이지 않은 채 `doors.wait.hold_s`가 지난 때다. 어느 쪽에서 기다려도 된다.
  - `hot`은 학생이 있는 구역 쪽 값이다. `source`는 `"local"`, `press_id`는 없다.
  - 한 번 기다리는 동안 한 번만 남긴다. 문에서 물러났다가 다시 기다리면 다시 남긴다.
  - 결과(뜨겁다, 뜨겁지 않다)는 그 자리에서 화면과 소리로 알려 준다.
- **`checked_before`**: 같은 문 앞에서 기다린 것이 `door_check.check_window_s` 안에 있었는가. 시간은 HANDLE_CHECK 시각이 아니라 **기다림이 끝난 시각**부터 잰다. 확인하고 문 앞에 더 서 있던 학생이 확인을 놓친 것으로 되지 않게 하려는 것이다. PC와 교관 대신 누르기는 HANDLE_CHECK 시각부터 잰다.
- **`checkable: false`**: 평가에서 빼는 문이다. v1.3부터는 모든 문을 확인할 수 있어 새 로그에는 나오지 않는다. 예전 로그와 표준 로그를 읽으려고 칸은 남긴다.
- **ABORT `network`를 남기는 때**:
  - 훈련 중 서버 연결이 `network.lost_abort_s` 넘게 끊기면 L5가 ABORT(system, network)로 끝낸다.
  - 그보다 짧게 끊기면 **멈추지 않고** 계속한다. 실제 건물에서는 학생이 계속 걷기 때문이다.
  - 끊긴 동안 이벤트는 폰에 쌓았다가 다시 보낸다.
  - 서버가 WS `abort {by: system, reason: network}`를 보낼 때도 같은 값을 남긴다.

## I9 평가 결과 (L5 → L4 → L2)

- 있는 `evaluation_result.schema.json`과 `POST /runs/{rid}/finish`를 그대로 쓴다.
- **정본은 폰의 결과다.** 서버는 받은 이벤트로 `ref_eval.py`를 다시 돌려 `server_check: {status: match | mismatch | missing_events | error | pending, diff}`를 run에 붙인다.
  - `pending`은 재계산이 아직 안 끝난 것이다. 평가(finish)가 없는 run은 `server_check`가 `null`이다.
  - finish 응답은 이 재계산을 기다리지 않는다. finish를 저장할 때 `pending`으로 두고, 끝나면 바꾼다.
  - `diff[]`의 모양은 `{item, phone, server}`다. `item`은 항목 ID이거나 `outcome`, `total_pct`다. 항목이면 값은 등급이다.
- 레포트 문장(`POST /runs/{rid}/report`, LLM)은 그대로 둔다. LLM은 문장만 쓰고 점수는 만들지 않는다.
- **평가 규칙 변화 (D2)**: door_check만 바뀐다. `checkable: false`인 DOOR_OPEN을 빼고 센다. `Evaluator.cs`, `ref_eval.py`, `evaluation.json`을 함께 고친다. extinguish는 `mvp_only`라 지금처럼 해당 없음이다(결정 X2).

## I10 레포트 조회 (L2 → L6)

| 요청 | 응답 |
| --- | --- |
| `GET /reports?participant=&floor_map_id=&from=&to=` | `{server_time, reports: [...]}` |
| `GET /reports/{run_id}` | 상세 |
| `GET /reports/summary?participant=&floor_map_id=&from=&to=&basis=latest\|all` | 반 요약 (거르기는 목록과 같음) |

- **`participant` 거르기**: `G-`(학년), `G-C-`(반), `G-C-N`(학생) 세 모양만 받는다. 끝의 `-`가 없으면 `2-1`이 `2-10`~`2-19`반까지 섞이기 때문이다.
- **목록 항목**: `{run_id, participant_code, floor_map_id, floor_map_version, scenario_id, attempt, started_at, ended_at, outcome, total_pct, grades, staff_input_count, server_check_status, closed_by}`
  - `server_check_status`는 `server_check.status` 값이고, 평가가 없으면 `null`이다.
  - `closed_by`는 서버가 닫은 run(`stale`, `replaced`, `staff`)에만 있고, 나머지는 `null`이다.
  - 평가가 없으면 `outcome`, `total_pct`, `grades`는 `null`이다.
  - `cancelled` run은 목록에 넣지 않는다.
  - 나눠 주지 않는다. 거르기에 맞는 것을 모두, `started_at` 새것부터 준다. L6가 목록 전체를 반으로 묶기 때문이다.
- **상세**:

```
{ "schema_version": 1, "server_time": "...",
  "run": { "run_id", "session_id", "participant_code", "device_id", "floor_map_id", "floor_map_version",
           "scenario_id", "attempt", "started_at", "ended_at", "state", "outcome",
           "abort": null | {"by", "reason"}, "closed_by": null | "stale" | "replaced" | "staff" },
  "evaluation": null | { ...evaluation_result.schema.json... },
  "items_meta": [ {"id", "name", "weight", "mvp", "rule_ref", "guideline"} ],
  "report_text": null | {"summary", "items": [ {"id", "good", "improve", "guideline"} ], "model", "fallback_used"},
  "path": [ [t, x, z, zone], ... ],
  "staff_inputs": [ {"t", "type", "target_id", "press_id"} ],
  "button_log": [ { ...I11 press..., "latency_ms": 310 | null } ],
  "server_check": null | {"status", "diff": [...]} }
```

  - `items_meta`: `evaluation.json`의 항목에서 만든다(`guideline`은 `text.guideline`). 웹이 항목 이름과 행동요령을 따로 갖지 않기 위해서다.
  - `path`: SAMPLE의 `[t, x, z, zone]` 목록이다. 뷰어는 그 run의 맵 버전(I4)을 받아 그 위에 그린다.
  - `staff_inputs`: `source: staff`인 조작 이벤트의 목록이다. `type`은 남은 이벤트 이름(I8)이다. `target_id`는 **`press_id`로 누름 기록에서 찾는다.** TOWEL_EQUIP처럼 대상이 `data`에 없는 이벤트가 있기 때문이다.
  - `button_log`: 그 run으로 간 누름이다. `latency_ms`는 서버가 누름을 받은 때부터 ack를 받은 때까지다.
- **요약**:

```
{ "schema_version": 1, "server_time": "...", "basis": "latest",
  "student_count": 28, "run_count": 28, "floor_map_ids": ["fm_3f"],
  "outcomes": {"escaped": 20, "rescued": 1, "failed": 3, "timeout": 2, "aborted": 2},
  "total_pct": {"avg": 68.4, "min": 20, "max": 100},          // 셀 run이 없으면 값이 null
  "items_meta": [ ...상세와 같음... ],
  "items": [ {"id": "door_check", "graded_n": 24, "na_n": 2, "avg_ratio": 0.42,
              "good_n": 8, "normal_n": 4, "poor_n": 12} ],
  "most_missed": ["door_check", "nose_mouth"] }
```

  - 평가가 있는 run만 센다. `basis=latest`(기본)는 학생마다 마지막 run만 센다.
  - `aborted` run은 `outcomes`에만 세고 `total_pct`와 `items`에서는 뺀다. 중단한 훈련의 점수는 비교할 수 없기 때문이다(사람 확인 필요, L2 U2).
  - `avg_ratio`는 `points / max`의 평균이다. 해당 없음(na)은 빼고 `na_n`으로 센다.
  - `most_missed`는 `poor_n`이 1 이상인 항목을 `poor_n / graded_n`이 큰 순서로 모두 준다. 몇 개를 보일지는 화면이 `web.missed_top_n`으로 자른다.
- **인증**: 기기 토큰. 학생 로그인은 없다(D8).

## I11 교관 명령·상태 (L6 ↔ L2)

| 요청 | 하는 일 | 상태 |
| --- | --- | --- |
| `GET /staff/devices` | 기기 연결·상태. 항목에 `kind: phone\|web\|smoke`를 더한다. `phase`(I12)는 항목의 `status` 안에 있다 | 있음, 칸 추가 |
| `POST /staff/abort/{device_id}` | 훈련 중단 → 폰에 WS `abort {by: staff, reason: staff_request}` | 있음 |
| `GET /staff/runs/active` | 맵마다 한 줄. run 없는 맵도 넣음. 모양은 아래 | 새로 |
| `POST /staff/runs/{rid}/close` | 진행 중 run을 강제로 닫아 맵을 풂(`closed_by: staff`). 폰에는 WS `abort {by: staff, reason: staff_request}`. 응답 `{ok, run_id, closed_by}`. 없는 run 404 `not_found`, 이미 끝난 run 409 `run_not_active` | 새로 |
| `GET /staff/buttons` | 버튼마다 짝, 마지막 신호, 마지막 누름. 신호가 없던 버튼도 넣음. 모양은 아래 | 새로 |
| `PUT /maps/{fm}/buttons/{button_id}` `{target_id, label}` | 버튼 짝 정하기·바꾸기 (맵 버전 안 바뀜). 응답 `{ok}`. 404 맵 없음, 422 `unknown_button`·`unknown_target` | 새로 |
| `DELETE /maps/{fm}/buttons/{button_id}` | 짝 풀기. 응답 `{ok}`. 짝이 없으면 404 | 새로 |
| `POST /staff/press` `{floor_map_id, target_id}` | 대신 누르기. I5 뒤와 같은 길을 `source: staff`, `held_s: null`로 탐. 응답 `{routed, press_id, reason?}`. 404 맵 없음, 422 `unknown_target` | 새로 |
| `GET /staff/ui-config` | 화면 설정 값. `{web: {staff_poll_s, ...}, buttons: {ack_timeout_s}}` | 새로 |
| `GET /staff`, `GET /staff/reports` | 교관 화면, 레포트 뷰어 페이지 (L6) | 있음 / 새로 |

**조작 기록 `press`**: `presses[]`, `last_press`, I10 `button_log`가 모두 이 모양이다.

```
{ "press_id": "p_...", "source": "button" | "staff", "button_id": "btn_ext1" | null,
  "target_id": "o_ext_1" | null, "received_at": "...",            // 짝 없는 버튼이면 target_id는 null
  "routed": true, "reason": null | "...",                          // I5 reason
  "ack": null | {"result", "reason", "t"},                         // I6 ack 그대로
  "ack_received_at": null | "...",
  "state": "none" | "pending" | "timeout" | "applied" | "ignored" | "rejected" }
```

- `state`는 서버가 정한다. `none` = 넘기지 않음, `pending` = ack 기다리는 중, `timeout` = `buttons.ack_timeout_s`가 지나도 ack 없음, 나머지 셋은 ack의 `result`다. 화면은 이 값을 그대로 쓰고 다시 계산하지 않는다.

`GET /staff/runs/active`

```
{ "schema_version": 1, "server_time": "...",
  "maps": [ { "floor_map_id": "fm_3f", "name": "본관 3층", "latest_version": 4,
              "active_run": null | { "run_id", "session_id", "participant_code", "device_id", "device_connected",
                                     "phase", "floor_map_version", "scenario_id", "attempt", "started_at",
                                     "last_activity_age_s" },
              "presses": [ press, ... ] } ] }                      // 새것부터 web.recent_presses_n개
```

- `presses`는 run 안이 아니라 **맵**에 붙는다. run이 없을 때 누른 것(설치 확인, `no_active_run`)도 보여야 하기 때문이다.

`GET /staff/buttons`

```
{ "schema_version": 1, "server_time": "...",
  "buttons": [ { "button_id": "btn_ext1",
                 "pairs": [ {"floor_map_id", "target_id", "label", "in_latest_version": true} ],
                 "last_seen_at": null | "...", "boot": null | 12, "uptime_s": null | 3600,
                 "battery_pct": null | 87, "rssi": null | -55, "fw": null | "...",
                 "last_press": null | press } ] }
```

- 버튼이 끊겼는지는 화면이 `last_seen_at`과 `web.button_silent_s`로 판단한다. 서버는 따로 판단하지 않는다.

- **기기 `kind`**: `DEVICE_TOKENS` 항목 끝에 선택 부분 `:web`을 붙이면 `web`, `:smoke`를 붙이면 `smoke`(연기 계산기, I15), 없으면 `phone`이다(예 `staff_pc:tok123:web`).
- **버튼 짝 표**: `(floor_map_id, button_id) → target_id`다. 한 버튼은 한 맵에서 한 대상에만 묶인다. 한 대상에는 버튼을 여러 개 묶어도 된다.
- **짝과 대신 누르기의 대상**: 그 맵 버전에 있는 기물(`o_`, `window` 제외)과 `handle`이 있는 문(`type: door`인 `e_`)이다. 짝은 마지막 버전으로, 대신 누르기는 진행 중 run의 버전으로 확인한다.
- **대신 누르기**는 짝이 없어도 된다. 버튼이 죽은 경우를 위해서다.
- **설치 확인(흐름 3a)**: 교관 화면에서 버튼을 눌러 "방금 눌림"이 뜨는지 본다. 진행 중인 run이 없으면 `routed: false`라 폰에는 가지 않는다.

## I12 훈련 세션 (L4 ↔ L2)

| 요청 | 내용 |
| --- | --- |
| `POST /sessions` | v2: `{schema_version: 2, floor_map_id, floor_map_version(정수), participant_code, device_id}`. v1(`building_id`)은 PC 데모용으로 계속 받는다. `device_id`는 토큰의 기기와 같아야 한다. 응답에 정규화한 `participant_code` |
| `POST /sessions/{sid}/runs` | `scenario_id`가 그 맵 버전의 시나리오인지 확인. 그 맵에 진행 중 run이 있으면 409 `map_busy` + `busy: {run_id, device_id, participant_code, started_at}`. 같은 기기의 옛 진행 중 run은 서버가 닫는다(`closed_by: replaced`) |
| `POST /runs/{rid}/cancel` `{reason}` | **RUN_START 전**의 run만 닫는다(`cancelled`). 맵이 바로 비고, 레포트에 나오지 않는다. 이미 RUN_START가 있으면 409 `run_not_cancellable` |
| `POST /runs/{rid}/finish` | run을 끝냄. 맵이 빔 |
| WS `status` (있음) | 선택 칸 `phase` 추가: `align`, `student`, `put_on`, `lens_fit`, `standing`, `door_check`, `briefing`, `training`, `abort_confirm`, `tracking_hold`, `end` |
| WS `abort` (있음) | 선택 칸 `reason` 추가: `staff_request`, `network` |

- **학생 번호 (D6)**:
  - 받을 때는 `^\s*\d{1,2}\s*-\s*\d{1,2}\s*-\s*\d{1,2}\s*$`를 허용한다.
  - 서버는 공백과 앞의 0을 지워 `2-3-7` 모양으로 저장한다.
  - 범위는 `participant.max_grade`, `max_class`, `max_number`다. 값은 `Config/mobile_runtime.json` 한 곳에 두고 폰과 서버가 같이 읽는다.
  - 이 식은 계약 파일(`schemas.py`, JSON Schema)에 고정한다. 폰도 보내기 전에 같은 식으로 검사한다.
- **run 상태**: `active`, `finished`, `cancelled`, `closed`. `closed`에는 `closed_by: stale | replaced | staff`를 둔다.
  - `runs.stale_s` 동안 `status`와 events가 없으면 서버가 `closed(stale)`로 닫는다.
  - `finished`, `cancelled`, `closed`가 되는 때에 `ended_at`을 쓴다. 그래서 `ended_at: null`이면 진행 중이라는 뜻이다.
- **닫힌 run에 늦게 온 events·finish**는 받아서 저장한다. outcome은 폰의 finish를 따른다. 그래도 맵 잠금은 다시 걸지 않는다.
- 폰은 **착용 전에** run을 만든다. 그래야 착용·브리핑 중에도 버튼 신호가 갈 곳이 정해진다. 브리핑 중의 `object_used`는 `ignored: not_training`이다.

## I13 공간·몸·분사 (L4 → L5)

있는 인터페이스를 쓴다. `IAimSource`는 지운다(손 인식 없음). `SprayAim`은 화면 중앙만 쓴다.

- `ISpaceProvider { Ready, BuildingToWorld }`:
  - L4의 A·B 정렬이 만든다.
  - **뜻**: Ready가 false에서 다시 true로 돌아오면 정렬이 그대로라는 뜻이다. 정렬을 잃었으면(다시 잡힌 위치가 크게 뜀) L4는 다시 정렬할 때까지 Ready를 false로 둔다.
- `IPlayerRig { Head, Forward, StandingHeight }`: 폰 카메라 위치가 머리다. `StandingHeight`는 착용 후 서서 잰다.
- `IContinuousSprayInput { SprayHeld }`: 소화기를 든 동안 볼륨 +를 누르고 있으면 분사한다.
- **추적 상실 (D7)**:
  - 훈련 중 Ready가 false가 되면 L5는 일시정지(`PauseReason.TrackingHold`)한다.
  - `tracking.lost_grace_s` 안에 돌아오면 이어 간다. 끊긴 동안의 SAMPLE은 남기지 않는다.
  - 넘으면 ABORT(system, tracking_lost)로 끝낸다.
  - L4는 그동안 "멈추세요"를 띄운다.

## I14 훈련 수명 (L4 ↔ L5) — 새로

정렬은 AR 세션에 묶여 있다. 그래서 학생이 바뀔 때 장면을 다시 읽지 않는다. 앱 셸 하나가 AR 세션을 유지하고, L5는 아래 인터페이스로 run을 시작하고 끝내고 처음 상태로 돌린다.

```
RunContext { run_id, attempt, floor_map_id, floor_map_version, scenario_id, checkable_edges[], smoke }   // smoke = I15 ISmokeSource, 없으면 null

readonly struct LifecycleResult { bool Ok; string Reason; }   // 실패 이유는 아래 표
readonly struct IntentResult { bool Applied; string Reason; float? T; }   // Applied=false → I6 ack rejected

interface ITrainingLifecycle {
  LifecycleResult Prepare(IFloorMapSource map, RunContext ctx);  // 맵·시나리오 준비 (장면 안 다시 읽음)
  LifecycleResult Begin();      // 브리핑 확인 후: RUN_START → PreFire
  void ResetForNextRun();       // 다음 학생: 엔진·기물·NPC·연기를 처음 상태로
  void RequestPause(PauseReason reason);   // L4가 거는 일시정지 (AbortConfirm)
  void ReleasePause(PauseReason reason);   // 취소하면 이어 감
  bool NetworkConnected { set; }           // L4가 서버 연결 상태를 알려 줌 → network.lost_abort_s 판단
  event Action<Intent, IntentResult> IntentHandled;   // → I6 ack
  event Action<Outcome, EvaluationResult> RunEnded;   // → I9 전송, 끝 화면
  FlowState State; bool InputEnabled; PauseReason? Pause;
  IReadOnlyList<string> HeldKinds; bool TowelEquipped;   // 분사 키 판단
}
enum PauseReason { ..., AbortConfirm, TrackingHold }
```

- **`LifecycleResult.Reason`**: 예외를 던지지 않고 이 값으로만 알린다. 자세한 내용은 Unity 로그에 남긴다.

| reason | 언제 |
| --- | --- |
| `wrong_state` | `Prepare`·`Begin`을 부를 수 있는 상태(`Calibration`)가 아님 |
| `scenario_missing` | `ctx.scenario_id`가 묶음의 시나리오와 다름 |
| `map_invalid` | 시나리오나 `checkable_edges`가 그래프에 없는 ID 또는 문이 아닌 것을 가리킴 |
| `not_prepared` | `Prepare` 없이 `Begin` |
| `not_ready` | `Begin`인데 `ISpaceProvider.Ready`가 false |
| `smoke_not_ready` | `Begin`인데 `RunContext.Smoke`가 있고 그 `Ready`가 false (I15) |

- **`IntentResult.Reason` (rejected 이유, L5가 고정)**: `not_training`, `paused`, `duplicate`, `unknown_target`, `wrong_target`, `already_done`, `no_towel`, `hold_too_short`, `too_far`, `extinguisher_empty`. I6 ack의 `ignored` 이유(L4가 엔진에 넣지 않은 경우)와는 따로 센다.
- `TrackingHold`는 L5가 `ISpaceProvider.Ready`를 보고 스스로 건다. `AbortConfirm`만 L4가 `RequestPause`로 건다.

- **`IFloorMapSource`**(있음): 그래프와 묶음에서 고른 시나리오를 그대로 준다. 템플릿과 합치는 `FloorMapScenario`는 폰에서 쓰지 않는다.
- **`checkable_edges`**: L4가 맵의 모든 문(`type: door`)을 넣는다(v1.3).
- **run ID**: L4가 I12로 만든 `run_id`를 `RunContext`로 넘긴다.
- **흐름 상태**:
  - Tutorial은 쓰지 않는다. 브리핑은 L4 화면이고, 확인하면 `Begin()`이 불린다.
  - 끝나면 `RunEnded`가 오고, L4가 끝 화면 → 메뉴로 간다.
- **중단 확인**: 학생이 볼륨 − 길게를 누르면 L4가 `RequestPause(AbortConfirm)`을 부른다. 확인하면 `Abort` 의도를 넣고, 취소하면 `ReleasePause(AbortConfirm)`으로 이어 간다.

---

## I15 연기 값 (연기 계산기 ↔ L2 ↔ L4 → L5) — 새로 (v1.4)

연기는 서버 PC에서 도는 Unity 프로그램(**연기 계산기**, 담당 L5)이 계산한다(D9). 폰은 계산하지 않고, 받은 값으로 그리고 노출량을 셈한다. 계산기와 폰은 서로 직접 붙지 않는다. 서버(L2)가 둘 사이를 넘겨 준다.

**누가 무엇을 정하나**

| 일 | 정하는 곳 |
| --- | --- |
| 훈련 시각, 발화 시각, 일시정지, 문 상태, 소화 여부, 화재 단계(`phases_s`) | 폰 (L5 엔진) |
| 구역마다 연기 짙기, 연기층 높이, 온도 | 연기 계산기 |
| 노출량(FED), 연기 단서, 뜨거운 문 판단, 이벤트 기록, 평가 | 폰 (L5 엔진). 받은 값으로 지금 규칙 그대로 |

**연결**
- 계산기는 `/ws/smoke/{device_id}?token=`에 붙는다. 토큰은 `DEVICE_TOKENS` 항목 끝에 `:smoke`를 붙인 것이다(예 `smoke_pc:tok456:smoke`). 다른 종류의 토큰으로는 이 경로에 붙을 수 없고, `smoke` 토큰으로는 `/ws/device/`에 붙을 수 없다.
- 계산기는 하나다. 새로 붙으면 옛 연결을 대신한다.
- 폰은 있는 `/ws/device/{device_id}`를 그대로 쓴다.
- 맵은 계산기가 I4 `GET /maps/{fm}/versions/{v}`로 받는다. 연기 메시지에 맵을 싣지 않는다.

**메시지**

```
서버 → 계산기
{ "type": "smoke_prepare", "run_id": "...", "floor_map_id": "fm_3f", "floor_map_version": 4,
  "scenario_id": "s_...", "state_interval_s": 0.5, "input_timeout_s": 3.0 }
{ "type": "smoke_stop", "run_id": "..." }                    // run이 끝나거나 취소되거나 닫힘

계산기 → 서버 → 폰
{ "type": "smoke_ready", "run_id": "...", "ready": true, "reason": null }
{ "type": "smoke_state", "run_id": "...", "fire_t": 41.5,
  "zones": { "z_corr_n": {"d": 0.42, "layer_y": 1.31, "temp_c": 48.0}, ... } }

폰 → 서버 → 계산기
{ "type": "fire_input", "run_id": "...", "fire_t": 41.2 | null, "running": true,
  "doors": { "e_lab_corr": false, ... }, "extinguished": false }
```

| 칸 | 뜻 |
| --- | --- |
| `fire_t` | 발화부터 잰 초. 일시정지한 시간은 넣지 않는다. 발화 전이면 `null`. `smoke_state`에서는 그 값이 가리키는 시각 |
| `running` | 훈련이 흐르고 있는가. 일시정지(중단 확인, 추적 상실)와 발화 전에는 `false` |
| `doors` | 맵의 모든 문(`type: door`)이 엔진에서 열려 있는가. 바뀐 것만이 아니라 **늘 전부** 보낸다 |
| `extinguished` | 불이 꺼졌는가. 꺼지면 연기를 새로 만들지 않고, 있던 연기는 남긴다 |
| `d` | 연기 짙기 0~1. 로그의 `zone_d`가 된다(I8) |
| `layer_y` | 연기층 아래 끝의 높이, 바닥에서 m. 연기가 없으면 천장 높이. 로그의 `layer_y`가 된다 |
| `temp_c` | 구역 온도. 뜨거운 문 판단(`hot_door_temp_c`)에 쓴다 |

- `zones`에는 그 맵의 모든 구역을 늘 넣는다. 하나라도 없거나 범위를 벗어나면 서버가 그 메시지를 버리고 로그에 남긴다.
- **`smoke_ready`의 `reason`** (`ready: false`일 때만): `no_calculator`(계산기가 붙어 있지 않음, 서버가 만듦), `preparing`(맵을 읽는 중), `busy`(다른 run을 계산하는 중), `map_failed`(이 맵을 계산할 수 없음. 예: 비스듬한 벽).

**순서**
1. 폰이 run을 만들면(I12) 서버가 계산기에 `smoke_prepare`를 보낸다. 계산기가 없으면 폰에 바로 `smoke_ready {ready: false, reason: no_calculator}`를 보낸다.
2. 계산기는 맵을 받아 준비하고 `smoke_ready`를 보낸다. 폰은 `ready: true`를 받아야 착용으로 넘어간다. 엔진의 `Begin()`도 한 번 더 확인한다(I14 `smoke_not_ready`).
   - `smoke_ready`는 `POST /runs`의 응답보다 먼저 올 수 있다. 폰은 모르는 `run_id`의 마지막 `smoke_ready`를 버리지 말고 들고 있는다.
3. RUN_START부터 폰이 `fire_input`을 보낸다. **값이 바뀌면 바로**, 바뀌지 않아도 `smoke.input_interval_s`마다 보낸다.
4. 계산기는 발화 뒤부터 `state_interval_s`마다 `smoke_state`를 보낸다. 발화 전에는 보내지 않고, 폰은 연기가 없는 것으로 본다.
5. run이 끝나면 서버가 `smoke_stop`을 보낸다. 계산기는 그 run의 상태를 버린다.

**시각 맞추기**
- 시계의 주인은 폰이다. 계산기는 마지막 `fire_input`의 `fire_t`에 받은 뒤 흐른 시간을 더한 시각까지만 계산한다. 앞서 있으면 기다린다. 뒤로 돌리지 않는다.
- `running: false`면 그 `fire_t`에서 멈춘다. 그래서 중단 확인이나 추적 상실 중에는 연기도 멈춘다.
- `input_timeout_s` 동안 `fire_input`이 없으면 멈춘다. 다시 오면 빠르게 계산해 따라잡고, 따라잡은 뒤에 `smoke_state`를 다시 보낸다.

**끊겼을 때**
- 폰은 새 값이 오지 않으면 **마지막 값을 그대로** 쓴다. 폰이 대신 계산하지 않는다.
- 발화 뒤 `running: true`인데 `network.lost_abort_s`를 넘게 `smoke_state`가 오지 않으면 L5가 ABORT(system, network)로 끝낸다. 서버 연결이 끊긴 것과 같은 규칙이다(I8).
- 폰이 다시 붙으면 서버가 마지막 `smoke_ready`와 `smoke_state`를 다시 보내고, 폰은 `fire_input`을 바로 보낸다.
- 계산기가 다시 붙으면 서버가 진행 중 run의 `smoke_prepare`와 마지막 `fire_input`을 다시 보낸다. 계산기는 처음부터 다시 계산해 따라잡는다. 이때 문이 언제 열렸는지는 알 수 없어 지금 문 상태로 계산한다. 그래서 값이 앞의 것과 조금 다를 수 있다.

**서버가 하는 것과 하지 않는 것**
- 폰의 메시지는 그 run의 기기가 보낸 것만, 계산기의 메시지는 진행 중 run의 것만 넘긴다. 나머지는 버리고 로그에 남긴다.
- 값을 고치거나 만들지 않는다. DB에도 저장하지 않는다. 평가에 쓰이는 값은 폰이 이벤트에 남긴다(I8).

**폰 안에서 (C#)**: L4가 `ISmokeSource`를 만들어 `RunContext.Smoke`로 넘긴다. L5는 이것으로 `IFireEngine`을 만든다. `RunContext.Smoke`가 `null`이면(PC 데모, 서버 없는 시험) 지금의 `FireEngine`이 계산한다.

```
interface ISmokeSource {
  bool Ready; string NotReadyReason;                    // 마지막 smoke_ready
  float? FireT;                                         // 마지막 smoke_state의 fire_t. 아직 없으면 null
  bool TryGet(string zoneId, out ZoneState state);      // 마지막 값. 아직 없으면 false
  event Action Received;                                // 새 smoke_state가 옴 (메인 스레드)
  void Send(FireInput input);                           // fire_input
}
```

---

## 계층별 책임

| 계층 | 만드는 경계 | 받는 경계 |
| --- | --- | --- |
| L1 맵 제작 | I2, I3 요청, `/maps/draft`·`/maps/editor` 안 코드 | I1, I3 응답, I4 |
| L2 서버 | I4, I6 `object_used`, I10, I11 응답, I12 응답, I5 응답, I15 `smoke_prepare`·`smoke_stop`과 넘겨 주기 | I3, I5, I6 ack, I8, I9, I11, I12, I15 |
| L3 IoT 버튼 | I5 | I5 응답 |
| L4 폰 앱 | I6 ack, I7, I13, I14 호출, I8·I9 전송, I12 요청, I15 `fire_input` 전송·`ISmokeSource` | I4, I6, I12 응답, I14 이벤트, I15 `smoke_ready`·`smoke_state` |
| L5 훈련 핵심 | I8, I9, I14 구현, I15 `FireInput` | I7, I13, I14 호출, I15 `ISmokeSource` |
| L5 연기 계산기 | I15 `smoke_ready`·`smoke_state` | I4, I15 `smoke_prepare`·`smoke_stop`·`fire_input` |
| L6 웹 화면 | I11 요청 | I4, I10, I11 응답 |

## 설정 키 (새로)

| 키 | 위치 | 뜻 | 계층 |
| --- | --- | --- | --- |
| `buttons.debounce_s` | 서버 | 같은 버튼 연타 무시 시간 | L2 |
| `buttons.heartbeat_s` | 서버 (heartbeat 응답으로 버튼에 전달) | 생존 신호 간격 | L2, L3 |
| `buttons.max_latency_ms` | 서버 (시험 기준) | 뗀 순간 → 폰 반영 목표 | L2 |
| `buttons.max_press_age_ms` | 서버 | 너무 늦은 누름을 넘기지 않는 기준 | L2 |
| `buttons.ack_timeout_s` | 서버 | ack 기다리는 시간 (교관 화면 경고) | L2, L6 |
| `button.max_hold_ms` | 버튼 펌웨어 | 떼지 않아도 보내는 누름 상한 | L3 |
| `runs.stale_s` | 서버 | 신호 없는 run을 닫는 시간 | L2 |
| `participant.max_grade`, `max_class`, `max_number` | `Config/mobile_runtime.json` (서버도 읽음) | 학생 번호 범위 | L2, L4 |
| `alignment.min_baseline_m` | `Config/mobile_runtime.json` (있음, 서버도 읽음) | A·B 최소 거리 | L1, L2, L4 |
| `alignment.min_anchor_to_door_m` | `Config/mobile_runtime.json` (서버도 읽음) | A·B와 문 사이 최소 거리 (warn) | L1, L2 |
| `maps.edge_zone_snap_m`, `maps.zone_overlap_m2` | 서버 검사 | 새 검사 기준 | L1, L2 |
| `maps.max_scan_bytes`, `maps.max_file_bytes` | 서버 (`/maps/authoring-kit`로 전달) | 스캔 파일·사진 크기 상한 | L1, L2 |
| `scan.*`, `editor.*` | 서버 (`/maps/authoring-kit`로 전달) | 변환·편집기 값 | L1 |
| `tracking.lost_grace_s` | `Config/runtime.json` | 추적 상실을 기다려 주는 시간 | L4, L5 |
| `network.lost_abort_s` | `Config/runtime.json` | 서버 연결 상실 후 중단까지 | L4, L5 |
| `interact.button_handle_min_hold_s` | `Config/runtime.json` | 버튼 손잡이 확인 최소 누름 | L5 |
| `items.spray_from_any_slot` | `Config/runtime.json` | 소화기가 가방에 있어도 분사 | L5 |
| `doors.open_by`, `doors.crossing.*` | `Config/runtime.json` (`mobile_runtime.json`에서 옮김) | 문 통과 판단 | L5 |
| `doors.wait.radius_m`, `.hold_s`, `.max_move_m` | `Config/runtime.json` | 문 앞에서 기다림 판단 (v1.3) | L5 |
| `smoke.state_interval_s`, `smoke.input_timeout_s` | 서버 (`smoke_prepare`로 계산기에 전달) | 연기 값을 보내는 간격, 폰 소식이 없으면 멈추는 시간 (v1.4) | L2, L5 계산기 |
| `smoke.input_interval_s` | `Config/runtime.json` | `fire_input`을 다시 보내는 간격 (v1.4) | L5 |
| `smoke.ready_timeout_s` | `Config/mobile_runtime.json` | 착용 전에 계산기 준비를 기다리는 시간 (v1.4) | L4 |
| `night.*` | `Config/mobile_runtime.json` | 밤 연출 기본값, 카메라 밝기 하한 | L4 |
| `web.*` | 서버 (`/staff/ui-config`) | 교관 화면 갱신 주기, 경고 기준 | L6 |

## 결정 X1~X5 (12/12 사용자 결정)

| # | 내용 | 결정 |
| --- | --- | --- |
| X1 | 한 맵에 시나리오 여러 개 | **1개로 시작.** v1 묶음은 시나리오 1개. 불 위치를 바꾸려면 맵 새 버전을 올린다. 불·NPC 위치 기준을 시나리오로 옮기는 일은 v2로 미룬다 |
| X2 | extinguish 항목을 켤지 (`mvp_only` 해제) | **끈다.** 지금처럼 해당 없음. 기존 표준 로그 3종의 기대값은 바뀌지 않는다 |
| X3 | 새 표준 로그 3종의 기대값 | **승인함(2026-12-23).** 생성한 값이 아래 참고값과 같다. 구현 때 `gen_golden.py`로 만들어 실제 값을 확인한 뒤 사람이 승인한다. 손 계산 참고값: `button_run` escaped 100%, `nocheck_run` escaped 64%, `tracking_lost_run` aborted 36% |
| X4 | 스캔 기기와 Mac·Xcode | **LiDAR 기기만 있다.** Mac이 없어 스캔 앱을 빌드하지 않는다. RoomPlan을 쓰는 **기존 앱** 중 방 구조(벽·문·통로)를 파일로 내보내는 것을 골라 I1로 삼는다. 앱과 형식은 L1이 조사해 정한다(아래 I1) |
| X5 | 설정 기본값 | **제안값대로 시작**하고 현장 시험 뒤 조정한다. 값은 아래 표 |

**X5 기본값**

| 키 | 값 | 키 | 값 |
| --- | --- | --- | --- |
| `buttons.debounce_s` | 1.0 | `runs.stale_s` | 60 |
| `buttons.heartbeat_s` | 30 | `participant.max_grade` / `max_class` / `max_number` | 3 / 20 / 60 |
| `buttons.max_press_age_ms` | 3000 | `tracking.lost_grace_s` | 3 |
| `buttons.ack_timeout_s` | 2.0 | `network.lost_abort_s` | 30 (`runs.stale_s`보다 짧게) |
| `buttons.max_latency_ms` | 500 | `interact.button_handle_min_hold_s` | 0.5 (PC 손잡이 확인과 같음) |

나머지 키는 각 계층 명세서의 제안값을 기본값으로 쓴다.

## 요청 처리 결과

`채택`은 그대로 반영한 것, `바꿔 채택`은 취지는 살리되 다른 요청과 맞추느라 모양을 바꾼 것, `안 함`은 반영하지 않은 것이다.

| 요청 | 처리 | 반영 위치 |
| --- | --- | --- |
| L1 R1 I2 칸 추가·왼손 좌표 | 채택 | 공통 규칙, I2 |
| L1 R2 issues level·target·새 code | 채택 (`level`로 이름 통일) | I3 |
| L1 R3 불 정본을 시나리오로, `title` | `title` 채택. 정본 이동은 결정 X1, v1은 시나리오 1개 | I3 |
| L1 R4 `/maps/draft`, `authoring-kit`, `editor` | 채택 | I3 |
| L1 R5 `editor_state`, L1이 I4를 받음 | 채택 | I3, I4 |
| L1 R6 `created_at` 서버, `device` 뜻 | 채택 | I3 |
| L1 R7 설정 키 | 채택 (A·B 키는 `alignment.*`로 통일, L2 R7) | 설정 키 |
| L2 R1 검사 함수가 code를 돌려줌, C#도 같은 code | 채택 | I3 |
| L2 R2 severity·zone_unreachable·묶음 `name` | 채택 (`severity` 대신 `level`) | I3, I4 |
| L2 R2d 시나리오 여럿과 불 위치 충돌 | 결정 X1, v1은 1개 | I3 |
| L2 R3 `boot`, `age_ms`, `prev_rtt_ms`, `press_id`, `reason` | 채택 | I5 |
| L2 R4 `busy`, 교관 강제 닫기, 같은 기기 새 run | 채택 | I11, I12 |
| L2 R5·R5b sessions v2, 학생 번호 정규화·거르기 | 채택 | I12, I10 |
| L2 R6 WS abort `reason` | 채택 | I12, I8 |
| L2 R7 A·B 키는 `mobile_runtime.json` | 채택 | 설정 키 |
| L2 R8 버전 목록, 맵별 짝, `button_log` | 채택 | I4, I10 |
| L2 R9 ack는 엔진 반영 뒤 | 채택 | I6 |
| L2 R10 오류 code | 채택 (+`run_not_cancellable`) | 공통 규칙 |
| L3 1 `boot`, 중복 키 | 채택 | I5 |
| L3 2 `age_ms`, `max_press_age_ms` | 채택 | I5 |
| L3 3 heartbeat `boot`, `uptime_s` | 채택 | I5 |
| L3 4 heartbeat 응답 `heartbeat_s`, `stay_awake` | 채택 | I5 |
| L3 5 `BUTTON_TOKENS` 형식, 401 | 채택 | 공통 규칙 |
| L3 6 지연 시작점 = 뗀 순간 | 채택 | I5 |
| L3 7 `routed: false`의 `reason` | 채택 | I5 |
| L3 8 설정 키 | 채택 | 설정 키 |
| L3 U8 `held_ms`를 판정에 쓰나 | 판정에 씀 (L5 R1) | I7 |
| L4 R1 Tutorial에서도 버튼 받기 | 안 함. Tutorial을 쓰지 않음(L5) | I14 |
| L4 R2 ack `reason`, `t`, 다시 온 press_id | 바꿔 채택: `result` 3값 + `reason` + `t` | I6 |
| L4 R3 Abort에 by·reason | 채택 | I7 |
| L4 R4 run 취소 API | 채택 | I12 |
| L4 R5 status `phase` | 채택 | I12, I11 |
| L4 R6 닫힌 run에 늦게 온 기록 | 채택 (받아 저장) | I12 |
| L4 R7 훈련 수명 경계 | 채택 (L5 R6과 합쳐 I14) | I14 |
| L4 R8 Ready의 뜻 | 채택 | I13 |
| L4 R9 시나리오 `lighting` | 채택 | I3 |
| L4 R10 zone_graph 다르면 훈련 막기 | 채택 | I4 |
| L4 R11 학생 번호 정규식을 계약에 | 채택 | I12 |
| L4 U11 / L5 U5 망 끊김 때 일시정지 | 멈추지 않음, `network.lost_abort_s` 넘으면 중단 (L5 권고) | I8 |
| L5 R1·R2 `PressId`, `ServerTime`, `HoldSeconds = held_s` | 채택 (Staff는 null) | I7 |
| L5 R3 버튼 수건은 켜기만 | 채택 | I7 |
| L5 R4 essential은 `runtime.json` kind별 | 채택 | I7 |
| L5 R5 `IntentHandled`, ack에 결과 | 채택 | I6, I14 |
| L5 R6 `IFloorMapSource` + `RunContext` | 채택 (I14) | I14 |
| L5 R7 RUN_START `checkable_edges` | 채택 | I8 |
| L5 R8 `held_s`, `server_time` | 채택 | I8 |
| L5 R9 DOOR_OPEN은 통과 순간 닫힌 문 | 채택 | I8 |
| L5 R10 새 칸은 선택 | 채택 | 공통 규칙, I8 |
| L5 R11 `network` 조건 | 채택 | I8 |
| L5 R12 `IAimSource` 지움 | 채택 | I13 |
| L5 R13 설정 키 | 채택 | 설정 키 |
| L6 R1·R2 `/staff/runs/active`, `/staff/buttons` 모양 | 채택 | I11 |
| L6 R3 `reason`, `device_offline` | 채택 | I5 |
| L6 R4 ack 기록 | 채택 | I11 |
| L6 R5 대신 누르기가 `press_id` 돌려줌 | 채택 | I11 |
| L6 R6 대신 누르기 `held_s: null` | 채택 | I6, I7 |
| L6 R7 `/staff/devices`에 `kind` | 채택 | I11 |
| L6 R8·R9 `/staff/ui-config`, `/staff/reports`, 토큰 없는 `/static/*` | 채택 | I11, 공통 규칙 |
| L6 R10 목록 칸 추가 | 채택 | I10 |
| L6 R11 상세 모양 | 채택 | I10 |
| L6 R12 요약 `basis`, `graded_n`, `na_n` | 채택 | I10 |
| L6 R13 `server_time` | 채택 | 공통 규칙 |
| L6 Q 대신 누르기를 짝 있는 대상만? | 짝 없어도 됨 | I11 |

## v1.1에서 정한 것 (12/12)

계층 명세서를 v1에 맞춘 뒤 11절에 남은 차이다.

| 출처 | 차이 | 정한 것 | 반영 위치 |
| --- | --- | --- | --- |
| L2 | 스키마 위반·목록에 없는 업로드 파일의 code가 없음 | `schema_invalid`, `file_unlisted` | I3 |
| L2 | 한 버튼이 두 맵에 묶였고 두 맵 모두 훈련 중 | `reason: ambiguous` | I5 |
| L2 | 기기 `kind`를 어디서 정하나 | `DEVICE_TOKENS` 항목 끝 `:web` | I11 |
| L5 1 | L4가 `AbortConfirm`을 걸고 풀 방법 | `RequestPause`, `ReleasePause` | I14 |
| L5 2 | `Prepare`·`Begin` 실패 알림 | `LifecycleResult {Ok, Reason}` | I14 |
| L5 3 | `IntentResult` 모양 | `{Applied, Reason, T}`, rejected 이유 10개 | I14 |
| L5 4 | 서버 연결 상태를 L5가 어디서 받나 | `NetworkConnected` (L4가 설정) | I14 |
| L6 N1 | 서버가 ack를 받은 시각의 칸 이름 | `ack_received_at` | I6 |
| L6 N2 | 비교하지 않은 run의 `server_check_status` | 재계산 중 `pending`, 평가 없음 `null` | I9, I10 |
| L6 N3 | close의 응답과 오류 | `{ok, run_id, closed_by}`, 404 `not_found`, 409 `run_not_active` | I11, 공통 규칙 |
| L6 N4 | 요약 요청의 `from`·`to` | 목록과 같은 거르기 | I10 |
| L6 N5 | ui-config에 `buttons.ack_timeout_s` | 넣음 | I11 |
| L6 N6 | 목록에 `closed_by` 없음 | 넣음 | I10 |

## v1.2에서 정한 것 (12/17)

계층 명세서 여섯 개를 경계별로 맞대어 찾은 차이다. 계층 명세서 본문도 모두 이대로 고쳤다.

**동작이 틀어지는 것**

| # | 차이 | 정한 것 | 반영 위치 |
| --- | --- | --- | --- |
| 1 | L4는 수건 버튼 한 번에 의도 둘을 같은 `press_id`로 낸다. L5는 같은 `press_id`의 두 번째를 버린다 → 수건을 쓸 수 없음 | 중복 키 `(PressId, Kind)`. ack는 둘을 합쳐 한 번 | I6, I7 (L4, L5) |
| 2 | L2 목록은 50개에서 잘린다. L6는 전부 온다고 보고 반을 묶는다 → 기록이 빠짐 | 나눠 주지 않는다. `limit`, `offset`, `reports.page_size` 삭제 | I10 (L2) |
| 3 | `staff_inputs`의 대상은 이벤트 `data`에서 얻을 수 없는 종류가 있다 | `press_id`로 누름 기록에서 찾는다 | I10 (L2) |
| 4 | L6는 `ended_at: null`을 진행 중으로 읽는다. 서버가 닫은 run에 `ended_at`을 쓴다는 말이 없다 | 끝나는 모든 경우에 쓴다 | I12 (L2) |
| 5 | 버튼 응답이 폰 ack를 기다리는지 적혀 있지 않다 | 기다리지 않는다 | I5 |

**같은 응답을 다르게 적은 것**

| # | 차이 | 정한 것 | 반영 위치 |
| --- | --- | --- | --- |
| 6 | `/staff/runs/active`: L2 `run` + 맵의 `presses`, L6 `active_run.presses` | `active_run`, `presses`는 맵에 | I11 (L2, L6) |
| 7 | ack 시각: L2 `ack.at`, L6 `ack.received_at`, v1.1 `ack_received_at` | `press.ack_received_at` | I11 (L2, L6) |
| 8 | "ack 안 옴"을 L2와 L6가 각각 계산 | 서버의 `state` 하나 | I11 (L6) |
| 9 | 버튼 끊김: L2 `online`(75초), L6 `web.button_silent_s`(90초) | 화면이 판단. `online`, `buttons.offline_after_s` 삭제 | I11 (L2) |
| 10 | `/staff/buttons`의 `in_latest_version`, `uptime_s`가 한쪽에만 있음 | 둘 다 넣음 | I11 (L2, L6) |
| 11 | `phase`의 자리 | `/staff/devices` 항목의 `status` 안 | I11 (L2) |
| 12 | 요약의 칸 이름이 모두 다름 (`mean`/`avg`, `good`/`good_n`, `runs`/`run_count`) | L6 쪽 이름. `_n`은 개수 | I10 (L2) |
| 13 | `most_missed` 순서: L2 인원 수, L6 비율. 개수 키도 둘 | 비율 순으로 모두. `web.missed_top_n`으로 화면이 자름. `reports.summary_top_missed` 삭제 | I10 (L2, L6) |
| 14 | `staff_inputs`: L2 `{t, type, target}`, L6 `{t, target_id, event}` | `{t, type, target_id, press_id}` | I10 (L2, L6) |
| 15 | `server_check.diff`: L2 `{item}`, L6 `{path}`. `pending`이 둘 다 없음 | `{item, phone, server}`, `pending` 넣음 | I9 (L2, L6) |
| 16 | `items_meta`, `report_text`의 칸 | 위 I10 모양 | I10 (L2, L6) |
| 17 | L5가 `Prepare`·`Begin`을 `void` + 예외로, 이유 이름도 다르게 적음 | `LifecycleResult`, 이유 5개(`not_ready` 더함) | I14 (L5) |

**한 값을 두 곳에 둔 것, v1.1이 본문에 안 들어간 것**

| # | 차이 | 정한 것 | 반영 위치 |
| --- | --- | --- | --- |
| 18 | 크기 상한: L1 `scan.max_file_mb`·`editor.max_photo_mb`, L2 `maps.max_*_bytes` | L2 키만 | I3 (L1) |
| 19 | 학생 번호 범위가 서버와 폰 설정에 따로 | `mobile_runtime.json` 하나 | I12 (L2, L4) |
| 20 | 최근 누름 개수: L2 `staff.recent_presses`, L6 `web.recent_presses_n` | `web.recent_presses_n` | I11 (L2) |
| 21 | v1.1의 `ambiguous`, `closed_by`(목록), close 응답·`run_not_active`, ui-config의 `buttons`, `RequestPause`, `NetworkConnected`가 본문에 없음. `window`와 손잡이 없는 문의 처리, 재전송 조건(409·429)도 다름 | 본문에 넣음 | L2~L6 |

## v1.3에서 정한 것 (12/28 사용자 결정)

문에 버튼을 붙이지 않는다. 실제 문은 열어 두고, AR로 닫힌 문을 보인다.

| 학생이 한 일 | 뜻 | 남는 이벤트 |
| --- | --- | --- |
| AR 문 앞에서 기다림 | 문 상태를 확인함 | HANDLE_CHECK |
| 문을 지나감 | 문을 열고 감 | DOOR_OPEN (지금 규칙 그대로) |

| # | 바뀌는 것 | 반영 위치 |
| --- | --- | --- |
| 1 | HANDLE_CHECK를 L5가 위치로 남긴다. 손잡이 버튼과 `interact.button_handle_min_hold_s`는 쓰지 않는다 | I7, I8 (L5) |
| 2 | `checkable_edges`는 맵의 모든 문이다. 그래서 **확인하지 않고 지나간 문은 모두 감점 대상**이 된다. 예전에는 버튼이 있는 문만 셌다 | I8, I14 (L4, L5) |
| 3 | 폰은 닫힌 문을 AR 문짝으로 그리고, 지나가면 열린 모습으로 바꾼다. 윤곽은 안전 층에 그대로 그린다 | L4 4.7 |
| 4 | 문 손잡이 버튼 1~2개가 필요 없다 | L3 |
| 5 | 이벤트 모양, 평가 식, 표준 로그 6종의 기대값은 그대로다 | I8, I9 |

**시작값 (제안, 현장에서 재고 조정)**: `doors.wait.radius_m` 1.0, `doors.wait.hold_s` 2.0, `doors.wait.max_move_m` 0.3. 거리만 보면 문으로 걸어가는 학생도 1 m 안에 1초쯤 머물러 확인한 것이 된다. 그래서 거의 멈춰 있는지도 본다.

## v1.4에서 정한 것 (12/29 사용자 결정)

연기는 서버 PC가 계산하고 폰은 받은 값을 그린다(D9). 12/25 디스코드에서 정한 것을 경계로 옮겼다.

| # | 바뀌는 것 | 반영 위치 |
| --- | --- | --- |
| 1 | 새 경계 I15: 메시지 5종 `smoke_prepare`, `smoke_stop`, `smoke_ready`, `smoke_state`, `fire_input` | I15 |
| 2 | 서버가 계산기와 폰 사이를 넘겨 준다. 토큰 종류 `:smoke` | I15, I11 (L2) |
| 3 | 훈련을 시작하려면 연기 계산기가 준비돼 있어야 한다 | I14 `smoke_not_ready`, I15 (L4, L5) |
| 4 | 새 값이 `network.lost_abort_s`를 넘게 오지 않으면 중단. 이유는 있는 값 `network`를 쓴다 | I15 (L5) |
| 5 | PC 데모(v1)와 서버 없는 시험은 지금의 `FireEngine`을 그대로 쓴다. `ref_fire.py`와 화재 튜닝 목표는 PC 데모에만 해당한다 | I15 |
| 6 | 이벤트 모양, 평가 식, 표준 로그 6종의 기대값은 그대로다 | I8, I9 |

**시작값 (제안, 현장에서 조정)**: `smoke.state_interval_s` 0.5, `smoke.input_interval_s` 1.0, `smoke.input_timeout_s` 3.0, `smoke.ready_timeout_s` 20.

**아직 정하지 않은 것 (사람)**

| # | 문제 | 왜 정해야 하나 |
| --- | --- | --- |
| S1 | 짙기의 기준. 계산기 시험판은 "10 m 앞까지 보이는 연기 = 0.3"으로 본다 | 평가가 `zone_d` 0.3 이상을 "짙은 연기"로 센다. 기준이 바뀌면 코·입 보호 점수가 달라진다 |
| S2 | 불의 세기. 시험판은 의자 하나이고, 예전 모델은 60초 뒤 방 전체다 | 연기가 퍼지는 빠르기가 시나리오 시간과 맞아야 한다. 시험판에서는 세 복도가 거의 같이 어두워져 "남쪽은 오래 안전"이 되지 않는다 |
| S3 | 출구(계단)의 연기. 예전 모델은 늘 0이고, 시험판은 빠져나가지 않는다 | 출구 앞에서 노출량이 쌓이는지가 달라진다 |
| S4 | 더 자세한 연기 모양(구역 하나에 값 하나가 아니라 작은 칸마다) | 지금은 방마다 한 값이라 방 안에서 짙기가 고르다. 필요하면 `smoke_state`에 선택 칸을 더한다 |
