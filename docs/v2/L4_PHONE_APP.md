# L4 폰 앱 — 계층 명세서 (초안)

**사람 승인 전 초안이다.** 경계는 [INTERFACES.md](INTERFACES.md) 확정안 v1(커밋 02c9e6e)을 따른다. 둘이 다르면 INTERFACES가 맞다. 결정 D1~D9는 [README.md](README.md), 흐름은 [../mobile/FLOW.md](../mobile/FLOW.md)에 있다. 이 문서가 승인되면 [../mobile/SPEC_MOBILE.md](../mobile/SPEC_MOBILE.md)의 3장(사용 흐름), 5장(착용 화면과 안전), 6장(입력), 9.2(손잡이 손 판정)를 대신한다.

수치는 설정 키로만 적는다. 키 이름 앞의 파일은 `unity/Assets/FireDrill/Config/`의 파일이다(`mobile_runtime.` = `mobile_runtime.json`).

## 1. 목적과 범위

**목적**: 선생님이 폰으로 맵을 고르고 정렬한 뒤, 학생이 폰을 머리 케이스에 쓰고 훈련을 끝까지 마치게 한다. 그동안 버튼·볼륨 키·시선을 훈련 의도로 바꿔 L5에 넘기고, 기록을 서버에 보낸다. 학생이 바뀌어도 앱을 끄지 않고 다음 학생으로 넘어간다.

**하는 것**

| 영역 | 내용 |
| --- | --- |
| 화면 흐름 | 맵 목록·내려받기·캐시 → A·B 정렬 → 학생 번호 → run 예약 → 착용(렌즈 간격, 선 키, 문틀 확인, 브리핑) → 훈련 → 끝 → 결과 → 다음 학생 |
| 입력 어댑터 | WebSocket `object_used`(I6) → `Intent`(I7) 변환, ack, `press_id` 중복 무시. 볼륨 키·시선 선택 → 의도. 분사 = 소화기를 든 동안 볼륨 + 누르고 있기, 방향은 화면 중앙 |
| 중단 길 | 모든 화면에서 같다: 볼륨 − 길게 → 확인 → 끝 화면 → 메뉴. 교관 중단도 같은 끝 화면으로 간다 |
| 공간 | A·B 두 점 정렬, 문틀 확인, `ISpaceProvider`·`IPlayerRig`(I13), 추적 상실 표시(D7) |
| 표시 | 렌즈 합성, 학생별 렌즈 간격, 밤 연출 중 안전 표시(버튼 기물·문틀은 밝게), "멈추세요" 표시 |
| 서버 연결 | I12 요청(session·run), I8 이벤트·I9 결과 전송과 재전송, 상태 보고 |
| 현장 확인 | 기존 폰 층 등록 화면을 줄여 남긴다: 문틀 오차 검사, 보행 정확도(M2), 케이스 렌즈 조정 |
| 정리 | 손 인식(MediaPipe)과 손 관련 화면·설정·시험 제거, anchors 키 `a`/`b` → `A`/`B` 통일 |

**하지 않는 것**

- 맵 편집과 저장. PC 웹(L1)이 한다. 폰은 서버에 맵을 올리지 않는다.
- 연기 계산. 서버 PC의 연기 계산기가 한다(D9). 폰 앱은 받은 값을 L5에 넘길 뿐이다(I15).
- 평가와 점수. L5가 한다. 폰 앱은 의도를 넘기고 결과를 보낼 뿐이다.
- 기물 거리 검사. 버튼 의도는 거리를 보지 않는다(I7). 거리 기록(`dist_m`)도 L5가 남긴다.
- 문 열림 판단(DOOR_OPEN). L5가 머리 위치로 한다. 폰 앱은 `ToggleDoor`를 내지 않는다(I7).
- 손 인식, 손 잘라내기, 손 조준, 손 선택지.
- 추적 상실 뒤 이어 하기(D7). 짧은 끊김만 이어 간다(I13).
- 손에 든 채 훈련하는 모드(터치로 줍기·쓰기). 훈련은 늘 착용 상태다.
- 버튼 설치 확인. 교관 화면(L6)에서 한다(I11).
- 학생 이름 저장, 학생 로그인(D6, D8).
- 자동 재정렬. 정렬이 깨지면 케이스를 벗고 A·B를 다시 짚는다.

## 2. 쓰는 경계

| 경계 | 방향 | L4가 하는 일 | 형식 |
| --- | --- | --- | --- |
| I4 맵 목록·내려받기 | L2 → L4 | 목록을 보이고, 고른 버전의 묶음과 안내 사진을 받아 캐시한다 | `GET /maps`, `GET /maps/{fm}/versions/{v}`, `.../files/{name}` |
| I6 기물 작동 | L2 ↔ L4 | `object_used`를 받아 의도로 바꾸고, 엔진 결과(`IntentHandled`)를 받은 뒤 `object_used_ack {result, reason, t}`를 돌려보낸다 | `/ws/device/{device_id}` |
| I7 의도 | L4 → L5 | `Intent`를 만든다. 출처(`InputSource`)를 채운다 | `Runtime/Contracts/PlatformContracts.cs` |
| I8 이벤트 로그 | L5 → L4 → L2 | L5가 남긴 이벤트를 모아 보내고, 실패하면 다시 보낸다 | `POST /runs/{rid}/events` |
| I9 평가 결과 | L5 → L4 → L2 | 결과를 `finish`로 보내고 레포트 문장을 청한다 | `POST /runs/{rid}/finish`, `/report` |
| I12 훈련 세션 | L4 ↔ L2 | 학생 번호로 session(v2), 맵 버전·시나리오로 run을 만든다. RUN_START 전에 멈추면 run을 취소한다. 상태(`phase`)를 보고하고 교관 중단(`abort {by, reason}`)을 받는다 | `POST /sessions`, `POST /sessions/{sid}/runs`, `POST /runs/{rid}/cancel`, WS `status`·`abort` |
| I13 공간·몸·분사 | L4 → L5 | `ISpaceProvider`, `IPlayerRig`, `IContinuousSprayInput`을 만든다. `IAimSource`는 지운다 | `PlatformContracts.cs` |
| I14 훈련 수명 | L4 ↔ L5 | `Prepare(map, RunContext)`, 브리핑 확인 때 `Begin()`, 다음 학생 때 `ResetForNextRun()`. `IntentHandled`로 ack, `RunEnded`로 끝 화면·전송. `RequestPause(AbortConfirm)`·`ReleasePause(AbortConfirm)`로 중단 확인을 걸고 풀고, 서버 연결이 바뀌면 `NetworkConnected`를 넣는다 | `ITrainingLifecycle`, `RunContext` |
| I15 연기 값 | L2 ↔ L4 → L5 | `smoke_ready`·`smoke_state`를 받아 `ISmokeSource`로 L5에 주고, L5의 `FireInput`을 `fire_input`으로 보낸다 | `/ws/device/{device_id}`, `ISmokeSource` |

L4 안에서만 쓰는 형식(맵 캐시, 진단 로그, 로컬 run 파일)은 5절에 적는다.

## 3. 구성 요소

| 구성 요소 | 하는 일 | 둘 곳 (새로 = 새 파일) |
| --- | --- | --- |
| 앱 셸 | 맵 하나를 여는 동안 AR 세션·XR Origin·BuildingRoot를 유지한다. 학생이 바뀌어도 장면을 다시 읽지 않는다. 서버에서 받은 맵에서만 켜진다 | `Platform/Mobile/App/PhoneShell.cs`, `Runtime/MobilePlatform.Shell.cs` |
| 화면 흐름 | 4.2의 상태 머신. 엔진을 참조하지 않는 클래스로 두어 EditMode로 시험한다 | `Platform/Mobile/App/PhoneFlow.cs` (새로) |
| 손에 든 화면 | 메뉴, 학생 번호, 예약, 결과. 터치를 받는다. 맵 목록·내려받기는 시작 장면(`MobileLauncher`), 정렬은 `MobilePlatform`이 그린다 | `Platform/Mobile/App/HandheldScreens.cs` |
| 맵 목록·캐시 | I4 요청, 캐시 저장·읽기, 묶음 검사, `IFloorMapSource` 만들기 | `Platform/Mobile/Maps/MapCatalog.cs`, `MapCache.cs`, `BundleFloorMapSource.cs` (새로) |
| 정렬 | A·B 터치, 거리 검사, BuildingRoot 배치, 정렬 상태(4.6) | `MobilePlatform.cs`에서 떼어 `Platform/Mobile/Space/AbAlignment.cs` (새로) |
| 착용 | 착용 단계, 렌즈 간격, 선 키, 문틀 확인, 브리핑, 착용 중 터치 버림 | `Runtime/MobilePlatform.Wearable.cs` (바꿈) |
| 입력 어댑터 | 볼륨 키·시선 → 의도와 화면 동작(4.3) | `Platform/Mobile/Input/PhoneKeyMap.cs` (새로, 엔진 비참조), `VolumeKeys.cs`, `ChoiceGazeInput.cs` |
| 버튼 어댑터 | `object_used` → `Intent`, 중복 무시, ack(4.4) | `Platform/Mobile/Input/ObjectUsedAdapter.cs` (새로, 엔진 비참조) |
| 서버 연결 | I12 run 예약·취소, I6 수신·ack, I8·I9 전송·재전송 | `Runtime/Net/ServerClient.cs` (바꿈), `Runtime/Net/RunOutbox.cs` (새로, `runs/pending.json`). 예약 순서는 `PhoneShell` |
| 연기 값 받기 | `ISmokeSource` 구현. 마지막 `smoke_ready`·`smoke_state`를 들고 있고 `fire_input`을 보낸다 | `Platform/Mobile/Net/ServerSmokeSource.cs` (새로) |
| 표시 | 렌즈 합성, 밤 어둡게 하기, 안전 층, "멈추세요" 표시 | `Display/LensCompositor.cs` (바꿈), `Display/SafetyOverlay.cs` (새로) |
| 현장 확인 | 문틀 오차 검사, 보행 정확도(M2), 케이스 렌즈 조정 | `App/DoorErrorCheck.cs`, `Runtime/MobilePlatform.Diag.cs`, `Display/LensCalibration.cs`. 예전 등록 화면(`Instructor/FloorMapEditor.cs`)은 웹 편집기가 쓰일 때까지 남긴다 |
| 진단 로그 | 기존 진단 로그. 손 표본을 빼고 버튼·ack·렌즈 간격·중단 확인을 더한다 | `Runtime/MobilePlatform.Diag.cs` (바꿈) |

