# L1 맵 제작 — 계층 명세서 (초안)

외부 스캔기로 층을 한 번 스캔하고, 그 파일을 맵 초안으로 바꾸고, PC 웹에서 맵과 시나리오를 편집해 서버에 올리는 계층이다. 경계는 [INTERFACES.md](INTERFACES.md)의 I1·I2·I3을 따른다. 흐름은 [../mobile/FLOW.md](../mobile/FLOW.md)의 1·1a·2·3단계다.

**사람 승인 전 초안이다.** 수치는 설정 키로만 적는다. 괄호 안의 값은 처음 넣을 값(제안)이고, 실기 뒤 바꾼다.

## 1. 목적과 범위

### 1.1 목적

- 선생님 한 명이 한 층을 **스캔 한 번 + PC 편집 한 번**으로 훈련용 맵 묶음(I3)을 만든다.
- 12/08 실기에서 폰 층 등록이 막힌 원인을 없앤다.

| 12/08 원인 | L1에서 없애는 방법 |
| --- | --- |
| 구역 모서리를 폰으로 하나씩 찍음. 방이 삼각형 두 개로 찍힘 | 구역 윤곽은 스캔에서 온다. 사람은 이름과 종류만 붙인다 |
| 문의 앞뒤 구역을 찍은 직후에만 고를 수 있음 | 변환기가 기하로 정한다(5.3). 편집기에서는 언제든 고친다 |
| 문을 찍으려다 같은 자리에 통로가 하나 더 들어감 | 변환기가 같은 자리의 문·통로를 하나로 합친다 |
| 출구 구역과 그리로 가는 문이 3m 떨어져도 검사가 못 잡음 | 서버 검사 `edge_far_from_zones`가 잡는다(INTERFACES I3) |
| 저장 실패 문구가 영어 JSON 경로 | 서버 검사 결과를 한국어 문장으로 보이고, 맵 위의 그 자리를 표시한다 |

### 1.2 범위

| 단계 | 하는 일 | 결과 |
| --- | --- | --- |
| 스캔 | 권하는 스캔기(Apple RoomPlan, 3장)로 출발 교실 → 복도 → 계단·출구를 한 좌표계로 스캔 | I1 스캔 파일 |
| 변환 | I1 → I2 맵 초안 | `floor_map_draft` JSON |
| 편집 | PC 웹 편집기에서 A·B 선택, 구역 이름·종류, 문 손잡이 쪽, 불·출발점·NPC·기물 배치, 시나리오, 긴 복도 나누기 | I3 맵 묶음 |
| 검사 표시 | 서버 `POST /maps/validate` 결과를 맵 위에 한국어로 표시 | 문제 목록, 맵 위 표시 |
| 올리기 | `POST /maps` | `floor_map_id`, `version` |

### 1.3 하지 않는 것

- **버튼 짝 정하기.** L6 몫이다(I11). 맵은 기물 ID만 갖는다.
- **검사 규칙 구현.** 검사는 서버 하나에서만 한다(I3). 편집기는 결과를 보여 주기만 한다.
- 맵 저장·버전 관리, 목록·내려받기 API. L2 몫이다.
- 현장 정렬(A·B 짚기, 문틀 확인), `checks[]` 측정. L4 몫이다. 편집기는 `checks`를 비워 올린다.
- 여러 층을 한 맵으로 묶기. 계단은 출구 쪽 구역으로만 쓴다(데모 건물 `floor_map.demo_3f.json`과 같은 방식).
- 창문(`window`) 배치. 범위 밖이다.
- 스캔 점구름·3D 메시 보기. 편집기는 위에서 본 2D 평면만 그린다.
- 폰에서 맵 편집. 폰은 현장 확인만 한다(L4).

## 2. 쓰는 경계

| 경계 | L1의 역할 | 내용 |
| --- | --- | --- |
| I1 스캔 파일 | **받는다**. 형식을 이 문서가 정한다 | RoomPlan `CapturedStructure`를 JSON으로 저장한 파일(3.1, 5.1) |
| I2 맵 초안 | **만들고 받는다** (L1 안) | 변환기가 만들고 편집기가 읽는다. 스키마 `floor_map_draft.schema.json`(5.2) |
| I3 맵 올리기·검사 | **만든다** (요청) / **받는다** (응답 `issues`) | `POST /maps/validate`, `POST /maps` |
| I4 맵 목록·내려받기 | **받는다** (선택) | 올린 맵을 다시 열어 고칠 때만 쓴다(4.10) |

서버 길 `POST /maps/draft`, `GET /maps/authoring-kit`, `GET /maps/editor`는 INTERFACES I3에 있다. 서버 쪽 경로 등록은 L2가, 그 안의 변환 코드와 정적 페이지는 L1이 만든다.

## 3. 구성 요소

| 구성 요소 | 위치 (새로) | 하는 일 |
| --- | --- | --- |
| 스캔 앱 | iPhone·iPad (3.1) | 여러 방을 이어 스캔하고 한 구조로 합쳐 JSON으로 내보낸다 |
| 변환기 | `server/app/mapdraft/` (Python) | I1 → I2. 명령줄(`python -m app.mapdraft`)과 서버 길(`POST /maps/draft`) 둘로 부른다 |
| 초안 → 맵 기준 구현 | `server/app/mapdraft/to_building.py` | A·B 좌표 변환, 묶음 조립의 기준 구현. 편집기 JS 결과와 비교하는 시험에 쓴다 |
| 웹 편집기 | `server/app/static/map_editor.html`, `map_editor/*.js` | 초안 열기, 편집, 검사 표시, 올리기. 빌드 단계 없는 HTML·JS·SVG |
| API 어댑터 | `map_editor/api.js` | 서버 호출을 한곳에 모은다. 가짜 어댑터(`api_fake.js`)로 바꿔 끼울 수 있다 |
| 초안 스키마 | `contracts/schemas/floor_map_draft.schema.json` | I2 |
| 표본 파일 | `contracts/examples/scan/`, `contracts/examples/floor_map_draft.*.json` | 시험용(8절) |

### 3.1 스캔기 선택 (D1)

**권하는 것: Apple RoomPlan(iOS 17 이상)의 여러 방 스캔(`StructureBuilder` → `CapturedStructure`)을 JSON으로 내보낸 파일.** 기기는 LiDAR가 있는 iPhone Pro(12 Pro 이후)나 iPad Pro다.

| 후보 | 벽·문이 선·사각형으로 나옴 | 여러 방을 한 좌표계로 | 판단 |
| --- | --- | --- | --- |
| **RoomPlan `CapturedStructure` JSON** | 됨. 벽·문·통로·창·바닥이 면 단위(위치 행렬 + 크기)로 나옴 | 됨. 같은 AR 세션 안에서 방마다 스캔하고 `StructureBuilder`로 합침 | **권함** |
| RoomPlan USDZ 내보내기 | 3D 모델. 면 종류 정보는 따로 가져와야 함 | 됨 | 쓰지 않음. 변환이 어려움 |
| RoomPlan `CapturedRoom` 한 방 JSON | 됨 | 안 됨. 방마다 좌표가 다름 | 쓰지 않음 |
| 점구름만 주는 스캔 앱 | 안 됨. 벽·문을 뽑는 일이 커짐 | 앱마다 다름 | 쓰지 않음 |

고른 까닭은 다음과 같다.
- 문이 `door(isOpen:)`, 통로가 `opening`으로 따로 나온다. 문 위치·폭·높이와 처음 열림 상태를 바로 얻는다(I1 필수 항목).
- `CapturedStructure`는 Apple이 `Codable`로 공개한 형이다. JSON으로 저장하고 읽을 수 있다.
- 방마다 스캔을 멈춰도 AR 세션을 이어 두면(`stop(pauseARSession: false)`) 모든 방이 한 좌표계에 놓인다. 세션이 끊기면 다시 위치를 찾아야(relocalization) 이어진다.
- 바닥 높이가 다른 방, 다른 층에 걸친 방도 한 구조로 합칠 수 있다고 Apple이 밝힌다. 우리는 한 층만 쓴다.

