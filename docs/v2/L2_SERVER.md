# L2 서버 — 계층 명세서

> **상태: 초안 (2026-12-12), 사람 승인 전. INTERFACES.md 확정안 v1(커밋 02c9e6e)에 맞췄다.** 이 문서와 [INTERFACES.md](INTERFACES.md)가 다르면 INTERFACES.md가 맞다. 결정 D1~D9는 [README.md](README.md)에 있다. 승인 전까지 저장소의 단일 기준은 `docs/SPEC.md`(9장, 14.6)와 `server/app/schemas.py`다.
> 표기: **[제안]**은 이 문서가 처음 정하는 값이다. 사람이 확정할 때까지 임시로 쓴다(INTERFACES 미결정 X5). 수치는 설정 키 이름으로 적고, 기본값은 5.6절 표에만 둔다.

## 1. 목적과 범위

L2는 시연 노트북에서 도는 FastAPI 서버(`server/`)다. 맵, 버튼, 훈련 기록이 모두 이 서버를 거친다. 다른 계층은 L2의 내부를 몰라도 된다. HTTP와 WebSocket 형식만 지키면 된다.

**하는 것**

| # | 일 | 경계 |
| --- | --- | --- |
| 1 | 맵 저장소: 맵 묶음 검사·저장(불변 버전), 안내 사진 파일, `editor_state` 보관, zone_graph 생성, 목록·내려받기 | I3, I4 |
| 2 | L1 편집기 자리: `/maps/draft`(변환 경로), `/maps/authoring-kit`(템플릿·설정 값), `/maps/editor`(페이지). 경로·인증·크기 제한만 L2이고 안의 코드는 L1이다 | I3 |
| 3 | 버튼 짝 표: `(floor_map_id, button_id) → target_id`. 맵 버전 밖에 둔다 | I11 |
| 4 | 버튼 신호 받기: 버튼 토큰, `(button_id, boot, seq)` 중복 제거, 늦은 누름·연타 거르기, heartbeat와 그 응답 | I5 |
| 5 | 버튼 → 폰 중계: 한 맵에 진행 중 run 하나, WebSocket `object_used`와 ack 기록 | I6 |
| 6 | 훈련 세션·run: 맵 버전, 학년-반-번호, 409 `map_busy`, 취소, 신호 없는 run 닫기 | I12 |
| 7 | 이벤트·평가 받기(있음), 서버 재평가 `server_check` | I8, I9 |
| 8 | 레포트 조회: 목록, 상세, 반 요약 | I10 |
| 9 | 교관 명령·상태, 교관 화면·레포트 뷰어 페이지와 `/static/*` 제공 | I11 |
| 10 | LLM 중계(NPC 대사, 레포트 문장): 지금 그대로 | SPEC 8장 |
| 11 | 연기 값 중계: 연기 계산기와 폰 사이에서 메시지를 넘긴다 | I15 |

**하지 않는 것**
- **점수를 정하지 않는다.** 정본은 폰의 평가 결과다(I9). 서버는 같은 규칙(`ref_eval.py`)으로 다시 계산해 비교만 한다.
- **검사 규칙을 따로 만들지 않는다.** 맵 검사는 `contracts/tools/ref_floor_map.py`의 함수가 한다. L2는 스키마 검사, 묶음·사진 검사, 같은 층 검사, code → 한국어 문장, path → `target`만 더한다.
- **스캔 변환과 편집기를 만들지 않는다.** `/maps/draft`가 부르는 변환기와 `/maps/editor`의 페이지는 L1이 만든다.
- **웹 화면을 만들지 않는다.** 교관 화면과 레포트 뷰어의 HTML·JS는 L6 몫이다. L2는 API와 파일 제공만 한다.
- **버튼 의미를 해석하지 않는다.** `held_ms`가 충분한지, 기물 종류가 무엇인지는 보지 않는다. 그대로 폰에 넘긴다. 누르고 있기 판단은 L5(I7)다.
- **연기를 계산하지 않는다.** 계산은 따로 도는 연기 계산기(L5)가 한다. 서버는 모양만 검사해 넘기고, 값을 고치거나 저장하지 않는다.
- **조작을 다시 보내지 않는다.** ack가 없어도 재전송하지 않는다. 교관 화면에 "ack 안 옴"으로만 보여 준다.
- **이벤트를 지어내지 않는다.** 서버가 run을 닫아도 events에 ABORT를 쓰지 않는다. run 행에 `closed_by`만 남긴다.
- **학생 이름·개별 로그인**: 두지 않는다(D6, D8).
- **여러 서버, 여러 작업자 프로세스**: 두지 않는다. 버튼 상태와 WebSocket 연결이 한 프로세스 메모리에 있다. uvicorn은 작업자 1개로 띄운다.
- **인터넷 밖 공개, HTTPS**: 하지 않는다. 훈련용 공유기 하나(D4) 안에서만 쓴다(10절 U5).

## 2. 쓰는 경계

| 경계 | L2가 | 상대 | 전송 | 이 문서의 절 |
| --- | --- | --- | --- | --- |
| I3 맵 올리기·검사 | 받는다 | L1 편집기 | HTTP | 4.1, 5.1 |
| I4 맵 목록·내려받기 | 만든다 | L1 편집기, L4 폰, L6 뷰어 | HTTP | 4.1, 5.1 |
| I5 버튼 신호 | 받고 응답을 만든다 | L3 버튼 | HTTP | 4.2, 5.2 |
| I6 기물 작동 | `object_used`를 만들고 ack를 받는다 | L4 폰 | WebSocket | 4.3, 5.3 |
| I8 이벤트 로그 | 받는다 | L4 폰 (L5가 만든 것) | HTTP | 4.5, 5.4 |
| I9 평가 결과 | 받는다 | L4 폰 (L5가 만든 것) | HTTP | 4.5, 5.4 |
| I10 레포트 조회 | 만든다 | L6 뷰어 | HTTP | 4.6, 5.5 |
| I11 교관 명령·상태 | 요청은 받고 응답을 만든다 | L6 교관 화면 | HTTP | 4.7, 5.5 |
| I12 훈련 세션 | 요청은 받고 응답·WS 메시지를 만든다 | L4 폰 | HTTP + WebSocket | 4.4, 5.3, 5.4 |
| I15 연기 값 | `smoke_prepare`·`smoke_stop`을 만들고 나머지는 넘긴다 | 연기 계산기(L5), L4 폰 | WebSocket | 4.9, 5.3 |

L2가 쓰는 계약 파일(승인 후)은 다음과 같다.
- `contracts/schemas/`: `floor_map`, `scenario`, 새 `map_bundle`, `map_issue`, `button_press`, `button_heartbeat`, `report_list`, `report_detail`, `report_summary`
- `contracts/tools/ref_floor_map.py`: `check`, `check_scenario`, `anchor_clearance`(모두 `(path, code, level, message)`를 돌려줌), `to_zone_graph`
- `contracts/tools/ref_eval.py`: `ZoneGraph`, `evaluate`
- `unity/Assets/FireDrill/Config/`: `evaluation.json`(재평가, `items_meta`), `mobile_runtime.json`(`alignment.*`)

## 3. 구성 요소

`server/app/` 안을 다음처럼 나눈다. 지금은 `factory.py` 하나에 모든 경로가 있다. 새 기능은 모듈마다 `APIRouter`를 만들고, `factory.create_app`은 조립만 한다.

| 구성 요소 | 파일 (새로/있음) | 하는 일 | 의존 |
| --- | --- | --- | --- |
| 앱 조립 | `factory.py` (있음, 줄임) | 설정·DB·허브·라우터 조립, 오류 형식, 인증, `/static` 연결, 시작·종료 작업 | 아래 전부 |
| 설정 | `settings.py` (있음, 키 추가) | 5.6절의 키 | — |
| DB | `db.py` (있음, 표 추가) | 표 정의, `init_db`, 옮기기(`migrate`) | settings |
| 계약 모델 | `schemas.py` (있음, 모델 추가) | 요청·응답·WS 메시지 Pydantic 모델 | — |
| 계약 도구 연결 | `refs.py` (새로) | `contracts/tools`를 불러오는 곳은 여기 하나. `ref_floor_map`, `ref_eval`을 감싼다 | settings |
| 맵 저장소 | `maps.py` (새로) | 묶음 검사, 저장, 목록, 내려받기, 사진, `editor_state` | refs, db |
| 검사 문장 | `issues.py` (새로) | `(path, code, level, message)` → `{path, code, level, message_ko, target}` | refs |
| 편집기 자리 | `authoring.py` (새로) | `/maps/draft`, `/maps/authoring-kit`, `/maps/editor` 경로. 변환 함수는 L1 모듈을 부른다 | settings, L1 모듈 |
| 버튼 짝 표 | `pairs.py` (새로) | 짝 정하기·풀기·찾기 | db, maps |
| 버튼 신호 | `buttons.py` (새로) | 토큰, 중복, 늦은 누름, 연타, heartbeat, 누름 기록 | db, pairs, relay |
| 중계 | `relay.py` (새로) | 누름 → 진행 중 run 찾기 → `object_used` 보내기, ack 기록 | runs, devices |
| run 관리 | `runs.py` (새로) | 세션·run 만들기, 맵 잠금, 취소, 닫기, 오래된 run 정리 | db, maps |
| 재평가 | `server_check.py` (새로) | 받은 이벤트로 `ref_eval.evaluate` → 폰 결과와 비교. finish 뒤 백그라운드로 | refs, db |
| 레포트 조회 | `reports.py` (새로) | 목록, 상세, 반 요약 | db |
| 기기 허브 | `devices.py` (있음, 추가) | WebSocket 연결, status(`phase` 포함), `abort`, 새로 `send`, ack 콜백 | — |
| 연기 중계 | `smoke.py` (새로) | `/ws/smoke/{device_id}`, 계산기 연결 하나, run마다 마지막 `smoke_ready`·`smoke_state`·`fire_input` 보관 | runs, devices |
| LLM 중계 | `llm.py`, `templates.py` (있음) | 그대로 | — |
| 시계 | `clock.py` (새로) | `now()`(UTC 벽시계)와 `mono()`(단조 시계). 시험에서 가짜 시계로 바꾼다 | — |

**상태를 두는 곳**
- **DB**: 맵·버전·파일 목록, 짝 표, 버튼 마지막 상태, 누름 기록, 세션·run, 이벤트, 평가, 재평가, 레포트 문장.
- **메모리**: WebSocket 연결, 기기별 마지막 status(지금처럼), 진행 중 run의 마지막 연기 메시지(4.9), run별 마지막 활동 시각(DB에도 주기적으로 쓴다).
- 서버를 다시 켜도 진행 중 run과 맵 잠금은 DB에 남는다. 폰이 다시 붙지 않으면 4.4의 정리 규칙으로 닫힌다.

## 4. 동작

### 4.1 맵 저장소 (I3, I4)

**검사 (`POST /maps/validate`, `POST /maps`도 같은 함수)**

INTERFACES I3의 순서대로 한다: 스키마 → `ref_floor_map` 함수들 → 묶음과 사진 → 같은 층인지. 앞 단계가 실패해도 뒤 단계를 할 수 있으면 계속해서 문제를 한 번에 모두 돌려준다. 단, 스키마가 실패하면 그 뒤는 하지 않는다(모양이 틀린 JSON에 참조 검사를 돌리면 예외가 난다).