## 4. 동작

### 4.1 화면 흐름

"손"은 선생님이 폰을 손에 든 화면(터치 받음), "착용"은 케이스 안 렌즈 화면(터치 버림)이다.

| # | 화면 | 손/착용 | 누가 | 하는 일 | 다음으로 |
| --- | --- | --- | --- | --- | --- |
| 1 | 맵 목록 | 손 | 선생님 | 서버 목록과 캐시 목록을 합쳐 보인다. 층·버전, 캐시 여부, 더 새 버전 표시 | 맵·시나리오 고름 → 없으면 내려받기 |
| 2 | 내려받기 | 손 | 앱 | 묶음과 안내 사진을 받아 검사하고 캐시한다(4.9) | 검사 통과 |
| 3 | 메뉴 | 손 | 선생님 | 맵, 정렬 상태, 서버 상태를 보인다. 버튼: 훈련, 다시 정렬, 맵 바꾸기, 현장 확인 | "훈련" → 정렬이 없으면 4, 있으면 5 |
| 4 | A·B 정렬 | 손 | 선생님 | 안내 사진·메모를 보고 화면 가운데 십자선으로 A, B를 짚는다. 거리 검사 | 거리 통과 → 정렬 `Placed` → 5 |
| 5 | 학생 번호 | 손 | 선생님 | 학년·반·번호를 고른다(4.8). "다음 번호"는 앞 학생 번호 + 1 | 확인 → 6 |
| 6 | run 예약 | 손 | 앱 | `POST /sessions`(v2: `floor_map_id`, `floor_map_version`) → `POST /sessions/{sid}/runs` → I14 `Prepare(map, RunContext)` → 연기 계산기 준비 기다림(I15 `smoke_ready`) | 성공 → 7. 실패·`map_busy`·연기 계산기 없음 → 5에 이유 표시 |
| 7 | 착용 | 착용 | 선생님 | 렌즈 화면을 켠다. 학생이 케이스를 쓴다. 이 순간부터 터치를 버린다 | 볼륨 + 짧게 |
| 8 | 렌즈 간격 | 착용 | 학생 | 맞춤 무늬를 보며 볼륨 +/− 짧게로 간격을 맞춘다 | "하나로 보임" = 볼륨 + 길게 |
| 9 | 선 키 | 착용 | 학생 | 똑바로 서서 정면을 본다 | `mobile_runtime.rig.standing_average_s` 평균이 끝남 |
| 10 | 문틀 확인 | 착용 | 학생·선생님 | 정렬에 안 쓴 문의 윤곽이 실제 문틀에 겹치는지 본다 | 볼륨 + 짧게 = 맞음 → 정렬 `Confirmed`. 볼륨 − 짧게 = 어긋남 → 12a |
| 11 | 브리핑 | 착용 | 선생님 | 실패 장면, 천천히 걷기, 선생님 동행, 멈추는 법(볼륨 − 길게)을 보인다 | 볼륨 + 짧게 → I14 `Begin()` (RUN_START → PreFire. Tutorial은 쓰지 않는다) |
| 12 | 훈련 | 착용 | 학생 | L5 진행(PreFire·Fire·Ending). 버튼·볼륨·시선으로 조작 | I14 `RunEnded` → 13 |
| 12a | 정렬 잃음 | 착용 | 선생님 | "멈추세요. 선생님이 케이스를 벗기고 A·B를 다시 짚습니다." run 예약을 취소한다 | 터치(잠금 뒤) → 4 |
| 13 | 끝 | 착용 | 학생 | "훈련이 끝났습니다. 제자리에 서세요." | `mobile_runtime.end.touch_unlock_s` 뒤 터치, 또는 볼륨 + 짧게 → 14 |
| 14 | 결과 | 손 | 선생님·학생 | 결과, 총점, 항목별 점수, 서버 저장 상태 | "다음 학생" → 5 (번호 + 1 채움). "메뉴" → 3 |

- 정렬은 앱을 끄지 않는 동안 학생 사이에 유지된다. 다음 학생은 5부터 한다.
- 다음 학생도 8~11을 모두 다시 한다. 렌즈 간격과 선 키는 사람마다 다르다. 문틀 확인은 정렬이 밀렸는지 잡는다(FLOW 4단계).
- 현장 확인(메뉴 → 현장 확인)은 정렬을 함께 쓰고 run을 만들지 않는다(4.10).
- **장면은 둘이다** (12/29): 0번이 1·2(맵 목록, 내려받기), 1번이 3부터 끝까지다. "맵 바꾸기"만 0번으로 돌아간다. 정렬은 맵 버전에 묶여 있어 맵을 바꾸면 어차피 다시 짚는다.
- 데모 건물과 예전에 폰에서 등록한 층은 서버에 없는 맵이라 앱 셸을 켜지 않는다. 전처럼 정렬 뒤 바로 훈련이 시작된다(시험용).

### 4.2 상태 머신

L4 상태(`PhoneState`)와 L5 상태(`FlowState`)는 따로다. L4는 L5 상태를 읽기만 한다.

```
 MapSelect ─▶ Download ─▶ Menu ─▶ Align ─▶ Student ─▶ Reserve ─▶ PutOn ─▶ LensFit ─▶ Standing
                            ▲ ▲      ▲         ▲                                         │
                            │ │      │         │                                         ▼
                            │ │      └─ AlignLost ◀─(문틀 어긋남·정렬 잃음)──────────── DoorCheck
                            │ │                │                                         │
                            │ └──── Result ◀── End ◀── Training ◀──────────────────── Briefing
                            └── FieldCheck
 어느 착용 상태에서든: 볼륨 − 길게 → AbortConfirm (겹침 상태) → 멈춤 → End / 계속 → 원래 상태
 어느 착용 상태에서든: Ready = false → TrackingHold (겹침 상태) → 돌아옴 → 원래 상태 / 시간 초과 → 아래 표
```

| 상태 | 들어오는 조건 | 나가는 조건 → 다음 |
| --- | --- | --- |
| `MapSelect` | 앱 시작 때 마지막 맵이 캐시에 없음, 또는 "맵 바꾸기" | 고름 → `Download`(캐시에 없을 때) 또는 `Menu` |
| `Download` | 캐시에 없는 버전을 고름 | 성공 → `Menu`. 실패 → `MapSelect`에 이유 |
| `Menu` | 맵 준비됨 | "훈련" → `Align`(정렬 없음) 또는 `Student`. "현장 확인" → `FieldCheck` |
| `Align` | 정렬 없음, "다시 정렬", `AlignLost`에서 터치 | A·B 통과 → 정렬 `Placed` → `Student`(훈련) 또는 `FieldCheck` |
| `Student` | 정렬 있음 | 번호 확인 → `Reserve` |
| `Reserve` | 번호 확인 | run 받고 `smoke_ready {ready: true}` → `PutOn`. 실패 → `Student`. `preparing`은 `smoke.ready_timeout_s`까지 기다리고, 넘거나 다른 이유면 run을 취소하고 `Student` |
| `PutOn` | run 받음 | 볼륨 + 짧게 → `LensFit` |
| `LensFit` | | 볼륨 + 길게 → `Standing` |
| `Standing` | | 선 키 끝 → `DoorCheck` |
| `DoorCheck` | | 볼륨 + 짧게 → `Briefing`. 볼륨 − 짧게 → `AlignLost` |
| `Briefing` | | 볼륨 + 짧게 → `Begin()` → `Training` |
| `Training` | `Begin()` 뒤 L5가 RUN_START를 남김 | `RunEnded` → `End` |
| `End` | run 끝(어떤 결과든), 또는 RUN_START 전 중단 | 잠금 뒤 터치 또는 볼륨 + 짧게 → `Result`(run이 있었을 때) 또는 `Student`(RUN_START 전 중단) |
| `AlignLost` | 문틀 어긋남, RUN_START 전 정렬 잃음(추적 상실이 `tracking.lost_grace_s`를 넘긴 것 포함) | 잠금 뒤 터치 → `Align`. 볼륨 − 길게 → `End` |
| `Result` | | "다음 학생" → `Student`. "메뉴" → `Menu` |
| `FieldCheck` | 메뉴 | 중단 길, 렌즈 값 저장 → `End` → `Menu`. 문틀 오차 검사는 손에 든 채라 "메뉴" 버튼 → `Menu`, 정렬을 잃으면 → `Align` |

**겹침 상태**(원래 상태 위에 뜨고, 끝나면 원래 상태로 돌아간다)

| 겹침 | 들어옴 | 그동안 | 끝 |
| --- | --- | --- | --- |
| `AbortConfirm` | 착용 상태 또는 `FieldCheck`에서 볼륨 − 길게 | L5 일시정지(I14 `RequestPause(AbortConfirm)`, 계속이면 `ReleasePause(AbortConfirm)`). 화면: "멈출까요? 볼륨 − : 멈춤 / 볼륨 + : 계속" | 볼륨 − (짧게·길게) → 4.5 멈춤. 볼륨 + 짧게 → 계속 |
| `TrackingHold` | `ISpaceProvider.Ready`가 false가 됨(L5는 `PauseReason.TrackingHold`로 일시정지, I13) | "멈추세요" 표시(4.6). 건물 가상 물체를 숨긴다 | Ready가 돌아옴 → 원래 상태. `tracking.lost_grace_s`(`runtime.json`)를 넘김 → 4.6 표 |

