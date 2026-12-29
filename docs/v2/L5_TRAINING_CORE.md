# L5 훈련 핵심 명세

L5는 훈련 엔진(화재·연기·NPC·흐름), 이벤트 기록, 평가기다. 코드는 `unity/Assets/FireDrill/Core/`와 `Runtime/`에 있다. 다른 계층과는 [INTERFACES.md](INTERFACES.md)(확정안 v1)의 I7·I8·I9·I13·I14·I15로만 맞닿는다. 결정 D1~D9는 [README.md](README.md)를 따른다. 이 문서와 INTERFACES.md가 다르면 INTERFACES.md가 맞다.

**사람 승인 전이다.** 평가 규칙 변경(D2)은 승인됐다. 표준 로그(golden) 기대값은 10절의 승인 요청(INTERFACES 미결정 X3)이 따로 통과해야 한다.

이 문서에서 "지금"은 `codex/mobile-foundation` 브랜치의 코드다. 수치는 설정 키로만 적는다. 키 위치는 5절에 있다.

---

## 1. 목적과 범위

### 하는 것
- **훈련 수명(I14)**: `ITrainingLifecycle`을 구현한다. 맵·시나리오를 준비하고(`Prepare`), run을 시작하고(`Begin`), 다음 학생을 위해 처음 상태로 돌린다(`ResetForNextRun`).
- **의도 처리(I7)**: L4가 올린 `Intent`를 받아 기물·문·NPC의 상태를 바꾸고 이벤트를 남긴다. 처리 결과를 `IntentHandled`로 알린다. L4는 이 결과로 I6 ack를 보낸다.
- **출처 기록**: 의도의 출처(`Local`/`Button`/`Staff`)를 이벤트 `data.source`에 남긴다. 버튼·대신 누르기면 `press_id`, 그리고 머리와 대상 사이 거리 `dist_m`도 남긴다.
- **문 통과 판정**: 실제 문에는 센서가 없다. 머리가 닫힌 문의 문틀을 지나가면 DOOR_OPEN을 남긴다. 닫힌 문 앞에서 기다리면 HANDLE_CHECK를 남긴다(INTERFACES v1.3). 모든 문을 평가한다.
- **흐름**: RUN_START → PreFire → Fire → RUN_END. 화재, 단서, NPC를 돌린다.
- **연기 계산기(I15)**: 서버 PC에서 도는 따로 된 Unity 프로그램. 구역마다 연기 짙기·층 높이·온도를 계산해 서버로 보낸다. 폰 안의 엔진은 연기를 계산하지 않고 받은 값을 쓴다.
- **중단**: ABORT에 `by`와 `reason`을 남긴다. 추적 상실과 서버 연결 상실이 설정 시간을 넘으면 스스로 중단한다(D7).
- **평가(I9)**: 이벤트 로그만으로 평가 결과를 만든다. D2의 버튼 전환을 반영한다.
- **손 코드 정리**: L5 쪽의 손 인식 코드와 손 광선 인터페이스(`IAimSource`)를 뺀다.

### 하지 않는 것
| 하지 않는 것 | 맡는 곳 |
| --- | --- |
| 버튼 신호 받기, 연타 무시, `press_id` 만들기 | L2 |
| I6 ack 보내기, `ignored` 판단(`not_training`, `paused`, `other_run`, `unknown_target`) | L4 |
| 기물 종류 → 의도 변환(I7 표), WS `abort` → `Abort` 의도 변환 | L4 입력 어댑터 |
| 볼륨 키·시선 입력 읽기, 중단 확인 화면, "멈추세요"·끝 화면 | L4 |
| A·B 정렬, `ISpaceProvider.Ready` 만들기, AR 세션 유지 | L4 |
| 맵·시나리오 내려받기, zone_graph 비교, 맵 묶음 검사 | L1, L2, L4 |
| 서버로 이벤트·결과 보내기, 서버 쪽 재평가(`server_check`) | L4(보내기), L2(비교) |
| 레포트 문장(LLM) | L2. LLM은 점수를 내지 않는다 |
| 학생 번호 | L2 session. 로그에는 넣지 않는다(D6) |
| 추적 상실 후 이어 하기 | 하지 않는다(D7) |
| 창문 구조(WINDOW_SIGNAL), 군중, 음성 대화 | 범위 밖 |

---

## 2. 쓰는 경계

| 경계 | 방향 | L5가 하는 일 |
| --- | --- | --- |
| I7 의도 | L4 → L5 | `IInteractionSource.IntentRaised`를 구독한다. 출처별 규칙(4.3)으로 처리한다 |
| I13 공간·몸·분사 | L4 → L5 | `IPlayerRig.Head`로 위치·자세·문 통과를 본다. `ISpaceProvider.Ready`로 추적 상실을 잰다(4.6). `IContinuousSprayInput.SprayHeld`로 분사한다 |
| I14 훈련 수명 | L4 ↔ L5 | `ITrainingLifecycle`을 구현한다(4.1). `IntentHandled`, `RunEnded`를 낸다 |
| I8 이벤트 로그 | L5 → L4 → L2 | `RunRecorder`가 `IEventLog`에 남기고 `Appended`로 내보낸다 |
| I9 평가 결과 | L5 → L4 → L2 | RUN_END 뒤 `Evaluator.Evaluate`가 만들어 `RunEnded`에 싣는다. 형식은 그대로다 |
| I15 연기 값 (폰) | L4 ↔ L5 | `RunContext.Smoke`의 값으로 `IFireEngine`을 만들고, 문·시각이 바뀌면 `FireInput`을 보낸다(4.11) |
| I15 연기 값 (계산기) | L2 ↔ 연기 계산기 | `smoke_prepare`를 받아 맵을 준비하고 `smoke_state`를 보낸다(4.12) |

---

## 3. 구성 요소

상태를 바꾸는 주인은 하나다(명세서 14.4). 다른 요소는 이벤트를 구독만 한다. 모든 로그는 `RunRecorder.Record` 하나로만 남긴다.

| 요소 | 경로 | 하는 일 | 지금 → v2 |
| --- | --- | --- | --- |
| `TrainingLifecycle` (새로) | `Runtime/Flow/` | `ITrainingLifecycle` 구현. 아래 요소를 묶어 Prepare·Begin·Reset을 한다. 평가를 돌려 `RunEnded`를 낸다 | 새로. 지금은 `Bootstrap`이 흩어서 한다 |
| `GameFlow` | `Runtime/Flow/GameFlow.cs` | 상태 머신, run 시각 `t`, 일시정지, 중단 | 있음. run 시작 방식, 중단 인자, 일시정지 이유, 감시를 바꾼다 |
| `RunWatchdogs` (새로) | `Runtime/Flow/` | 추적 상실(4.6)과 서버 연결 상실(4.7)의 시간을 재서 넘으면 중단 | 새로. `GameFlow` 안에 둬도 된다 |
| `RunRecorder` | `Runtime/Recording/RunRecorder.cs` | Snapshot을 채워 로그에 추가. ZONE_ENTER·POSTURE·SAMPLE | 있음. 그대로 |
| `IntentGate` (새로) | `Runtime/Interact/` | 의도를 받아 상태·중복을 거르고, 중단을 처리하고, 출처 정보를 붙여 아래 둘에 넘긴다. 결과를 모아 `IntentHandled`로 낸다 | 새로. 지금은 둘이 `IntentRaised`를 직접 구독한다 |
| `DoorInteractions` | `Runtime/Interact/DoorInteractions.cs` | 손잡이 확인, 문 상태 소유, PC의 문 열기·닫기 | 있음. 출처 규칙, `checkable`, 중단 분리 |
| `DoorPassage` (새로) | `Runtime/Interact/` | `DoorCrossingDetector`로 문틀 통과를 보고 DOOR_OPEN을 남긴다 | 새로. 지금은 폰 어댑터가 통과를 `ToggleDoor`로 올린다 |
| `DoorCrossingDetector` | `Core/Spatial/DoorCrossing.cs` | 머리 위치 표본으로 문틀 통과를 찾는다. 위치 점프는 세지 않는다 | 있음. 그대로 |
| `ItemInteractions` | `Runtime/Interact/ItemInteractions.cs` | 줍기·사용·수건·분사, `Inventory` 소유 | 있음. 출처 규칙, 수건 규칙, 분사 조건, 결과 반환 |
| `Inventory` | `Runtime/Items/Inventory.cs` | 손 1칸 + 가방 칸, 수건 상태. I14 `HeldKinds`·`TowelEquipped`의 원본 | 있음. 수건 "켜기만" 메서드 추가 |
| `FireDirector`, `FireEngine`, `Exposure` | `Runtime/Fire/`, `Core/Fire/` | 화재·연기·FED | 있음. `FireEngine`은 PC 데모와 서버 없는 시험에서만 쓴다 |
| `ReceivedFireEngine` (새로) | `Runtime/Fire/` | `IFireEngine` 구현. 짙기·층 높이·온도는 `ISmokeSource`에서 받고, 단계·소화·문 상태는 스스로 든다 | 새로 (4.11) |
| 연기 계산기 | `tools/smoke-lab` | 서버 PC에서 도는 연기 계산 | 시험판 있음(`v2/d-smoke`). 서버 연결은 새로 (4.12) |
| `NpcDirector`, `NpcAgent`, `NpcBrain` | `Runtime/Npc/` | NPC 행동, 대화 → NPC_INTERACT | 있음. 처음 상태로 돌리기만 확인 |
| `EventLog` | `Core/Log/EventLog.cs` | seq 1부터, `Appended` | 있음. 그대로 |
| `Evaluator` | `Core/Evaluation/Evaluator.cs` | 로그 → 평가 결과(순수 함수) | 있음. door_check만 바꾼다(4.10) |
| `ref_eval.py` | `contracts/tools/ref_eval.py` | 같은 규칙의 Python 판. 서버 재평가(I9)도 이것을 쓴다 | 있음. door_check만 바꾼다 |