| 단계 | 검사 | 근거 | code |
| --- | --- | --- | --- |
| 1 | JSON 스키마: `map_bundle`(시나리오 **정확히 1개**, X1), 그 안의 `floor_map`, `scenarios[0]` | `jsonschema` (Draft 2020-12) | `schema_invalid` |
| 2 | 맵 안 참조, 출구 연결, 구역 겹침, 문 위치, 기준선 | `ref_floor_map.check(fm, …)` | `edge_same_zone`, `edge_side_missing`, `no_exit`, `zone_unreachable`, `no_exit_path`, `edge_far_from_zones`, `zone_overlap`, `zone_type_unknown`, `door_handle_missing`, `baseline_short` |
| 3 | 시나리오의 맵 참조. 출발점과 NPC가 구역 안에 있는가, `initial_doors`·`door_events`가 문인가(통로는 안 됨. `blocked_edges`는 됨). 엔진 `TrainingLifecycle.Check`가 거절할 것을 저장 때 잡는다 | `ref_floor_map.check_scenario(fm, sc)` | `spawn_outside` 등 |
| 4 | A·B 옆 문 (`warn`) | `ref_floor_map.anchor_clearance(fm, …)` | `anchor_near_door` |
| 5 | 묶음과 사진: `files` 이름 형식·중복, `anchors.*.photo`가 `files`에 있음, 저장 때는 올라온 파일과 `files`가 같음 | `maps.py` | `file_missing`, `file_unlisted` |
| 6 | 같은 층: 이미 있는 `floor_map_id`면 `building_id`가 같은가, 시나리오의 `building_id`가 맵과 같은가 | `maps.py` | `bundle_floor_mismatch` |

- 2~4단계의 기준값은 서버가 함수 인자로 넘긴다. `alignment.min_baseline_m`, `alignment.min_anchor_to_door_m`(`mobile_runtime.json`), `maps.edge_zone_snap_m`, `maps.zone_overlap_m2`(서버 설정).
- `level`이 `error`인 것이 하나라도 있으면 `ok: false`이고 저장하지 않는다. `warn`만 있으면 저장한다.
- 편집기 쪽에서 쓰는 같은 값은 `/maps/authoring-kit`로 내준다. 그래서 편집기와 서버의 기준이 어긋나지 않는다.

**검사 결과 → `issues[]`**
- `path`, `code`, `level`은 함수가 준 값 그대로다. 시나리오 쪽 path(`scenario.…`)는 서버가 `$.scenarios[0].…`로, 맵 쪽 path(`$.…`)는 `$.floor_map.…`로 바꿔 적는다.
- `message_ko`는 `issues.py`의 code → 한국어 문장 표로 만든다. 예: `edge_same_zone` → "문 {target}의 양쪽 구역이 같습니다. 한쪽을 다른 구역으로 바꾸세요." 표에 없는 code는 함수의 `message`를 그대로 쓴다.
- `target`은 path에서 서버가 찾는다. `$.floor_map.edges[3].to`면 `floor_map.edges[3].id`, `$.scenarios[0].blocked_edges[1]`이면 그 값(`e_…`)이다. 특정 대상의 문제이면 늘 채운다. 대상이 없는 문제(`no_exit` 등)만 `null`이다.

**저장 (`POST /maps`)**
1. multipart를 받는다. `bundle`(JSON 글), `files`(파일 여러 개, 파일 이름 = 묶음의 `files` 이름).
2. 위 검사를 한다. `error`가 있으면 422 `map_invalid` + `issues`.
3. 서버가 값을 덮어쓴다(I3).
   - `floor_map.version` = 그 `floor_map_id`의 마지막 버전 + 1 (없으면 1). 클라이언트 값은 무시한다.
   - `floor_map.created_at` = 서버 시각.
   - `floor_map.device`는 그대로 둔다(`"<스캔 기기> via web-editor"` 허용).
4. `zone_graph` = `ref_floor_map.to_zone_graph(floor_map)`. 버전을 덮어쓴 뒤에 만든다.
5. 사진을 임시 폴더 `maps.dir/{fm}/.tmp-{uuid}/`에 쓴다.
6. 한 트랜잭션으로 `floor_maps`(없으면 만듦, `name`·`latest_version`·`updated_at` 갱신), `floor_map_versions`, `map_files`를 쓴다. `(floor_map_id, version)`이 기본 키라 동시에 두 번 올려도 하나만 들어간다. 충돌하면 3단계부터 한 번 다시 한다.
7. 커밋한 뒤 임시 폴더를 `maps.dir/{fm}/{version}/`으로 바꾼다. 커밋이 실패하면 임시 폴더를 지운다. 서버가 켜질 때 남은 `.tmp-*`를 지운다.
8. `buildings`에 그 `building_id` 행이 없으면 하나 만든다(이름 = building_id). 있으면 건드리지 않는다. 기존 `sessions.building_id` 외래 키를 맞추기 위해서다(6.4).
9. 응답 `{floor_map_id, version}`.

**`editor_state`**
- 묶음의 선택 칸이다(I2 초안, A·B로 고른 모서리). 서버는 **보관만** 한다. 검사하지 않고, 버전 행의 묶음 안에 그대로 저장한다.
- I4 내려받기에 그대로 돌려준다. 편집기(L1)가 이 버전에서 이어 고치는 데 쓴다. 폰은 무시한다.
- 크기는 묶음 전체와 함께 `maps.max_bundle_bytes`에 든다.

**불변 규칙**
- 저장한 버전은 고치거나 지우는 API가 없다.
- 사진 파일도 버전 폴더 안에 둔다. 같은 이름의 사진을 다음 버전에서 바꿔도 옛 버전의 사진은 그대로다.
- 파일마다 `sha256`을 `map_files`에 남긴다. 내려줄 때 `ETag`로 쓴다.

**내려받기 (`GET /maps/{fm}/versions/{v}`)**
- `v`는 정수 또는 `latest`.
- 저장된 묶음(`name`, `floor_map`, `scenarios`, `files`, `editor_state`)에 `zone_graph`와 `buttons`를 붙여 준다.
- `buttons`는 짝 표에서 `floor_map_id`가 같고 `target_id`가 **그 버전에** 있는(`objects[].id` 또는 `edges[].id`) 짝만 고른다. 짝 표는 버전 밖이라 내려받을 때마다 지금 짝을 붙인다.
- 같은 버전이라도 짝을 바꾸면 `buttons`가 달라진다. 폰은 세션을 만들기 직전에 다시 받는다(L4). 폰은 `checkable_edges`(I14)를 이 `buttons`에서 고른다.

**사진 (`GET /maps/{fm}/versions/{v}/files/{name}`)**
- `map_files`에 있는 이름만 준다. 경로를 이름으로 만들지 않고 표의 저장 경로를 쓴다(경로 조작 방지).
- 웹의 `<img src>`는 헤더를 못 붙이므로 `?token=`을 받는다(지금 `/staff`와 같다).

**편집기 자리 (`/maps/draft`, `/maps/authoring-kit`, `/maps/editor`)**

| 경로 | L2가 하는 것 | L1이 하는 것 |
| --- | --- | --- |
| `POST /maps/draft` (multipart 스캔 파일) | 기기 토큰, 크기 상한 `maps.max_scan_bytes`, 변환 함수 호출, 예외 → 422 `invalid`. 저장하지 않는다 | 변환 함수(I1 → I2)와 그 모듈 위치 |
| `GET /maps/authoring-kit` | `{schema_version, server_time, scenario_template, settings: {scan.*, editor.*, alignment.*, maps.*}}`를 모아 준다 | 템플릿 파일 내용, `scan.*`·`editor.*` 키 목록과 기본값 |
| `GET /maps/editor` | 기기 토큰(`?token=`)을 확인하고 페이지 HTML을 준다 | 페이지와 `/static/map_editor/*` 파일 |

- `alignment.*`는 `mobile_runtime.json`에서, 나머지는 서버 설정에서 읽는다. 한 값을 두 곳에 적지 않는다.
- 템플릿 파일 위치는 설정 `maps.scenario_template_path`다. 파일은 L1이 둔다.

### 4.2 버튼 신호 받기 (I5)

**press 처리 순서** (`POST /buttons/{button_id}/press`)

| 단계 | 하는 일 | 결과 |
| --- | --- | --- |
| 1 | `X-Button-Token`이 `BUTTON_TOKENS`에서 경로의 `button_id`의 토큰인가 | 아니면 401 `bad_token` |
| 2 | 본문 검사 (`button_press.schema.json`) | 틀리면 422 `invalid` |
| 3 | 받은 시각 `received_at`(벽시계), `received_mono`(단조 시계)를 잰다 | — |
| 4 | 중복: `(button_id, boot, seq)`가 `presses`에 있는가 | 있으면 **처음 응답을 그대로** 돌려준다. 아무것도 다시 하지 않는다 |
| 5 | `button_state` 갱신: `boot`, 배터리, fw, `prev_rtt_ms`, 마지막 신호 시각 | — |
| 6 | 늦은 누름: `age_ms` > `buttons.max_press_age_ms` | `routed: false, reason: too_old` |
| 7 | 연타: 이 버튼에서 마지막으로 **넘긴** 누름이 `buttons.debounce_s` 안인가 | `routed: false, reason: debounced` |
| 8 | 중계(4.3) | `routed`와 `reason` |
| 9 | `presses`에 한 행 쓴다. 넘겼으면 `button_state.last_routed_at`을 바꾼다 | — |
| 10 | 응답 `{schema_version, accepted: true, routed, press_id, reason?}` | — |

- `boot`는 필수 칸이다. 켤 때마다 1 오르는 부팅 번호라서, 재부팅 뒤 `seq`가 1로 돌아가도 새 누름이 중복으로 버려지지 않는다.
- 4단계의 "처음 응답 그대로"는 `presses` 행의 `routed`, `reason`, `press_id`로 다시 만든다. 버튼이 응답을 못 받아 다시 보내도 같은 답을 받는다.
- 연타 기준은 "넘긴 누름"이다. 연타·늦은 누름·짝 없음으로 넘기지 않은 누름은 기준 시각을 바꾸지 않는다.
- 응답은 폰에 WS를 보낸 **뒤에** 돌려준다. 그래야 `routed`가 사실이다. 폰의 ack는 기다리지 않는다(I5). 보내기는 메모리 작업이라 지연이 거의 없다.

**heartbeat** (`POST /buttons/{button_id}/heartbeat`)
- 토큰 검사는 press와 같다.
- `button_state`의 `last_heartbeat_at`, `boot`, `uptime_s`, `battery_pct`, `rssi`, `fw`를 갱신한다.
- `boot`가 바뀌면 "다시 켜짐"으로 보고 `button_state.boots`를 1 올린다. 배터리 문제를 찾는 데 쓴다.
- 응답 `{schema_version, ok: true, heartbeat_s, stay_awake}`.
  - `heartbeat_s` = 설정 `buttons.heartbeat_s`. 펌웨어를 다시 올리지 않고 간격을 바꿀 수 있다.
  - `stay_awake` = 이 버튼이 짝으로 묶인 맵 중 하나에 진행 중 run이 있으면 `true` [제안]. 훈련 중에는 버튼이 깊은 잠에 들지 않게 한다. 설치 확인(흐름 3a)처럼 run 없이 깨어 있어야 할 때는 `buttons.stay_awake_always`를 켠다.