I1 필수 항목을 얻는 방법은 다음과 같다(I1 표).

| I1 필수 항목 | RoomPlan에서 얻는 곳 |
| --- | --- |
| 단위 m, 한 좌표계로 이어진 경로 전체 | `CapturedStructure` 한 개. 좌표는 ARKit 세계 좌표(m, y 위, 중력 정렬)다 |
| 벽 선분 | `walls[]`의 `transform`(면 중심의 자세)과 `dimensions`(폭·높이) |
| 방 윤곽 | `rooms[]`마다 `floors[]`의 `polygonCorners`. 없으면 그 방 벽 선분을 이어 만든다 |
| 문·통로 위치·폭·높이·문짝 유무 | `doors[]`(문짝 있음, `isOpen`), `openings[]`(문짝 없음) |
| 바닥 높이 | `floors[]`의 높이. 없으면 벽 아래 끝 |
| (있으면 좋음) 천장 높이 | 벽 높이(`dimensions`의 높이) |
| (있으면 좋음) 방 종류 추정 | `sections[]`의 `label`. 집 기준 이름(거실·침실 등)이라 학교에는 맞지 않는다. 편집기에 참고로만 보인다 |

**확실하지 않은 것** (10절 미결정, 첫 실제 표본으로 확정):
- `dimensions`의 각 성분(폭·높이·깊이)의 뜻과 `transform` 원점(면 중심인지). Apple 문서에 적혀 있지 않다. ARKit 관례로는 (폭, 높이, 깊이)이고 원점은 면 중심이다.
- JSON에 저장되는 칸 이름. `Codable` 출력 모양은 문서로 고정돼 있지 않고, 문서에 없는 내부 칸이 섞여 나온다는 개발자 포럼 보고가 있다. 변환기는 **문서에 있는 칸만** 읽고 나머지는 무시한다.
- 긴 복도(학교 복도 수십 m)를 방 하나로 스캔할 수 있는지. Apple 연구 글은 방 크기 상한을 15m×15m로 적는다. 복도는 구간을 나눠 여러 "방"으로 스캔한다(4.1). 이렇게 하면 긴 복도 나누기(4.5)도 스캔 단계에서 대부분 끝난다.
- 계단실을 방으로 스캔할 수 있는지.

**스캔 앱을 구하는 길** (10절 미결정 U1):
- RoomPlan은 앱이 아니라 iOS 개발 도구다. 내보내기를 하려면 앱이 필요하다.
- 길 1 (권함): Apple 예제 "Scanning the rooms of a single structure"를 거의 그대로 빌드한 작은 앱. 여러 방 스캔 → 합치기 → `JSONEncoder`로 저장 → 공유(AirDrop·파일 앱)만 한다. Mac과 Xcode가 필요하다.
- 길 2: `CapturedStructure` JSON을 내보내는 기존 앱. 확인된 앱이 없다. 찾으면 5.1의 칸이 그대로 나오는지 표본으로 확인한 뒤 쓴다.
- 길 3 (대비): 스캔기를 못 구하면 편집기에서 빈 초안에 구역·문을 손으로 그린다(4.5의 "새로 그리기"). 정확도 근거가 약해지므로 시연용 대비로만 둔다.

## 4. 동작

### 4.1 스캔 (선생님, 층마다 한 번)

1. 실제 조명을 밝게 켠다. 경로 위의 문은 훈련 때와 같은 상태(열림·닫힘)로 둔다. RoomPlan의 `isOpen`이 초안의 `door_open`이 된다.
2. 출발 교실에서 스캔을 시작한다. 방 하나를 다 돌면 그 방 스캔을 끝낸다. AR 세션은 끊지 않는다.
3. 걸어서 다음 공간(복도 구간)으로 가 다음 방 스캔을 시작한다. 복도는 `scan.guide_corridor_segment_m`(10m) 안팎의 구간으로 나눠 한 구간씩 스캔한다.
4. 출구 쪽 계단실·현관까지 같은 방법으로 이어 간다.
5. 모든 방을 끝내면 앱이 한 구조로 합치고 JSON 파일 하나로 저장한다. 파일 이름은 `scan_<건물>_<층>_<yyyymmdd>.json`으로 한다.
6. 파일을 PC로 옮긴다(AirDrop, 메일, USB 등).

- 중간에 앱이 백그라운드로 가거나 추적을 잃으면 앱이 위치를 다시 찾을 때까지 기다린다. 다시 못 찾으면 처음부터 다시 스캔한다. 좌표계가 둘로 나뉜 파일은 변환기가 거절한다(7절).
- 선생님이 정렬 기준점 A·B 안내 사진을 이때 같이 찍어 두면 좋다. 사진은 편집기에서 올린다(4.4).

### 4.2 변환

- 편집기 첫 화면 "스캔 파일 열기"에서 파일을 고르면 편집기가 `POST /maps/draft`로 보낸다. 서버의 변환기가 I2 초안을 돌려준다. 서버는 저장하지 않는다.
- 서버 없이 쓸 때는 `server/` 폴더에서 명령줄로 바꾼다. `uv run python -m app.mapdraft <스캔 파일> -o <초안 파일>`. 편집기 "초안 파일 열기"로 연다.
- 변환 절차는 5.3에 있다. 변환기가 남긴 알림(`notes[]`)은 편집기의 문제 목록에 "변환 알림"으로 같이 보인다.

### 4.3 편집기 화면

```
┌──────────────────────────────────────────────┬────────────────────────┐
│ [건물·층 이름] [초안/v3 편집 중]  검사: 오류 2 · 주의 1 │ 저장 상태 · 서버 연결 │
├──────────────────────────────────────────────┼────────────────────────┤
│                                              │ ① 기준점 ② 구역 ③ 문   │
│          위에서 본 평면 (SVG)                  │ ④ 배치 ⑤ 시나리오      │
│   벽(회색 선), 구역(이름·색), 문(사각 표시),       │ ⑥ 검사·올리기          │
│   모서리 후보(점), 기물·NPC·불·출발점(아이콘),      │ ─────────────────────── │
│   문제 표시(빨강 오류, 노랑 주의)                  │ 고른 것의 속성 칸        │
│   끌기=이동, 휠=확대                             │ 문제 목록 (누르면 맵 이동) │
└──────────────────────────────────────────────┴────────────────────────┘
```

- 화면 글자는 모두 한국어다. 구역·문·기물 종류 이름은 `Core/FloorMap/FloorMapLabels.cs`와 같은 말을 쓴다(방, 복도, 계단, 엘리베이터 홀, 출구, 대피 공간 / 문, 열린 통로, 계단 / 수건, 소화기 …).
- 맵 위의 아무것이나 누르면 오른쪽에 그 속성 칸이 열린다. 문제 목록의 항목을 누르면 맵이 그 대상으로 이동하고 깜빡인다.
- 탭 ①~⑥은 권하는 순서일 뿐이다. 어느 탭이든 언제든 고칠 수 있다(12/08의 "찍은 직후에만 고를 수 있음"을 없앰).
- 편집 상태는 바꿀 때마다 브라우저 저장소(localStorage)에 자동 저장한다. "작업 파일 내려받기"로 파일로도 남긴다. 다시 열면 이어서 고친다.

### 4.4 기준점 A·B (탭 ①)