**정렬 상태**(`AlignmentState`)

| 값 | 뜻 | `ISpaceProvider.Ready` |
| --- | --- | --- |
| `None` | 정렬한 적 없음, 또는 정렬을 잃음 | false |
| `Placed` | A·B 거리 통과, BuildingRoot 배치. 문틀 확인 전 | false (선 키는 배치 좌표로 잰다) |
| `Confirmed` | 문틀 확인 통과 | 추적 중이면 true |

- `Confirmed`는 다음 학생의 문틀 확인 전까지 유지한다. 다음 학생의 `DoorCheck`는 `Confirmed`인 채로 다시 확인만 받는다. 어긋나면 `None`이 된다.
- 정렬은 맵 버전에 묶인다. 맵을 바꾸면 `None`이 된다.

### 4.3 입력 표

**볼륨 키**: 짧게 = `mobile_runtime.wearable.confirm_press_max_s` 안에 뗌. 길게 = `mobile_input.abort_hold_s` 동안 누름(떼기 전에 바로 동작). 그 사이 길이는 버린다. 두 키를 함께 누르는 동작은 쓰지 않는다(7절, 안드로이드 접근성 단축키와 겹침).

| 상태 | 볼륨 + 짧게 | 볼륨 − 짧게 | 볼륨 + 누르고 있기 / 길게 | 볼륨 − 길게 |
| --- | --- | --- | --- | --- |
| `PutOn` | 다음 | — | — | 중단 확인 |
| `LensFit` | 간격 + `lens_fit.step_mm` | 간격 − `lens_fit.step_mm` | 길게(`lens_fit.done_hold_s`) = 하나로 보임, 다음 | 중단 확인 |
| `Standing` | — | — | — | 중단 확인 |
| `DoorCheck` | 맞음 | 어긋남 | — | 중단 확인 |
| `Briefing` | 시작 | — | — | 중단 확인 |
| `Training` (소화기 안 듦) | 시선 대상이 NPC면 `TalkTo(npc_)`. 선택지가 떠 있으면 시선이 머문 선택지를 바로 고름 | 들고 있는 물건 `Drop` | — | 중단 확인 |
| `Training` (소화기 듦) | — (분사 키) | `Drop` | 누르는 동안 분사(`SprayHeld = true`), 방향은 화면 중앙 | 중단 확인 |
| `TrackingHold` | — | — | — | 중단 확인 |
| `AbortConfirm` | 계속 | 멈춤 | — | 멈춤 |
| `End` | 결과로 | — | — | — |
| `FieldCheck` 보행 정확도 | 기록(`mark`) | — | — | 중단 확인 → 메뉴 |
| `FieldCheck` 케이스 렌즈 | 값 + | 값 − | 길게 = 다음 값, 마지막 값 뒤 = 저장 | 중단 확인(저장 안 함) |

- 손에 든 화면(`Menu`, `Align`, `Student`, `Result` 등)에서는 볼륨 키를 쓰지 않는다. 화면 버튼을 쓴다.
- 분사 중에는 볼륨 + 의 짧게 동작을 내지 않는다. "소화기를 들었나"는 I14 `HeldKinds`로 본다.
- `Training`에서 볼륨 키 의도는 L5가 입력을 받을 때(`InputEnabled`)만 낸다. 일시정지 중에는 버린다. 중단 확인만 예외다.

**터치**

| 상태 | 터치 |
| --- | --- |
| 손에 든 화면 | 받는다 |
| `PutOn` ~ `Training`, `AbortConfirm`, `TrackingHold` | **모두 버린다.** UI Toolkit 패널에도 넘기지 않는다. 착용을 끄지도 않는다(12/08 원인: 케이스에 넣을 때 터치로 착용 해제, 렌즈 화면 터치 NullReference) |
| `End`, `AlignLost` | `mobile_runtime.end.touch_unlock_s`가 지난 뒤 화면 아무 곳 터치 = 손에 든 화면으로. 렌즈 화면을 끈다 |

**시선**: 화면 중앙 광선이다.
- 대화 선택지: 기존 `ChoiceGazeInput`. 선택지에 `mobile_input.gaze_dwell_s` 머물면 고른다. 볼륨 + 짧게로 바로 고를 수도 있다.
- NPC: 광선이 `runtime.pc.talk_range_m` 안의 NPC에 닿으면 `FocusedTargetId`에 그 NPC를 두고 화면에 "볼륨 + : 말 걸기"를 보인다.
- 분사 조준: 화면 중앙(`SprayAim` 폴백, I7·I13).

### 4.4 버튼 신호 → 의도 (I6 → I7)

`object_used`를 받으면 아래 순서로 처리하고 ack(`result`, `reason`, `t`)를 한 번 돌려보낸다. 엔진에 넣은 의도는 I14 `IntentHandled`를 받은 **뒤에** ack를 보낸다.

1. `press_id`가 이 run에서 이미 처리한 것이면 의도를 내지 않는다. ack는 처음과 같은 값으로 다시 보낸다.
2. `run_id`가 지금 run이 아니면 버린다(`ignored`, 이유 `other_run`).
3. L5 상태가 PreFire·Fire가 아니면 버린다(`ignored`, `not_training`. 브리핑 중도 여기). 일시정지 중(`AbortConfirm`, `TrackingHold`)이면 버린다(`ignored`, `paused`).
4. `target_id`가 이 맵에 없으면 버린다(`ignored`, 이유 `unknown_target`).
5. 아래 표로 의도를 만들어 `MobilePlatform.Raise`로 넘긴다. `Source`는 `button` → `Button`, `staff` → `Staff`. `PressId`, `ServerTime`을 채운다. `IntentHandled`가 `applied`면 `applied`, 아니면 `rejected` + L5의 이유(예 `no_towel`, `already_done`)로 ack.
   - 수건은 의도가 둘(`Grab`, `TowelToggle`)이고 `PressId`가 같다. 두 `IntentHandled`를 모두 받은 뒤 ack를 한 번 보낸다. 하나라도 반영되면 `applied`(`t`는 반영된 의도의 값), 둘 다 거절되면 `rejected` + 마지막 의도의 이유다(I6).
6. `press_id`를 처리한 목록에 넣는다. 목록은 run이 끝나면 비운다.

| 대상 (`floor_map` 기물 `kind` 또는 `e_`) | 낼 의도 | L4가 더 보는 것 |
| --- | --- | --- |
| `alarm` | `Use(o_)` | — |
| `elevator_button` | `Use(o_)` | — |
| `extinguisher` | `Grab(o_)` | — |
| `towel` | `Grab(o_)` 뒤 같은 프레임에 `TowelToggle` | — (버튼의 `TowelToggle`은 켜기만, L5) |
| `faucet` | `Use(o_, HoldSeconds = held_s)` | — (수건이 없으면 L5가 `rejected: no_towel`) |
| `phone`, `document`, `bag` | `Grab(o_)` | — |
| 문 `e_` (교관 대신 누르기만) | `HandleCheck(e_, HoldSeconds = null)` | 버튼은 없다. 학생의 확인은 L5가 위치로 판단한다(I8) |
| `window`, 그 밖 | 없음(`unknown_target`) | — |

- `HoldSeconds`에는 I6 `held_s`를 그대로 넣는다. 대신 누르기(`held_s: null`)는 null이다. 누르고 있기 검사는 L5가 한다. L4는 L5의 시간 설정을 읽지 않는다.
- "이미 했음" 판단도 L5가 한다(`rejected: already_done`). L4는 따로 막지 않는다.
- `applied`면 그 기물 표지를 `mobile_runtime.safety.press_flash_s` 동안 밝게 깜빡인다. 학생이 눌림이 먹혔는지 안다.
- **ack**: `{"type": "object_used_ack", "press_id", "result": "applied"|"ignored"|"rejected", "reason", "t"}`. `t`는 run 밖이면 null.
- 받은 시각과 처리 결과를 진단 로그 `button` 줄에 남긴다(5.4).

### 4.5 중단 길

모든 착용 상태와 `FieldCheck`에서 같다. 앱을 닫는 것 말고 메뉴로 나오는 길이 늘 있다(12/08 원인 ③).

| 시작 | 확인 | 그다음 |
| --- | --- | --- |
| 학생·선생님이 볼륨 − 길게 | `AbortConfirm`. 그동안 L5 일시정지 | 볼륨 − → 멈춤. 볼륨 + 짧게 → 계속 |
| 교관 화면 중단(WS `abort {by, reason}`) | 없음(선생님이 이미 정함) | 바로 멈춤. `GameFlow.Abort`를 부르지 않고 `Abort(By, Reason)` 의도로 넣는다 |
| 망 끊김이 `network.lost_abort_s`(`runtime.json`)를 넘김 | 없음 | L5가 ABORT(system, network)로 끝냄(I8). L4는 끝 화면만 |
| 추적 상실이 `tracking.lost_grace_s`를 넘김 | 없음 | L5가 멈춤(I13). L4는 끝 화면만 |

**멈춤**은 L4 상태에 따라 다르다.

| L4 상태 | 하는 일 | 끝 화면 다음 |
| --- | --- | --- |
| `Training` | L5에 `Abort(By, Reason)` 의도(I7). L5가 ABORT·RUN_END를 남기고 run을 끝낸다. L4는 events·finish를 보낸다 | `Result` |
| `PutOn` ~ `Briefing` (RUN_START 전) | run 예약 취소(I12 `POST /runs/{rid}/cancel`). L5 run은 시작하지 않는다 | `Student` (같은 번호 채움) |
| `FieldCheck` | 측정을 멈춘다. 보행 정확도는 진단 로그를 닫는다 | `Menu` |