- 서버는 버튼이 끊겼는지 판단하지 않는다. `last_seen_at`만 주고, 교관 화면이 `web.button_silent_s`로 판단한다(I11).

### 4.3 버튼 → 폰 중계 (I6)

**보낼 곳 찾기**

| 단계 | 하는 일 | 못 찾으면 `reason` |
| --- | --- | --- |
| 1 | 짝 표에서 이 버튼의 짝 `(floor_map_id, target_id)`를 모두 찾는다 | `unpaired` |
| 2 | 그중 진행 중 run이 있는 맵만 남긴다 | `no_active_run` |
| 3 | 남은 것이 둘 이상이면 보내지 않는다(한 버튼이 두 층에 묶였고 두 층 모두 훈련 중) | `ambiguous` |
| 4 | `target_id`가 그 run의 맵 **버전**에 있는가. 짝은 버전 밖이라 새 버전에서 기물이 빠졌을 수 있다. 그 run이 받은 `buttons`에도 이 짝은 없었다 | `unpaired` + `detail: target_not_in_version` |
| 5 | run의 기기가 WebSocket에 붙어 있는가 | `device_offline` |
| 6 | `object_used`를 보낸다. `sent_at`, `sent_mono`를 남긴다 | 보내다 예외가 나면 `device_offline` |

- 보낸 경우만 `routed: true`다. 응답에 `reason`을 넣지 않는다.
- `reason`은 I5의 여섯 값(`unpaired`, `no_active_run`, `debounced`, `device_offline`, `too_old`, `ambiguous`)만 쓴다. 더 자세한 원인은 `presses.detail`과 서버 로그에 남긴다.
- `held_s` = `held_ms / 1000`. 대신 누르기는 `null`이다. `null`은 "누르고 있기 조건을 이미 채웠다"는 뜻이다(I6, I7).
- `server_time` = `received_at`(누름을 받은 시각)이다. 보낸 시각이 아니다.
- `press_id`는 `p_` + 임의 문자열(uuid4 hex 앞 16자) [제안].

**ack** (`{type: "object_used_ack", press_id, result, reason, t}`)
- 받으면 `presses`의 `ack_at`, `ack_mono`, `ack_result`, `ack_reason`, `ack_t`를 쓴다.
- 모르는 `press_id`, 그 누름을 받은 기기가 아닌 기기의 ack는 무시하고 로그에만 남긴다.
- 같은 `press_id`의 두 번째 ack는 무시한다(처음 값을 남긴다).
- 교관 화면에는 누름마다 아래 상태(`state`) 중 하나로 준다.

| `state` | 조건 | 화면 (L6) |
| --- | --- | --- |
| `none` | `routed: false` | 넘기지 않음 + `reason` |
| `pending` | 보냈고, ack 없음, `buttons.ack_timeout_s` 안 | 기다리는 중 |
| `timeout` | 보냈고, ack 없이 `buttons.ack_timeout_s` 지남 | "ack 안 옴" → 교관이 대신 누를지 정함 |
| `applied` | `result: applied` | 반영됨 |
| `ignored` | `result: ignored`, `reason`(`not_training`, `paused`, `other_run`, `unknown_target`) | 폰이 엔진에 넣지 않음 |
| `rejected` | `result: rejected`, `reason`(L5가 줌, 예 `no_towel`, `already_done`) | 엔진이 반영하지 않음 |

- **다시 보내지 않는다**(I6). `timeout`이면 교관이 보고 대신 누른다.
- ack가 늦게 와도 받는다. 상태는 `timeout`에서 ack 결과로 바뀐다. 지연 측정에도 쓴다.

**대신 누르기** (`POST /staff/press`)
- 본문 `{floor_map_id, target_id}`. 기기 토큰.
- 버튼 쪽 단계(토큰, 중복, 늦은 누름)를 건너뛰고 4.3의 2단계부터 탄다. `source: "staff"`, `button_id: null`, `held_s: null`.
- 대상은 **짝이 없어도 된다**. 그 맵의 진행 중 run의 맵 버전에 있는 `o_` 기물(`window` 제외)이나 손잡이(`handle`)가 있는 `e_` 문이면 된다. 버튼이 죽은 경우를 위해서다.
  - 진행 중 run이 없으면 대상을 마지막 버전에서 확인하고 `routed: false, reason: no_active_run`.
  - 대상이 그 버전에 없으면 422 `unknown_target`.
- 연타 거르기는 `(floor_map_id, target_id)`마다 `buttons.debounce_s`로 따로 센다. 웹에서 두 번 눌리는 경우를 막는다(`reason: debounced`).
- 응답 `{schema_version, server_time, routed, press_id, reason?}`. 기록은 버튼 누름과 같은 `presses` 표에 남는다.

### 4.4 훈련 세션과 run (I12)

**세션 만들기** (`POST /sessions`)
- v2(`schema_version: 2`): `{floor_map_id, floor_map_version, participant_code, device_id}`.
  - `floor_map_version`은 정수만 받는다. 폰이 무엇을 받았는지 서버가 정확히 알아야 한다. 그 버전이 없으면 404.
  - `device_id`는 토큰의 기기와 같아야 한다. 다르면 422. 버튼 신호를 이 기기로 보내기 때문이다.
  - 응답 `{schema_version: 2, session_id, participant_code}`. `participant_code`는 정규화한 값이다.
- v1(`schema_version: 1`, `building_id`)은 PC 데모용으로 그대로 받는다. 이 세션의 run은 맵 잠금과 버튼 중계에서 빠진다.

**학년-반-번호 (`participant_code`, D6)**
- 받는 모양: `^\s*\d{1,2}\s*-\s*\d{1,2}\s*-\s*\d{1,2}\s*$`. 이 식은 `schemas.py`와 JSON Schema에 고정한다(I12). 폰도 보내기 전에 같은 식으로 검사한다.
- 서버가 공백과 숫자의 앞 0을 지워 저장한다. `02-03-07` → `2-3-7`.
- 범위: 학년 1~`participant.max_grade`, 반 1~`participant.max_class`, 번호 1~`participant.max_number`. 벗어나면 422. 값은 `mobile_runtime.json`에서 읽는다(5.6).
- 정규화 결과는 최대 8자다. 기존 16자 칸에 들어간다.
- 이름은 받지 않는다. 다른 모양(이름 같은 글자)이 오면 422다.
- v1 세션은 지금처럼 16자 이하 아무 문자열이다.

**run 만들기** (`POST /sessions/{sid}/runs`)
1. `scenario_id`가 그 세션의 맵 버전 묶음의 시나리오인가. 아니면 422.
2. 이 기기의 진행 중 run이 있으면 먼저 닫는다(`closed_by: replaced`). 폰 앱이 죽었다 다시 켜진 경우다.
3. 그 맵에 **다른 기기의** 진행 중 run이 있으면 409 `map_busy` + `busy: {run_id, device_id, participant_code, started_at}`.
4. run을 만든다. `state: active`, `active_floor_map_id = floor_map_id`로 잠근다.

**맵 잠금**
- `runs.active_floor_map_id`에 고유 인덱스를 둔다. 진행 중이면 맵 ID, 그 밖에는 `NULL`이다. SQLite는 `NULL`을 여럿 허용한다. 그래서 "한 맵에 진행 중 run 하나"를 DB가 보장한다. 동시에 두 폰이 만들어도 하나는 고유 키 오류 → 409.

**run 상태 (I12)**

| 상태 | 들어가는 때 | 맵 잠금 | 레포트 목록 |
| --- | --- | --- | --- |
| `active` | run 만듦 | 걸림 | 나옴 (평가 칸 `null`) |
| `finished` | 폰의 `POST /runs/{rid}/finish` | 풀림 | 나옴 |
| `cancelled` | 폰의 `POST /runs/{rid}/cancel` (RUN_START 전만) | 풀림 | **안 나옴** |
| `closed` | 서버나 교관이 닫음. `closed_by: stale \| replaced \| staff` | 풀림 | 나옴 |

```
            POST runs                 finish
 (없음) ────────────> active ─────────────────────────> finished
                        │ ├─cancel (RUN_START 전)─────> cancelled
                        │ └─stale / replaced / staff──> closed ──(늦은 events·finish 받아 저장)
```

- `finished`, `cancelled`, `closed`가 되는 때에 `ended_at`을 쓴다. 화면은 `ended_at: null`을 진행 중으로 읽는다(I12). 닫힌 run에 늦은 finish가 와도 `ended_at`은 처음 값을 둔다.
- `closed_by`의 뜻:
  - `stale`: `runs.stale_s` 동안 활동이 없음(아래).
  - `replaced`: 같은 기기가 새 run을 만듦.
  - `staff`: 교관이 `POST /staff/runs/{rid}/close`로 닫음.
- **닫힌 run에 늦게 온 events·finish는 받아서 저장한다**(I12). 폰 큐에 남아 있던 기록이다.
  - finish가 오면 평가를 저장하고 `outcome`을 폰 값으로 바꾼다. 상태는 `closed`, `closed_by`는 그대로 둔다. 레포트에서 "서버가 먼저 닫음"을 볼 수 있다.
  - 맵 잠금은 다시 걸지 않는다.
- `finished` 뒤의 finish는 지금처럼 덮어쓴다.

**run 취소** (`POST /runs/{rid}/cancel {reason}`)
- 폰이 착용 전에 만든 run을 훈련 시작 전에 접을 때 쓴다(학생을 바꿈, 정렬 다시 등).
- 조건: `state: active`이고 그 run에 RUN_START 이벤트가 저장되지 않았음. 아니면 409 `run_not_cancellable`.
- 이미 `cancelled`이면 같은 응답을 다시 준다(200). 폰이 응답을 잃고 다시 보내는 경우다.
- `cancel_reason`에 `reason`(문자열 ≤ 32자)을 남긴다. 맵 잠금은 바로 풀린다.
- 취소한 run에 나중에 events가 오면 저장은 하되 레포트에는 넣지 않는다. RUN_START가 오면 경고 로그를 남긴다.

**신호 없는 run 정리 (`closed_by: stale`)**
- run의 마지막 활동 시각 = 다음 중 가장 늦은 것.
  - run을 만든 시각
  - 그 run 기기의 WebSocket `status` (`run_id`가 비어도 센다. 착용·브리핑 중에는 `run_id`가 없을 수 있다)
  - 그 run의 `POST /runs/{rid}/events`
  - 그 기기의 `object_used_ack`
- 서버 시작 때 정리 작업(`asyncio` 작업)을 띄운다. `runs.reap_interval_s`마다 `active` run을 보고, 마지막 활동이 `runs.stale_s`보다 오래되면 `closed(stale)`로 닫는다.
- 마지막 활동 시각은 메모리에 두고 `runs.activity_flush_s`마다 `runs.last_activity_at`에 쓴다. 서버를 다시 켜면 DB 값에서 시작한다.
- 닫은 run의 기기가 다시 붙어 그 `run_id`로 `status`를 보내면 `{type: "abort", by: "system", reason: "network"}`를 보낸다. 폰은 그 run을 ABORT(system, network)로 끝낸다(I8).
- **값의 관계**: 폰은 망이 `network.lost_abort_s` 넘게 끊기면 스스로 ABORT(system, network)로 끝낸다(I8). 그보다 짧게 끊기면 멈추지 않고 계속한다. 그래서 `runs.stale_s`는 `network.lost_abort_s`보다 길게 둔다. 짧으면 폰이 아직 이어 가는 run을 서버가 먼저 닫는다.