1. 맵에 모서리 후보(`corners[]`, 벽과 바닥이 만나는 꼭짓점)가 점으로 보인다. **이 점들만 고를 수 있다**(I2 규칙).
2. A를 고르고 B를 고른다. 화면에 A·B 거리가 보인다.
3. 편집기는 그 순간 건물 좌표로 바꾼 미리보기를 만든다(5.4). 이때부터 서버 검사를 부를 수 있다.
4. A·B마다 안내 사진(jpg·png)을 올리고 한 줄 설명을 쓴다. 예: "301호 앞문 오른쪽 바닥 모서리".

| 조건 | 처리 |
| --- | --- |
| A·B 거리 < `alignment.min_baseline_m` | 고르지 못하게 막는다. "A와 B가 너무 가깝습니다(최소 ○m)" |
| A·B 바닥 높이 차 > `editor.anchor_level_tol_m` | 막는다. "A와 B의 바닥 높이가 다릅니다". 같은 높이의 바닥에서 다시 고른다 |
| 모서리 각이 `editor.corner_angle_min_deg`~`max_deg` 밖 | 고를 수는 있다. "현장에서 짚기 어려운 모서리" 주의를 띄운다 |
| A·B 가까이에 문틀이 있음 | 서버 검사의 주의(`anchor_near_door`)로 보인다. 그 문은 정렬 확인용으로 쓸 수 없다 |

- 편집 상태는 늘 **스캔 좌표로** 갖고 있고, A·B가 바뀌면 미리보기를 다시 만든다. 그래서 A·B를 나중에 바꿔도 다른 편집이 사라지지 않는다. 검사·올리기에는 늘 바꾼 결과(건물 좌표)를 보낸다.

### 4.5 구역 (탭 ②)

| 동작 | 설명 |
| --- | --- |
| 이름·종류 정하기 | 종류는 교실(`room`), 복도(`corridor`), 계단(`stair`), 엘리베이터 홀(`elevator_lobby`), 출구(`exit`), 대피 공간(`refuge`). `unknown`이 남으면 올릴 수 없다 |
| 천장 높이 | 스캔 벽 높이가 기본값. 없으면 `editor.default_ceiling_h_m` |
| 합치기 | 한 공간이 두 방으로 스캔됐을 때 두 구역을 고르고 합친다. 둘 사이의 통로 edge는 지운다 |
| 나누기 (긴 복도) | 구역 위에 자르는 선을 긋는다. 두 구역이 생기고, 잘린 선이 `opening` edge가 된다(문틀 두 점 = 선과 윤곽의 교점) |
| 새로 그리기 | 꼭짓점을 차례로 눌러 다각형을 만든다. 스캔에 없는 출구 바깥, 계단실에 쓴다. 꼭짓점은 벽·모서리에 `editor.snap_m` 안이면 붙는다 |
| 출구 만들기 | 한쪽만 닿은 문(`to: null`)을 고르고 누른다. 문 바깥에 문 폭 × `editor.exit_zone_depth_m` 사각형 출구 구역을 만들고 잇는다 |
| 지우기 | 그 구역에 닿은 edge, 안의 기물·NPC·출발점도 같이 지운다는 확인을 받는다 |

**긴 복도 규칙**
- 복도 구역의 가장 긴 변이 `editor.corridor_split_len_m`(8m)보다 길면 "나누기를 권함" 주의를 띄운다.
- "자동 나누기"를 누르면 길이 방향으로 같은 간격의 자르는 선을 제안한다. 사람이 위치를 옮기고 확인한다.
- 문이 자르는 선 위에 걸리지 않게 한다. 걸리면 선을 문 밖으로 `editor.snap_m`만큼 옮겨 제안한다.
- 스캔을 구간별로 했으면(4.1) 이미 나뉘어 있어 대개 할 일이 없다.

### 4.6 문·통로 (탭 ③)

| 칸 | 설명 |
| --- | --- |
| 종류 | 문 / 열린 통로 / 계단 |
| 앞뒤 구역 (`from`, `to`) | 변환기가 정한 값이 기본이다. 목록에서 바꿀 수 있다 |
| 처음 상태 (`door_open`) | 스캔의 `isOpen`이 기본. 시나리오마다 바꾸는 것은 탭 ⑤ |
| 손잡이 쪽 | "왼쪽 문틀 쪽 / 오른쪽 문틀 쪽"을 고른다. 손잡이 점은 그 문틀에서 다른 문틀 방향으로 `editor.handle_inset_m`, 높이 `editor.handle_height_m`에 자동으로 놓인다. 맵에서 끌어 옮길 수 있다 |
| 손잡이가 있는 면 (`side_from_handle`) | 두 구역 중 하나, 또는 "양쪽" (null) |
| 위 높이 (`top_y`) | 스캔 문 높이가 기본 |

- 문은 손잡이 쪽을 정하기 전에는 `handle`이 비어 있다. 비어 있으면 서버 검사가 오류를 낸다(문에는 `handle`이 필수).
- 문에는 버튼을 붙이지 않는다(D3, 12/28). 모든 문은 앞에서 기다리면 상태를 확인할 수 있다.
- 겹친 문·통로(변환기가 못 합친 것)는 둘 다 고르고 "하나로 합치기"를 누른다.

### 4.7 배치 (탭 ④)

| 대상 | 놓는 방법 | 쓰는 칸 |
| --- | --- | --- |
| 출발점 | 맵을 누르고 바라볼 방향으로 끈다 | 구역의 `spawn`, 시나리오 `player_spawn`·`retry_spawn`의 `pos`와 `yaw`(도, 0 = +Z, 90 = +X) |
| 불 | 구역 안을 누른다 | `fire.origin_zone`, `fire.pos` |
| NPC | 템플릿의 NPC 목록에서 골라 놓는다 | `npcs[]`의 `id`·`zone`·`pos`, 시나리오 `npcs[].spawn`·`home_zone` |
| 기물 | 종류를 골라 놓는다 | `objects[]`의 `kind`·`pos`·`zone`·`movable` |

- `zone`은 놓은 점이 들어 있는 구역으로 편집기가 채운다. 구역 밖이면 놓지 못한다.
- 기물 높이(`pos`의 y)는 종류별 기본값 `editor.object_default_y_m.<kind>`를 쓰고, 속성 칸에서 바꾼다.
- `movable`은 종류별 기본값 `editor.object_movable.<kind>`를 쓴다(수건·서류·가방·휴대폰은 참, 경보기·소화기·수도·엘리베이터 버튼은 거짓).
- 같은 종류를 여러 개 놓을 수 있다. ID는 `o_<종류>_<번호>`로 편집기가 붙인다.
- 창문은 목록에 없다.

### 4.8 시나리오 (탭 ⑤)

시나리오는 맵의 구역·문·기물 ID를 가리킨다(I3). 그래서 맵과 같이 편집하고 같이 올린다.

- 새 시나리오는 **템플릿**에서 시작한다. 템플릿은 폰과 같은 `Config/scenario.json`이고 `GET /maps/authoring-kit`로 받는다(INTERFACES I3).
- 장소가 아닌 값(시각, 단서, 대화 노드, NPC 이름·성격·행동, 제한 시간)은 템플릿 값이 기본이다. 장소 값은 이 맵에서 고른다. 기본값 규칙은 지금 폰의 `Core/FloorMap/FloorMapScenario.cs`와 같다(단 `tutorial`은 뺀다). 폰은 이 클래스를 더 쓰지 않고 묶음의 시나리오를 그대로 쓴다(INTERFACES I14).