Core는 UnityEngine을 참조하지 않는다. 새로 Core에 두는 것은 없다. `DoorCrossingDetector`와 `Evaluator`는 이미 Core에 있고 UnityEngine 없이 돈다. 새 요소는 `IPlayerRig`·`ISpaceProvider`(Runtime)를 쓰므로 Runtime에 둔다.

---

## 4. 동작

### 4.1 흐름 상태와 훈련 수명 (I14)

`FlowState` 이름은 그대로 쓴다. `Tutorial`은 쓰지 않는다. 브리핑은 L4 화면이다.

`ITrainingLifecycle`, `RunContext`, `LifecycleResult`, `IntentResult`, `PauseReason`의 모양은 **INTERFACES I14 그대로**다. 여기에 따로 적지 않는다.

| 호출·상태 | 언제 | L5가 하는 일 | 상태 |
| --- | --- | --- | --- |
| (앱 시작) | 앱 셸이 L5를 만든다 | 설정 읽기 | `Boot` → `Calibration` |
| `Prepare(map, ctx)` | L4가 맵·학생·run을 정한 뒤(착용 전) | 시나리오 확인(4.8), `ctx` 보관. 맵이 바뀌었으면 `BuildingRoot` 아래 건물만 다시 짓는다. **Unity 장면은 다시 읽지 않는다**(AR 세션 유지) | `Calibration` 그대로 |
| `Begin()` | 브리핑 확인 뒤 | RUN_START(4.9) → `PreFire` | `PreFire` |
| (진행) | | `scenario.fire.fire_at_s` 뒤 발화. 결말 판정은 그대로(출구 → escaped, NPC와 도착 → rescued, FED 1.0 → failed, `scenario.timeout_s` → timeout) | `Fire` → `Ending` |
| `RunEnded(outcome, result)` | RUN_END 직후 | 평가를 돌려 결과와 함께 낸다. 평가가 예외로 실패하면 `result`는 null | `Ending`(결말) 또는 `Aborted`(중단) |
| (결말) | | `flow.ending_s` 뒤 `Report`. L4는 그동안 끝 화면을 띄운다 | `Report` |
| `ResetForNextRun()` | L4가 메뉴로 돌아갈 때 | 화재 엔진, 연기, 문, 기물·인벤토리, NPC를 처음 상태로. 기록기를 닫는다. 정렬은 건드리지 않는다 | `Calibration` |

- `InputEnabled`는 `State`가 `PreFire`·`Fire`이고 `Pause`가 null일 때만 true다. L4는 이 값이 false면 버튼 의도를 엔진에 넣지 않고 `ignored`로 ack한다.
- `Pause`는 지금 걸린 일시정지 이유 중 하나를 준다. 여러 개면 `AbortConfirm` > `TrackingHold` 순이다.
  - `AbortConfirm`: 학생이 볼륨 − 길게를 누르면 L4가 건다. 확인하면 L4가 `Abort` 의도를 넣고, 취소하면 L4가 푼다(I14 `RequestPause`, `ReleasePause`).
  - `TrackingHold`: L5가 건다(4.6).
- 일시정지 중에는 run 시각, 화재, SAMPLE, 문 통과 판정이 멈춘다(지금 규칙).
- 재시도(`GameFlow.Retry`)는 폰에서 쓰지 않는다. 같은 학생이 다시 하면 L4가 새 run을 만들고 `attempt`를 올려 `Prepare`부터 한다.
- 시나리오에 `tutorial`이 있어도 쓰지 않는다. 심부름 물건을 손에 쥐여 주는 동작(`ItemInteractions.GiveErrandObject`)도 하지 않는다.

### 4.2 매 프레임 순서

```
GameFlow.Tick → RunWatchdogs → FireDirector → DoorPassage → RunRecorder.Update → 출구 판정
```
- `DoorPassage`가 `RunRecorder`보다 먼저다. 그래서 DOOR_OPEN이 같은 걸음의 ZONE_ENTER보다 먼저 남는다(표준 로그 순서와 같다).
- 일시정지 중에는 `DoorPassage`와 `RunRecorder.Update`를 돌리지 않는다(지금 규칙).

### 4.3 의도 처리 (I7)

**`Intent`** (INTERFACES I7 그대로)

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

**`IntentResult`** (I14 `IntentHandled`의 두 번째 값)

```
readonly struct IntentResult {
  bool Applied;      // true → ack result "applied"
  string Reason;     // Applied가 false일 때 아래 표의 값 → ack result "rejected", reason
  float? T;          // 처리한 훈련 시각. run 밖이면 null → ack t
}
```

**공통 규칙** (`IntentGate`)

| 규칙 | Local | Button | Staff |
| --- | --- | --- | --- |
| 받는 상태 | 지금처럼 | `InputEnabled`가 true | 같음 |
| 같은 누름 | — | `(press_id, 의도 종류)`가 run 안에서 두 번째부터 `duplicate`. `press_id`만 보면 수건의 `Grab` 뒤 `TowelToggle`이 버려진다(I7) | 같음 |
| 거리 검사 | 한다(`pc.interact_range_m`, `pc.handle_range_m`) | **하지 않는다** | **하지 않는다** |
| 누르고 있기 검사 | 한다(`pc.faucet_hold_s`, `pc.handle_hold_s`) | `HoldSeconds`를 수도는 `pc.faucet_hold_s`, 손잡이는 `interact.button_handle_min_hold_s`와 비교 | `null`이라 통과 |
| 줍는 중 대기(`pc.pickup_s`) | 한다 | **하지 않고, 대기도 걸지 않는다** | 같음 |
| 이벤트 `data`에 더하는 것 | `source: "local"`, `dist_m` | `source: "button"`, `press_id`, `dist_m`, `held_s`, `server_time` | `source: "staff"`, `press_id`, `dist_m`, `server_time` |

- `dist_m`은 머리와 대상의 **수평 거리**(m, 소수 3자리)다. 대상 위치는 기물 `pos`, 문은 손잡이 위치(없으면 문 중심), 분사는 발화 구역 중심이다.
- `held_s`는 `HoldSeconds` 값이다.
- 이벤트의 시각 `t`는 L5가 의도를 받은 순간의 run 시각이다. `server_time`은 기록만 하고 평가에 쓰지 않는다.
- 모든 의도는 처리 뒤 `IntentHandled`를 한 번 낸다. Local 의도도 낸다(L4가 ack를 보내지 않을 뿐이다).

**`rejected` 이유 목록 (고정)**: L4는 이 값을 I6 ack의 `reason`에 그대로 싣는다. 새 값은 이 표와 INTERFACES I6을 함께 고쳐야 더할 수 있다.