**교관 중단** (`POST /staff/abort/{device_id}`, 있음)
- WS `{type: "abort", by: "staff", reason: "staff_request"}`를 보낸다. run은 서버가 닫지 않는다. 폰이 ABORT(staff)로 끝내고 finish를 보낸다.
- 폰이 붙어 있지 않으면 404다(지금과 같다). 그때 교관은 `POST /staff/runs/{rid}/close`로 맵을 푼다.

### 4.5 이벤트·평가 받기와 재평가 (I8, I9)

**events** (`POST /runs/{rid}/events`, 있음)
- 지금 규칙 그대로다. `(run_id, seq)` 중복 무시, `last_seq` 응답, 최대 500개.
- 더하는 것: run 활동 시각 갱신. 평가가 있는 run이면 재평가를 다시 예약한다(아래).
- `RUN_START.data`의 `floor_map_id`, `floor_map_version`, `scenario_id`가 run과 다르면 받되 경고 로그를 남기고 `server_check.meta_mismatch`에 적는다.
- I8의 새 칸은 모두 `data` 안의 선택 칸이라 서버는 검사하지 않고 그대로 저장한다.

**finish** (`POST /runs/{rid}/finish`, 있음)
- 지금 규칙 그대로 저장한다. 더하는 것: `active`면 `finished`로 바꾸고 맵 잠금 풀기, 재평가 예약.
- 응답은 재평가를 기다리지 않는다(I9).

**재평가 (`server_check`)**
- FastAPI `BackgroundTasks`로 finish 응답 뒤에 돈다. finish를 저장할 때 `server_check.status`를 `pending`으로 두고, 끝나면 바꾼다. 평가가 없는 run은 `server_check`가 `null`이다.
1. run의 이벤트를 `seq` 순으로 읽는다.
2. `seq`가 1부터 빠짐없는지 본다. 빠졌으면 `status: missing_events`, `missing_seq`를 남기고 비교하지 않는다. `RUN_END`가 아직 없으면 마지막 다음 번호가 빠진 것으로 본다. 적는 번호는 `reports.missing_seq_limit`(10000)개까지다. 빠진 이벤트가 나중에 오면 다시 한다.
3. 입력을 고른다.
   - v2 run: 그 맵 버전의 `zone_graph`, 묶음의 시나리오, `config_dir/evaluation.json`.
   - v1 run: `ref_eval.default_inputs()`와 같다(Config의 zone_graph, scenario).
4. `ref_eval.evaluate(events, ZoneGraph(zone_graph), scenario, cfg)`를 부른다.
5. 폰 결과와 비교한다: `outcome`, `total_pct`, 항목별 `grade`.
6. `evaluations.server_check`에 쓴다.

```
{ "status": "match" | "mismatch" | "missing_events" | "error" | "pending",
  "diff": [ {"item": "door_check", "phone": "good", "server": "poor"},
            {"item": "total_pct", "phone": 82, "server": 76} ],
  "missing_seq": [],
  "checked_last_seq": 412,
  "ref_eval": "sha256 앞 12자",          // 어떤 ref_eval.py로 계산했나
  "meta_mismatch": [] }
```

- 예외가 나면 `status: error`와 짧은 메시지만 남긴다. 재평가는 검증용이라 폰의 저장을 막지 않는다.
- **의존**: D2 규칙(door_check가 `checkable: false`인 DOOR_OPEN을 뺌)은 L5가 `Evaluator.cs`, `ref_eval.py`, `evaluation.json`에 함께 넣는다(I9). 그 전에는 새 로그의 `server_check`가 `mismatch`로 나올 수 있다. L2는 `ref_eval.py`를 고치지 않는다.

### 4.6 레포트 조회 (I10)

**목록** (`GET /reports`)
- 거르기: `participant`, `floor_map_id`, `from`, `to`(run 시작 시각, ISO 8601). `from`·`to`는 양 끝을 포함하고, 시간대가 없으면 UTC로 읽는다.
- `participant`는 `G-`(학년), `G-C-`(반), `G-C-N`(학생) 세 모양만 받는다. 앞 0은 같이 지운다. 다른 모양은 422다. 끝의 `-`가 없으면 `2-1`이 `2-10`~`2-19`반까지 섞이기 때문이다.
- `cancelled` run은 넣지 않는다. v1 run(맵 없음)은 `floor_map_id`를 주면 빠진다.
- 정렬은 최근 시작 순. 나눠 주지 않고 거르기에 맞는 것을 모두 준다. L6가 전체를 반으로 묶기 때문이다(I10).
- 응답 `{schema_version, server_time, reports: [...]}`. 항목:

| 칸 | 만드는 법 |
| --- | --- |
| `run_id`, `participant_code`, `floor_map_id`, `floor_map_version`, `scenario_id`, `attempt`, `started_at`, `ended_at` | `runs`, `sessions` |
| `outcome`, `total_pct` | `evaluations`. 평가가 없으면 `null` |
| `grades` | `{item_id: grade}`. 평가가 없으면 `null` |
| `staff_input_count` | `data.source == "staff"`인 조작 이벤트 수 |
| `server_check_status` | `server_check.status`. 재계산 중이면 `pending`, 평가가 없으면 `null` |
| `closed_by` | `runs.closed_by`. 서버가 닫은 run이 아니면 `null` |

**상세** (`GET /reports/{run_id}`)

응답 `{schema_version, server_time, run, evaluation, items_meta, report_text, path, staff_inputs, button_log, server_check}`.

| 칸 | 만드는 법 |
| --- | --- |
| `run` | 목록 항목의 run 칸 + `outcome`, `session_id`, `device_id`, `state`, `closed_by`, `abort: {by, reason} \| null`. `abort`는 마지막 ABORT 이벤트의 `data`에서 온다 |
| `evaluation` | `evaluations` 행을 `evaluation_result` 모양으로. 없으면 `null` |
| `items_meta` | `evaluation.json`의 `items[]`에서 `{id, name, weight, mvp, rule_ref, guideline}`. `guideline`은 `text.guideline`이다. 웹이 항목 이름과 행동요령을 따로 갖지 않게 한다 |
| `report_text` | `reports.text`(`ReportText`)에 `reports`의 `model`, `fallback_used`를 붙인 것. 없으면 `null` |
| `path` | SAMPLE 이벤트의 `[t, x, z, zone]`. `reports.path_max_points`보다 많으면 고르게 솎는다(처음과 끝은 남김) |
| `staff_inputs` | `data.source == "staff"`인 조작 이벤트: `[{t, type, target_id, press_id}]`. `target_id`는 이벤트 `data`가 아니라 `press_id`로 `presses`에서 찾는다(TOWEL_EQUIP, TOWEL_WET, ELEVATOR_CALL은 `data`에 대상이 없다) |
| `button_log` | 그 run으로 간 `presses`를 I11 "조작 기록 `press`" 모양으로 + `latency_ms`(= `ack_mono − received_mono`, ack가 없으면 `null`) |
| `server_check` | 4.5의 값 또는 `null` |

- `cancelled` run의 상세는 404다.
- 뷰어는 `run.floor_map_id/version`으로 I4를 따로 불러 맵을 그린다. 상세에 맵을 넣지 않는다.

**반 요약** (`GET /reports/summary`)
- 거르기: `participant`, `floor_map_id`, `from`, `to`, `basis`.
- 평가가 있는 run만 센다. `basis=latest`(기본)는 학생마다 마지막 run 하나만 센다. 여러 번 한 학생이 평균을 끌지 않게 한다. `basis=all`은 모두 센다.
- 응답은 INTERFACES I10 "요약" 모양 그대로다.
- `student_count`는 센 학생 수, `run_count`는 센 run 수, `floor_map_ids`는 그 run들의 맵이다.
- `avg_ratio` = 그 항목의 `points / max` 평균. 해당 없음(na)은 평균에서 빼고 `na_n`으로 센다.
- `most_missed` = `poor_n`이 1 이상인 항목을 `poor_n / graded_n`이 큰 순으로(같으면 `poor_n`이 큰 쪽 먼저) 모두. 화면이 `web.missed_top_n`으로 자른다.
- `aborted` run은 `outcomes`에만 세고 `total_pct`·`items`에서는 뺀다 [제안]. 중단한 훈련의 점수는 비교할 수 없다(10절 U2).

### 4.7 교관 명령·상태 (I11)

| 요청 | 동작 |
| --- | --- |
| `GET /staff/devices` | 있음. 항목에 `kind: phone \| web`을 더한다. `phase`는 항목의 `status`(WS status의 마지막 값) 안에 있다. 응답에 `server_time` |
| `POST /staff/abort/{device_id}` | 있음. WS `abort {by: staff, reason: staff_request}` |
| `GET /staff/runs/active` | **맵마다 한 줄**. run 없는 맵도 넣는다(`active_run: null`). 모양은 INTERFACES I11. `presses`는 run이 아니라 맵에 붙는 최근 누름 `web.recent_presses_n`개다(`state`는 4.3 표) |
| `POST /staff/runs/{rid}/close` | `active` run을 `closed(staff)`로 닫고 맵을 푼다. 기기가 붙어 있으면 `abort {by: staff, reason: staff_request}`도 보낸다. 응답 `{ok, run_id, closed_by}`. 없는 run은 404 `not_found`, `active`가 아니면 409 `run_not_active` |
| `GET /staff/buttons` | 모양은 INTERFACES I11. 버튼 목록 = `BUTTON_TOKENS`의 버튼 ∪ 짝 표의 버튼. 신호가 없던 버튼도 넣는다. `pairs[].in_latest_version`은 그 맵 마지막 버전에 대상이 있는가다 |
| `GET /maps/{fm}/buttons` | 그 맵의 짝 표 전체 |
| `PUT /maps/{fm}/buttons/{button_id}` `{target_id, label}` | 짝 정하기·바꾸기. 응답 `{ok}`. 맵이 없으면 404. 아래 검사 |
| `DELETE /maps/{fm}/buttons/{button_id}` | 짝 풀기. 응답 `{ok}`. 없으면 404 |
| `POST /staff/press` `{floor_map_id, target_id}` | 대신 누르기. 4.3. 맵이 없으면 404 |
| `GET /staff/ui-config` | `{schema_version, server_time, web: {...}, buttons: {ack_timeout_s}}`. `web.*`의 키 목록과 기본값은 L6가 정하고 `settings.py`에 둔다 |
| `GET /staff`, `GET /staff/reports` | 교관 화면, 레포트 뷰어 페이지(L6 파일). 기기 토큰(`?token=`) 확인 |

**`kind`**: `DEVICE_TOKENS` 항목의 세 번째 부분으로 정한다. `device:token`이면 `phone`, `device:token:web`이면 `web`이다(I11). 기존 형식은 그대로 통한다.