| 시나리오 칸 | 편집기에서 |
| --- | --- |
| `id` | `s_` + 사람이 쓴 영문 이름. 묶음 안에서 겹치지 않게 |
| 표시 이름 | 한국어 이름(시나리오 선택 칸 `title`, INTERFACES I3) |
| `building_id` | 맵의 `building_id` |
| `player_spawn`, `retry_spawn` | 탭 ④의 출발점 |
| `fire.origin_zone`, `fire_at_s`, `retry_fire_at_s` | 불 구역은 탭 ④, 시각은 템플릿 값을 고칠 수 있음 |
| `initial_doors` | 문마다 "맵 기본값 / 열림 / 닫힘". 기본값이면 넣지 않는다 |
| `door_events` | 문을 고르고 시각·동작(`burst_open`, `open`, `close`)을 넣는다. 템플릿의 발화 구역 문 사건은 이 맵 발화 구역의 모든 문에 같은 시각으로 미리 채운다 |
| `blocked_edges` | 맵에서 막을 문·통로를 고른다 |
| `cues`, `timeout_s` | 템플릿 값을 고칠 수 있음 |
| `lighting` (선택) | 낮·밤(`mode`)과 `camera_brightness`. 비우면 폰 설정 `night.*`를 쓴다(INTERFACES I3) |
| `npcs[]` | 탭 ④에서 놓은 NPC. 이름·성격·처음 행동은 템플릿 값. `go_elevator`면 `elevator_button` 기물이 있어야 한다(서버 검사) |
| `tutorial` | 넣지 않는다. 폰 흐름은 Tutorial을 쓰지 않는다(INTERFACES I14) |
| `tuning_targets` | 넣지 않는다(템플릿 장소 이름이라 옮길 수 없음) |

- 불·NPC 위치가 맵(`floor_map.fire`, `floor_map.npcs`)과 시나리오 양쪽에 있다. v1 묶음의 시나리오는 **정확히 1개**다(INTERFACES I3, 미결정 X1). 편집기는 시나리오를 하나만 만들고, 맵의 불·NPC 위치를 그 시나리오와 같게 쓴다.

### 4.9 검사·올리기 (탭 ⑥)

**검사**
- A·B가 정해진 뒤에는 편집할 때마다 `editor.validate_debounce_ms`가 지나면 묶음 전체를 `POST /maps/validate`로 보낸다.
- 받은 `issues[]`(`{path, code, level, message_ko, target}`, code 목록은 INTERFACES I3)를 문제 목록과 맵에 보인다. `message_ko`를 그대로 보이고, `path`와 `code`는 "자세히"를 눌러야 보인다.
- 맵 표시는 `target`(`z_`/`e_`/`o_` ID)으로 찾는다. `target`이 없으면 `path`의 배열 위치(`$.edges[3]`)로 그 항목을 찾는다. 둘 다 없으면 목록에만 보인다.
- 오류(`level: error`)는 빨강, 주의(`level: warn`)는 노랑이다(INTERFACES I3).
- 검사 규칙은 편집기에 없다. 편집기가 막는 것은 입력 모양(빈 칸, A·B 조건, 구역 밖 배치)뿐이다.

**올리기**
1. 오류가 0개이고 서버가 연결돼 있을 때만 "서버에 올리기"가 켜진다.
2. 올리기 직전에 `GET /maps`(응답 `{server_time, maps[]}`)로 그 층의 `latest_version`을 본다. 편집을 시작한 버전보다 새 버전이 있으면 "다른 곳에서 v○가 올라왔습니다. 그래도 새 버전으로 올릴까요?"를 묻는다.
3. `POST /maps`(multipart: `bundle` JSON + 안내 사진)로 보낸다.
4. 성공하면 "fm_… v○로 올렸습니다"를 띄우고 그 버전을 편집 시작 버전으로 삼는다.
5. 422 `map_invalid`이면 받은 `issues[]`를 검사 때와 같이 보인다. 413 `too_large`이면 "묶음이나 사진이 너무 큽니다"를 띄운다.

### 4.10 올린 맵 다시 고치기

- "서버의 맵 열기" → `GET /maps` 목록 → (지난 버전을 고를 때 `GET /maps/{fm}/versions`) → `GET /maps/{fm}/versions/{v}`(`latest` 허용). 안내 사진은 `GET /maps/{fm}/versions/{v}/files/{name}`으로 받는다. L1은 I4를 받는 쪽이다(INTERFACES I4).
- 묶음에 편집 상태(`editor_state`, INTERFACES I3·I4)가 있으면 스캔 좌표 초안과 A·B 모서리까지 되살린다. A·B를 다시 고를 수 있다.
- 없으면(편집기 밖에서 만든 묶음, 예: `floor_map.demo_3f.json`) 건물 좌표를 그대로 "스캔 좌표"로 보고 연다. A는 원점, B는 `[0, 0, baseline_m]` 모서리로 둔다. 벽선이 없어서 A·B는 바꿀 수 없다.

### 4.11 편집기 상태

| 상태 | 들어가는 조건 | 할 수 있는 것 |
| --- | --- | --- |
| 빈 화면 | 처음 | 스캔 파일 열기, 초안 파일 열기, 서버의 맵 열기, 작업 이어 하기 |
| 초안 열림 | 초안을 받음 | 모든 편집. 검사·올리기는 안 됨("A·B를 먼저 고르세요") |
| 편집 중 | A·B 정함 | 모든 편집, 자동 검사 |
| 검사 중 | 검사 요청을 보냄 | 편집은 계속. 응답이 오면 그 요청 이후 편집이 없을 때만 결과를 반영한다 |
| 올리는 중 | 올리기를 누름 | 편집 잠금 |
| 올림 | 201 응답 | 편집 계속(다음 버전 준비) |
| 서버 끊김 | 요청 실패 | 편집과 자동 저장은 계속. 검사·올리기 꺼짐, 다시 연결되면 자동 검사 |

## 5. 데이터 형식과 설정 키

### 5.1 I1 스캔 파일 (RoomPlan `CapturedStructure` JSON)

- 스캔 앱이 `CapturedStructure`를 `JSONEncoder`로 그대로 저장한 파일이다. 변환기는 아래 칸만 읽는다.

| 칸 | 쓰는 곳 |
| --- | --- |
| `rooms[]` (`CapturedRoom`), 각 방의 `identifier`, `story`, `floors[]`, `walls[]`, `doors[]`, `openings[]`, `sections[]` | 구역 하나 = 방 하나 |
| 각 면(`Surface`)의 `identifier`, `parentIdentifier`, `category`(`wall`, `door(isOpen)`, `opening`, `floor`, `window`), `confidence`, `transform`(4×4), `dimensions`(3), `polygonCorners`, `story` | 벽·문·바닥 |
| 구조 전체의 `walls[]`, `doors[]`, `openings[]`, `floors[]` | 방 사이의 같은 벽·문을 합칠 때 확인용 |
| `objects[]` | 계단(있으면)만 `hints[]`로 옮긴다. 나머지 가구는 버린다 |
| `version`, `identifier` | `source`에 남긴다 |

- 위 칸 이름은 Apple 문서의 속성 이름이다. JSON 안의 실제 키 이름과 중첩 모양은 첫 실제 표본으로 확정해 `contracts/examples/scan/`에 둔다(10절 U2).
- `window`와 곡면 벽(`curve`)은 읽지 않는다. 곡면 벽은 양 끝점을 잇는 직선으로 본다.

### 5.2 I2 맵 초안 (`floor_map_draft.schema.json`)

`floor_map`과 같은 모양이다. 다른 점은 INTERFACES I2에 적힌 것과 아래 "더함" 표시 칸이다. 더한 칸은 INTERFACES I2 표에 있고, 그 표보다 자세한 칸(예: `corners[]`의 `walls`·`angle_deg`, `source`의 `device`·`os`·`file_sha256`·`story`)은 L1 안에서만 쓰는 선택 칸이다.