- ABORT의 `data.by`·`data.reason`은 I8을 따른다: 볼륨 키 = `trainee`/`trainee_request`, 교관 = `staff`/`staff_request`, 망 = `system`/`network`. 추적 상실(`system`/`tracking_lost`)은 L5가 정한다.
- 끝 화면은 어떤 결과(대피, 구조, 실패, 시간 초과, 중단)든 같은 문구로 시작한다: "훈련이 끝났습니다. 제자리에 서세요." 실패와 중단은 둘째 줄에 "선생님이 케이스를 벗겨 줍니다"를 더한다.

### 4.6 추적 상실 (D7)

| 일 | L4 동작 |
| --- | --- |
| ARCore가 `SessionTracking`이 아니게 됨, 또는 앱이 잠시 멈춤 | `Tracking = false` → `Ready = false`. 정렬은 지우지 않는다. `TrackingHold`를 띄운다 |
| 끊긴 동안 | 화면 가운데 큰 글자 "멈추세요"(밝게, 어둡게 하기와 연기 위). 건물 가상 물체를 숨긴다. 진단 로그 `track` |
| `tracking.lost_grace_s` 안에 돌아옴 | 돌아온 카메라 위치가 끊기기 직전과 수평으로 `tracking.max_regain_jump_m` 넘게 다르면 정렬을 잃은 것으로 본다(`None`, Ready는 false로 남음). 아니면 `Ready = true`, 원래 상태로 |
| AR 세션이 초기화됨(원점이 바뀜) | 정렬을 잃은 것으로 본다(`None`) |
| `Training` 중 Ready가 false | L5가 `PauseReason.TrackingHold`로 멈춘다. `lost_grace_s` 넘게 false면 L5가 ABORT(`system`, `tracking_lost`)로 끝낸다(I13). L4는 `End`로 간다. 정렬은 `None`으로 한다. 다음 학생 전에 다시 정렬한다 |
| RUN_START 전 착용 상태에서 `lost_grace_s`를 넘김 | run 예약을 취소하고(`/cancel`, reason `tracking_lost`) `AlignLost`로 간다 |

- 지금 코드는 추적이 한 번만 끊겨도 정렬을 지운다(`TrackedBuildingSpace.LoseTracking`, `MobilePlatform.LoseTracking`). I13의 "짧게 끊겼다 돌아오면 이어 간다"와 맞지 않아서 바꾼다(6절).
- `Ready`가 false인 동안 L5는 SAMPLE을 남기지 않는다(I13). 그래서 L4는 그동안 `IPlayerRig.Head`를 마지막 값으로 둔다.

### 4.7 밤 연출과 안전 표시

밤은 화면 안에서만 만든다. 실제 조명은 밝게 둔다(FLOW 4절).

| 층 (그리는 순서) | 내용 | 밤에 |
| --- | --- | --- |
| 1. 카메라 영상 | 실제 공간 | 밝기 × `night.camera_brightness`. 단, `night.min_camera_brightness` 아래로 내리지 않는다(실제 장애물이 보여야 함) |
| 2. 가상 장면 | 불, 연기(서버에서 받은 값으로 그림, I15), NPC, 가상 기물 (L5) | L5가 정한 대로 |
| 3. 안전 층 | 버튼이 있는 기물의 표지, 모든 문·통로의 문틀 윤곽 | 어둡게 하지 않는다. 연기 위에 그린다 |
| 4. UI | 안내, 선택지, "멈추세요" | 어둡게 하지 않는다 |

- **버튼 기물 표지**: 실제 버튼 자리를 둘러싼 고리와 이름표(I4 `buttons[].label`). 가운데는 비워 실제 버튼을 가리지 않는다. 가상 기물 모델이 버튼 자리를 덮으면 그 모델을 `safety.button_clear_radius_m` 밖으로 옮겨 그린다(12/08 원인 ②: 가상 물건이 손과 실제 물체를 가림).
- **문틀 윤곽**: 맵의 모든 `edges`(문, 통로)를 `safety.door_outline_width_m` 굵기로.
- **AR 문짝** (12/28, D3): 실제 문은 열려 있으므로 엔진에서 닫힌 문은 가상 장면 층에 닫힌 문짝으로 그린다. 지나가거나 불에 터지면 열린 모습으로 바꾼다. 문틀 확인 중과 보행 정확도 측정 중에는 그리지 않는다(실제 문틀을 봐야 한다). 머리가 문짝에서 `ar_door.open_near_m` 안으로 들어오면 **반대쪽으로 밀려 열리는 모습만** 먼저 보인다. 불투명한 문짝에 시야가 막힌 채 걷지 않게 하려는 것이다. 이때 엔진의 문은 닫힌 그대로이고, 지나가야 DOOR_OPEN이 남는다. 지나가지 않고 물러나면(`ar_door.close_beyond_m`) 다시 닫힌다. 문 앞에서 기다려 나온 확인 결과(뜨겁다, 뜨겁지 않다)는 UI 층에 보인다. 문틀 윤곽은 문짝 위에 그대로 그린다.
- 색과 굵기는 `safety.*` 설정이다. 밤이 아닐 때도 같은 층을 그린다(밝기만 다르다).
- 밤 여부와 밝기는 시나리오 `lighting: {mode, camera_brightness}`(I3)가 정한다. 없으면 `night.*`를 쓴다.
- 화면 흔들림은 쓰지 않는다(`SetShake`는 아무것도 하지 않는다, 지금과 같음).

### 4.8 학생 번호

- 형식은 `학년-반-번호`(예 `2-3-15`)다. 기존 `participant_code`(16자)에 넣는다. 정규식은 I12의 것(계약 파일에 고정)을 폰도 보내기 전에 쓴다. 서버가 정규화한 `participant_code`를 응답으로 준다.
- 입력: 학년 `participant.max_grade`, 반 `participant.max_class`, 번호 `participant.max_number`(`mobile_runtime.json`, 서버도 같은 파일을 읽는다)까지 고르는 숫자 버튼. 자판은 쓰지 않는다.
- "다음 학생"은 앞 학생의 번호 + 1을 채운다. 선생님은 확인만 누른다.
- 학생 번호는 서버 session에만 있다. 폰은 RUN_START에 넣지 않는다(I8, D6). 결과 화면과 진단 로그 `session` 줄에는 남기지 않는다. 폰에 남는 학생 정보는 서버로 아직 못 보낸 run의 요청 본문뿐이고, 보내면 지운다.

### 4.9 맵 목록·내려받기·캐시

- 앱 시작 때 `GET /maps`를 부른다. 서버에 닿지 않으면 캐시 목록만 보이고 "서버 없음: 훈련은 서버가 있어야 시작합니다"를 함께 보인다(I4).
- 내려받기: `GET /maps/{fm}/versions/{v}` → 묶음 검사 → `files`마다 사진 받기 → 캐시에 원자적으로 쓴다(임시 폴더 → 이름 바꾸기). 하나라도 실패하면 그 버전을 캐시에 넣지 않는다.
- **묶음 검사**(폰, 받을 때와 읽을 때):
  - `schema_version`이 아는 값, `floor_map.floor_map_id`·`version`이 요청과 같음
  - `anchors`에 `A`·`B`가 있음
  - Core `FloorMapConverter`로 만든 구역 그래프가 묶음의 `zone_graph`와 같음. 다르면 그 맵으로 훈련하지 않는다("맵 변환 불일치", 진단 로그에 차이)
  - `buttons[].target_id`가 맵에 있음. 없는 것은 버리고 알린다
- `checkable_edges`(I14 `RunContext`, I8 RUN_START): 맵의 모든 문(`type: door`)이다. L4가 만든다
- v1 묶음의 시나리오는 1개다. 그것을 쓴다. 지금의 템플릿 변환(`FloorMapScenario`)은 폰에서 쓰지 않는다. 시나리오가 실제 ID를 가리키기 때문이다(I3).
- 저장한 버전은 바뀌지 않으므로(I3) 캐시는 버전마다 그대로 쓴다. 서버에 더 새 버전이 있으면 목록에 "새 버전 v○"을 보인다. 자동으로 바꾸지 않는다.
- 버튼 짝은 버전에 들지 않아 버전이 그대로여도 바뀐다(I4). 캐시에 있는 버전을 고르면 서버에 묶음을 다시 물어 `buttons`만 새로 쓴다. 같은 버전인데 맵 내용이 다르면(서버 DB를 새로 만든 경우) 사진까지 다시 받는다. 서버에 닿지 않으면 저장된 것을 그대로 쓴다.
- 서버 주소·기기 이름·토큰은 메뉴의 "서버 설정"에서 넣고 `server.json`(5.1)에 둔다. 노트북 주소는 망마다 바뀌어 APK에 넣지 않는다.
- 맵 하나에 최근 `maps.keep_versions`개 버전만 남긴다. 보내지 않은 run이 가리키는 버전은 지우지 않는다.

### 4.10 현장 확인 (기존 층 등록 화면을 줄임)

맵을 만들지 않는다. 받은 맵이 현장과 맞는지만 본다.

| 도구 | 하는 일 | 지금 코드 |
| --- | --- | --- |
| 맵 겹쳐 보기 | 정렬 뒤 모든 문틀 윤곽, 손잡이, 기물·버튼 표지를 보인다 | `BuildDoorOutlines` |
| 문틀 오차 검사 | 폰을 손에 들고 한다. 가장 가까운 문이 먼저 골라진다. 실제 다섯 점(문틀 바닥 둘, 위 둘, 손잡이)에 + 를 맞추고 화면을 누르면 cm 오차가 보인다. 문이 열려 있어 잴 수 없는 점(손잡이)은 건너뛴다. 재는 동안에는 초록 윤곽을 끈다(눈이 윤곽을 따라가지 않게). A·B에서 `alignment.min_anchor_to_door_m` 안의 문은 전체 평균에서 뺀다 | `App/DoorErrorCheck.cs` |
| 보행 정확도 (M2) | 착용하고 걸으며 볼륨 + 짧게로 기록. 집계는 `scripts/walk_accuracy_summary.py` | `MobilePlatform.Diag.cs` |
| 케이스 렌즈 조정 | 케이스마다 한 번: 배율, 기본 렌즈 간격, 위치, 왜곡. `persistentDataPath/mobile_lens.json`에 저장 | `LensCalibration` |