**짝 정하기 검사**
- `button_id`가 `^btn_[a-z0-9_]+$`이고 `BUTTON_TOKENS`에 있어야 한다. 토큰 없는 버튼은 신호를 못 보내니 짝을 받지 않는다(422 `unknown_button`).
- `target_id`가 그 맵 **마지막 버전**의 `objects[].id`(`window` 제외)이거나 `handle`이 있는 문(`type: door`)의 `edges[].id`여야 한다. 아니면 422 `unknown_target`.
- 한 버튼은 한 맵에서 한 대상에만 묶인다(`PUT`이 덮어씀). 한 대상에는 버튼을 여러 개 묶어도 된다.
- `label`은 1~20자.
- 진행 중 run이 있어도 바꿀 수 있다. 다음 누름부터 바로 쓴다.
- 짝 표는 바뀐 때(`updated_at`)만 남긴다. 이력 표는 두지 않는다 [제안]. 어떤 누름이 어디로 갔는지는 `presses`에 남는다.

**설치 확인 (흐름 3a)**: 교관이 버튼을 누르면 `GET /staff/buttons`의 `last_press`가 바뀐다. 진행 중 run이 없으면 `reason: no_active_run`으로 보인다. L6가 이 값을 `web.*`의 주기로 읽어 "방금 눌림"을 띄운다.

### 4.8 인증

| 호출자 | 헤더 | 확인 |
| --- | --- | --- |
| 폰, 웹 화면, 편집기 | `X-Device-Token` 또는 `?token=` | `DEVICE_TOKENS`에 있는가 (있음) |
| 폰 WebSocket | `?token=` | 토큰의 기기 = 경로의 `device_id` (있음) |
| 연기 계산기 WebSocket | `?token=` | 토큰의 기기 = 경로의 `device_id`이고 종류가 `smoke` (`DEVICE_TOKENS` 항목 끝 `:smoke`). `smoke` 토큰은 폰 WebSocket에 쓸 수 없다 |
| 버튼 | `X-Button-Token` | `BUTTON_TOKENS`(`btn_id:token,...`)에서 경로의 `button_id`의 토큰인가. 아니면 401 `bad_token` |
| `/static/*` | 없음 | 토큰 없이 내준다. 데이터가 없는 파일(JS·CSS·그림)만 둔다 |

- 페이지(`/staff`, `/staff/reports`, `/maps/editor`)는 기기 토큰을 확인한다. 페이지가 쓰는 JS·CSS는 `/static/*`에서 받는다.
- 기기 토큰은 지금처럼 역할을 나누지 않는다. 역할 분리는 10절 U4.
- 토큰 비교는 `hmac.compare_digest`로 한다.
- 버튼 토큰은 `/buttons/*` 말고는 쓸 수 없다. 기기 토큰은 `/buttons/*`에 쓸 수 없다.

### 4.9 연기 값 중계 (I15)

| 언제 | 서버가 하는 일 |
| --- | --- |
| v2 run을 만듦 | 계산기가 붙어 있으면 `smoke_prepare`를 보낸다. 없으면 그 폰에 `smoke_ready {ready: false, reason: no_calculator}`를 보낸다. v1 세션(PC 데모)의 run은 하지 않는다 |
| 폰이 `fire_input`을 보냄 | 그 run이 진행 중이고 그 기기의 것이면 보관하고 계산기에 넘긴다. run 활동 시각에도 쓴다 |
| 계산기가 `smoke_ready`·`smoke_state`를 보냄 | 진행 중 run의 것이고 모양이 맞으면 보관하고 그 run의 폰에 넘긴다. `zones`가 그 맵 버전의 구역 전부인지 본다 |
| run이 끝남·취소됨·닫힘 | 계산기에 `smoke_stop`을 보내고 보관한 것을 지운다 |
| 계산기가 끊김 | 진행 중 run의 폰에 `smoke_ready {ready: false, reason: no_calculator}`를 보낸다. 마지막 `smoke_state`는 지우지 않는다 |
| 계산기가 붙음 | 진행 중인 v2 run마다 `smoke_prepare`와 보관한 `fire_input`을 보낸다 |
| 폰이 다시 붙음 | 보관한 `smoke_ready`와 `smoke_state`를 보낸다 |

- 넘기기는 버튼 신호를 늦추면 안 된다. `smoke_state`는 밀리면 **마지막 것만** 보낸다. `object_used`와 `abort`는 연기 메시지를 기다리지 않는다.
- 서버를 다시 켜면 보관한 것이 없다. 계산기와 폰이 다시 붙으면서 채워진다.

## 5. 데이터 형식과 설정 키

모든 본문에 `schema_version`이 있다. 아래 표에는 그 밖의 칸만 적었다.
- 오류는 모두 `{error: {code, message}}`다. 필요하면 같은 깊이에 `issues`(422 `map_invalid`) 또는 `busy`(409 `map_busy`)를 붙인다.
- 새 API의 응답에는 `server_time`(서버 시각, ISO 8601)을 넣는다. 화면이 "n초 전"을 서버 시각으로 계산하게 한다. 기존 API 응답은 PC 데모 호환을 위해 바꾸지 않는다(`/health`에는 이미 있다).

### 5.1 맵 API (I3, I4)

| 요청 | 본문 | 응답 | 오류 |
| --- | --- | --- | --- |
| `POST /maps/draft` | multipart: 스캔 파일 | I2 초안 | 401, 413 `too_large`, 422 `invalid` |
| `GET /maps/authoring-kit` | — | `{server_time, scenario_template, settings: {scan, editor, alignment, maps}}` | 401 |
| `GET /maps/editor` | — | HTML | 401 |
| `POST /maps/validate` | `map_bundle` JSON | `{ok, issues}` | 401, 413, 422 `invalid`(JSON이 아님) |
| `POST /maps` | multipart: `bundle`(JSON 글) + `files`(0개 이상) | `{floor_map_id, version}` | 401, 413, 422 `map_invalid` + `issues` |
| `GET /maps` | — | `{server_time, maps: [{floor_map_id, building_id, name, latest_version, updated_at}]}` | 401 |
| `GET /maps/{fm}/versions` | — | `{server_time, versions: [{version, created_at, device, scenario_ids}]}` | 401, 404 |
| `GET /maps/{fm}/versions/{v}` | — | `{name, floor_map, scenarios, files, zone_graph, buttons, editor_state?}` | 401, 404 |
| `GET /maps/{fm}/versions/{v}/files/{name}` | — | 사진 (`image/jpeg`, `image/png`), `ETag` | 401, 404 |
| `GET /maps/{fm}/buttons` | — | `{server_time, buttons: [{button_id, target_id, label, updated_at}]}` | 401, 404 |

`issues[]` 한 항목(`map_issue`):

| 칸 | 형식 | 뜻 |
| --- | --- | --- |
| `path` | 문자열 | `$.floor_map.edges[3].to`, `$.scenarios[0].blocked_edges[1]`, `$.files[2]` |
| `code` | `^[a-z_]+$` | I3의 code 목록. `contracts/README.md`에 고정 |
| `level` | `error` \| `warn` | `error`가 하나라도 있으면 저장 안 함 |
| `message_ko` | 문자열 | 사람이 읽는 문장 |
| `target` | `z_`/`e_`/`o_`/`npc_`/`c_` ID 또는 `null` | 편집기가 맵 위에 표시 |

- 묶음 전체 크기는 `maps.max_bundle_bytes`, 사진 하나는 `maps.max_file_bytes`, 사진 수는 `maps.max_files`, 스캔 파일은 `maps.max_scan_bytes` 이하.
- 사진 이름은 `floor_map.anchors.*.photo`의 패턴(`^[A-Za-z0-9_.-]+\.(jpg|png)$`)을 따른다.
- 시나리오의 선택 칸 `title`, `lighting`은 서버가 스키마 검사만 하고 그대로 보관한다.

### 5.2 버튼 API (I5)

| 요청 | 본문 | 응답 | 오류 |
| --- | --- | --- | --- |
| `POST /buttons/{button_id}/press` | `{boot, seq, held_ms, age_ms?, prev_rtt_ms?, battery_pct, fw}` | `{accepted, routed, press_id, reason?}` | 401 `bad_token`, 422 `invalid` |
| `POST /buttons/{button_id}/heartbeat` | `{boot, uptime_s, battery_pct, rssi, fw}` | `{ok, heartbeat_s, stay_awake}` | 401, 422 |

| 칸 | 형식 |
| --- | --- |
| `boot` | 정수 ≥ 1, 필수. 켤 때마다 1 오르는 부팅 번호 |
| `seq` | 정수 ≥ 1. 같은 `boot` 안에서 누름마다 1씩 오른다 |
| `held_ms` | 정수 ≥ 0. `button.max_hold_ms`에 닿으면 떼지 않아도 보낸다 |
| `age_ms` | 정수 ≥ 0, 선택. 뗀 순간(또는 누름 상한 도달) → 이번 전송. 재전송하면 늘어난다 |
| `prev_rtt_ms` | 정수 ≥ 0, 선택. 직전 요청의 보내기 → 응답 |
| `uptime_s` | 정수 ≥ 0. 켠 뒤 지난 시간 |
| `battery_pct` | 정수 0~100 또는 `null` |
| `rssi` | 정수(dBm) 또는 `null` |
| `fw` | 문자열 ≤ 32자 |
| `reason` | `unpaired`, `no_active_run`, `debounced`, `device_offline`, `too_old`, `ambiguous`. `routed: true`면 없음 |

- 버튼은 응답이 2xx면 성공이다. 409·429, 5xx, 시간 초과는 같은 `boot`·`seq`로 다시 보낸다. 그 밖의 4xx는 다시 보내지 않는다(I5).
- 버튼 펌웨어가 읽는 것은 상태 코드와 heartbeat의 `heartbeat_s`, `stay_awake`뿐이다. `press_id`, `routed`, `reason`은 시리얼 로그에만 남기고 LED로 구분하지 않는다(L3).

### 5.3 WebSocket 메시지 (I6, I12, I15)

| 방향 | 메시지 | 비고 |
| --- | --- | --- |
| 서버 → 폰 | `{type: "object_used", run_id, press_id, target_id, source: "button"\|"staff", held_s, server_time}` | 새로 |
| 폰 → 서버 | `{type: "object_used_ack", press_id, result: "applied"\|"ignored"\|"rejected", reason, t}` | 새로. `t`는 run 밖이면 `null` |
| 폰 → 서버 | `{type: "status", run_id, state, t, zone, fed, stage, phase?}` | 있음 + 선택 칸 `phase`(`align`, `student`, `put_on`, `lens_fit`, `standing`, `door_check`, `briefing`, `training`, `abort_confirm`, `tracking_hold`, `end`). run 활동 시각에 쓴다 |
| 서버 → 폰 | `{type: "abort", by: "staff"\|"system", reason?: "staff_request"\|"network"}` | 있음 + 선택 칸 `reason` |
| 서버 → 폰 | `{type: "ping"}` | 있음 |
| 계산기 ↔ 서버 ↔ 폰 | `smoke_prepare`, `smoke_stop`, `smoke_ready`, `smoke_state`, `fire_input` | 새로. 모양은 INTERFACES I15 |

- 잘못된 메시지는 지금처럼 무시하고 로그에 남긴다. 연결은 끊지 않는다.
- 한 기기에 보내는 메시지는 지금의 `DeviceConn.lock`으로 순서를 지킨다.