```
{
  "schema_version": 1,
  "frame": "scan",
  "source": { "scanner": "roomplan", "device": "iPhone16,1", "os": "iOS 18.2",
              "file": "scan_school_3f_20261215.json", "file_sha256": "…",
              "scanned_at": "2026-12-15T10:00:00+09:00", "story": 0 },
  "building_id": "",                  // 비어도 됨. 편집기에서 채움
  "zones":   [ … ],
  "edges":   [ … ],
  "walls":   [ … ],                    // 더함
  "corners": [ … ],                    // 더함
  "hints":   [ … ],                    // 더함
  "notes":   [ … ],                    // 더함
  "objects": [], "npcs": [], "fire": null, "checks": []
}
```

| 칸 | 모양 | 설명 |
| --- | --- | --- |
| `frame` | `"scan"` | 좌표가 스캔 좌표다. `anchors`가 없다 |
| 좌표계 | m, y 위 | 스캔 좌표를 **건물 좌표와 같은 손잡이(Unity, 왼손)로 뒤집은 것**이다. RoomPlan(ARKit, 오른손)은 변환기가 z 부호를 바꾼다(INTERFACES I3). 그래서 편집기의 A·B 변환은 회전과 평행 이동만 한다 |
| `zones[]` | `floor_map` zone + | `id`는 `z_scan_<n>`. `type`에 `unknown` 허용. `name`은 빈 문자열 허용. `polygon`은 위에서 봐서 반시계. 더함: `floor_y`(스캔 좌표 바닥 높이), `scan_ref`(RoomPlan 방 identifier), `label_hint`(RoomPlan section label, 없으면 null) |
| `edges[]` | `floor_map` edge + | `id`는 `e_scan_<n>`. `type`은 `door`/`opening`(계단은 편집기에서). `to: null` 허용(한 구역에만 닿은 문). `handle`, `side_from_handle`은 null. `door_open`은 문이면 `isOpen`. 더함: `scan_ref`(면 identifier 목록, 합친 문은 둘), `confidence`(`low`/`medium`/`high`) |
| `walls[]` (더함) | `{id: "w_<n>", a: vec3, b: vec3, height, zones: [z_], scan_ref}` | 바닥 높이의 벽 선분. 편집기가 배경으로 그리고, 자르기·그리기의 붙는 기준으로 쓴다 |
| `corners[]` (더함) | `{id: "c_<n>", pos: vec3, walls: [w_, w_], angle_deg, zone}` | 두 벽이 바닥에서 만나는 꼭짓점. **A·B 후보는 이것뿐이다** |
| `hints[]` (더함) | `{kind: "stairs" \| "section", pos: vec3, label, scan_ref}` | 편집기에 참고 표시만 한다 |
| `notes[]` (더함) | `{code, message_ko, target}` | 변환 알림(5.3). `target`은 `z_`/`e_`/`w_`/`c_` ID 또는 null |
| `objects`, `npcs`, `checks` | 빈 배열 | |
| `fire` | `null` | `floor_map`의 `fire`는 `origin_zone`이 필수라 초안에서는 null로 둔다 |

### 5.3 변환 절차 (I1 → I2)

| # | 단계 | 규칙 |
| --- | --- | --- |
| 1 | 읽기 | JSON인지, `rooms`가 1개 이상인지 본다. `source.file_sha256`을 남긴다 |
| 2 | 층 고르기 | `story`가 여럿이면 `--story`(기본: 방이 가장 많은 층)만 쓴다. 다른 층 방은 `notes`에 `other_story_dropped` |
| 3 | 손잡이 맞추기 | 모든 점 (x, y, z) → (x, y, −z). 회전 행렬도 같이 바꾼다 |
| 4 | 믿음 낮은 면 | `confidence`가 `scan.min_confidence`(`medium`)보다 낮은 벽·문은 버리고 `notes`에 `low_confidence_dropped` |
| 5 | 벽 | 벽 면의 중심·폭에서 바닥 높이의 양 끝점 `a`, `b`를 구한다. 양 끝이 `scan.corner_merge_m`(0.10m) 안이면 같은 점으로 합친다 |
| 6 | 모서리 | 합친 점에서 벽 두 개가 만나면 `corners[]`. `angle_deg`는 두 벽 사이 각 |
| 7 | 구역 | 방마다 바닥 `polygonCorners`를 세계 좌표로 옮겨 윤곽을 만든다. 없으면 그 방 벽 선분을 이어 만든다. 면적이 음수면 순서를 뒤집는다. `ceiling_h` = 그 방 벽 높이의 최댓값(없으면 `editor.default_ceiling_h_m`). `type: "unknown"`, `name: ""` |
| 8 | 문·통로 | 면 중심 ± 폭/2를 면의 가로축 방향으로 옮겨 `jamb_left`, `jamb_right`(바닥 높이). `top_y` = 바닥 + 높이 |
| 9 | 같은 문 합치기 | 두 방에 같은 문이 따로 잡히면(중심 거리 < `scan.door_merge_m`(0.30m), 방향 차 < `scan.door_merge_deg`(15°)) 하나로 합친다. 문과 통로가 겹치면 문을 남긴다. `notes`에 `door_merged` |
| 10 | 앞뒤 구역 | 문 중심에서 벽에 수직으로 ±`scan.zone_probe_m`(0.30m) 떨어진 두 점이 든 구역을 `from`, `to`로 한다. 한쪽만 구역이면 `to: null`, `notes`에 `door_one_side`. 두 점이 같은 구역이면 `notes`에 `door_same_zone`(사람이 고침) |
| 11 | 문 안 닿은 구역 쌍 | 두 방 윤곽이 `scan.zone_gap_m`(0.30m) 안으로 맞닿는데 문·통로가 없으면 `notes`에 `zones_touch_no_edge`(벽 없는 경계일 수 있음. 편집기에서 통로를 그림) |
| 12 | 단서 | 계단 물체, 방 종류 추정을 `hints[]`로 |
| 13 | ID | 구역·문·벽·모서리 번호는 윤곽 중심의 (x, z) 순서로 붙인다. 같은 파일은 늘 같은 초안이 나온다 |

변환기는 스캔기마다 읽기 단계(1~4, 7~8의 면 해석)만 다르다. `mapdraft/readers/roomplan.py` 하나로 두고, 기종을 바꾸면 읽기 모듈만 더한다. 5~13단계와 I2 모양은 그대로다.

### 5.4 A·B 좌표 변환 (I2 → I3)

A = (aₓ, a_y, a_z), B = (bₓ, b_y, b_z)는 스캔 좌표(손잡이 맞춘 뒤)의 모서리다.

```
dx = bₓ − aₓ,  dz = b_z − a_z,  L = √(dx² + dz²)
cos = dz / L,  sin = dx / L
점 p → p' :  x' = cos·(pₓ − aₓ) − sin·(p_z − a_z)
            z' = sin·(pₓ − aₓ) + cos·(p_z − a_z)
            y' = p_y − a_y
```

- B는 `[0, b_y − a_y, L]`이 된다. 높이 차는 `editor.anchor_level_tol_m` 안이어야 하고(4.4), 그 안이면 B의 y를 0으로 적는다.
- `anchors.baseline_m = L`. 크기는 바꾸지 않는다. 회전이라 다각형의 반시계 순서가 그대로다.
- yaw(출발점 방향)는 각도를 같은 만큼 돌린다: yaw' = yaw − atan2(dx, dz)(도).
- 결과를 소수 `editor.coord_decimals`(4)자리로 반올림한다(`ref_floor_map.py`의 `DECIMALS`와 같음).
- 편집기 JS와 기준 구현 `to_building.py`는 같은 표본에 같은 결과를 내야 한다(8절).

### 5.5 I3 맵 묶음 채우기