- 결과는 `persistentDataPath/field_checks/`와 진단 로그에 남긴다. 맵(`checks[]`)에 쓰지 않는다. 문틀 오차 파일은 정렬 한 번에 하나다(오차는 그 정렬의 것이라). 점마다 바로 저장한다. 저장한 맵 버전은 바뀌지 않기 때문이다. 서버에 올릴지는 미결정(10절).
- 버리는 편집 기능: 새 지도, 구역·출입구·물건·NPC·불·출발점 찍기, 출입구 앞뒤 구역 고르기, A·B 사진·메모 찍기, 임시 저장, 저장(검사 후 교체), 백업 버전.

### 4.11 이벤트 전송·재전송 (I8, I9)

| 일 | 동작 |
| --- | --- |
| run 예약 | 서버가 꼭 있어야 한다. 실패하면 훈련을 시작하지 않는다. 지금의 "로컬 run으로 계속"(`_localRuns`)은 폰에서 쓰지 않는다 |
| 훈련 중 | L5 이벤트는 먼저 로컬 run 파일(`runs/{run_id}.jsonl`)에 쓴다(있음). `network.upload_interval_s`마다 묶어 보낸다(있음) |
| 보낸 위치 | 항목은 RUN_START 바로 전에 만든다. 서버가 준 `last_seq`를 `runs/pending.json`에 적는다. 다음은 `last_seq + 1`부터 보낸다. 서버는 `(run_id, seq)` 중복을 버린다(있음) |
| 실패 (5xx, 망) | `network.retry_delays_s` 뒤 다시. 다 실패하면 오프라인으로 두고 `network.offline_probe_s`마다 `/health`(있음). 큐는 버리지 않는다 |
| 닫힌 run | 서버가 `closed`로 닫은 run에도 events·finish를 보낸다. 서버가 받아 저장한다(I12) |
| 4xx | 그 묶음을 버리지 않는다(지금은 버림). 진단 로그에 남기고 그 run 전송을 멈춘다. 결과 화면에 "서버 거절: 선생님 확인"을 보인다 |
| run 끝 | 이벤트를 다 보낸 뒤 `finish`(I9). 그다음 `report`(LLM 문장, `network.report_timeout_s`). 문장이 늦으면 결과 화면은 점수와 문장 틀로 먼저 보인다(있음) |
| 앱을 다시 켬 | `runs/pending.json`에 남은 run을 이어 보낸다(이벤트는 `runs/{run_id}.jsonl`에서 읽는다). 시작 장면에서도 보낸다. 서버가 거절했던 run도 다시 시도한다. 다 보내면 그 항목을 지운다. 끝나기 전에 앱이 꺼진 run은 이벤트만 보낸다(결과 없음). 닫는 것은 서버가 한다(`runs.stale_s`) |
| run 취소 | RUN_START 전 중단은 `POST /runs/{rid}/cancel`. 답을 받을 때까지 다시 보낸다(앱을 끄면 서버가 `runs.stale_s`로 닫는다) |
| WS 끊김 | **멈추지 않는다.** 훈련은 계속하고 이벤트는 쌓았다가 다시 보낸다. 지금의 ping 감시 일시정지(`ServerDisconnected`)는 폰에서 쓰지 않는다. L4는 I14 `NetworkConnected`를 false로 넣고, 돌아오면 true로 넣는다. 화면 구석에 "서버 연결 끊김"만 보인다. `network.lost_abort_s`(`runtime.json`)를 넘기면 L5가 ABORT(system, network) |
| 상태 보고 | WS `status`를 `network.ws_status_interval_s`마다(있음). 선택 칸 `phase`(I12 값)를 더한다 |
| 연기 값 (I15) | `ISmokeSource.Send`는 바로 보낸다. 쌓지 않는다. 끊긴 동안의 `fire_input`은 버리고, 다시 붙으면 마지막 것 하나만 보낸다. 받은 값은 메인 스레드에서 `Received`로 알린다. 새 값이 없으면 마지막 값을 그대로 준다 |

## 5. 데이터 형식과 설정 키

### 5.1 폰 저장소 (`Application.persistentDataPath` 아래)

| 경로 | 내용 | 상태 |
| --- | --- | --- |
| `maps/index.json` | `{schema_version, last: {floor_map_id, version, scenario_id}, entries: [{floor_map_id, version, name, cached_at}]}` | 새로 |
| `maps/{floor_map_id}/v{version}/bundle.json` | I4 응답 그대로 | 새로 |
| `maps/{floor_map_id}/v{version}/files/{name}` | A·B 안내 사진 | 새로 |
| `server.json` | `{server_url, device_id, device_token}`. 있으면 `app_config.json`보다 먼저 쓴다. 값이 틀리면 다른 서버로 넘어가지 않고 알린다 | 새로 |
| `runs/{run_id}.jsonl` | L5 이벤트 로그 (`log_event.schema.json`) | 있음 |
| `runs/pending.json` | `[{run_id, session_id, floor_map_id, floor_map_version, last_seq, finish: {...} 또는 null, report_requested}]`. 맵 버전은 캐시에서 지우지 않으려고 적는다(4.9). 학생 번호는 적지 않는다 | 있음 |
| `diag/{session}.jsonl` | 진단 로그 (`diag_event.schema.json`) | 있음, 종류 바꿈 |
| `field_checks/{floor_map_id}_v{version}_{time}.json` | 문틀 오차 검사 결과 | 새로 |
| `mobile_lens.json` | 케이스 렌즈 조정 결과(설정 파일보다 먼저 읽음) | 있음 |
| `floormap/` | 예전 폰 등록 지도 | 읽지 않음. 지우지도 않는다(사람이 `adb pull`로 백업) |

### 5.2 I6 ack

```
{ "type": "object_used_ack", "press_id": "p_...", "result": "applied", "t": 12.3 }
{ "type": "object_used_ack", "press_id": "p_...", "result": "ignored", "reason": "not_training", "t": null }
{ "type": "object_used_ack", "press_id": "p_...", "result": "rejected", "reason": "no_towel", "t": 40.1 }
```

- `ignored`의 `reason`: `not_training`, `paused`, `other_run`, `unknown_target` (L4가 정함).
- `rejected`의 `reason`: I14 `IntentHandled`의 이유 (L5가 정함).

### 5.3 의도 출처 (I7)

| 입력 | `Intent.Source` |
| --- | --- |
| 볼륨 키, 시선 | `Local` (학생 중단은 `Abort(By=Trainee, Reason=TraineeRequest)`) |
| `object_used`, `source: button` | `Button` |
| `object_used`, `source: staff` | `Staff` (`HoldSeconds = null`) |
| WS `abort` | `Abort(By=Staff 또는 System, Reason=WS reason)` |

### 5.4 진단 로그 종류 (L4 안의 형식, `contracts/schemas/diag_event.schema.json`)

| 종류 | 상태 | 내용 |
| --- | --- | --- |
| `session`, `track`, `align`, `confirm`, `reject`, `wear`, `flow`, `sample`, `jump`, `mark` | 있음 | 그대로. `session`에 학생 번호를 넣지 않는다 |
| `hand`, `hand_action` | 버림 | 손 인식 제거 |
| `button` | 새로 | `press_id`, `target_id`, `source`, `held_s`, `server_time`, 받은 시각, ack 결과(`applied`/`ignored`/`rejected` + `reason`), 낸 의도, `IntentHandled`까지 걸린 시간 |
| `ack` | 새로 | `press_id`, `result`, `reason`, `t`, 보낸 시각, 보내기 실패 여부 |
| `lens_fit` | 새로 | 시작 값, 끝 값(mm), 걸린 시간 |
| `abort` | 새로 | 시작(키·교관·망·추적), 확인 결과(멈춤·계속), L4 상태 |
| `net` | 있음 | WS가 붙거나 끊길 때 `ws`, `server`(연결 상태), `error`(마지막 오류) |
| `phase` | 있음 | L4 상태 바뀜 (`from`, `to`) |

### 5.5 설정 키

**있는 키 (쓰는 것)**

| 키 | 쓰는 곳 |
| --- | --- |
| `mobile_input.abort_hold_s` | 볼륨 − 길게 (중단 확인) |
| `mobile_input.gaze_dwell_s`, `mobile_input.choice_ui.*` | 시선 선택지 |
| `mobile_input.capture_volume_keys` | 볼륨 키가 시스템 음량을 바꾸지 않게 |
| `mobile_runtime.wearable.enabled`, `.confirm_press_max_s` | 착용, 짧게 누름 |
| `mobile_runtime.wearable.text_replace` | 착용 문구. 손 문구를 버튼·볼륨 문구로 바꾼다 |
| `mobile_runtime.rig.standing_average_s`, `.default_standing_m` | 선 키 |
| `mobile_runtime.alignment.min_baseline_m`, `.height_tolerance_m`, `.require_door_confirm` | 정렬 |
| `mobile_runtime.diag.enabled`, `.sample_interval_s`, `.walk_min_step_m` | 진단 로그 |
| `mobile_runtime.camera.near_clip_m`, `.far_clip_m` | AR 카메라 |
| `mobile_runtime.handheld.gui_reference_height`, `.outline_width_m`, `.handle_marker_m` | 손에 든 화면, 현장 확인 |
| `mobile_lens.*` | 렌즈 합성. `lens_separation_mm`은 케이스 기본값, 학생별 값은 `lens_fit`으로 run마다 |
| `mobile_lens.screen_dpi` | 0이면 안드로이드 `DisplayMetrics.xdpi`를 읽는다(지금은 `Screen.dpi`). 12/08 원인 ①: S26의 `Screen.dpi`(450)는 실제 xdpi(375.8)와 달라 렌즈 간격이 약 20% 넓게 그려졌을 수 있다 |
| `runtime.network.*` | 전송·재전송·WS (4.11) |
| `runtime.pc.talk_range_m` | NPC 말 걸기 거리 |
| `app_config.server_url`, `.device_id`, `.device_token` | 서버 연결 |