### 5.4 세션·run·기록 API (I8, I9, I12)

| 요청 | 본문 | 응답 | 바뀌는 점 |
| --- | --- | --- | --- |
| `POST /sessions` | v2: `{floor_map_id, floor_map_version, participant_code, device_id}` / v1: `{building_id, participant_code, device_id}` | v2: `{session_id, participant_code}` / v1: `{session_id}` | v2 새로 |
| `POST /sessions/{sid}/runs` | `{scenario_id, attempt}` | `{run_id}` | 시나리오 확인, 409 `map_busy` + `busy`, `replaced` |
| `POST /runs/{rid}/cancel` | `{reason}` | `{ok}` | 새로. 409 `run_not_cancellable` |
| `POST /runs/{rid}/events` | 있음 | 있음 | 활동 시각, 재평가 예약 |
| `POST /runs/{rid}/finish` | 있음 | 있음 | 잠금 풀기, 재평가 예약 |
| `POST /runs/{rid}/report` | 있음 | 있음 | 없음 |
| `GET /runs/{rid}/export` | 있음 | CSV | 없음 |

409 `map_busy` 응답:

```
{ "error": {"code": "map_busy", "message": "fm_main_3f에서 2-3-15 학생이 훈련 중입니다"},
  "busy": {"run_id": "...", "device_id": "phone-02", "participant_code": "2-3-15", "started_at": "..."} }
```

### 5.5 레포트·교관 API (I10, I11)

4.6, 4.7의 표가 형식이다. 레포트 응답 모양은 `report_list`, `report_detail`, `report_summary` 스키마에 고정한다(I10). 교관 API 응답은 `schemas.py`에 둔다.

### 5.6 설정 키

서버 수치는 `server/app/settings.py`에 둔다. 점 이름(`buttons.debounce_s`)은 문서용이다. 코드에서는 `buttons_debounce_s`, 환경 변수는 `BUTTONS_DEBOUNCE_S`다.

**INTERFACES 설정 키 표에 있는 것**

| 키 | 기본값 [제안] | 뜻 |
| --- | --- | --- |
| `BUTTON_TOKENS` | `""` | `btn_id:token,…`. `.env`에만 둔다 |
| `buttons.debounce_s` | 1.0 | 마지막으로 넘긴 누름부터 연타를 거르는 시간 (대신 누르기는 대상마다) |
| `buttons.heartbeat_s` | 30 | 버튼 생존 신호 간격. heartbeat 응답으로 버튼에 전달 |
| `buttons.max_latency_ms` | 500 | 뗀 순간 → 폰 반영 목표. 시험 기준으로만 쓴다(9절) |
| `buttons.max_press_age_ms` | 3000 | `age_ms`가 이보다 크면 넘기지 않음(`too_old`) |
| `buttons.ack_timeout_s` | 2.0 | ack를 기다리는 시간. 지나면 "ack 안 옴" |
| `runs.stale_s` | 60 | 활동 없는 run을 `closed(stale)`로 닫는 시간. `network.lost_abort_s`보다 길게 |
| `maps.edge_zone_snap_m` | (L1 제안값) | `edge_far_from_zones` 검사 기준 |
| `maps.zone_overlap_m2` | (L1 제안값) | `zone_overlap` 검사 기준 |
| `scan.*`, `editor.*` | (L1이 정함) | `/maps/authoring-kit`로 전달 |
| `web.*` | (L6가 정함) | `/staff/ui-config`로 전달 |
| `smoke.state_interval_s` | 0.5 | 계산기가 `smoke_state`를 보내는 간격. `smoke_prepare`로 전달 |
| `smoke.input_timeout_s` | 3.0 | `fire_input`이 없으면 계산을 멈추는 시간. `smoke_prepare`로 전달 |

**L2 안에서만 쓰는 것**

| 키 | 기본값 [제안] | 뜻 |
| --- | --- | --- |
| `buttons.stay_awake_always` | false | 켜면 heartbeat 응답의 `stay_awake`가 늘 true(설치 확인용) |
| `runs.reap_interval_s` | 5 | 정리 작업 주기 |
| `runs.activity_flush_s` | 10 | 메모리의 활동 시각을 DB에 쓰는 주기 |
| `maps.dir` | `server/data/maps` | 사진 파일 폴더. 상대 경로는 `server/` 기준 |
| `maps.max_bundle_bytes` | 5 MB | 묶음 JSON 크기 상한(`editor_state` 포함) |
| `maps.max_file_bytes` | 5 MB | 사진 하나 크기 상한 |
| `maps.max_files` | 10 | 사진 수 상한 |
| `maps.max_scan_bytes` | 50 MB | `/maps/draft` 스캔 파일 크기 상한 |
| `maps.scenario_template_path` | (L1 파일) | `/maps/authoring-kit`의 템플릿 |
| `reports.path_max_points` | 2000 | 상세의 경로 점 상한 |
| `reports.missing_seq_limit` | 10000 | `missing_seq`에 적는 번호 상한 |
| `latency.samples` | 20 | 영상 지연 측정 횟수. 시험 기준으로만 쓴다(8절) |
| `contracts_tools_dir` | `<repo>/contracts/tools` | `ref_floor_map.py`, `ref_eval.py`를 불러오는 곳 |

**폰과 함께 쓰는 것** (서버에 두 번 적지 않고 `config_dir/mobile_runtime.json`을 읽는다)

| 키 | 서버에서 쓰는 곳 |
| --- | --- |
| `alignment.min_baseline_m` (있음) | `baseline_short` 검사 기준, authoring-kit |
| `alignment.min_anchor_to_door_m` (새로) | `anchor_near_door` 검사 기준, authoring-kit |
| `participant.max_grade`, `max_class`, `max_number` (새로, 3 / 20 / 60) | 학생 번호 범위 검사(4.4) |

### 5.7 DB 표

SQLModel + SQLite(지금과 같다). **굵게**는 새 표나 새 칸이다.

| 표 | 칸 | 키·인덱스 | 비고 |
| --- | --- | --- | --- |
| `buildings` | id, name, zone_graph, version | PK id | 있음. PC 데모 Config 씨앗. 맵 저장 때 없으면 행만 만든다 |
| **`floor_maps`** | floor_map_id, building_id, name, latest_version, created_at, updated_at | PK floor_map_id | 층 하나 = 행 하나. `name`은 마지막 버전의 묶음 이름 |
| **`floor_map_versions`** | floor_map_id, version, bundle(JSON, `editor_state` 포함), zone_graph(JSON), warnings(JSON), created_at, device, bundle_sha256 | PK (floor_map_id, version) | 바꾸지 않음 |
| **`map_files`** | floor_map_id, version, name, rel_path, content_type, size, sha256 | PK (floor_map_id, version, name) | 실제 파일은 `maps.dir` |
| **`button_pairs`** | floor_map_id, button_id, target_id, label, updated_at | PK (floor_map_id, button_id); 인덱스 button_id | 맵 버전 밖 |
| **`button_state`** | button_id, boot, boots, uptime_s, prev_rtt_ms, last_seen_at, last_heartbeat_at, last_routed_at, battery_pct, rssi, fw | PK button_id | 버튼 마지막 상태 |
| **`presses`** | press_id, source, button_id, boot, seq, held_ms, age_ms, floor_map_id, target_id, run_id, device_id, received_at, received_mono, routed, reason, detail, sent_at, sent_mono, ack_at, ack_mono, ack_result, ack_reason, ack_t | PK press_id; 고유 (button_id, boot, seq); 인덱스 run_id, button_id, floor_map_id | 누름과 대신 누르기를 모두 남김. `detail`은 `target_not_in_version` 같은 서버 내부 원인 |
| `sessions` | id, building_id, participant_code, device, started_at, **floor_map_id**, **floor_map_version** | PK id | 새 칸은 v1 세션에서 `NULL` |
| `runs` | id, session_id, scenario_id, attempt, outcome, started_at, ended_at, **state**, **active_floor_map_id**, **last_activity_at**, **closed_by**, **cancel_reason** | PK id; **고유 active_floor_map_id** | `state`: active/finished/cancelled/closed |
| `events` | 있음 | PK (run_id, seq) | 그대로 |
| `evaluations` | 있음 + **server_check(JSON)** | PK run_id | |
| `reports` | 있음 | PK run_id | 그대로. `fallback_used`가 상세의 `report_text.fallback_used` |
| `llm_calls` | 있음 | | 그대로 |
| **`db_meta`** | key, value | PK key | `schema_rev` 저장(옮기기용) |

- `*_mono`는 서버 프로세스 안의 단조 시계(`time.perf_counter_ns`) 값이다. 지연 계산에만 쓴다. 서버를 다시 켜면 이어지지 않으므로 같은 행 안에서만 뺀다.
- 대신 누르기는 `button_id`, `boot`, `seq`가 `NULL`이라 고유 키에 걸리지 않는다(SQLite는 `NULL`을 서로 다른 값으로 본다).

## 6. 지금 코드에서 쓰는 것·바꿀 것·버릴 것

### 6.1 그대로 쓰는 것

| 파일 | 무엇 |
| --- | --- |
| `server/app/llm.py`, `templates.py`, `server/prompts/` | NPC·레포트 LLM 중계, 대체 응답 |
| `server/app/factory.py` | 오류 형식(`ApiError`, 예외 처리기 3개), `device_token`, `/health`, `/runs/{rid}/report`, `/npc/react`, `/runs/{rid}/export`, `/staff` 페이지 제공 방식 |
| `server/app/devices.py` | `DeviceHub`의 연결·상태·`abort`·`ping_loop`, `DeviceConn.lock` |
| `server/app/db.py` | `make_engine`, `utcnow`, `json_col`, 기존 표 |
| `server/app/schemas.py` | `LogEvent`, `EvaluationResult`, `ReportText`, NPC 모델, `PostEvents*`, `FinishRunRequest`, `Ws*` |
| `contracts/tools/ref_floor_map.py`, `ref_eval.py` | 검사·변환·재평가. 서버는 부르기만 한다. 반환 모양을 바꾸는 일(I3)은 계약 작업이다 |
| `server/tests/test_server.py` | 기존 시험은 모두 그대로 통과해야 한다(9절) |

### 6.2 바꿀 것

| 파일 | 바꿀 점 |
| --- | --- |
| `server/app/factory.py` | 새 라우터 조립, `/static` 연결(`StaticFiles`, 토큰 없음), 시작 때 정리 작업·`.tmp-*` 청소, WS 수신에 `object_used_ack`·`phase`·활동 시각 처리, `create_session`·`create_run`·`post_events`·`finish_run`을 `runs.py`로 옮김 |
| `server/app/devices.py` | `send(device_id, payload) -> bool`, `last_seen(device_id)`, ack 콜백, `snapshot`에 `kind`·`phase` |
| `server/app/db.py` | 5.7의 새 표·칸, `migrate()`, `init_db`에서 `migrate` 호출 |
| `server/app/schemas.py` | 5절의 새 모델. `ErrorBody.code`에 `map_busy`, `map_invalid`, `too_large`, `unknown_button`, `unknown_target`, `run_not_cancellable`, `run_not_active` 추가. `CreateSessionRequest`를 v1·v2 두 모양으로. `WsStatus.phase`, `WsAbort.reason` 선택 칸. 학생 번호 정규식 |
| `server/app/settings.py` | 5.6절의 키, `button_tokens` 파싱(`tokens`와 같은 방식), `DEVICE_TOKENS`의 선택 `:web` |
| `server/.env.example` | `BUTTON_TOKENS` 예시 줄 |
| `server/pyproject.toml` | `python-multipart`(multipart 업로드), `jsonschema`를 dev에서 본 의존성으로 옮김 |
| `.github/workflows/contracts.yml` | 바꿀 것 없음. 새 시험도 `server/tests`에 두면 같이 돈다 |