| 칸 | 값 |
| --- | --- |
| `floor_map.floor_map_id` | 처음: `fm_<building_id>_<층>`(편집기가 제안, 사람이 고침). 다시 고칠 때: 연 맵의 ID |
| `floor_map.version` | 1을 넣는다. 서버가 무시하고 새로 붙인다(I3) |
| `floor_map.created_at` | 보내는 시각. 서버가 저장 시각으로 덮어쓴다(INTERFACES I3) |
| `floor_map.device` | `"<스캔 기기 모델> via web-editor"`(INTERFACES I3) |
| `floor_map.anchors` | 5.4 결과 + `photo`(올린 사진 이름), `note` |
| `floor_map.zones/edges/objects/npcs/fire` | 편집 결과, 건물 좌표. `walls`·`corners`·`hints`·`notes`·`scan_ref`·`floor_y`·`label_hint`·`confidence`는 빼고 보낸다 |
| `floor_map.checks` | `[]` |
| `name` | 목록 표시 이름(예: "본관 3층"). 편집기 상단의 건물·층 이름 |
| `scenarios` | 탭 ⑤ 결과. v1은 정확히 1개 |
| `files` | 안내 사진 이름 |
| `editor_state` (선택) | 스캔 좌표 초안 + A·B 모서리 ID. 서버는 그대로 보관만 한다 |

### 5.6 설정 키

`scan.*`, `editor.*`, `maps.*`는 서버 `server/app/settings.py`, `alignment.*`는 `Config/mobile_runtime.json`에 둔다. 편집기는 숫자를 갖지 않고 모두 `GET /maps/authoring-kit`의 `settings`로 받는다. 괄호 안은 처음 넣을 값(제안)이다.

| 키 | 쓰는 곳 | 뜻 |
| --- | --- | --- |
| `scan.min_confidence` | 변환기 | 이보다 낮은 면은 버림 (`medium`) |
| `scan.corner_merge_m` | 변환기 | 벽 끝점을 한 점으로 합치는 거리 (0.10) |
| `scan.door_merge_m`, `scan.door_merge_deg` | 변환기 | 같은 문으로 합치는 중심 거리·방향 차 (0.30, 15) |
| `scan.zone_probe_m` | 변환기 | 문 앞뒤 구역을 찾는 거리 (0.30, 지금 `mobile_instructor.json` `zoneProbeOffset`과 같음) |
| `scan.zone_gap_m` | 변환기 | 맞닿은 구역으로 보는 거리 (0.30) |
| `maps.max_scan_bytes` | 변환기 | 받는 스캔 파일 크기 상한. L2가 갖고 있는 값이다 |
| `scan.guide_corridor_segment_m` | 안내 문구 | 복도를 나눠 스캔할 길이 (10) |
| `alignment.min_baseline_m` | 편집기 입력 막기, 서버 검사 | A·B 최소 거리. `Config/mobile_runtime.json`에 있고 서버도 읽는다 (1.0) |
| `alignment.min_anchor_to_door_m` | 서버 검사(warn) | A·B와 문틀 사이 최소 거리. `Config/mobile_runtime.json`, 서버도 읽음 (1.0) |
| `maps.edge_zone_snap_m`, `maps.zone_overlap_m2` | 서버 검사 | `edge_far_from_zones`, `zone_overlap` 기준 (INTERFACES 설정 키) |
| `editor.anchor_level_tol_m` | 편집기 | A·B 바닥 높이 차 허용 (0.03) |
| `editor.corner_angle_min_deg`, `editor.corner_angle_max_deg` | 편집기 | 짚기 쉬운 모서리 각 (60, 120) |
| `editor.default_ceiling_h_m` | 변환기, 편집기 | 천장 높이를 모를 때 (2.4, 지금 `defaultCeilingH`) |
| `editor.default_door_h_m` | 편집기 | 새로 놓은 문의 위 높이 기본값(바닥에서). 2.1. 폰 `runtime.json` `door_top_m`과 같다 |
| `editor.handle_height_m` | 편집기 | 손잡이 기본 높이 (0.95) |
| `editor.handle_inset_m` | 편집기 | 문틀에서 손잡이까지 (0.07) |
| `editor.corridor_split_len_m` | 편집기 | 복도 나누기를 권하는 길이 (8) |
| `editor.exit_zone_depth_m` | 편집기 | "출구 만들기" 사각형 깊이 (1.5) |
| `editor.snap_m` | 편집기 | 벽·모서리에 붙는 거리 (0.15) |
| `editor.object_default_y_m.<kind>` | 편집기 | 기물 종류별 기본 높이 |
| `editor.object_movable.<kind>` | 편집기 | 기물 종류별 `movable` 기본값 |
| `editor.coord_decimals` | 편집기, 기준 구현 | 좌표 반올림 자리 (4) |
| `editor.validate_debounce_ms` | 편집기 | 마지막 편집 뒤 검사까지 기다림 (600) |
| `maps.max_file_bytes` | 편집기 | 안내 사진 크기 상한. L2가 갖고 있는 값이다 |

## 6. 지금 코드에서 쓰는 것·바꿀 것·버릴 것

### 6.1 쓰는 것

| 파일 | 어떻게 |
| --- | --- |
| `contracts/schemas/floor_map.schema.json` | I3 안의 `floor_map` 모양 그대로 |
| `contracts/schemas/scenario.schema.json` | I3 안의 `scenarios[]` 모양 그대로(선택 칸 `title`, `lighting`만 더함, INTERFACES I3) |
| `contracts/tools/ref_floor_map.py` | 서버가 부르는 검사. 편집기는 따로 구현하지 않는다. `polygon_area`, `contains`, `DECIMALS`는 변환기·기준 구현이 가져다 쓴다 |
| `contracts/examples/floor_map.demo_3f.json` | 편집기 "다시 열기 → 그대로 내보내기" 시험 표본(8절) |
| `unity/Assets/FireDrill/Core/FloorMap/FloorMapLabels.cs` | 한국어 이름표. 편집기 JS에 같은 말을 둔다 |
| `unity/Assets/FireDrill/Core/FloorMap/FloorMapScenario.cs` | 템플릿 → 시나리오 기본값 규칙. 편집기 탭 ⑤의 기본값이 같은 규칙을 따른다 |
| `unity/Assets/FireDrill/Config/scenario.json` | 시나리오 템플릿(authoring-kit로 내려줌) |
| `unity/Assets/FireDrill/Config/mobile_instructor.json` | `defaultCeilingH`, `zoneProbeOffset` 값을 서버 키의 처음 값으로 옮긴다 |
| `server/app/static/staff.html` | 화면 모양(CSS 변수, 밝기 모드), `?token=` 인증 방식 |
| `server/app/settings.py` | 5.6 키를 여기 더한다 |
| `out/field-1208/floormap/` | 12/08 실패 맵. 같은 상황의 초안 표본을 만드는 근거(8절, 저장소 밖) |

### 6.2 새로 만드는 것 (L1)

| 파일 | 내용 |
| --- | --- |
| `contracts/schemas/floor_map_draft.schema.json` | I2 (5.2) |
| `server/app/mapdraft/__init__.py`, `__main__.py` | 변환 진입점, 명령줄 |
| `server/app/mapdraft/readers/roomplan.py` | I1 읽기 |
| `server/app/mapdraft/build.py` | 5.3의 5~13단계 |
| `server/app/mapdraft/to_building.py` | 5.4·5.5 기준 구현 |
| `server/app/static/map_editor.html`, `server/app/static/map_editor/*.js` | 편집기(`api.js`, `api_fake.js`, `geom.js`, 탭별 모듈) |
| `server/app/static/map_editor/test.html` | 브라우저에서 여는 편집기 시험 페이지(8절) |
| `server/tests/test_mapdraft.py`, `server/tests/test_to_building.py` | 변환기·기준 구현 시험 |
| `contracts/examples/scan/*.json`, `contracts/examples/floor_map_draft.*.json` | 표본(8절) |
| (U1 길 1이면) `tools/ios-scan/` | Swift 스캔 앱. Apple 예제 기반 |