**새 키 (`runtime.json`, L5와 함께 읽음)**: `tracking.lost_grace_s`(추적 상실 기다림), `network.lost_abort_s`(서버 연결 상실 후 중단, `runs.stale_s`보다 작게).

**새 키 (`mobile_runtime.json`)**

| 키 | 뜻 |
| --- | --- |
| `tracking.max_regain_jump_m` | 돌아온 뒤 이보다 크게 뛰면 정렬을 잃은 것으로 봄 |
| `lens_fit.step_mm` | 학생별 렌즈 간격 한 번 누름의 변화 |
| `lens_fit.min_mm`, `lens_fit.max_mm` | 학생별 렌즈 간격 범위 |
| `lens_fit.done_hold_s` | "하나로 보임" 볼륨 + 길게 시간 |
| `participant.max_grade`, `.max_class`, `.max_number` | 학생 번호 범위 (3 / 20 / 60). 서버도 이 파일에서 읽는다(I12) |
| `end.touch_unlock_s` | 끝·정렬 잃음 화면에서 터치를 받기 시작하는 시간 |
| `smoke.ready_timeout_s` | 예약 뒤 연기 계산기의 `smoke_ready`를 기다리는 시간 (20) |
| `device.min_battery_pct` | 이보다 낮으면 훈련 시작을 막음 (20). 배터리를 읽을 수 없으면 막지 않음 |
| `night.enabled`, `night.camera_brightness`, `night.min_camera_brightness` | 밤 연출 기본값과 카메라 영상 밝기 하한 |
| `safety.door_outline_width_m`, `safety.door_outline_color` | 문틀 윤곽 |
| `safety.button_marker_radius_m`, `safety.button_marker_color`, `safety.button_clear_radius_m` | 버튼 기물 표지, 가상 모델이 비켜 그릴 거리 |
| `safety.press_flash_s` | 버튼 의도를 낸 뒤 표지를 깜빡이는 시간 |
| `ar_door.open_near_m`, `.close_beyond_m`, `.width_margin_m` | AR 문짝을 밀어 여는 거리 (0.4, 0.6, 0.15). `doors.wait.radius_m`보다 충분히 작아야 닫힌 문 앞에서 기다릴 자리가 남는다 |
| `maps.keep_versions` | 맵마다 캐시에 남길 버전 수 (3) |
| `device.min_battery_pct` | 이보다 낮으면 훈련 시작을 막음 |
| `menu.show_demo` | 데모 건물(시험용) 버튼 보이기. 기본 false |

**버리는 키**

| 키 | 이유 |
| --- | --- |
| `mobile_runtime.participant_code` | 학생 번호는 화면에서 입력 |
| `mobile_runtime.door_crossing.*` | `runtime.json`의 `doors.crossing.*`로 옮김(L5) |
| `mobile_runtime.handheld.touch_controls`, `.text_replace` | 손에 든 채 훈련하는 모드 제거 |
| `mobile_runtime.diag.hand_sample_interval_s` | 손 제거 |
| `mobile_input.handle_check_radius_m`, `.handle_hold_s`, `.observation_max_gap_s`, `.hand_max_age_s`, `.hand_ui_distance_m`, `.hand_interaction.*` | 손 제거. 문 확인은 L5가 위치로 판단 |
| `hand_probe.json` 전체 | 손 실험 앱 제거 |
| `mobile_instructor.json`, `mobile_probe.json`의 등록 전용 값 | 폰에서 맵을 만들지 않음. 현장 확인에 쓰는 값만 남긴다 |
| `app_config.building_id`, `.scenario_id` (폰) | 맵 목록에서 고름. PC는 그대로 쓴다 |

## 6. 지금 코드에서 쓰는 것·바꿀 것·버릴 것

경로는 `unity/Assets/FireDrill/` 아래다. "버림"은 파일을 지운다. 시험도 함께 고치거나 지운다.

| 파일·클래스 | 판정 | 내용 |
| --- | --- | --- |
| `Platform/Mobile/Runtime/MobilePlatform.cs` | 바꿈 | A·B 정렬을 `Space/AbAlignment.cs`로 뗌. 손에 든 채 훈련(터치 줍기·쓰기, 수건·내려놓기·가방 버튼, 터치 분사, 터치 멈춤 버튼) 제거. `DoorCrossingDetector`와 `ToggleDoor`, `IDoorStateConsumer` 제거(L5로). `LoseTracking`은 정렬을 지우지 않게(4.6). `SprayHeld` = 볼륨 + 누름 |
| `Platform/Mobile/Runtime/MobilePlatform.Wearable.cs` | 바꿈 | `UpdateCaseTouch`가 착용을 끄지 않고 터치를 버림. `LensFit` 단계, `AbortConfirm`, `End`·`AlignLost` 화면 추가. `WearReject`의 "교관 화면으로" 제거(중단 길 하나만). 문구를 버튼·볼륨으로 |
| `Platform/Mobile/Runtime/MobilePlatform.Hands.cs` | 버림 | 손 조준. `IAimSource`는 계약에서 지운다(I13). `SprayAim`은 화면 중앙만 |
| `Platform/Mobile/Runtime/MobilePlatform.Diag.cs` | 바꿈 | 손 표본 제거, 5.4의 새 종류. 보행 정확도는 중단 길로 메뉴에 나옴 |
| `Platform/Mobile/Runtime/RootAlignment.cs`, `AssemblyInfo.cs` | 씀 | |
| `Platform/Mobile/Input/VolumeKeys.cs`, `LongPressDetector.cs` | 씀 | |
| `Platform/Mobile/Input/VolumeAbort.cs` | 바꿈 | 볼륨 − 만. `GameFlow.Abort`를 바로 부르지 않고 `AbortConfirm`을 연다. `Suspended`(렌즈 조정 중 중단 막기) 제거 |
| `Platform/Mobile/Input/ChoiceGazeInput.cs` | 바꿈 | 손 포인터(`Hand`) 제거. 볼륨 + 짧게로 바로 고르기 추가 |
| `Platform/Mobile/Input/IHandPointer.cs` | 버림 | |
| `Platform/Mobile/Input/MobileConfigFiles.cs` | 바꿈 | 5.5의 새 키와 버린 키 |
| `Platform/Mobile/Display/LensCompositor.cs` | 바꿈 | xdpi 읽기, run마다 렌즈 간격 덮어쓰기, 밤 밝기, 안전 층. 착용 중 UI 터치 변환(`ScreenToPanel`) 경로를 쓰지 않음(12/08 원인 ④) |
| `Platform/Mobile/Display/LensMath.cs` | 씀 | |
| `Platform/Mobile/Display/LensCalibration.cs` | 바꿈 | 현장 확인 안으로. 키 배치를 4.3 표대로(볼륨 − 길게 = 중단 길) |
| `Platform/Mobile/Display/WearableTestScene.cs`, `Display/Editor/BuildWearableTest.cs` | 씀(개발용) | 렌즈 시험 장면. 남길지는 10절 |
| `Platform/Mobile/Hands/` 전체 (`HandDetector`, `HandProbe`, `MobileHands`, `hand_landmarker.task.bytes`, `Editor/BuildHandProbe`, `Editor/HandModelAssets`) | 버림 | |
| `Assets/Plugins/Android/HandBridge.java` | 버림 | |
| `Assets/Plugins/Android/mainTemplate.gradle` | 바꿈 | `com.google.mediapipe:tasks-vision` 빼기 |
| `Assets/Plugins/Android/VolumeKeys.java` | 씀 | |
| `Platform/Mobile/Instructor/MobileLauncher.cs` | 바꿈 | 손에 든 화면(`App/HandheldScreens.cs`)으로. 장면을 다시 읽지 않는다 |
| `Platform/Mobile/Instructor/FloorMapEditor.cs` | 바꿈(크게 줄임) | `FieldCheck.cs`로. 4.10에서 버리는 편집 기능 제거 |
| `Platform/Mobile/Instructor/FloorMapStore.cs` | 버림 | `Maps/MapCache.cs`가 대신 |
| `Platform/Mobile/Instructor/InstructorSettings.cs` | 바꿈 | 현장 확인 값만 |
| `Platform/Mobile/Instructor/ScreenDraw.cs` | 씀 | |
| `Platform/Mobile/Instructor/Editor/BuildFloorInstructor.cs` | 버림 | 교관 전용 빌드 |
| `Platform/Mobile/FloorProbe.cs`, `Platform/Mobile/Editor/BuildFloorProbe.cs` | 버림 | 정렬 실험 앱. 본 앱이 대신한다 |
| `Platform/Mobile/Editor/BuildMobile.cs` | 바꿈 | 손 에셋 빼기. 장면 구성(앱 셸 + 훈련 한 장면) |
| `Runtime/Platform/TrackedBuildingSpace.cs` | 바꿈 | `Aligned`와 `Tracking`을 나눔. `Ready = Aligned && Tracking`. `LoseTracking()`은 `Tracking`만 끔. `InvalidateAlignment()` 추가 |
| `Runtime/Contracts/PlatformContracts.cs` | 바꿈 | `Intent`의 `HoldSeconds?`, `Source`, `PressId`, `ServerTime`, `By`, `Reason`(I7). `IAimSource` 삭제(I13). `ITrainingLifecycle`·`RunContext`(I14, L5 구현) |
| `Runtime/Net/ServerClient.cs` | 바꿈 | `object_used` 받기와 ack(`result`), WS `abort`를 의도로, ping 감시 일시정지를 폰에서 끔, sessions v2(`schema_version: 2`)에 `floor_map_id`·`floor_map_version`, run 예약·취소(`/cancel`), `map_busy`(+`busy`), `last_seq`로 재전송, 4xx를 버리지 않음, `pending.json`, `status.phase`, 맵 목록·내려받기. PC 동작은 그대로 둔다(PC 회귀) |
| `Runtime/Bootstrap.cs` | 바꿈(L5와 함께) | I14 `ITrainingLifecycle` 구현(L5). 서버 중단은 L4가 의도로 넣음 |
| `Runtime/World/FloorMapSource.cs` (`RegisteredFloorMapSource`) | 폰에서 안 씀 | 폰은 `Maps/BundleFloorMapSource.cs`. PC·시험이 쓰면 남긴다 |
| `Core/FloorMap/FloorMapContracts.cs` (`FloorAnchors`) | 바꿈 | `A`·`B` 속성에 `[JsonProperty("A")]`, `[JsonProperty("B")]`. 지금은 `FireDrillJson`의 snake_case 규칙이 `"a"`·`"b"`로 쓴다(12/08 계약 어긋남의 원인). 읽기는 Newtonsoft가 대소문자를 가리지 않아 예전 파일도 읽힌다. 시험: 직렬화 결과가 `floor_map.schema.json`을 통과 |
| `Core/FloorMap/FloorMapScenario.cs` | 폰에서 안 씀 | 시나리오는 묶음에서 옴 |
| `Core/Hands/HandInteraction.cs`, `Core/Hands/HandHold.cs` | 버림 | 손 전용. L5와 함께 지운다 |
| `Tests/EditMode/HandInteractionTests.cs`, `HandHoldTests.cs` | 버림 | |
| `Tests/PlayMode/Mobile/MobilePlatformTests.cs`, `Tests/MobilePlayMode/WearableDisplayTests.cs` | 바꿈 | 손 포인터·터치 훈련 시험 제거, 8절 시험 추가 |
| `Config/mobile_runtime.json`, `mobile_input.json`, `mobile_lens.json` | 바꿈 | 5.5 |
| `Config/hand_probe.json` | 버림 | |
| `Config/mobile_instructor.json`, `mobile_probe.json` | 바꿈(줄임) | 현장 확인 값만 |
| `contracts/schemas/diag_event.schema.json`, `mobile_input.schema.json` | 바꿈 | 5.4, 5.5 (L4 안의 형식) |
| `scripts/walk_accuracy_summary.py` | 씀 | |