| reason | 언제 |
| --- | --- |
| `not_training` | `State`가 `PreFire`·`Fire`가 아님(L4가 먼저 거르지만 L5도 막는다) |
| `paused` | `Pause`가 걸려 있음(같은 이유) |
| `duplicate` | 같은 run에서 이미 처리한 `(press_id, 의도 종류)` |
| `unknown_target` | 그래프에 없는 `o_`/`e_`/`npc_` |
| `wrong_target` | 의도와 대상이 맞지 않음(문이 아닌 곳에 `HandleCheck`, 쓸 수 없는 기물에 `Use`, 주울 수 없는 기물에 `Grab`) |
| `already_done` | 이미 가진 기물을 다시 `Grab`, 이미 켠 수건을 버튼 `TowelToggle`, 이미 젖은 수건에 수도 |
| `no_towel` | 수건 없이 수도 또는 `TowelToggle` |
| `hold_too_short` | 누르고 있기가 설정보다 짧음 |
| `too_far` | Local만. 거리 검사에 걸림 |
| `extinguisher_empty` | Local 분사(`Use("fire")`, PC)에서 소화기가 비었음 |

**I7 표 확인 결과** (지금 코드로 하나씩 따라감)

| 대상 | 의도 | 지금 코드 경로 | 지금 남는 이벤트 | 버튼으로 막히는 곳 | v2 규칙 |
| --- | --- | --- | --- | --- | --- |
| `alarm` | `Use(o_)` | `ItemInteractions.Use` → `case "alarm"` → `FireDirector.AlarmPressed` | ALARM_PRESSED `{object}` | 거리(`InRange`), 줍는 중 대기 | 공통 규칙으로 됨. 다시 누르면 다시 남긴다(applied) |
| `elevator_button` | `Use(o_)` | `ItemInteractions.Use` → `case "elevator_button"` | ELEVATOR_CALL `{}` | 거리, 대기 | 공통 규칙으로 됨. 누를 때마다 남긴다 |
| `extinguisher` | `Grab(o_)` | `ItemInteractions.Grab` → `Inventory.Pickup` | PICKUP `{item, object, essential}` | 거리, 대기. 두 번째 누름은 이벤트 없음 | 두 번째는 `already_done` |
| 소화기 분사 | `SprayHeld`(I13) | `Bootstrap.UpdateExtinguisher` → `ItemInteractions.UpdateSpray` | EXTINGUISH `{phase, duration, success}` | **손 칸에 소화기가 있어야 분사된다.** 소화기를 든 뒤 다른 기물 버튼을 누르면 소화기가 가방으로 가서 분사가 안 된다 | **수정**: `items.spray_from_any_slot`이 true면 인벤토리 어디든 소화기가 있으면 분사. 폰은 true |
| `towel` | `Grab(o_)` 뒤 `TowelToggle` | `Grab` → PICKUP, 그다음 `ToggleTowel` | PICKUP, TOWEL_EQUIP `{on}` | **① `Grab`이 `pc.pickup_s` 대기를 걸어 바로 뒤의 `TowelToggle`이 버려진다 → TOWEL_EQUIP이 남지 않는다. ② 두 번째 누름은 `Grab`이 거절되고 `TowelToggle`이 수건을 벗긴다(on: false)** | **수정**: 버튼·대신 누르기에는 대기가 없다. 버튼·대신 누르기의 `TowelToggle`은 **켜기만** 한다. 이미 켜져 있으면 `already_done`. 벗기는 것은 Local의 `Drop`·`TowelToggle`만 |
| `faucet` | `Use(o_, HoldSeconds=held_s)` | `ItemInteractions.Use` → `case "faucet"` → `Inventory.WetTowel` | TOWEL_WET `{}` | 거리, 대기 | 누르고 있기는 `pc.faucet_hold_s`와 비교. 수건이 없으면 `no_towel`, 이미 젖었으면 `already_done` |
| `phone`, `document`, `bag` | `Grab(o_)` | `ItemInteractions.Grab` | PICKUP | 거리, 대기 | 됨. `essential`은 `runtime.json`의 `scene.objects.<kind>.essential` |
| 문 손잡이 | `HandleCheck(e_, HoldSeconds=held_s)` | `DoorInteractions.Handle` → `case HandleCheck` | HANDLE_CHECK `{edge, hot}` | 거리(`pc.handle_range_m`), 누르고 있기(`pc.handle_hold_s`) | 누르고 있기는 `interact.button_handle_min_hold_s`와 비교. 다시 누르면 다시 남기고 확인 시각을 새로 잡는다. `hot`은 학생이 있는 구역 쪽 값(지금 그대로) |
| 중단 | `Abort` | `DoorInteractions.Handle` → `GameFlow.Abort("staff")` | ABORT `{by: "staff"}` | **출처와 상관없이 `staff`로 남는다.** 볼륨 키 중단이 먼저 의도를 올려 `trainee`가 묻힌다 | **수정**: 4.5 |
| 문 열기 | `ToggleDoor` | 폰: `MobilePlatform.Update`가 문틀 통과를 `ToggleDoor`로 올린다 | DOOR_OPEN | 실제 문은 학생이 연다 | 폰은 올리지 않는다(L4가 없앰). L5 `DoorPassage`가 남긴다(4.4). PC·시험은 그대로 |

정리하면, 거리·대기·누르고 있기를 출처별로 나누고 **수건 두 곳, 분사 조건, 중단 출처**를 고치면 I7 표의 "남는 이벤트"가 모두 그대로 나온다.

### 4.4 문 통과와 DOOR_OPEN

문 처리 방식은 `doors.open_by`로 정한다. 폰은 `"crossing"`, PC와 기존 시험은 `"toggle"`(지금 동작)이다.

**`crossing`일 때** (`DoorPassage`)
1. 매 프레임 `IPlayerRig.Head`를 `DoorCrossingDetector.Observe(head, 시각, 세대)`에 넣는다.
   - 시각은 Tick으로 누적한 시간이다. 시험에서 `time_scale`을 따라간다.
   - 세대는 `ISpaceProvider.Ready`가 false → true로 돌아올 때마다 1씩 올린다. 돌아온 첫 표본은 기준만 다시 잡는다. Ready가 돌아오면 정렬은 그대로라는 뜻이지만(I13), 끊긴 동안 학생이 걸었을 수 있기 때문이다.
   - 일시정지 중이거나 Ready가 false면 넣지 않고 `Reset()`한다.
2. 통과가 나오면, 그 순간 엔진에서 **닫혀 있는 문**일 때만 DOOR_OPEN을 남긴다.
   - 처음부터 열린 문, 불에 터져 열린 문(`door_events`의 `burst_open`), NPC가 연 문은 남기지 않는다.
   - 한 문은 run에서 한 번만 남긴다.
3. `data`는 다음과 같다.

| 칸 | 값 |
| --- | --- |
| `edge` | 문 ID |
| `hot` | 통과 직전 구역(`DoorCrossing.From`) 쪽에서 본 `IsDoorHot` |
| `checked_before` | 같은 문의 HANDLE_CHECK가 통과 시각 전 `door_check.check_window_s` 안에 있었나(뜻 그대로) |
| `checkable` | 그 문이 `RunContext.checkable_edges`에 있나 |
| `source` | `"local"` (위치로 판정) |

4. 남긴 뒤 문을 연 상태로 바꾼다(화면의 문, `FireDirector.SetDoor`). 실제로 닫았는지는 알 수 없으므로 run 끝까지 열린 것으로 본다. DOOR_CLOSE는 남기지 않는다(10.2 U4).

**문 앞에서 기다리기 (INTERFACES v1.3, 12/28)**: `crossing`일 때 `DoorPassage`가 닫힌 문마다 함께 본다.
- 머리가 문 중심에서 수평으로 `doors.wait.radius_m` 안에 있고, 처음 자리에서 `doors.wait.max_move_m` 넘게 움직이지 않은 채 `doors.wait.hold_s`가 지나면 HANDLE_CHECK `{edge, hot, source: "local", dist_m}`을 남긴다. 여러 문이 걸리면 가장 가까운 문 하나만 본다.
- 한 번 기다리는 동안 한 번만 남긴다. 확인한 뒤 반경 안에 있는 동안에는 확인 시각을 계속 지금으로 갱신한다. `checked_before`는 이 시각부터 잰다.
- 일시정지 중이거나 Ready가 false면 세지 않고 처음부터 다시 잰다.
- 4.3의 문 손잡이 버튼 줄과 `interact.button_handle_min_hold_s`는 이제 쓰지 않는다. 교관 대신 누르기의 `HandleCheck`(null)는 그대로 받는다.