### 6.3 바꿀 것 (다른 계층에 요청)

| 파일 | 바꿀 점 | 맡는 계층 |
| --- | --- | --- |
| `contracts/tools/ref_floor_map.py` | `(path, code, level, message)`를 돌려준다. 새 검사 code는 INTERFACES I3 목록 | L2 (계약) |
| `server/app/factory.py` | `/maps/validate`, `/maps`, `/maps/draft`, `/maps/authoring-kit`, `/maps/editor` | L2 |
| `contracts/schemas/scenario.schema.json` | 선택 칸 `title`, `lighting` (INTERFACES I3) | L2·L5 (계약) |

### 6.4 버릴 것 (맵 제작 용도로는 더 쓰지 않음)

맵 제작은 PC 웹으로 옮긴다. 아래는 폰에서 맵을 만들던 코드다. 지우거나 확인용으로 줄이는 것은 L4가 정한다.

| 파일 | 까닭 |
| --- | --- |
| `unity/Assets/FireDrill/Platform/Mobile/Instructor/FloorMapEditor.cs` | 폰으로 구역 모서리·문틀을 찍던 등록 화면. 12/08에 막힌 곳 |
| `unity/Assets/FireDrill/Platform/Mobile/Instructor/FloorMapStore.cs` | 폰 안 임시본·교체 저장. 맵 원본은 서버(I3·I4)가 된다 |
| `mobile_instructor.json`의 `ceilingStep`, `handHeightMin`, `handHeightMax` | 폰 등록 전용 값 |
| `FloorMapScenario.cs`의 "템플릿 + 맵 → 시나리오" 실행 시 생성 | 시나리오가 묶음에 실려 온다. 폰은 이 클래스를 쓰지 않는다(INTERFACES I14). 규칙은 편집기 기본값으로만 남는다 |

## 7. 오류 처리

| 상황 | 화면 문구 (예) | 처리 |
| --- | --- | --- |
| 스캔 파일이 JSON이 아님, 크기 초과 | "스캔 파일을 읽을 수 없습니다(JSON이 아니거나 ○MB를 넘습니다)" | 변환 안 함. 400 |
| `rooms`가 없음 | "방이 하나도 없습니다. 스캔 앱에서 '합치기'까지 끝냈는지 확인하세요" | 변환 안 함 |
| `CapturedRoom` 한 방 파일, 또는 방마다 다른 파일 | "여러 방을 한 구조로 합친 파일이 아닙니다" | 변환 안 함. 다시 스캔 |
| 방들이 한 좌표계가 아님(방 사이가 `scan.zone_gap_m`보다 멀고 문으로 이어지지 않는 방 무리가 둘 이상) | "이어지지 않은 방 무리가 ○개 있습니다" | 초안은 만들되 `notes`에 `disconnected_rooms`. 편집기에서 오류처럼 보인다 |
| 여러 층 | "○층 방 ○개는 뺐습니다" | `notes`, 계속 |
| 문이 한쪽만 닿음 | "이 문은 한쪽에만 구역이 있습니다. 출구 만들기 또는 구역 잇기" | 맵 위 노랑 표시 |
| 문 앞뒤가 같은 구역 | "문 양쪽이 같은 구역입니다. 구역을 나누거나 문을 지우세요" | 맵 위 노랑 표시 |
| A·B 조건 위반 | 4.4 표 | 고르지 못하게 막음 |
| 구역 밖에 배치 | "구역 안에만 놓을 수 있습니다" | 놓지 않음 |
| `unknown` 구역, 손잡이 없는 문이 남음 | 서버 검사 오류 `zone_type_unknown`, `door_handle_missing`으로 보임 | 올리기 꺼짐 |
| 검사 요청 실패(서버 끊김) | 상단 "서버 연결 끊김. 편집은 저장됩니다" | 편집 계속, `editor.validate_debounce_ms` 뒤 다시 시도 |
| 검사 응답이 늦게 옴 | — | 그 사이 편집이 있으면 버리고 다시 검사 |
| 올리기 422 `map_invalid` | 검사 결과와 같이 보임 | 올리지 않음 |
| 올리기 413 `too_large` | "묶음이나 사진이 너무 큽니다" | 올리지 않음 |
| 올리기 중 끊김 | "올렸는지 확인하지 못했습니다" | `GET /maps`로 최신 버전을 다시 보고 결과를 알린다. 같은 묶음을 두 번 올려도 버전만 하나 더 생긴다 |
| 다른 곳에서 새 버전이 올라옴 | 4.9의 확인 질문 | 사람이 고른다 |
| 사진 크기 초과, jpg·png 아님 | "사진은 jpg·png, ○MB 이하" | 올리지 않음 |
| 브라우저를 닫음 | 다시 열면 "이어서 고치기" | localStorage 자동 저장 |
| 인증 토큰 틀림 | "토큰이 맞지 않습니다" | 모든 요청 막힘. 주소의 `?token=` 확인 |

## 8. 따로 시험하는 방법

L2·L4가 없어도 L1을 끝까지 시험할 수 있게 한다.

### 8.1 표본 파일

| 파일 | 내용 | 쓰는 곳 |
| --- | --- | --- |
| `contracts/examples/scan/roomplan_min.json` | 손으로 만든 RoomPlan 모양 JSON. 교실 2개 + 복도 2구간 + 계단실, 문 3개(하나는 두 방에 중복), 바깥 문 1개, 통로 1개, 믿음 낮은 벽 1개 | 변환기 단위 시험 |
| `contracts/examples/scan/roomplan_1208like.json` | 12/08 실패를 다시 만든 것: 문과 통로가 같은 자리, 한쪽만 닿은 통로 2개, 문에서 3m 떨어진 출구 | 회귀 시험 |
| `contracts/examples/scan/roomplan_real_<날짜>.json` | 첫 실제 스캔(U2 확정 뒤). 개인 물건이 찍힌 `objects`는 지우고 넣는다 | 칸 이름 확인, 정확도 기록 |
| `contracts/examples/floor_map_draft.min.json` | 위 첫 표본의 기대 초안 | 변환기 비교 |
| `contracts/examples/floor_map_draft.min.edited.json` + `.bundle.json` | 기대 초안을 편집한 상태와, A·B를 정해 만든 기대 묶음 | 편집기 JS ↔ 기준 구현 비교 |
| `contracts/examples/maps_validate.sample.json` | 가짜 검사 응답(오류·주의, `target` 있음·없음 섞음) | 가짜 API |

### 8.2 가짜 상대

| 상대 | 가짜 | 방법 |
| --- | --- | --- |
| 스캔기 | 8.1 표본 | 스캔 기기 없이 변환기·편집기 시험 |
| L2 서버 | `map_editor/api_fake.js` | 주소에 `?fake=1`이면 끼운다. validate는 `maps_validate.sample.json`을 돌려주고, 올리기는 받은 묶음을 `floor_map.schema`·`scenario.schema`로 확인한 뒤 `{floor_map_id, version}`을 지어 준다. 초안은 브라우저에서 표본을 읽는다 |
| L2 검사 | 명령줄 | `server/`에서 `uv run python -m app.mapdraft.check <bundle.json>`이 `ref_floor_map.check`·`check_scenario`·`anchor_clearance`를 바로 불러 문제 목록을 낸다(서버 길이 생기기 전 대용) |

### 8.3 시험