## 7. 오류 처리와 안전

### 7.1 오류

| 일 | 폰 동작 | 화면 |
| --- | --- | --- |
| 서버 없음 (맵 목록) | 캐시 목록만 | "서버 없음: 훈련은 서버가 있어야 시작합니다" |
| 내려받기 실패 | 그 버전을 캐시에 넣지 않음. 앞 버전은 그대로 | 이유 + "다시" |
| 묶음 검사 실패, 구역 그래프 불일치 | 그 맵으로 훈련 막음 | 무엇이 틀렸는지 한국어로 |
| `POST /sessions` 실패, 학생 번호 형식 거절(422) | `Student`에 머묾 | 서버 메시지 |
| `POST /runs` 409 `map_busy` | `Student`에 머묾 | "이 층에서 다른 훈련이 진행 중입니다" + `busy`의 기기·시작 시각. 교관은 웹에서 강제로 닫을 수 있다(I11) |
| 볼륨 키 플러그인 없음(`VolumeKeys.Available = false`) | 훈련 시작 막음. 중단 길이 없기 때문이다 | "볼륨 키를 읽을 수 없습니다" |
| 배터리 `device.min_battery_pct` 미만 | 훈련 시작 막음 | 배터리 표시 |
| 발열 경고(안드로이드 열 상태) | 메뉴에 경고만 | 진단 로그 `session`에 기록 |
| 앱이 잠시 멈춤(홈 제스처, 전화) | 추적 상실과 같다(4.6) | "멈추세요" |
| 훈련 중 WS 끊김 | 계속 진행, 쌓아 두고 재전송(4.11) | "서버 연결 끊김" (구석) |
| 착용 전 연기 계산기 없음·준비 실패 (`no_calculator`, `busy`, `map_failed`, 시간 초과) | run을 취소하고 `Student`로 | "서버 PC에서 연기 계산기를 켜 주세요" 등 이유별 안내 |
| 훈련 중 연기 값이 끊김 | 마지막 값으로 계속. 오래가면 L5가 중단(I15) | "연기 연결 끊김" (구석) |
| `object_used` 이상(모르는 대상, 다른 run) | 의도 없음, ack `ignored` | 없음 (진단 로그) |
| 이벤트 4xx | 그 run 전송 멈춤, 로컬 파일 유지 | 결과 화면 "서버 거절" |
| 예외 | 착용 중 예외가 나도 볼륨 키 처리와 중단 길은 따로 돈다(`VolumeKeyHub`가 다른 구성 요소에 기대지 않음) | |

### 7.2 안전 규칙

1. 중단 길은 늘 둘 이상 있다: 볼륨 − 길게(폰), 교관 화면 중단(L6). 앱이 멎으면 선생님이 말로 멈추고 케이스를 벗긴다(SPEC_MOBILE 5.3).
2. 중단은 한 키(볼륨 −)로만 한다. 두 볼륨 키를 함께 오래 누르면 안드로이드가 접근성 단축키로 가져갈 수 있다. `abort_hold_s`는 그 시간(약 3초)보다 짧게 둔다.
3. 중단 확인 중에는 훈련을 멈춘다. 확인을 기다리는 동안 불·연기·시간이 가지 않는다.
4. 추적이 끊기면 바로 "멈추세요"를 띄우고 가상 물체를 숨긴다. 어긋난 맵을 보며 걷지 않게 한다.
5. 밤에도 카메라 영상은 `night.min_camera_brightness` 아래로 어둡게 하지 않는다. 버튼 표지와 문틀은 늘 밝다(4.7).
6. 가상 모델이 실제 버튼을 덮지 않는다(4.7).
7. 착용 중 화면이 눌려도 아무 일도 일어나지 않는다. 화면 흔들림, 급한 밝기 변화를 쓰지 않는다.
8. 선생님이 늘 옆에 있다. 계단·문턱은 훈련 경로에서 뺀다(SPEC_MOBILE 5.2).
9. 안드로이드 탐색 막대는 몰입 모드(immersive sticky)로 숨긴다. 가장자리를 밀어 앱이 멈춰도 7.1의 "앱이 잠시 멈춤"으로 처리된다.

## 8. 따로 시험하는 방법

L2, L5가 없어도 시험할 수 있게 한다.

### 8.1 엔진 없는 시험 (EditMode)

| 대상 | 시험 |
| --- | --- |
| `ObjectUsedAdapter` | 4.4 표의 모든 대상 → 의도. 같은 `press_id` 두 번 → 의도 한 번, ack 두 번 같은 값. 다른 run, 모르는 대상, 훈련 아님, 일시정지 → `ignored` + 이유. 가짜 `IntentHandled` rejected → ack `rejected` + 이유. `HoldSeconds = held_s`(staff는 null) |
| `PhoneKeyMap` | 4.3 표: 상태 × (짧게, 길게, 사이 길이) → 동작. 소화기 들었을 때 볼륨 + 는 분사만 |
| `PhoneFlow` | 4.2의 모든 전이. 어느 착용 상태에서든 중단 → 맞는 끝 화면. RUN_START 전 중단 → 예약 취소 |
| `MapCache` | 임시 폴더에 쓰기·읽기, 쓰는 중 실패 → 남지 않음, `keep_versions`, 보내지 않은 run의 버전 보존 |
| 묶음 검사 | `contracts/examples/floor_map.*.json`으로 만든 묶음 통과, `zone_graph` 한 칸 바꾸면 불일치 |
| 학생 번호 | 형식 검사, "다음 번호" |
| anchors | `FloorMap` 직렬화가 `A`·`B`를 쓰고 스키마를 통과. 예전 `a`·`b` 파일도 읽힘 |
| `TrackedBuildingSpace` | 짧은 상실 → 정렬 유지, `InvalidateAlignment` → Ready false 유지 |

### 8.2 가짜 서버와 에디터 (PlayMode)

- **가짜 L2**: `tools/fake_l2/`(새로, Python FastAPI, 계약 스키마로 검사). `contracts/examples`의 맵으로 I4를 내준다. I12 session·run(맵마다 run 하나, `map_busy`), I8 events(`last_seq`), I9 finish, WS `status`·`abort`. 시험용 HTTP `POST /_test/press {target_id, source}`가 I6 `object_used`를 보내고 ack를 기록한다. `POST /_test/drop_ws`는 WS를 끊는다. L2가 생기면 같은 시험을 실제 서버로 돌린다.
- **에디터 장면**: 기존 시험 이음매를 쓴다. `FakeVolumeKeys`(볼륨 키), `TrackingProbe`·`PoseProbe`(추적·카메라 자세), 터치는 Input System 가짜 터치스크린.
- **PlayMode 시나리오**:
  1. 맵 목록 → 내려받기 → 정렬(가짜 A·B) → 학생 → 예약 → 착용 단계(볼륨 키) → 브리핑 → 훈련 → 버튼 `press`로 소화기 듦 → 볼륨 + 누름 동안 `SprayHeld` → 대피 → 결과 → 다음 학생(장면을 다시 읽지 않음, 정렬 유지)
  2. 착용 중 터치 20번 → 상태 그대로, 예외 0
  3. 각 착용 상태에서 볼륨 − 길게 → 확인 → 멈춤 → 끝 화면 → 맞는 다음 화면. 교관 `abort` → 확인 없이 끝 화면
  4. 같은 `press_id` 두 번, 브리핑 중 press(`ignored: not_training`), 일시정지 중 press(`paused`), 수건 없이 수도(`rejected: no_towel`), 수건 버튼(의도 둘, ack 한 번 `applied`), 수건 버튼 두 번째 누름(`rejected: already_done`) → ack 내용
  5. 추적 끊김 `lost_grace_s`보다 짧게 → 이어 감. 길게 → ABORT `tracking_lost`, 정렬 `None`
  6. WS 끊김 → 훈련 계속(일시정지 없음) → `lost_abort_s` → ABORT `network`. 서버 끊긴 동안 쌓인 이벤트가 다시 연결 뒤 빠짐없이 감
  7. 앱 종료 뒤 다시 켬 → `pending.json`의 run을 이어 보냄
  8. `map_busy`, 422 학생 번호, 볼륨 키 없음 → 시작 막힘