**`toggle`일 때** (PC, 시험): 지금 `DoorInteractions.Toggle`이 그대로 DOOR_OPEN/CLOSE를 남긴다. `checkable`은 `checkable_edges`가 비어 있으면 남기지 않는다(없으면 true로 읽는다). PC는 모든 문에서 H로 확인할 수 있다.

### 4.5 중단(ABORT)

모든 중단은 `Abort` 의도 한 길로 온다(L5가 스스로 하는 중단만 예외). `IntentGate`가 의도의 `By`·`Reason`으로 `GameFlow.Abort(by, reason)`을 부른다. run 중이면 ABORT → STATE_CHANGE(→Aborted) → RUN_END(aborted)를 남긴다(지금 순서). run 밖이면 남기지 않고 `Calibration`에 머문다.

| 경우 | 의도를 넣는 곳 | `by` | `reason` |
| --- | --- | --- | --- |
| 학생: 볼륨 − 길게 → 중단 확인 | L4, `Intent(Abort, Local, By=Trainee, Reason=TraineeRequest)` | `trainee` | `trainee_request` |
| 교관 화면 중단 | L4가 WS `abort {by: staff, reason: staff_request}`를 의도로 | `staff` | `staff_request` |
| 서버가 망 문제로 중단 | L4가 WS `abort {by: system, reason: network}`를 의도로 | `system` | `network` |
| 추적 상실이 길어짐 | L5 `RunWatchdogs` (의도 없이) | `system` | `tracking_lost` |
| 서버 연결 상실이 길어짐 | L5 `RunWatchdogs` (의도 없이) | `system` | `network` |
| PC Esc 길게 | `PcPlayer`, `Intent(Abort, Local, By=Staff, Reason=StaffRequest)` | `staff` | `staff_request` |

- `By`·`Reason`이 비어 있는 `Abort` 의도(옛 코드)는 `staff`/`staff_request`로 남긴다.
- 지금 `DoorInteractions`의 `case IntentKind.Abort`, `Bootstrap`의 `Server.AbortReceived += Flow.Abort`, `VolumeAbort`의 직접 호출은 없앤다.

### 4.6 추적 상실 (D7)

`ISpaceProvider.Ready`만 본다(I13). run 중(`PreFire`·`Fire`)에만 잰다.

| 상황 | 동작 |
| --- | --- |
| Ready가 false가 됨 | `Pause = TrackingHold`. run 시각, 화재, SAMPLE, 문 통과 판정이 멈춘다. `InputEnabled`가 false가 된다 |
| `tracking.lost_grace_s` 안에 돌아옴 | 일시정지를 풀고 이어 간다. 문 통과 판정은 기준을 다시 잡는다. 끊긴 동안의 SAMPLE은 없다 |
| `tracking.lost_grace_s`를 넘김 | ABORT(system, tracking_lost). 이어 하지 않는다 |
| run 밖 | 재지 않는다. `Begin`은 Ready가 true여야 한다 |

- 기다린 시간은 Tick의 `dt`로 잰다. 일시정지라도 이 시간은 흐른다.
- 지금의 `PauseReason.TrackingLost`·`Realigning`은 `TrackingHold` 하나로 합친다. 다시 정렬은 중단 뒤 메뉴에서 한다.

### 4.7 서버 연결 상실

INTERFACES I8의 규칙이다(L5 U5 권고 채택).

| 상황 | 동작 |
| --- | --- |
| 훈련 중 서버 연결이 끊김 | **멈추지 않는다.** 실제 건물에서는 학생이 계속 걷는다. 이벤트는 폰에 쌓았다가 다시 보낸다(L4) |
| `network.lost_abort_s` 안에 돌아옴 | 그대로 계속 |
| `network.lost_abort_s`를 넘김 | ABORT(system, network) |

- 연결 상태는 L4가 I14 `NetworkConnected`로 넣어 준다. L5는 `ServerClient.WatchdogChanged`를 직접 듣지 않고, 이 값으로 `GameFlow`를 일시정지하지도 않는다. `PauseReason.ServerDisconnected`는 폰에서 쓰지 않는다.
- `offline: true`(PC 서버 없이 실행)면 이 감시를 끈다(지금 규칙과 같다).
- 발화 뒤 훈련이 흐르는데 연기 값(`ISmokeSource.Received`)이 `network.lost_abort_s`를 넘게 오지 않아도 같은 이유로 중단한다(I15). 일시정지 중에는 재지 않는다. 그 전까지는 마지막 값으로 계속한다.

### 4.8 시나리오와 맵을 받는 방식

- L4가 `Prepare(map, ctx)`로 준다.
  - `map.Graph`: 묶음의 `floor_map`을 Core `FloorMapConverter`로 바꾼 것. 묶음의 `zone_graph`와 같은지는 L4가 미리 확인한다(I4).
  - `map.Scenario`: 묶음의 시나리오(v1은 1개) **그대로**. 템플릿과 합치지 않는다.
- `Prepare`에서 다음을 확인한다. 어긋나면 `LifecycleResult { Ok: false, Reason }`을 돌려주고 상태를 바꾸지 않는다. 예외를 던지지 않는다. 무엇이 어긋났는지는 Unity 로그에 남긴다.

| `Reason` | 확인 |
| --- | --- |
| `wrong_state` | `State`가 `Calibration`이다 |
| `scenario_missing` | `ctx.scenario_id == map.Scenario.Id` |
| `map_invalid` | 시나리오가 그래프에 있는 ID만 가리킨다: 발화 구역, `initial_doors`·`door_events`·`blocked_edges`의 문, NPC `spawn`·`home_zone`의 구역 |
| `map_invalid` | `ctx.checkable_edges`가 모두 그래프의 문(`type: door`)이다 |

- 검사 규칙의 원본은 L2의 `check_scenario`다. L5는 엔진이 돌 수 있는지만 본다.
- `Begin()`은 `Prepare`가 끝났고 Ready가 true일 때만 시작한다. 아니면 `LifecycleResult`의 `not_prepared` 또는 `not_ready`를 돌려준다. `RunContext.Smoke`가 있는데 `Ready`가 false면 `smoke_not_ready`다.

### 4.9 이벤트 발생 조건 (v2에서 바뀌는 것만)

| type | 언제 | `data` (v2) |
| --- | --- | --- |
| RUN_START | `Begin()` | `scenario_id`, `attempt`, `floor_map_id`, `floor_map_version`, `checkable_edges`. 학생 번호는 넣지 않는다 |
| ALARM_PRESSED | 경보기 의도를 반영 | `object` + 출처 칸 |
| ELEVATOR_CALL | 엘리베이터 버튼 의도를 반영 | 출처 칸 |
| PICKUP | 줍기 반영 | `item`, `object`, `essential` + 출처 칸 |
| TOWEL_EQUIP | 수건 켜기(버튼) / 켜기·끄기(Local) / 수건을 내려놓음 | `on` + 출처 칸 |
| TOWEL_WET | 수도 의도를 반영 | 출처 칸 |
| HANDLE_CHECK | 손잡이 의도를 반영 | `edge`, `hot` + 출처 칸 |
| EXTINGUISH | 분사 한 번(누르기~떼기 또는 단계 바뀜) | `phase`, `duration`, `success` + `source: "local"`, `dist_m` |
| USE | 지금 코드에서 남기지 않는다. v2도 남기지 않는다 | — |
| DOOR_OPEN | 4.4 | `edge`, `hot`, `checked_before`, `checkable`, `source` |
| ABORT | 4.5 | `by`, `reason` |

"출처 칸"은 4.3 공통 규칙 표의 마지막 줄이다. 나머지 이벤트(STATE_CHANGE, CUE_EXPOSED, ZONE_ENTER, POSTURE, SAMPLE, SHOUT, NPC_INTERACT, BODY_STAGE, RUN_END)는 그대로다.

### 4.10 평가 규칙 변화 (D2)