### 6.3 버리거나 줄일 것

| 대상 | 처리 |
| --- | --- |
| `GET /buildings/{id}/zone-graph` | 남긴다. PC 데모가 쓴다. 폰 v2는 I4만 쓴다. PC 데모가 맵 저장소로 옮겨 오면 지운다 |
| `seed_buildings` (Config/zone_graph.json → buildings) | 남긴다. 같은 이유 |
| v1 `POST /sessions`(`building_id`) | 남긴다. 맵 잠금·버튼 중계 없음. PC 데모가 옮겨 오면 지운다 |
| SPEC 14.6의 "ping 5초 없으면 일시정지" | 폰 v2에서는 쓰지 않는다(I8: 멈추지 않고 `network.lost_abort_s` 뒤 중단). 서버의 ping은 그대로 보낸다 |

### 6.4 기존 DB에서 옮기기

지금 `server/firedrill.db`는 PC 데모와 폰 시험 기록뿐이다. 그래도 지우지 않고 옮긴다.

1. 서버가 켜질 때 `init_db`가 `db_meta.schema_rev`를 읽는다. 표가 없으면 rev 0이다.
2. rev가 낮으면 먼저 DB 파일을 `firedrill.db.bak-<rev>-<YYYYMMDDHHMMSS>`로 복사한다(SQLite 파일일 때만).
3. `SQLModel.metadata.create_all`이 새 표를 만든다(있는 표는 건드리지 않는다).
4. 있는 표에 새 칸을 `ALTER TABLE … ADD COLUMN`으로 더한다. 모두 `NULL` 허용이라 SQLite에서 된다. 칸이 이미 있으면(`PRAGMA table_info`) 건너뛴다.
5. 옛 run의 `state`를 채운다: `outcome`이 있으면 `finished`, 없으면 `closed`(`closed_by: stale`). 옛 run은 맵 잠금이 없으니 `active`로 두지 않는다.
6. 고유 인덱스는 `CREATE UNIQUE INDEX IF NOT EXISTS ix_runs_active_map ON runs(active_floor_map_id)`로 따로 만든다. SQLite의 `ADD COLUMN`은 UNIQUE를 못 붙이기 때문이다.
7. `schema_rev`를 올리고 커밋한다.

- 각 단계는 다시 돌려도 같은 결과가 나온다. 중간에 실패하면 서버를 띄우지 않고 백업 파일 이름을 로그에 적는다.
- Alembic은 쓰지 않는다. 의존성이 늘고, 바꿀 것이 칸 추가뿐이다.
- 되돌릴 때는 서버를 끄고 백업 파일을 원래 이름으로 복사한다.

### 6.5 Windows 개발 PC 제약 (AGENTS.md)

| 제약 | L2에서 지킬 것 |
| --- | --- |
| 서명 없는 실행 파일·DLL 차단 | 새 의존성은 순수 Python 휠만 쓴다. `python-multipart`는 순수 Python이다. `jsonschema`가 쓰는 `rpds-py`(확장 모듈)는 이미 dev 의존성으로 개발 PC venv에 깔려 있다. `/maps/draft`의 변환기(L1)도 같은 제약을 지켜야 한다 |
| uv가 받는 Python 차단 | 시스템 Python 3.15로 만든 venv를 그대로 쓴다. 의존성을 더한 뒤 `uv sync --project server --python <시스템 python.exe> --python-preference only-system` |
| 콘솔 스크립트 차단 | 서버·시험·도구는 `python -m uvicorn`, `python -m pytest`, `python scripts/…`로만 실행한다 |
| 소스 빌드 패키지 불가 | `uvicorn[standard]`, `uvloop`, `httptools`를 쓰지 않는다. WebSocket은 지금처럼 `--ws wsproto` |
| 작업자 1개 | `--workers`를 주지 않는다(3절 상태 이유와 같음) |

- 버튼(L3)과 폰이 노트북 서버에 닿으려면 Windows 방화벽에서 8000번 포트 수신을 허용해야 한다. 서버 실행 안내(HANDOFF)에 적는다.
- 서버는 노트북의 고정 IP(공유기 DHCP 예약)로 띄운다. 버튼 펌웨어에 서버 주소가 들어가기 때문이다(10절 U3).

## 7. 오류 처리

| 상황 | 서버 동작 | 응답 |
| --- | --- | --- |
| 토큰 없음·틀림 (기기, 버튼) | 처리 안 함 | 401 `bad_token` |
| 본문 모양 틀림 | 처리 안 함 | 422 `invalid` (첫 오류 위치) |
| 맵 검사 실패 | 저장 안 함 | 422 `map_invalid` + `issues` |
| 스캔 변환 실패 (`/maps/draft`) | 저장 안 함 | 422 `invalid` + 변환기 메시지 |
| 묶음·사진·스캔 파일이 너무 큼 | 읽다가 멈춤 | 413 `too_large` |
| 맵·버전·파일·run·세션 없음, `cancelled` run 상세 | — | 404 `not_found` |
| 짝: 토큰 없는 버튼 / 버전에 없는 대상 | 저장 안 함 | 422 `unknown_button` / `unknown_target` |
| 대신 누르기 대상이 그 버전에 없음 | 보내지 않음 | 422 `unknown_target` |
| 같은 맵에 다른 기기의 진행 중 run | run 만들지 않음 | 409 `map_busy` + `busy` |
| 같은 기기의 진행 중 run이 있음 | 옛 run `closed(replaced)` 뒤 새로 만듦 | 200 |
| RUN_START 뒤의 취소, `active` 아닌 run 취소 | 바꾸지 않음 | 409 `run_not_cancellable` |
| `active` 아닌 run 강제 닫기 | 바꾸지 않음 | 409 `run_not_active` |
| 같은 버전 동시 저장 | 고유 키 충돌 → 한 번 다시 | 200 (다른 버전 번호) |
| 사진 쓰기 실패 | 임시 폴더 지움, DB 안 씀 | 500, 로그 |
| 버튼 같은 `(boot, seq)` 다시 옴 | 처음 응답 다시 | 200 |
| 늦은 누름·연타·짝 없음·run 없음·기기 끊김 | 기록만 | 200 `routed: false` + `reason` |
| `object_used` 보내다 예외 | 기록, 연결 정리는 기존 허브가 함 | 200 `routed: false, reason: device_offline` |
| ack 안 옴 | 다시 보내지 않음 | 교관 화면 "ack 안 옴" |
| 연기 계산기가 없음·끊김 | run은 그대로 둔다. 폰에 알린다(4.9) | WS `smoke_ready` + `no_calculator` |
| 연기 메시지의 모양이 틀림, 진행 중 아닌 run, 다른 기기의 run | 넘기지 않고 로그에만 | — |
| 폰이 `runs.stale_s` 동안 조용함 | run을 `closed(stale)`로 닫고 맵 풂 | — |
| 닫힌 run의 기기가 다시 status를 보냄 | `abort {by: system, reason: network}` 보냄 | — |
| 닫힌 run에 events·finish가 옴 | 받아 저장, 잠금은 다시 걸지 않음 | 200 |
| 재평가 예외 | `server_check.status = error` | finish는 이미 200 |
| `ref_floor_map`·`ref_eval`을 못 불러옴 | 서버 시작을 멈춘다(시작 때 한 번 불러 본다) | — |
| `mobile_runtime.json`에 `alignment.*` 키 없음 | 서버 시작을 멈춘다 | — |
| DB 옮기기 실패 | 서버 시작을 멈추고 백업 이름을 로그에 | — |

- 서버 로그에는 토큰을 쓰지 않는다. 버튼 ID와 기기 ID만 쓴다.
- 학생 번호는 로그에 쓰지 않는다. run_id만 쓴다. DB와 레포트 API에서만 보인다.

## 8. 따로 시험하는 방법

L2는 다른 계층 없이 시험한다. 진짜 버튼·폰·편집기 대신 아래 가짜를 쓴다.

| 가짜 | 무엇 | 어디 |
| --- | --- | --- |
| 가짜 맵 묶음 | `contracts/examples/floor_map.demo_3f.json` + Config의 `scenario.json`을 묶은 것. 망가뜨린 변형(같은 구역 문, 출구 없음, 짧은 기준선, 사진 없음, 시나리오 2개, 다른 건물) | `server/tests/fixtures.py`에서 만든다 |
| 가짜 변환기 | `/maps/draft`가 부르는 함수를 고정 초안을 돌려주는 함수로 바꾼다. L1 변환기 없이 경로·크기 제한·오류를 시험한다 | pytest |
| 가짜 버튼 | `TestClient.post("/buttons/{id}/press")`. `boot`, `seq`, `age_ms`를 시험이 정한다 | pytest |
| 가짜 폰 | `TestClient.websocket_connect("/ws/device/…")`로 붙어 `object_used`를 받고 `result`를 골라 ack를 보낸다 | pytest |
| 가짜 시계 | `clock.py`의 `FakeClock`. 연타·ack 시간 초과·stale을 잠 없이 시험한다 | pytest |
| 정리 작업 직접 부르기 | `app.state.runs.sweep()`을 시험이 부른다. 백그라운드 주기를 기다리지 않는다 | pytest |
| 현장용 가짜 버튼 | `scripts/fake_button.py --server http://<IP>:8000 --button btn_ext1 --token … [--repeat N --interval S --heartbeat]` | 진짜 서버에 |
| 현장용 가짜 폰 | `scripts/fake_phone.py --server … --device phone-01 --token … --map fm_… --participant 2-3-15` — 세션·run을 만들고 WS에 붙어 `object_used`를 받으면 바로 `applied` ack, 받은 시각을 찍는다 | 진짜 서버에 |

**pytest로 볼 것** (새 파일 `server/tests/test_maps.py`, `test_buttons.py`, `test_runs_v2.py`, `test_reports.py`)