| 시험 | 방법 | 통과 |
| --- | --- | --- |
| 변환기 단위 | `uv run --project server python -m pytest server/tests/test_mapdraft.py` | 표본 → 기대 초안과 같음. 초안이 `floor_map_draft.schema` 통과. 같은 입력 두 번 → 같은 출력 |
| 회귀(12/08) | 같은 pytest | 문·통로 합쳐짐, `door_one_side` 알림 2개, 떨어진 출구는 서버 검사의 `edge_far_from_zones`(INTERFACES I3) |
| 손잡이 방향 | 실제 표본에서 비대칭 공간(예: 출발 교실의 앞문이 오른쪽)을 사람이 확인 | 편집기 평면이 실제와 거울상이 아님 |
| 좌표 변환 | `server/tests/test_to_building.py`와 `map_editor/test.html` | 두 결과가 `editor.coord_decimals` 자리까지 같음. B = `[0, 0, L]`. 모든 구역 면적 > 0 |
| 데모 맵 다시 열기 | 편집기로 `floor_map.demo_3f.json` + `Config/scenario.json` 묶음을 열고 바로 내보냄 | `version`, `created_at`, `device` 말고 같음. `ref_floor_map.to_zone_graph` 결과가 `Config/zone_graph.json`과 같음 |
| 편집기 화면 | 브라우저 창에서 `?fake=1`로 4.4~4.9를 차례로 함 | 모든 문제가 한국어로 보이고, 누르면 맵의 그 대상이 깜빡임 |
| 서버와 함께 (L2가 생긴 뒤) | 실제 서버로 올림 → `GET /maps/{fm}/versions/latest`로 받음 | 받은 묶음이 보낸 묶음과 같음(서버가 붙인 칸 빼고) |

## 9. 검수 기준

1. 실제 학교 층(출발 교실 → 복도 → 계단·출구)을 권한 스캔기로 스캔해 **파일 하나**가 나온다. 변환한 초안에 경로 위 모든 공간이 한 좌표계로 들어 있다.
2. 초안의 문 개수와 위치가 실제와 맞는다(사람이 평면도와 대조). 빠지거나 겹친 문이 0개이거나, 남은 것은 `notes`로 표시된다.
3. 스캔한 문 폭과 방 한 변 길이를 줄자로 잰 값과 비교한 오차 평균이 5cm 이내다(목표. 실측 뒤 조정. 전체 요구는 가상 사물 오차 평균 30cm, SPEC_MOBILE 4.6). 결과를 실기 기록에 남긴다.
4. 개발자가 아닌 사람(선생님 역)이 초안에서 올리기까지 한 층을 30분 안에 끝낸다(목표).
5. 서버 검사의 모든 문제가 한국어 문장으로 보이고, `target`이 있는 문제는 맵 위 그 대상이 표시된다. 영어 JSON 경로는 "자세히" 안에만 있다.
6. 오류가 남은 묶음은 올릴 수 없다. 올린 묶음은 서버 검사를 통과하고, 폰(L4)이 그 맵으로 A·B 정렬을 하고 정렬에 쓰지 않은 문틀 윤곽이 실제 문에 겹친다.
7. 편집기 JS의 좌표 변환이 기준 구현과 같다(8.3). 데모 맵 다시 열기 시험을 통과한다.
8. 변환기 pytest가 CI(`contracts.yml`)에서 돈다.
9. 편집기 JS와 변환기에 수치가 없다. 모두 5.6의 키로 받는다.
10. 긴 복도가 `editor.corridor_split_len_m`보다 길면 주의가 뜨고, 나누면 두 구역과 `opening` edge가 생기고 검사를 통과한다.

## 10. 미결정

| # | 내용 | 권하는 쪽 / 정할 때 |
| --- | --- | --- |
| U1 (INTERFACES X4) | 스캔 앱을 구하는 길. Mac·Xcode가 있는지, LiDAR iPhone·iPad(iOS 17 이상)를 누가 갖고 있는지 | 길 1(Apple 예제 기반 작은 앱). 기기·Mac이 없으면 길 2를 찾고, 그것도 없으면 길 3(손으로 그리기)으로 시연한다. **사람이 기기 사정을 알려 줘야 한다** |
| U2 | `CapturedStructure` JSON의 실제 키 이름·중첩, `dimensions` 성분 뜻, `transform` 원점 | 첫 실제 표본으로 확정하고 5.1과 표본 파일을 고친다 |
| U3 | 학교 복도·계단실이 RoomPlan으로 잘 잡히는지(긴 복도, 유리문, 넓은 현관) | 실제 층 시험 스캔 한 번으로 확인. 안 되면 그 구간만 길 3으로 그린다 |
| U4 | 계단을 어떻게 둘지 | 데모 맵처럼 계단실을 `exit` 구역으로 둔다. 층 사이 연결은 범위 밖 |
| U5 | 손잡이 기본 높이·문틀 거리, 기물별 기본 높이 | 학교 문 몇 개를 재서 정한다 |
| U6 | 변환기를 서버 길로도 열지, 명령줄만 둘지 | 둘 다(INTERFACES I3의 `POST /maps/draft`와 명령줄). 선생님이 Python을 다루지 않아도 되게 |
| U7 (INTERFACES X1) | 한 맵에 시나리오 여럿 | v1은 정확히 1개 |
| U8 | 편집기에 들어오는 인증 | 기존 기기 토큰(`?token=`)을 그대로. 편집 전용 토큰을 따로 둘지는 L2가 정한다 |
| U9 | 안내 사진을 어디서 찍을지 | 스캔 때 같은 iPhone으로 찍거나, 현장에서 아무 카메라로 찍어 편집기에 올린다. RoomPlan은 사진을 주지 않는다 |

## 11. 인터페이스 변경 요청

**INTERFACES 확정안 v1에 모두 반영됨.** 초안의 요청 R1~R7은 모두 채택됐다(INTERFACES "요청 처리 결과"). 이름이 바뀐 곳은 이 문서 본문을 INTERFACES에 맞춰 고쳤다.

| 초안 요청 | 확정안에서 | 이 문서에서 |
| --- | --- | --- |
| R1 I2 칸 추가, 왼손 스캔 좌표 | 공통 규칙, I2 | 5.2 |
| R2 `issues[]`의 `level`·`target`·새 code | I3 (`level: error \| warn`, code 목록 고정) | 4.9. code 목록은 INTERFACES I3을 따른다 |
| R3 시나리오 | `title`, `lighting` 선택 칸. v1 묶음은 시나리오 정확히 1개(미결정 X1) | 4.8, 5.5 |
| R4 서버 길 3개 | I3 API 표 | 2절, 4.2 |
| R5 `editor_state`, L1이 I4를 받음 | I3, I4 | 4.10, 5.5 |
| R6 `created_at`, `device` | I3 | 5.5 |
| R7 설정 키 | A·B 키는 `alignment.min_baseline_m`, `alignment.min_anchor_to_door_m`(`Config/mobile_runtime.json`, 서버도 읽음) | 5.6 |

남은 차이: 없음.

> 12/12: INTERFACES의 미결정 X1~X5는 "결정 X1~X5"로 모두 정해졌다. **X4로 스캔 앱을 직접 빌드하는 길(Mac·Xcode 필요)은 빠졌다.** LiDAR 기기만 있으므로 방 구조를 파일로 내보내는 기존 RoomPlan 앱을 골라 I1로 삼는다. 이 문서의 스캔 앱 빌드 내용(3·4·6절, U1)은 앱 조사 뒤 고친다.

> 12/17: INTERFACES **v1.2**에 맞춰 본문을 고쳤다. 무엇이 바뀌었는지는 INTERFACES "v1.2에서 정한 것"에 있다.