| 항목 | 바뀌는 것 | Evaluator·ref_eval 코드 |
| --- | --- | --- |
| door_check | 셈하는 DOOR_OPEN을 **`checkable`이 false가 아닌 것**으로 줄인다. 칸이 없으면 true로 본다(PC·기존 표준 로그). 뜨거운 문 즉시 미흡도 셈하는 문에만 적용한다. 셈할 문이 없으면 해당 없음. evidence에 `skipped`(뺀 문 수)를 더한다 | **바뀜** |
| nose_mouth | 근거 이벤트가 버튼에서 온다(TOWEL_EQUIP, TOWEL_WET). 판정은 그대로. 순서가 EQUIP → WET이 되어도 결과는 같다("처음 연기 표본 전에 켜져 있고 WET이 있었나") | 그대로 |
| extinguish | PICKUP이 버튼에서 온다. 분사는 볼륨 +, 방향은 화면 중앙. 판정은 그대로. **`mvp_only: true`라서 지금처럼 해당 없음이다(INTERFACES X2)** | 그대로 |
| 나머지 7개 | 근거 이벤트 그대로 | 그대로 |

- 평가는 `source`를 보지 않는다. 대신 누르기도 학생이 한 것으로 센다.
- `door_check.check_window_s` 값은 바꾸지 않는다(10.2 U3).

### 4.11 폰의 화재 엔진 (I15)

`RunContext.Smoke`가 있으면 `ReceivedFireEngine`을, 없으면 지금의 `FireEngine`을 쓴다. 둘 다 `IFireEngine`이라 `FireDirector`, `PlayerExposure`, `SmokeRenderer`, NPC는 바뀌지 않는다.

| `IFireEngine` | `ReceivedFireEngine`이 하는 일 |
| --- | --- |
| `Get(zone)` | `ISmokeSource.TryGet`의 마지막 값. 발화 전이나 아직 값이 없으면 연기 없음(짙기 0, 층 = 천장, `temp.base_c`) |
| `Phase`, `Extinguish` | 지금 규칙 그대로(`phases_s`, `extinguish_needed_s`, `extinguish_range_m`). 발화부터 잰 시각은 폰의 것 |
| `SetDoor`, `IsDoorOpen` | 문 상태를 스스로 든다. 시작값은 맵과 시나리오 `initial_doors` |
| `IsDoorHot`, `HeadConcentration` | 받은 값에 지금 식 그대로(`hot_door_temp_c`, `below_layer_factor`) |
| `Tick` | 연기를 계산하지 않는다. 시각만 올린다 |

- **`FireInput`을 보내는 때**: 발화, 문이 바뀜(통과, 시나리오 `door_events`), 일시정지와 풀림, 소화가 일어나면 바로. 그 밖에는 `smoke.input_interval_s`마다. RUN_START부터 RUN_END까지 보낸다.
- 시나리오의 `door_events`는 폰이 처리한다. 계산기는 `doors`만 보므로 두 번 처리되지 않는다.
- FED는 지금처럼 0.1초마다 마지막 값으로 쌓는다. 값이 0.5초마다 와도 식은 같다.

### 4.12 연기 계산기 (서버 PC, I15)

- 서버에 `/ws/smoke/{device_id}`로 붙어 있다가 `smoke_prepare`가 오면 I4로 맵 묶음을 받는다. 묶음의 `zone_graph`, `floor_map.fire`, 시나리오의 `blocked_edges`를 쓴다. 준비가 끝나면 `smoke_ready`를 보낸다.
- 문의 처음 상태는 맵이 아니라 첫 `fire_input`의 `doors`를 따른다.
- `fire_input`의 `fire_t`를 따라 계산하고, `state_interval_s`마다 모든 구역의 `d`, `layer_y`, `temp_c`를 보낸다. 시각 맞추기와 끊겼을 때의 규칙은 I15에 있다.
- 한 번에 run 하나만 계산한다. 다른 run의 `smoke_prepare`가 오면 `busy`로 답한다. 같은 run의 것이 다시 오면 처음부터 다시 계산한다.
- `layer_y`는 0.3 m(`min_layer_y`)보다 낮게 보내지 않는다. 폰이 0을 "연기 없음"으로 읽는 곳이 있다.
- 계산기 창이 서버 PC에서 건물과 연기를 보여 준다. 웹 교관 화면(L6)에는 연기를 그리지 않는다.
- 끊기면 스스로 다시 붙는다. 화면에 서버 연결과 지금 계산 중인 run을 보인다.

---

## 5. 데이터 형식과 설정 키

### 5.1 C# 계약 (I7, I14)

4.1과 4.3의 `Intent`, `InputSource`, `AbortBy`, `AbortReason`, `IntentResult`, `RunContext`, `ITrainingLifecycle`, `PauseReason`을 `Runtime/Contracts/PlatformContracts.cs`에 둔다.
- `IntentKind`에서 빼는 값은 없다. `ToggleDoor`, `SwapBag1/2`는 PC·시험에서만 쓴다.
- `Intent`의 새 칸은 모두 기본값이 있다(`Source = Local`, 나머지 null). PC·시험 코드는 그대로 컴파일된다.
- `HoldSeconds`가 `float?`로 바뀐다. 지금 `float`를 쓰는 곳(`ScriptedPlayer`, `PcPlayer`, `DoorInteractions`, `ItemInteractions`)을 함께 고친다.
- `PauseReason`은 지금 `[Flags]` 값이다. 안에서는 여러 이유를 함께 들고, I14 `Pause`로는 4.1의 순서로 하나만 낸다.

### 5.2 I8 `log_event.schema.json`

공통 칸은 그대로다. `data` 안만 바뀐다. **새 칸은 모두 선택(optional)**이다. 기존 표준 로그가 그대로 통과한다.

| 위치 | 칸 | 형식 |
| --- | --- | --- |
| 조작 이벤트 `data` (ALARM_PRESSED, ELEVATOR_CALL, PICKUP, USE, TOWEL_EQUIP, TOWEL_WET, HANDLE_CHECK, EXTINGUISH) | `source` | `"local" \| "button" \| "staff"` |
| 〃 | `press_id` | 문자열 `^p_`. `source`가 button·staff일 때 필수 |
| 〃 | `dist_m` | 0 이상 실수 |
| 〃 | `held_s` | 0 이상 실수. button일 때만 |
| 〃 | `server_time` | ISO 8601 문자열. button·staff일 때만 |
| DOOR_OPEN `data` | `checkable` | boolean. 없으면 true로 읽는다 |
| DOOR_OPEN `data` | `source` | `"local"` |
| RUN_START `data` | `floor_map_id` | 문자열 `^fm_` |
| 〃 | `floor_map_version` | 1 이상 정수 |
| 〃 | `checkable_edges` | 문자열 배열 `^e_` |
| ABORT `data` | `by` | `"trainee" \| "staff" \| "system"` (지금은 enum 없음) |
| 〃 | `reason` | `"trainee_request" \| "staff_request" \| "network" \| "tracking_lost"` |

### 5.3 I9

`evaluation_result.schema.json`은 그대로다. door_check의 `evidence`에 `skipped`가 더해지지만 `evidence`는 자유 형식이다.

### 5.4 설정 키

| 키 | 파일 | 뜻 | 새로/있음 |
| --- | --- | --- | --- |
| `tracking.lost_grace_s` | `Config/runtime.json` | 추적 상실을 기다려 주는 시간 | 새로 |
| `network.lost_abort_s` | `Config/runtime.json` | 서버 연결 상실 후 중단까지. 서버 `runs.stale_s`보다 짧게 둔다 | 새로 |
| `doors.open_by` | `Config/runtime.json` | `"toggle"`(PC) 또는 `"crossing"`(폰). 폰 빌드의 설정에서 `crossing` | 새로 |
| `doors.crossing.width_margin_m`, `rearm_distance_m`, `max_step_m`, `max_speed_mps` | `Config/runtime.json` | 문틀 통과 판정 | 있음. `mobile_runtime.json`의 `door_crossing`에서 옮긴다 |
| `items.spray_from_any_slot` | `Config/runtime.json` | 인벤토리 어디든 소화기가 있으면 분사 | 새로. PC false, 폰 true |
| `interact.button_handle_min_hold_s` | `Config/runtime.json` | 버튼 손잡이 확인에 필요한 누름 시간. 0이면 검사 안 함 | 새로. 기본값은 INTERFACES X5 |
| `door_check.check_window_s` | `Config/evaluation.json` (door_check `thresholds`) | 손잡이 확인 → 문 통과 사이 허용 시간 | 있음. 값 그대로 |
| `pc.faucet_hold_s` | `Config/runtime.json` | 수도 누르고 있기. Local과 Button에 쓴다 | 있음 |
| `pc.interact_range_m`, `pc.handle_range_m`, `pc.handle_hold_s`, `pc.pickup_s` | `Config/runtime.json` | Local 의도의 거리·누르기·대기 | 있음. 버튼에는 쓰지 않는다 |
| `scene.objects.<kind>.essential` | `Config/runtime.json` | 소지품이 필수인가 | 있음 |
| `flow.sample_interval_s`, `flow.ending_s`, `flow.tick_s` | `Config/runtime.json` | 표본, 결말, 화재 틱 | 있음 |
| `smoke.input_interval_s` | `Config/runtime.json` | 바뀐 것이 없어도 `fire_input`을 다시 보내는 간격 | 새로 (v1.4) |