| 시험 | 확인 |
| --- | --- |
| 묶음 검사 | 정상 묶음 `ok: true`. 망가진 변형마다 기대 `code`, `level`, `path`, `target`이 나온다. `validate`와 `POST /maps`의 `issues`가 같다. 시나리오 2개는 `schema_invalid` |
| `warn`만 | `anchor_near_door`만 있으면 저장된다 |
| 버전 | 같은 `floor_map_id`로 세 번 올리면 1, 2, 3. 클라이언트 `version`·`created_at`은 무시. 옛 버전 내려받기가 그대로다 |
| `editor_state` | 올린 값이 내려받기에 그대로 나온다. 검사에 영향이 없다 |
| zone_graph | 저장된 `zone_graph` = `ref_floor_map.to_zone_graph(저장된 floor_map)` |
| 사진 | 올린 바이트와 내려받은 바이트가 같다. 목록에 없는 이름은 404. `../` 이름은 422 |
| 편집기 자리 | `/maps/draft`가 가짜 변환기 결과를 주고 저장하지 않는다. 큰 파일 413. `authoring-kit`의 `alignment.*`가 `mobile_runtime.json` 값과 같다 |
| 짝 표 | 짝을 바꿔도 맵 버전이 그대로. 내려받기의 `buttons`가 바뀐다. 그 버전에 없는 대상의 짝은 빠진다 |
| 토큰 | 다른 버튼의 토큰, 기기 토큰으로 press하면 401. `/static/*`은 토큰 없이 200 |
| 중복 | 같은 `(button, boot, seq)` 두 번 → 폰에 한 번만 감, 두 응답이 같다. `boot`가 바뀌면 `seq: 1`도 새 누름 |
| 늦은 누름·연타 | `age_ms` > `max_press_age_ms` → `too_old`. `debounce_s` 안 두 번째 → `debounced`. 계속 두드려도 `debounce_s`마다 하나는 간다 |
| heartbeat | 응답의 `heartbeat_s`가 설정값. 짝 맵에 run이 있을 때만 `stay_awake: true` |
| 중계 | run 없음 → `no_active_run`. run 있음 → 가짜 폰이 받은 `object_used` 칸이 I6과 같다. ack `applied`/`ignored`/`rejected`가 `/staff/buttons`에 그대로 보인다. ack 없이 시간 지나면 `timeout` |
| 대신 누르기 | `source: staff`, `held_s: null`로 간다. 짝 없는 대상도 간다. 버전에 없는 대상은 422 `unknown_target` |
| 맵 잠금 | 둘째 기기 run → 409 `map_busy` + `busy`. 같은 기기 → 옛 run `closed(replaced)`. finish 뒤 다시 가능. 동시에 두 요청이어도 하나만 성공 |
| 취소 | RUN_START 전 취소 → `cancelled`, 맵 풀림, 목록에 없음. RUN_START 뒤 → 409 `run_not_cancellable`. 같은 취소 두 번 → 200 |
| stale | 가짜 시계로 `stale_s`를 넘기면 `closed(stale)`, 맵 풀림. 그 run_id로 status를 보내면 `abort {by: system, reason: network}`. 늦게 온 finish가 저장되고 잠금은 다시 걸리지 않는다 |
| 학생 번호 | `02-03-07` → `2-3-7`. 범위 밖, 이름 글자 → 422 |
| 재평가 | 표준 로그 3종을 이벤트로 올리고 `golden/*.expected.json`과 같은 평가로 finish → `match`. 한 항목을 바꿔 finish → `mismatch`와 `diff`. 이벤트 하나를 빼면 `missing_events`. finish 응답이 재평가 전에 온다 |
| 레포트 | 목록 거르기(`2-`, `2-3-`, `2-3-15`), `2-3`은 422. 목록의 `grades`, `staff_input_count`. 상세의 `abort`, `items_meta`, `report_text.fallback_used`, `path`, `staff_inputs`, `button_log`. 요약 `basis=latest`가 학생별 마지막 run만 세고, `graded_n`·`na_n`이 맞다 |
| 교관 | `/staff/runs/active`에 run 없는 맵도 한 줄. `/staff/devices`의 `kind`, `phase`. `/staff/ui-config`가 `web.*`를 준다 |
| 옮기기 | 지금 모양의 DB 파일(시험이 옛 표 정의로 만든 것)에 서버를 띄우면 백업이 생기고, 옛 run·events가 그대로 읽히고, 새 API가 돈다. 두 번 띄워도 같다 |
| 기존 시험 | `test_server.py`, `test_contracts.py`, `test_floor_map.py`가 그대로 통과 |

**지연 측정 (뗀 순간 → 폰 반영)**

반영 시각을 한 장치의 시계로 잴 수 없다(버튼 시계는 믿지 않는다). 그래서 구간을 나눠 길이만 잰다.

| 구간 | 재는 법 | 기록 |
| --- | --- | --- |
| A. 서버 안 | `sent_mono − received_mono` | `presses` |
| B. 서버 → 폰 → 서버 | `ack_mono − sent_mono`. 폰은 엔진 결과(I14 `IntentHandled`)를 받은 뒤 ack를 보내므로(I6) "폰 반영 + 왕복"의 위쪽 한계다 | `presses` |
| C. 버튼 쪽 | `age_ms`(뗀 순간 → 전송 시작, 재전송 대기 포함) + `prev_rtt_ms`의 절반 이하(버튼 → 서버) | `presses.age_ms`, `button_state.prev_rtt_ms` |

- **자동 측정**: `scripts/press_latency.py`가 `presses`에서 A+B(`ack_mono − received_mono`)와 C의 중앙값, 95%, 최대를 낸다. 위쪽 한계 합 = A+B+C.
- **영상 측정(검수 기준)**: 버튼과 폰 화면이 한 화면에 들어오게 다른 폰으로 고속 촬영(240fps)한다. 손가락이 버튼에서 떨어진 프레임(또는 누름 상한 도달)에서 폰 화면이 바뀐 프레임까지 센다. `latency.samples`번 한다. 폰은 착용 상태 화면 그대로 쓴다.
- 영상 측정이 진짜 값이고, 자동 측정은 시연 전에 망 상태를 보는 용도다.
- 가짜 폰으로 재면 B는 망 왕복만이다. 서버와 망의 몫을 폰 몫과 떼어 볼 수 있다.

## 9. 검수 기준

| # | 기준 | 확인 방법 |
| --- | --- | --- |
| 1 | `uv run --project server python -m pytest server/tests`가 모두 통과 (기존 + 8절 새 시험) | CI, 개발 PC |
| 2 | 편집기가 보낸 묶음의 `validate` 결과와 `POST /maps`의 판단이 항상 같다 | 8절 묶음 검사 시험 |
| 3 | 저장한 맵 버전은 바뀌지 않는다. 같은 `(fm, v)`의 내려받기에서 `floor_map`, `scenarios`, `zone_graph`, `editor_state`, 사진 바이트가 언제나 같다 | 8절 버전·사진 시험 |
| 4 | 서버의 `zone_graph`가 폰 Core 변환 결과와 같다(다르면 폰이 훈련을 시작하지 않으므로 반드시 맞아야 한다) | 계약 시험(L4·L5와 같이) |
| 5 | 한 맵에 진행 중 run은 언제나 하나 이하다 | 8절 맵 잠금 시험(동시 요청 포함) |
| 6 | 같은 버튼 신호를 여러 번 받아도 폰에는 한 번만 간다. 연타는 `debounce_s`마다 하나만 간다 | 8절 중복·연타 시험 |
| 7 | 뗀 순간 → 폰 반영이 `buttons.max_latency_ms` 이하: 영상 측정 `latency.samples`번의 평균과 최대 | 현장, 훈련용 공유기, 실제 버튼·폰 |
| 8 | 시연 망에서 자동 측정 A+B의 95%가 `buttons.max_latency_ms`의 절반 이하 [제안] | `scripts/press_latency.py` |
| 9 | 폰을 끄거나 망에서 빼면 `runs.stale_s` + `runs.reap_interval_s` 안에 맵이 풀린다. 착용 전 run은 취소로 바로 풀린다 | 현장 또는 `fake_phone.py` |
| 10 | 표준 로그 3종의 재평가가 `match` | 8절 재평가 시험 |
| 11 | 지금 DB를 복사해 새 서버를 띄우면 백업이 생기고 옛 기록이 레포트 목록에 나온다 | 개발 PC에서 한 번 |
| 12 | 학생 이름을 받는 칸이 어디에도 없다. 로그에 학생 번호가 없다 | 코드 검토, 로그 검색 |
| 13 | 개발 PC에서 `python -m` 명령만으로 서버·시험·도구가 돈다 | 개발 PC |
| 14 | 가짜 계산기와 가짜 폰을 붙이면 `fire_input`과 `smoke_state`가 서로에게 가고, 둘 중 하나를 끊었다 붙여도 마지막 값부터 이어진다. 연기 메시지가 흐르는 동안에도 버튼 지연이 기준 7·8을 지킨다 | pytest, `scripts/press_latency.py` |

## 10. 미결정

INTERFACES의 미결정 X1(시나리오 여럿), X5(설정 기본값)가 L2에도 걸린다. 아래는 L2 안에서 정할 것이다.

| # | 문제 | 권하는 쪽 | 누가 |
| --- | --- | --- | --- |
| U1 | 5.6절 [제안] 기본값들 | 표대로 시작하고 현장 시험 뒤 조정(X5) | 사람 |
| U2 | `aborted` run을 반 요약 점수 평균에서 뺄지 | 뺀다(4.6) | 사람 |
| U3 | 서버 주소를 버튼에 어떻게 넣을지(고정 IP, mDNS 이름) | 공유기 DHCP 예약 고정 IP. mDNS는 Windows·펌웨어 양쪽 일이 늘어난다 | L3와 함께 |
| U4 | 토큰 역할 분리(폰 토큰으로 맵 올리기·run 닫기를 막을지) | 시연에서는 나누지 않는다. 학교에 실제로 두면 `web` 기기만 맵·짝·닫기를 하게 나눈다 | 사람 |
| U5 | HTTPS | 두지 않는다. 훈련용 공유기 안의 닫힌 망이다(D4) | 사람 |
| U6 | 맵 지우기 | API로 두지 않는다. 잘못 올린 층은 새 `floor_map_id`로 다시 올리고, 목록에서 숨기는 칸(`hidden`)만 나중에 검토 | 사람 |
| U7 | 시연 전 시험용 학생 번호(교관이 직접 해 볼 때) | `0-0-0`을 시험용으로 허용하고 요약에서 뺄지 정한다. 지금은 범위 밖이라 거절된다 | 사람 |
| U8 | 짝 표 바꾼 이력을 남길지 | 남기지 않는다. `presses`의 `target_id`로 충분하다 | 사람 |
| U9 | 서버가 레포트 문장(`/report`)을 finish 때 스스로 만들지 | 지금처럼 폰이 부른다. 폰이 못 부르고 끝나면 상세의 `report_text`가 `null` → L6가 `/runs/{rid}/report`를 부른다 | L6와 함께 |
| U10 | `stay_awake`를 켜는 조건 | 짝 맵에 진행 중 run이 있을 때, 또는 `buttons.stay_awake_always`(4.2) | L3와 함께 |

## 11. 인터페이스 변경 요청

이 문서 초안의 요청 R1~R10은 **INTERFACES v1에 모두 반영됐다**("요청 처리 결과" 표). 본문도 v1의 이름과 모양에 맞췄다.

남은 차이: 없음. 초안에 있던 세 가지(스키마 위반·목록에 없는 파일의 code, `ambiguous`, 기기 `kind`)는 v1.1에서 정해져 본문에 들어갔다.


> 12/12: INTERFACES의 미결정 X1~X5는 "결정 X1~X5"로 모두 정해졌다. 이 문서에서 X1~X5를 미결정으로 적은 곳은 그 표를 따른다.

> 12/17: INTERFACES **v1.2**에 맞춰 본문을 고쳤다. 무엇이 바뀌었는지는 INTERFACES "v1.2에서 정한 것"에 있다.

> 12/29: INTERFACES **v1.4**의 연기 값 중계(I15)를 4.9에 넣었다.