- PC 회귀: 기존 EditMode·PlayMode 전부 통과, 표준 로그 기대값 그대로.

### 8.3 기기 실기 (S26 + 케이스)

`docs/mobile/notes/field-check.md`를 이 흐름으로 고쳐 쓴다(그 문서 수정은 구현 때). 순서와 멈출 조건:

| # | 실기 | 통과 | 안 되면 |
| --- | --- | --- | --- |
| 1 | 맵 받기, 서버 끄고 캐시로 정렬 | 서버 없이 정렬까지, 훈련 시작은 막힘 | 멈춤 |
| 2 | 케이스에 넣기 10번 (화면이 눌리게) | 착용 해제 0번, 예외 0 | 멈춤 (12/08 원인 재확인) |
| 3 | 렌즈 간격, 3명 | 3명 모두 "하나로 보임", 값(mm) 기록 | xdpi 값, 케이스 기본 간격 다시 |
| 4 | 문틀 확인 | 윤곽이 실제 문틀에 겹침(눈으로), 어긋남이면 정렬 잃음으로 감 | |
| 5 | 중단 길: 착용 각 단계, 훈련, 보행 정확도, 케이스 렌즈 조정 | 모든 곳에서 메뉴까지 옴. 볼륨 − 길게 → 확인 화면이 `abort_hold_s` + 1초 안 | 멈춤 |
| 6 | 버튼 지연 | 버튼 → 폰 반영이 `buttons.max_latency_ms` 이하 (서버가 press 받은 시각 ↔ ack 받은 시각으로 잰다. 시계를 맞출 필요 없음) | L2·L3와 원인 나눔 |
| 7 | 연타, 같은 press 다시 보내기 | 의도 한 번 | |
| 8 | 추적 상실(흰 벽 앞, 카메라 가리기) | 짧게 → 이어 감. 길게 → 중단, 다음 학생 전 다시 정렬 | |
| 9 | 밤 연출 | 어두운 화면에서 버튼 표지·문틀이 보이고, 실제 바닥·장애물이 보인다 (착용자 확인) | 밝기 하한 올림 |
| 10 | 학생 두 명 연달아 | 다시 정렬 없이 두 번째 학생이 끝까지. 두 run이 서버에 있음 | |
| 11 | 공유기 껐다 켜기 (훈련 중) | 멈추지 않고 계속, 돌아오면 쌓인 이벤트가 감. `lost_abort_s`를 넘기면 중단. 이벤트 빠짐 없음 | |
| 12 | 성능 | 훈련 내내 평균 29.5fps 이상(SPEC_MOBILE 11장) | 안전 층·어둡게 하기 비용 확인 |

## 9. 검수 기준

| 기능 | 통과 조건 | 측정 |
| --- | --- | --- |
| 맵 받기·캐시 | 목록·내려받기·캐시. 서버 없이 캐시로 정렬. 불일치 묶음은 막힘 | EditMode, PlayMode, 실기 1 |
| anchors | 폰이 쓰는 모든 지도 JSON의 키가 `A`·`B`, 스키마 통과 | EditMode |
| 착용 중 터치 | 케이스 넣기 10번에 착용 해제 0, 렌즈 화면 터치 예외 0 | PlayMode 2, 실기 2 |
| 렌즈 간격 | 학생마다 조정, 3명 모두 하나로 보임 | 실기 3 |
| 중단 길 | 모든 착용 상태·현장 확인에서 메뉴로 나옴. 교관 중단은 확인 없이 1초 안에 끝 화면 | PlayMode 3, 실기 5 |
| 버튼 → 의도 | 4.4 표 전부, 중복 0, ack 100% (WS 연결 중, `IntentHandled` 뒤) | EditMode, PlayMode 4, 실기 6·7 |
| 버튼 지연 | `buttons.max_latency_ms` 이하 (반복 20번의 95%) | 실기 6 |
| 분사 | 소화기를 든 동안 볼륨 + 누름 = 분사, 떼면 멈춤, 방향 화면 중앙 | PlayMode 1 |
| 추적 상실 | 짧게 → 이어 감, 길게 → ABORT `tracking_lost`, 끊긴 동안 "멈추세요"와 가상 물체 숨김 | PlayMode 5, 실기 8 |
| 밤 안전 표시 | 버튼 표지·문틀이 밝게, 카메라 밝기 하한 지킴 | 실기 9 (착용자 확인) |
| 전송·재전송 | WS·HTTP를 끊었다 이어도 서버 이벤트 수 = 폰 이벤트 수, 앱을 다시 켜도 같음 | PlayMode 6·7, 실기 11 |
| 연기 값 받기 | 가짜 계산기가 보낸 값이 그대로 L5에 가고, 계산기가 없으면 착용 전에 막힘 | PlayMode (실제 서버 + 가짜 계산기) |
| 다음 학생 | 장면을 다시 읽지 않고, 다시 정렬 없이 연달아 두 run | PlayMode 1, 실기 10 |
| 손 제거 | 빌드에 MediaPipe 없음, `hand`·`hand_action` 진단 줄 0, 손 관련 파일 6절대로 지워짐 | 빌드 로그, 코드 검색 |
| PC 회귀 | PC EditMode·PlayMode 전부 통과, 표준 로그 기대값 그대로 | 자동 |
| 성능 | 평균 29.5fps 이상 | 실기 12 |

실제 케이스로 2·3·5·9를 확인하기 전에는 착용 흐름을 완료로 적지 않는다.

## 10. 미결정

| # | 항목 | 권하는 쪽 | 이유 |
| --- | --- | --- | --- |
| U1 | 중단 키를 볼륨 − 하나로 할지 (지금 명세는 "어느 쪽이든 길게") | 볼륨 − 하나 | 볼륨 + 는 분사에 쓴다. 두 키 동시는 안드로이드 접근성 단축키와 겹친다 |
| U2 | 학생 중단에 확인 단계를 둘지 | 둔다 (FLOW 5단계). 대신 확인 중에는 훈련을 멈춘다 | 볼륨 키를 실수로 오래 누르는 경우가 있다 |
| U3 | 학생별 렌즈 간격을 학생 번호로 저장해 다음에 쓸지 | 저장하지 않음 | D6(번호 말고 저장하지 않음)의 뜻에 가깝고, 조정이 몇 초면 끝난다 |
| U4 | 밤 연출이 run 중에 바뀌는지(정전 등) | 처음엔 run 내내 같음 | 시나리오 `lighting` 칸 하나로 끝난다(I3) |
| U5 | 결과 화면에 "같은 학생 다시"를 둘지 | 두지 않음 | 다음 학생 흐름을 단순하게. 필요하면 같은 번호로 새 session |
| U6 | 현장 확인 결과를 서버에 올릴지 | 처음엔 폰 파일과 진단 로그만 | 맵 버전은 바꾸지 않는다. 올리려면 새 API가 필요하다 |
| U7 | 데모 건물(시험용) 모드를 남길지 | 숨겨 남김(`menu.show_demo` false) | 서버 없이 책상 시험할 때 쓴다 |
| U8 | 렌즈 시험 장면(`WearableTestScene`)을 남길지 | 남김 | 케이스가 바뀔 때 렌즈 값 맞추는 데 쓴다 |
| U9 | NPC 말 걸기를 시선 + 볼륨 + 로 할지, 시선 머무름만으로 할지 | 시선 + 볼륨 + | NPC를 지나치며 보기만 해도 말을 거는 일을 막는다 |
| U10 | 안전 층의 문틀을 모든 문·통로에 그릴지, 경로 위만 그릴지 | 모두 | 맵에 "경로" 정보가 없다 |

## 11. 인터페이스 변경 요청

**INTERFACES v1에 모두 반영됨**(R1은 "안 함": Tutorial을 쓰지 않아 필요 없음. R2는 `result` 3값으로 바꿔 채택. R3~R11 채택, R7은 I14). 망 끊김(U11)은 "멈추지 않음"으로 정해졌다.

남은 차이: 없음.

> 12/17: INTERFACES **v1.2**에 맞춰 본문을 고쳤다. 무엇이 바뀌었는지는 INTERFACES "v1.2에서 정한 것"에 있다.

> 12/29 (꾸러미 11): 앱 셸·학생 번호·예약·전송·연기 값 받기를 구현하며 3, 4.1, 4.2, 4.10, 4.11, 5.1, 5.4, 5.5절을 코드에 맞췄다. 실제 계산기가 나올 때까지 받은 맵에서 훈련하려면 서버 PC에서 `scripts/fake_smoke.py`를 켜 둔다.

> 12/29: INTERFACES **v1.4**(I15 연기 값)에 맞춰 1, 2, 3, 4.1, 4.2, 4.7, 4.11, 7.1, 9절을 고쳤다.