`runtime.json`에 키를 더하면 `contracts/schemas/runtime.schema.json`과 `Core/Contracts/RuntimeConfig.cs`도 같은 커밋에서 고친다.

---

## 6. 지금 코드에서 쓰는 것·바꿀 것·버릴 것

### 6.1 그대로 쓰는 것

| 경로 | 내용 |
| --- | --- |
| `Core/Fire/FireEngine.cs`, `Exposure.cs`, `Runtime/Fire/*` | 화재·연기·FED. `FireEngine`은 PC 데모와 서버 없는 시험용으로 남긴다 |
| `Core/Log/EventLog.cs`, `Runtime/Recording/RunRecorder.cs` | 로그, ZONE_ENTER·POSTURE·SAMPLE, 반올림 규칙 |
| `Core/Spatial/ZoneGraph.cs`, `DoorCrossing.cs`, `WalkMeter.cs` | 구역 그래프, 문틀 통과, 걸음 측정 |
| `Core/FloorMap/FloorMapConverter.cs`, `TwoPointAlignment.cs`, `FloorMapContracts.cs`, `FloorMapLabels.cs` | 맵 변환(I4 비교에도 씀) |
| `Runtime/Npc/*`, `Runtime/Dialogue/DialogueRunner.cs`(NPC 대화만) | NPC, 대화 선택 → NPC_INTERACT·SHOUT |
| `Core/Input/ObservedHoldTimer.cs` | 시선 선택(L4)이 쓴다. 손 전용이 아니다 |
| `Runtime/Scripted/ScriptedPlayer.cs`, `Playscript.cs` | 자동 플레이. 칸만 더한다(8절) |

### 6.2 바꿀 것

| 경로 | 바꿀 것 |
| --- | --- |
| `Runtime/Contracts/PlatformContracts.cs` | 5.1의 계약. `IAimSource` 삭제, `SprayAim.TryResolve(Camera, out Ray)`로 줄임(화면 중앙만) |
| `Runtime/Flow/TrainingLifecycle.cs` (새로) | `ITrainingLifecycle` 구현. 지금 `Bootstrap`의 `Begin`·`OnRunFinished`·`PlaceTrainee`를 옮겨 온다 |
| `Runtime/Flow/GameFlow.cs` | `Begin`(RUN_START data 확장, 받은 `run_id` 사용), `Abort(by, reason)`, `Reset()`(→ `Calibration`), `TrackingHold`·`AbortConfirm`, 서버 연결로 일시정지하지 않음, `Tutorial`·`Retry` 길을 폰에서 쓰지 않음. `IRunIdSource`는 PC 전용으로 남긴다 |
| `Runtime/Interact/DoorInteractions.cs` | `Abort` 처리 삭제(→ `IntentGate`), 출처별 거리·누르기 검사, `checkable`, `toggle`/`crossing` 분기, 결과 반환 |
| `Runtime/Interact/ItemInteractions.cs` | 출처별 거리·대기·누르기 검사, 버튼 수건 "켜기만", 분사 조건(`items.spray_from_any_slot`), 출처 칸 기록, 결과 반환. `GiveErrandObject`는 PC에서 시나리오에 `tutorial`이 있을 때만 |
| `Runtime/Items/Inventory.cs` | `EquipTowel()`(켜기만, 바뀌었으면 true), `HeldKinds` |
| `Runtime/Bootstrap.cs` | 앱 셸이 L5를 한 번 만들고 유지하게 나눈다. 건물 짓기를 `Prepare`에서 맵이 바뀔 때만. `IntentGate`·`DoorPassage`·`RunWatchdogs` 연결, 프레임 순서(4.2), 분사 방향을 화면 중앙으로만, `Server.AbortReceived`·`WatchdogChanged` 직접 연결 삭제 |
| `Runtime/World/FloorMapSource.cs` | 맵 묶음용 `IFloorMapSource` 구현(만드는 쪽은 L4). 템플릿 합치기를 거치지 않는다 |
| `Runtime/Config/ConfigSet.cs` | `UseFloorMap`의 `app_config.scenario_id` 검사를 `RunContext.scenario_id` 기준으로 |
| `Core/Contracts/RuntimeConfig.cs`, `Runtime/Config/MobileRuntimeConfig.cs` | 5.4 키 추가, `door_crossing`을 `runtime.json`으로 옮김 |
| `Platform/Pc/PcPlayer.cs` | Esc 중단 의도에 `By=Staff, Reason=StaffRequest` |
| `Core/Evaluation/Evaluator.cs` | `DoorCheck`: `checkable` 필터, `skipped` evidence |
| `contracts/tools/ref_eval.py` | door_check: `e["data"].get("checkable", True)` 필터 |
| `contracts/tools/gen_golden.py` | 새 표준 로그 3종(10.1), `open_door(..., checkable=)`, 출처 칸 |
| `contracts/schemas/log_event.schema.json` | 5.2 |
| `contracts/schemas/playscript.schema.json` | 8.2 |
| `contracts/schemas/runtime.schema.json` | 5.4 |
| `Config/evaluation.json` | `door_check.measure` 문장: "DOOR_OPEN은 Runtime이 문틀 통과(폰) 또는 문 열기(PC)로 남긴다. data.checkable = false인 DOOR_OPEN은 빼고 센다. 셀 것이 없으면 na". 수치는 그대로 |
| `docs/SPEC.md` 5·6·7·14장 | 위 계약 변경을 같은 커밋에서 반영(AGENTS.md 규칙) |

### 6.3 버릴 것 (손 관련)

L5 범위만 적는다. L4 범위는 L4 명세서가 정한다. 두 명세의 PR은 같은 날 합쳐야 컴파일이 깨지지 않는다.

| 경로 | 버림 | 이유 |
| --- | --- | --- |
| `Core/Hands/HandHold.cs`, `Core/Hands/HandInteraction.cs` | 파일 삭제 | 손 동작 → 의도 판정. 버튼으로 대신함 |
| `Tests/EditMode/HandHoldTests.cs`, `HandInteractionTests.cs` | 파일 삭제 | 위 코드의 시험 |
| `Core/Contracts/MobileConfig.cs`의 `HandInteractionSettings`, `HandMaxAgeS`, `HandUiDistanceM` | 칸 삭제 | 손 설정. `mobile_input.json`·스키마의 같은 키는 L4가 뺀다 |
| `Runtime/Contracts/PlatformContracts.cs`의 `IAimSource` | 인터페이스 삭제 | 손 광선(I13) |
| `Runtime/Bootstrap.cs`의 `Platform.Input as IAimSource`, `fromHand` 분사 시작점 | 코드 삭제 | 위와 같음 |
| `Tests/PlayMode/FireDemoTests.cs`의 손 조준 가짜 구현 | 고침 | `IAimSource` 삭제에 따라 |

**L5가 쓰지 않게 되는 L4 쪽 코드(참고)**: `Platform/Mobile/Hands/*`(MediaPipe 포함), `Input/IHandPointer.cs`, `Runtime/MobilePlatform.Hands.cs`, `ChoiceGazeInput`·`ChoiceSelector`의 손 입력, `Config/hand_probe.json`, `MobilePlatform.Update`의 문틀 통과 → `ToggleDoor`, `IDoorStateConsumer`, `VolumeAbort`의 `GameFlow.Abort` 직접 호출.

### 6.4 버릴 것 (그 밖)

| 경로 | 버림 | 이유 |
| --- | --- | --- |
| `Core/FloorMap/FloorMapScenario.cs`의 템플릿 합치기(`Build`) | 폰에서 쓰지 않음. 파일은 PC 시험이 남아 있는 동안 둔다 | 시나리오는 L1이 맵 묶음에 완성해 넣는다. 검사는 L2 `check_scenario` |
| `GameFlow.Retry`, `Tutorial` 진입 폰 경로 | 폰에서 부르지 않음 | 재시도 대신 다음 학생, 브리핑은 L4 |
| `PauseReason.ServerDisconnected` 폰 경로 | 폰에서 쓰지 않음 | 4.7 |

---

## 7. 오류 처리

| 상황 | 동작 | 남는 것 |
| --- | --- | --- |
| 의도가 반영되지 않음 | 이벤트를 남기지 않는다 | `IntentHandled(applied: false, reason)`, 4.3 이유 표 |
| 같은 `press_id`·같은 의도 두 번 | 두 번째는 무시 | `duplicate` |
| `Prepare`의 확인 실패 | 상태를 바꾸지 않는다 | `LifecycleResult.Reason`(4.8 표) |
| `Begin`인데 준비 안 됨·Ready false | run을 시작하지 않는다 | `LifecycleResult.Reason`: `not_prepared`, `not_ready`, `smoke_not_ready` |
| 연기 값이 늦음 | 마지막 값으로 계속 | — |
| 연기 값이 오래 안 옴 | 중단 | ABORT(system, network) |
| 추적 상실 길어짐 | 중단 | ABORT(system, tracking_lost) |
| 서버 연결 상실 길어짐 | 중단 | ABORT(system, network) |
| run 중 앱이 죽음 | 로그 파일에 RUN_END가 없다 | 평가기는 `aborted`로 읽는다(지금 규칙). 서버는 `runs.stale_s` 뒤 `closed(stale)` |
| 평가 중 예외 | 결과 없이 끝낸다 | `RunEnded(outcome, null)`, Unity 오류 로그 |
| 같은 run에 같은 문 통과가 다시 일어남 | 첫 번째만 DOOR_OPEN | — |
| 문틀에 서 있다가 위치가 튐(추적 복구) | 세지 않는다(`DoorCrossingDetector` 점프 규칙) | — |
| `ResetForNextRun`을 run 중에 부름 | 먼저 ABORT(staff, staff_request)로 끝낸 뒤 처음 상태로 | ABORT |

---

## 8. 따로 시험하는 방법

L5는 L4 없이 시험한다. 폰·버튼·서버가 없어도 된다.

### 8.1 EditMode

| 시험 | 확인할 것 |
| --- | --- |
| `IntentGateTests` (새로) | Button 의도는 거리·대기 검사를 건너뛴다. 누르고 있기는 설정과 비교하고, Staff(null)는 통과한다. Local은 지금처럼 거절된다. 같은 `(press_id, 의도 종류)`는 한 번만이고, 같은 `press_id`의 `Grab` 뒤 `TowelToggle`은 통과한다. 4.3 이유 표의 각 reason이 한 번씩 나온다 |
| `ItemInteractionsTests` (새로 또는 `InventoryAndEffectsTests` 확장) | 버튼 수건: Grab → TowelToggle → PICKUP + TOWEL_EQUIP(on). 두 번째 누름은 `already_done`, 이벤트 없음. 소화기를 든 뒤 가방 버튼 → `spray_from_any_slot`이면 분사됨 |
| `DoorPassageTests` (새로) | 닫힌 문 통과 → DOOR_OPEN 1번, `checkable`, `checked_before`(창 안·밖), `hot`이 `From` 쪽 값. 열린 문·터진 문은 없음. 일시정지 중 통과는 없음 |
| `GameFlowTests` 확장 | RUN_START data, `Abort(by, reason)` 순서, 추적 상실이 `lost_grace_s` 안이면 이어 가고 넘으면 ABORT(system, tracking_lost), 서버 연결 상실은 멈추지 않고 `lost_abort_s`를 넘으면 ABORT(system, network) |
| `TrainingLifecycleTests` (새로) | Prepare·Begin 실패 이유(4.8), `InputEnabled`·`Pause` 값, `RunEnded`에 결과, `ResetForNextRun` 뒤 인벤토리·문·화재가 처음 상태 |
| `EvaluatorTests` 확장 | 새 표준 로그 3종(10.1)이 기대값과 같다. `checkable` 없는 DOOR_OPEN은 true로 센다 |
| `DoorCrossingTests` | 그대로(이미 있음) |

### 8.2 ScriptedPlayer (PlayMode, 사람 없이)

`ScriptedPlayer`는 `IPlayerRig`·`IInteractionSource`를 이미 구현한다. 다음을 더한다.

| 더할 것 | 형식 |
| --- | --- |
| `intent` 단계의 출처 | `"source": "local" \| "button" \| "staff"`, `"press_id": "p_..."` (button·staff면 필수). `hold_s`를 빼면 Staff는 null |
| 추적 끊기 | 새 단계 `{"do": "tracking", "on": false}` / `true`. `ScriptedPlayer`가 `ISpaceProvider`도 구현해 Ready를 바꾼다 |
| 서버 끊기 | 새 단계 `{"do": "server", "on": false}` / `true` |
| 문 방식 | 최상위 `"door_mode": "toggle" \| "crossing"` (기본 toggle) |
| 손잡이 버튼 문 | 최상위 `"checkable_edges": ["e_..."]` → `RunContext`로 넘김 |
| 시작 | `start`에 `"briefing"` 추가: `Prepare` → `Begin`으로 바로 `PreFire` |

새 플레이 스크립트는 다음과 같다. `demo_3f`로 돈다.

| 파일 | 내용 | `expect` |
| --- | --- | --- |
| `button_play.json` | `door_mode: crossing`, `checkable_edges: [e_stair_b]`. 수건·수도·손잡이를 `source: button`으로, 경보는 `staff`로, 302호 문은 통과만. 나머지는 `model_play`와 같은 동선 | escaped, `door_check` good, `nose_mouth` good, MVP 8항목 good |
| `tracking_lost_play.json` | 발화 뒤 `tracking on:false`를 `lost_grace_s`보다 짧게 한 번(이어 감), 길게 한 번 | aborted |

### 8.3 표준 로그와 ref_eval 일치

- `gen_golden.py`로 표준 로그를 만들고, `ref_eval.py`와 C# `Evaluator`가 같은 등급·총점을 내는지 본다. 지금 방식(`EvaluatorTests`, `server/tests`, CI의 재생성 비교)을 그대로 쓴다.
- 새 표준 로그 3종(10.1)을 더한다. 기존 3종은 그대로 통과해야 한다.
- 서버 재평가(I9 `server_check`)는 `ref_eval.py`를 쓴다. 그래서 이 일치가 곧 폰·서버 결과 일치다.
- 명령은 `AGENTS.md`의 "표준 로그 재생성", "계약·서버 테스트", "EditMode 테스트"를 쓴다.

---

## 9. 검수 기준

| # | 기준 | 확인 방법 |
| --- | --- | --- |
| 1 | I7 표의 모든 행이 `source: button`으로 "남는 이벤트"를 그대로 낸다(수건은 PICKUP + TOWEL_EQUIP) | `IntentGateTests`, `ItemInteractionsTests` |
| 2 | 버튼 의도에는 거리 검사가 없고, 모든 조작 이벤트에 `source`·`dist_m`, 버튼·대신 누르기면 `press_id`가 있다 | EditMode + 스키마 검사 |
| 3 | 모든 의도가 `IntentHandled`를 한 번 내고, `rejected` 이유는 4.3 표의 값뿐이다 | `IntentGateTests` |
| 4 | 폰 방식에서 닫힌 문 통과마다 DOOR_OPEN이 한 번, 열린 문은 0번. `checkable`이 `checkable_edges`와 맞다 | `DoorPassageTests` |
| 5 | RUN_START에 `floor_map_id`·`floor_map_version`·`scenario_id`·`checkable_edges`가 있고 학생 번호는 없다 | `GameFlowTests` |
| 6 | ABORT의 `by`·`reason`이 4.5 표와 같다 | `GameFlowTests` |
| 7 | 추적 상실이 `tracking.lost_grace_s` 이하면 이어 가고, 넘으면 ABORT(system, tracking_lost). 끊긴 동안 SAMPLE 없음 | `GameFlowTests`, `tracking_lost_play` |
| 8 | 서버 연결 상실로 멈추지 않고, `network.lost_abort_s`를 넘으면 ABORT(system, network) | `GameFlowTests` |
| 9 | `ResetForNextRun` 뒤 장면을 다시 읽지 않고 다음 `Prepare`·`Begin`이 된다 | `TrainingLifecycleTests` |
| 10 | 기존 표준 로그 3종의 기대값이 바뀌지 않는다 | `EvaluatorTests`, pytest, CI |
| 11 | 새 표준 로그 3종에서 C# `Evaluator`와 `ref_eval.py`가 같다 | 같음 |
| 12 | `button_play`가 escaped, MVP 8항목 good | PlayMode |
| 13 | `FireDrill.Core`가 UnityEngine을 참조하지 않는다. `Core/Hands`가 없다 | 컴파일(`noEngineReferences`) |
| 14 | 새 수치가 코드에 없다(5.4 키로만) | 코드 검토 |
| 15 | 가짜 `ISmokeSource`가 준 값이 그대로 `zone_d`·`layer_y`·FED에 쓰이고, 문을 지나면 `FireInput.doors`가 바로 바뀐다. 값이 `network.lost_abort_s`를 넘게 없으면 ABORT(system, network) | EditMode (새 시험) |
| 16 | 계산기가 실제 서버에 붙어 맵을 받고, 가짜 폰의 `fire_input`대로 멈추고 이어 가고 따라잡는다 | 서버 + `scripts/fake_phone.py` |

---

## 10. 미결정과 승인 요청

### 10.1 승인 요청: 표준 로그(golden) — INTERFACES X3

**기존 3종은 기대값을 바꾸지 않는다.** 새 칸은 모두 선택이고, `checkable`이 없으면 true로 읽기 때문이다.

| 파일 | 로그(jsonl) | 기대값(expected) | 승인 |
| --- | --- | --- | --- |
| `model_run` | 그대로 | 그대로: escaped, 100% | 필요 없음 |
| `fail_run` | 그대로 | 그대로: failed, 6% | 필요 없음 |
| `na_run` | 그대로 | 그대로: escaped, 69% | 필요 없음 |

**새로 더하는 3종의 기대값 승인을 요청한다.** 값은 이 문서의 규칙으로 손으로 셈한 것이다. `gen_golden.py`로 만든 뒤 `ref_eval.py`가 다른 값을 내면 다시 승인을 요청한다.

| 새 파일 | 상황 | outcome | 등급 (alert / evac_delay / no_elevator / door_check / nose_mouth / low_posture / extinguish / blocked_response / belongings / warn_others) | total_pct |
| --- | --- | --- | --- | --- |
| `button_run` | `model_run`과 같은 동선을 v2 방식으로. 수건 자리 버튼(PICKUP + TOWEL_EQUIP on) → 세면대 버튼(TOWEL_WET), 경보기는 교관 대신 누르기(`source: staff`), 302호 문은 손잡이 버튼 없이 통과(`checkable: false`), 남쪽 계단 문은 손잡이 버튼 뒤 통과(`checkable: true, checked_before: true`) | escaped | good / good / good / good (1/1, skipped 1) / good / good / na / na / good / good | 100 |
| `nocheck_run` | `na_run`에서 손잡이 확인을 빼고, 남쪽 계단 문을 `checkable: false`로 통과 | escaped | poor / good / good / **na** / na / na / na / na / good / poor | **64** (35/55) |
| `tracking_lost_run` | `na_run`처럼 남쪽 복도에서 시작. 발화(t=20) 뒤 서 있다가 t=22에 추적 상실 → `lost_grace_s` 넘어 ABORT(system, tracking_lost) | aborted | poor / poor / good / na / na / na / na / na / good / poor | **36** (20/55) |

- `nocheck_run`은 "버튼 없는 문만 지나면 door_check는 해당 없음"을 고정한다. 같은 동선의 `na_run`(69%)과 비교하는 용도다.
- `tracking_lost_run`은 중단 run도 같은 규칙으로 평가된다는 것을 고정한다(지금 동작). 레포트에서 중단 run의 점수를 숨길지는 L6가 정한다.

### 10.2 미결정

| # | 미결정 | 권하는 쪽 | 정하는 사람 |
| --- | --- | --- | --- |
| U1 | **extinguish를 켤지 (INTERFACES X2).** 지금 `mvp_only: true`라서 D2로 근거를 바꿔도 점수에 안 들어간다. 켜려면 `evaluation.json`에서 extinguish를 `mvp: true`로 바꾸고, `ref_eval.py`와 C# `Evaluator`에 판정을 새로 넣어야 한다(둘 다 지금 고정 na). 켜면 소화기를 안 쓴 run은 "보통"이 되어 **기존 기대값이 바뀐다**: model_run 100 → 95, fail_run 6 → 10, na_run 69 → 67 | 시연까지는 켜지 않는다 | 사람(평가 규칙 + 기대값 승인) |
| U2 | **버튼 손잡이 확인에 누르고 있기를 요구할지** (`interact.button_handle_min_hold_s`의 값, INTERFACES X5). 요구하면 "손등을 잠깐 댄다"에 가깝지만, 짧게 누른 학생은 확인을 놓친다 | 0(요구 안 함). `held_s`를 로그에 남겨 현장에서 본 뒤 정한다 | 사람 |
| U3 | **`door_check.check_window_s` 값.** 손잡이 버튼 → 실제 문 열기 → 문틀 통과까지 걸리는 시간이 지금 값 안에 드는지 모른다 | 현장에서 3명 이상 재고 정한다. 바꾸면 평가 기준 변경이라 승인 필요 | 사람 |
| U4 | **통과한 문을 계속 열린 것으로 볼지.** 실제로 닫아도 알 수 없다. 열린 것으로 보면 연기가 더 퍼진다(나쁜 쪽으로 안전) | 열린 것으로 본다. DOOR_CLOSE 없음 | 사람 |
| U5 | ~~서버 연결이 끊길 때~~ | **결정됨**: 멈추지 않고 `network.lost_abort_s`를 넘으면 중단(INTERFACES I8, 4.7) | — |
| U6 | **뜨거운 문인데 손잡이 버튼이 없는 경우.** D2대로면 평가에서 빠지므로 뜨거운 문을 열어도 감점이 없다 | **끝남(12/28)**: 문에 버튼이 없고 모든 문을 평가한다(INTERFACES v1.3) | 끝남 |
| U7 | **NPC가 연 문.** NPC가 연 문은 DOOR_OPEN이 없다. 가상 NPC가 연 실제 문을 학생이 열고 지나가도 기록되지 않는다 | 그대로 둔다. 폰 시나리오에서 NPC가 문을 여는 동선을 만들지 않는다 | 사람 |
| U8 | **`pc.faucet_hold_s`를 버튼에도 쓰는 것.** INTERFACES I7대로 버튼 수도도 이 값과 비교한다. 키 이름이 `pc.`라 폰에서 헷갈린다 | 값은 그대로 쓰고, 계약 파일로 옮길 때 `interact.faucet_hold_s`로 이름만 옮길지 정한다 | 사람 |

---

## 11. 인터페이스 변경 요청

**첫 초안의 요청 R1~R13은 INTERFACES 확정안 v1에 모두 반영됐다.** 이 문서는 v1에 맞춰 고쳤다. 남은 차이: 없음. 초안에 있던 네 가지(중단 확인, 준비 실패, `IntentResult`, 서버 연결 상태)는 I14에서 정해져 본문에 들어갔다.


> 12/12: INTERFACES의 미결정 X1~X5는 "결정 X1~X5"로 모두 정해졌다. 이 문서에서 X1~X5를 미결정으로 적은 곳은 그 표를 따른다.

> 12/17: INTERFACES **v1.2**에 맞춰 본문을 고쳤다. 무엇이 바뀌었는지는 INTERFACES "v1.2에서 정한 것"에 있다.

> 12/29: INTERFACES **v1.4**(I15 연기 값)에 맞춰 4.7, 4.8, 4.11, 4.12와 관련 표를 고쳤다. 아직 정하지 않은 짙기 기준·불 세기·출구 연기는 INTERFACES v1.4의 S1~S4에 있다.
