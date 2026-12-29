# L3 IoT 버튼 명세서 (초안)

> **상태: 초안 v0.2 (2026-12-11).** 사람 승인 전이다. 경계는 [INTERFACES.md](INTERFACES.md) 확정안 v1의 I5를 따른다. 초안의 변경 요청은 모두 v1에 반영됐다(11절).
> 부품 값과 가격은 웹 자료로 잡은 추정이다. 실물로 재기 전에는 "후보"이고, 9절 검수를 통과한 조합만 "고정"으로 적는다.

## 1. 목적과 범위

**목적**: 학생이 실제 기물 자리에서 버튼을 누르면, 그 사실을 훈련 서버(L2)에 빠르고 정확하게 한 번만 알린다. 버튼 쪽은 "누가, 몇 번째로, 얼마나 오래 눌렀나"만 안다. 어느 기물인지, 어느 폰으로 보낼지는 서버가 정한다(I11 짝 표).

**하는 것**

| 항목 | 내용 |
| --- | --- |
| 하드웨어 권장 | 보드, 버튼, 배터리, 상태 LED, 케이스. 부품 목록과 대략 비용 |
| 펌웨어 | 공유기 접속, 누름 감지, I5 press 전송, 재전송, heartbeat, 절전, LED 표시 |
| 설정 | 버튼 ID·토큰·서버 주소·Wi‑Fi를 넣는 설정 모드와 설정 도구 |
| 현장 | 이름표, 설치 위치와 고정 방법, 설치 확인 |
| 시험 도구 | 가짜 서버, 버튼 흉내 스크립트(다른 계층이 버튼 없이 시험할 때도 씀) |

**하지 않는 것**

| 항목 | 맡는 곳 / 이유 |
| --- | --- |
| 버튼 ↔ 기물 짝, 중복·연타 판정, 폰으로 넘기기 | L2 (I5, I6, I11) |
| 버튼 신호를 의도로 바꾸기, 화면 표시 | L4 (I7) |
| 평가 | L5. 버튼은 점수와 무관하다 |
| 교관 화면의 버튼 목록·대신 누르기 | L6 (I11) |
| MQTT·BLE·ESP‑NOW 같은 다른 전송 | 안 함. I5는 HTTP로 고정했다 |
| 무선 펌웨어 업데이트(OTA) | 안 함. 펌웨어는 USB로만 올린다 |
| 버튼 시계 맞추기 | 안 함. 버튼 시계는 믿지 않는다(공통 규칙) |
| 학교 Wi‑Fi(기업용 인증) 접속, 5 GHz | 안 함. 훈련용 공유기 하나, 2.4 GHz(D4) |
| 실제 소방 설비(경보기, 소화전 등)와 연결 | 안 함. 버튼은 훈련용 별도 장치다 |
| 소리, 화면, 진동 | 넣지 않는다(10절 미결정에 부저만 남김) |

## 2. 쓰는 경계

| 경계 | 방향 | L3가 하는 일 |
| --- | --- | --- |
| I5 `POST /buttons/{button_id}/press` | L3 → L2 | 누를 때마다 보낸다 |
| I5 `POST /buttons/{button_id}/heartbeat` | L3 → L2 | `buttons.heartbeat_s`마다 보낸다 |
| I5 응답 `{accepted, routed, press_id, reason?}`, `{ok, heartbeat_s, stay_awake}`, `ErrorResponse` | L2 → L3 | LED 표시와 재전송 여부를 정한다 |
| 공통 규칙: 인증 | — | 헤더 `X-Button-Token`. 토큰은 서버 `.env`의 `BUTTON_TOKENS`에서 가져와 설정 도구로 버튼에 넣는다 |
| 공통 규칙: ID | — | `button_id`는 `btn_[a-z0-9_]+` |
| D4 망 | — | 훈련용 공유기 하나에 접속한다 |

간접으로만 닿는 것(L3가 직접 부르지 않음):
- I11 `GET /staff/buttons`: 교관 화면이 heartbeat·press 결과를 보여 준다. 설치 확인(흐름 3a)은 이 화면으로 한다.
- I11 `PUT /maps/{fm}/buttons/{button_id}`: 짝은 교관이 웹에서 정한다. 버튼은 자기가 무엇에 묶였는지 모른다.
- I4 `buttons[].label`: 이름표 글씨와 같게 맞춘다(3.4).

## 3. 구성 요소

### 3.1 하드웨어 권장

**권하는 보드: Seeed Studio XIAO ESP32C3** (후보)

| 고른 이유 | 내용 |
| --- | --- |
| Wi‑Fi 2.4 GHz | ESP32‑C3. 공유기에 바로 붙어 HTTP를 보낸다 |
| 배터리 충전 내장 | 3.7 V 리튬 배터리를 BAT 패드에 붙이면 USB‑C를 꽂는 동안 충전한다. 충전 모듈을 따로 달지 않는다 |
| 깊은 잠 전류 | 약 44 µA (Seeed 자료) |
| USB | 칩 내장 USB 시리얼. Windows 기본 드라이버로 잡힌다. 드라이버 설치가 없다 |
| 크기·값 | 21×17.5 mm, 약 5달러 |
| 안테나 | 외장 안테나(U.FL)가 같이 온다. 케이스 안에서 위치를 잡을 수 있다 |

**구성**

```
 [LiPo 3.7V] ─ 전원 스위치 ─ BAT+/BAT− ─┐
                                       XIAO ESP32C3 ── USB‑C (충전·설정·펌웨어)
 [큰 버튼(마이크로스위치)] ─ D2 ────────┤   (외부 풀업 100kΩ → 3V3)
 [배터리 분압 220k/220k] ─── D1 ────────┤   (ADC로 전압 → battery_pct)
 [RGB LED(공통 음극)+저항] ─ D3/D4/D5 ──┘
```

| 핀 | GPIO | 연결 | 이유 |
| --- | --- | --- | --- |
| D2 | GPIO4 | 버튼 (다른 쪽은 GND) | ESP32‑C3는 GPIO0~5만 깊은 잠에서 깨울 수 있다. 부트 설정 핀(GPIO2, 8, 9)은 피한다 |
| D1 | GPIO3 | 배터리 분압 중간점 | ADC1 채널. GPIO2(부트 설정 핀)는 분압 전압이 부팅을 흔들 수 있어 피한다 |
| D3, D4, D5 | GPIO5, 6, 7 | LED 빨강·초록·파랑 | 일반 출력 |

- 핀 번호는 하드웨어 사실이라 펌웨어의 `board.h`에 둔다. 조정할 수 있는 수치(시간, 횟수, 문턱)는 3.6의 기본값 파일에 둔다.
- 버튼은 **지름 60 mm 아케이드 버튼(마이크로스위치형)**을 권한다. 어두운 화면 연출 중에도 학생이 카메라 화면으로 찾고 손바닥으로 누를 수 있어야 한다. 버튼 안 LED는 쓰지 않는다(전압이 12 V·5 V 제품이 섞여 있다). 상태 LED는 따로 단다.
- 배터리는 **보호 회로가 있는 1S LiPo 1000 mAh 이상**(JST 커넥터, KC 인증품)을 쓴다.
- 전원 스위치는 배터리와 BAT+ 사이에 둔다. 보드에 스위치가 없다.

**고르지 않은 것**

| 후보 | 고르지 않은 이유 |
| --- | --- |
| 기성 Wi‑Fi 버튼(스마트홈 제품) | 정해진 URL을 GET으로 부르는 정도라 I5의 POST 본문(`seq`, `held_ms`)과 토큰 헤더를 못 맞춘다 |
| ESP32‑C3 초소형 보드(충전 없음) + 충전 모듈 | 더 싸지만 부품과 배선이 늘어난다. 10개 남짓 만들기에는 XIAO가 덜 번거롭다 |
| M5Stack ATOM류(케이스·버튼 일체형) | 버튼이 작다. 큰 버튼을 따로 달면 장점이 줄고 배터리가 없다 |
| ESP32 원판(이중 코어) | 기능은 충분하지만 전류가 더 크고 보드가 크다 |
| XIAO ESP32C6 | 쓸 수 있다(10절). Wi‑Fi 6 절전 기능은 공유기가 지원해야 의미가 있다 |

### 3.2 부품 목록과 대략 비용 (버튼 1개)

| 부품 | 규격 | 수량 | 대략 값 |
| --- | --- | --- | --- |
| 보드 | Seeed XIAO ESP32C3 (안테나 포함) | 1 | 7,000~10,000원 |
| 버튼 | 60 mm 아케이드 버튼, 마이크로스위치형 | 1 | 2,000~5,000원 |
| 배터리 | 3.7 V LiPo 1000~2000 mAh, 보호 회로, JST, KC 인증 | 1 | 5,000~9,000원 |
| 전원 스위치 | 소형 슬라이드 또는 로커 스위치 | 1 | 300~800원 |
| 상태 LED | 5 mm RGB LED 공통 음극 + 저항 3개(330 Ω~1 kΩ) | 1 | 500원 |
| 저항 | 220 kΩ 2개(분압), 100 kΩ 1개(풀업) | 3 | 100원 |
| 케이스 | 정션박스 약 100×100×50 mm(뚜껑에 60 mm 구멍) 또는 3D 출력 | 1 | 2,000~4,000원 |
| 고정 | 떼어 낼 수 있는 양면테이프, 벨크로, 낙하 방지 끈 | 1식 | 1,000~2,000원 |
| 이름표 | 라벨 출력 또는 코팅 종이 | 1 | 500원 |
| 배선 | 전선, 수축 튜브, 핀 헤더 | 1식 | 1,000원 |
| **합계** | | | **약 2~3만원** |

- **수량**: 한 층 시나리오의 기물은 경보기, 소화기, 수건, 세면대, 엘리베이터 버튼, 소지품 1~2개다. 문에는 버튼을 붙이지 않는다(D3, 12/28). 6~7개에 여분 2~3개를 더해 **8~10개**를 권한다. 합계 약 16~30만원이다.
- **공용 장비**(한 번만): 납땜 인두, USB‑C 데이터 케이블, 멀티미터(전류 측정용). 공유기는 D4 공용이다.
- 값은 국내 쇼핑몰 기준 추정이다. 사기 전에 확인한다.

### 3.3 배터리 수명 추정

| 상태 | 평균 전류(추정) | 근거 |
| --- | --- | --- |
| 연결 대기, modem sleep, DTIM 1 | 약 25 mA | Espressif 자료의 ESP32‑C3 modem sleep 평균 약 21 mA(차폐 상자 측정) + 보드 부품. Seeed 표도 modem sleep 25 mA |
| 연결 대기, 자동 light sleep, DTIM 1 | 약 2~3 mA | 칩 평균 약 1.4 mA + 보드 부품. **실험 항목**(10절) |
| 깊은 잠 | 약 55 µA | 보드 44 µA + 분압 저항 약 10 µA |
| 누름 1회, heartbeat 1회 | 무시할 만함 | 송수신 수백 ms. 30초 heartbeat를 더해도 대기 전류의 몇 % |

| 배터리 | modem sleep으로 계속 켜 둠 | 깊은 잠으로 둠 |
| --- | --- | --- |
| 1000 mAh (쓸 수 있는 몫 80%) | 약 30시간 | 몇 달 (실제로는 배터리 자가 방전이 먼저) |
| 2000 mAh | 약 60시간 | 위와 같음 |

**운영 규칙**
- 기본은 modem sleep이다. 반응 지연이 가장 짧고 펌웨어가 단순하다.
- 수업 하루(약 8시간)는 1000 mAh로 넉넉하다. 훈련 전날 충전하는 것을 규칙으로 둔다.
- `button.idle_sleep_s` 동안 누름이 없고 서버가 깨어 있으라고 하지 않으면 깊은 잠에 든다(4절). 깨어난 첫 누름은 1~3초 늦다. 그래서 진행 중인 run이 있는 동안은 잠들지 않게 한다(I5 heartbeat 응답 `stay_awake`).
- 배터리가 `button.battery_low_pct` 아래면 LED로 알리고 heartbeat로 교관 화면에도 보인다.

### 3.4 이름표

| 면 | 내용 | 예 |
| --- | --- | --- |
| 앞면(크게) | 대상 이름. I4 `buttons[].label`과 같은 글씨 | "소화기 1" |
| 앞면(작게) | "훈련용 버튼 · 실제 설비 아님" | |
| 뒷면 | `button_id`, 펌웨어 버전, 설정한 날, 충전한 날 칸 | `btn_ext1` / `fdbtn-1.0.0` / 12/15 |

- `button_id`는 장치에 붙는 이름이다. 대상(기물)은 짝 표로 바뀔 수 있으니 앞면 이름표는 떼었다 붙일 수 있게 한다.
- ID는 장치 번호로 짓는 것을 권한다(`btn_01`~`btn_12`). 기물 이름으로 지으면(`btn_ext1`) 다른 기물로 옮길 때 헷갈린다.
- 케이스 뚜껑 안쪽에도 `button_id`를 적는다. 앞면 이름표가 떨어져도 찾을 수 있다.

### 3.5 설치

| 대상 | 자리 | 주의 |
| --- | --- | --- |
| 소화기 | 실제 소화기 걸이 옆 | 실제 소화기를 가리거나 옮기지 않는다 |
| 경보기 | 실제 발신기에서 떨어진 곳 | **실제 발신기 옆에 두지 않는다.** 헷갈려 진짜 경보를 누를 수 있다. "훈련용" 표시를 크게 |
| 엘리베이터 버튼 | 실제 호출 버튼에서 떨어진 벽 | 위와 같은 이유 |
| 세면대(faucet) | 세면대 옆, 물이 튀지 않는 높이 | 물에 젖지 않게. 케이스 구멍을 막는다 |
| 수건, 소지품 | 시나리오가 정한 자리의 책상·벽 | 학생이 지나는 길을 막지 않는다 |

- **고정**: 떼어 낼 수 있는 양면테이프 또는 벨크로로 붙이고, 낙하 방지 끈을 단다. 학교 벽을 뚫지 않는다.
- 버튼 면은 학생이 서서 손바닥으로 누를 수 있는 방향(정면 또는 약간 위)으로 둔다.
- 안테나는 케이스 안 벽 반대쪽 면에 붙인다. 설치 후 heartbeat의 `rssi`가 `button.rssi_warn_dbm`보다 나쁘면 자리를 옮기거나 공유기를 옮긴다.
- **설치 확인**(흐름 3a): 교관 화면의 버튼 목록에서 버튼마다 눌러 "방금 눌림"이 뜨는지 본다. 진행 중인 run이 없으면 `routed: false`라 폰에는 가지 않는다(I11). 버튼 LED가 초록으로 깜박이면 서버가 받은 것이다.

### 3.6 펌웨어 구성

| 선택 | 내용 | 상태 |
| --- | --- | --- |
| 프레임워크 | Arduino core for ESP32 (`arduino-esp32`) 3.x | 후보. 첫 빌드 성공 후 고정 |
| 보드 지정 | `esp32:esp32:XIAO_ESP32C3` | 후보 |
| 라이브러리 | 내장 `WiFi`, `HTTPClient`, `Preferences`(NVS 저장), `esp_sleep`. 외부는 `ArduinoJson` 7.x 하나 | 후보 |
| 빌드 도구 | `arduino-cli` (단일 실행 파일, CI에서 같은 명령으로 빌드) | 후보 |
| 올리기 | `python -m esptool` (PyPI 순수 Python 패키지) 또는 브라우저 Web Serial(esptool-js, Chrome·Edge) | 후보 |

펌웨어 안의 모듈은 다음과 같다.

| 모듈 | 하는 일 |
| --- | --- |
| `input` | 버튼 읽기, 떨림 제거(`button.switch_debounce_ms`), 누른 시간 재기, 누름 큐에 넣기 |
| `net` | Wi‑Fi 접속·재접속, press·heartbeat 전송, 재전송 |
| `led` | LED 모양 재생(5.4) |
| `battery` | 분압 전압 → `battery_pct` |
| `config` | NVS 설정 읽기·쓰기, 기본값, 설정 모드의 시리얼 명령 |
| `power` | modem sleep, 깊은 잠 진입·깨어남 |

- 입력과 전송은 FreeRTOS 작업 두 개로 나눈다. 전송이 막혀도(HTTP 대기) 누름을 놓치지 않는다. 둘은 누름 큐로만 맞닿는다.
- 조정 수치는 코드에 쓰지 않는다. `config/button_defaults.json`에 두고, 빌드 전에 `tools/gen_defaults.py`가 헤더(`defaults_gen.h`, git 제외)로 바꾼다. 장치마다 다른 값은 NVS에 둔다(5.3).

### 3.7 빌드 도구와 Windows 제약

개발 PC는 서명 없는 실행 파일·DLL이 막힌다(AGENTS.md, 스마트 앱 컨트롤). ESP32 컴파일러(gcc 툴체인)와 그 보조 실행 파일은 서명이 없을 가능성이 크다. `arduino-cli` 본체의 서명 여부는 확인하지 못했다. 그래서 다음 순서로 정한다.

| 순서 | 방법 | 개발 PC에서 막힐까 | 비고 |
| --- | --- | --- | --- |
| 기본 | **GitHub Actions(ubuntu)에서 빌드**. `arduino-cli`로 빌드해 `.bin`을 산출물로 올린다 | 안 막힘 | 릴리스 빌드는 항상 CI에서 만든다. `fw` 문자열에 커밋 해시가 들어가 재현된다 |
| 1안 | 개발 PC에서 `arduino-cli` 직접 빌드 | 막힐 수 있음 | 처음 5분 안에 시도해 본다. 막히면(오류 4551) 2안으로 |
| 2안 | WSL2(Ubuntu) 안에서 `arduino-cli` 빌드 | 안 막힐 것으로 봄(리눅스 실행 파일) | 첫 시도로 확인한다. 산출물은 Windows 쪽에서 올린다 |
| 3안 | 제약 없는 다른 PC | 해당 없음 | 팀원 PC |

**펌웨어 올리기는 개발 PC에서 된다.**
- `esptool`은 PyPI의 순수 Python 패키지라 시스템 Python으로 만든 venv에서 `python -m esptool`로 돌린다(AGENTS.md의 Python 규칙과 같다).
- Python도 막히면 Chrome·Edge의 Web Serial로 올린다(esptool-js 기반 페이지). 설치가 없다. 이 페이지를 저장소에 둘지는 10절.

이 제약 때문에 **펌웨어를 자주 고치지 않아도 되게 만든다**.
- 동작 수치는 NVS와 heartbeat 응답으로 바꾼다(I5 heartbeat 응답 `stay_awake`).
- 흐름 논리는 Python 참조 구현(`button_sim.py`)으로 먼저 시험한다(8절).

## 4. 동작 (상태 머신)

```
            ┌───────────── 설정 없음 / 버튼 누른 채 켬 / 시리얼 "setup" ─────────────┐
            v                                                                    │
 [설정 모드] ──"reboot"──> [켜짐] ──설정 있음──> [접속] ──성공──> [대기] <───────────┘
                             ^                     │              │  ^
                             │              실패 오래(wifi_fail)   │  │ 성공·버림
                             │                     v              │  │
                        깨어남(버튼)          [깊은 잠] <──idle──── │  │
                             │                     ^              v  │
                             └─────────────────────┘          [누름] ─뗌·상한─> [전송] ─실패─> [재전송]
                                                                               ^               │
                                                                               └──── 시간 남음 ─┘
```

| 상태 | 들어오는 조건 | 하는 일 | 나가는 조건 |
| --- | --- | --- | --- |
| **켜짐** | 전원 켬, 깊은 잠에서 깸, 재부팅 | NVS에서 설정과 부팅 번호(`boot`)를 읽고 `boot`를 1 올려 저장. `seq`를 0으로. 깨어난 이유가 버튼이면 그 누름을 바로 누름 큐에 넣는다(뗀 순간을 그때부터 잰다) | 설정 없음·버튼 누른 채 `button.setup_hold_ms` → 설정 모드. 아니면 접속 |
| **접속** | 켜짐, 대기 중 Wi‑Fi 끊김 | 공유기 접속(저장해 둔 채널·BSSID 먼저, 고정 IP 설정이 있으면 그대로). LED 파랑 천천히. 접속되면 heartbeat 한 번 | 성공 → 대기. `button.wifi_fail_sleep_s` 동안 실패 → 깊은 잠 |
| **대기** | 접속 성공, 전송 끝 | Wi‑Fi modem sleep. `buttons.heartbeat_s`마다 heartbeat. 배터리 부족이면 `button.lowbatt_blink_s`마다 주황 짧게 | 버튼 눌림 → 누름. 끊김 → 접속. 마지막 누름 뒤 `button.idle_sleep_s` 지나고 `stay_awake`가 아님 → 깊은 잠 |
| **누름** | 버튼 눌림(떨림 제거 후) | LED 흰색을 켜 둔다(학생에게 "눌리고 있음") | 뗌, 또는 누른 채 `button.max_hold_ms` 도달 → 누름 큐에 `{seq, held_ms, released_at}`를 넣고 전송. 상한으로 보낸 뒤에는 뗄 때까지 새 누름을 만들지 않는다 |
| **전송** | 큐에 누름이 있음 | 큐 맨 앞을 `POST /press`. 시도마다 `age_ms`를 새로 잰다 | 2xx `accepted: true` → 초록, 큐에서 뺌. 재시도할 오류 → 재전송. 재시도 안 할 오류 → 설정 오류 표시, 큐에서 뺌 |
| **재전송** | 전송 실패(시간 초과, 연결 실패, 5xx) | `button.retry_backoff_ms` 표대로 기다렸다가 **같은 `boot`·`seq`로** 다시 보낸다 | 성공 → 대기. 뗀 뒤 `button.max_press_age_ms`가 지남 → 버림, 빨강 |
| **설정 모드** | 위 그림 | 공유기에 접속하지 않는다. USB 시리얼 명령을 받는다(5.3). LED 파랑 빠르게 | `reboot` 명령, 또는 `button.setup_timeout_s` 동안 아무 명령 없음 → 켜짐(설정이 있을 때만) |
| **깊은 잠** | 대기·접속에서 | LED 보라 천천히 1번 후 끔. GPIO4 Low로 깨어나게 한다 | 버튼 누름 → 켜짐 |

**규칙**
- **보내는 때는 "뗀 순간"이다.** `held_ms`가 있어야 하기 때문이다. 상한(`button.max_hold_ms`)을 넘게 누르고 있으면 상한에서 보낸다. 그래서 버튼이 끼어 눌린 채여도 한 번만 보낸다.
- **누름은 순서대로 보낸다.** 전송 중에 또 누르면 큐에 쌓는다. 큐가 `button.press_queue_max`를 넘으면 가장 새 누름을 버리고 빨강을 켠다. 연타 판정은 서버가 한다(`buttons.debounce_s`). 버튼은 걸러 내지 않는다.
- **`seq`는 같은 `boot` 안에서 누름마다 1씩 오른다.** 재전송은 `seq`를 바꾸지 않는다. 다른 누름이 같은 `seq`를 쓰는 일은 없다.
- **`boot`는 켜질 때마다 1 오르는 번호다**(NVS 저장). 전원을 껐다 켜면 `seq`가 1부터 다시 시작하므로, 서버가 `(button_id, seq)`만 보면 새 누름을 옛 누름의 중복으로 버린다. 그래서 `boot`를 같이 보내 `(button_id, boot, seq)`로 판정하게 한다(I5 중복 키).
- **오래된 누름은 보내지 않는다.** 뗀 뒤 `button.max_press_age_ms`가 지나면 버린다. 늦게 도착한 조작이 엉뚱한 때 반영되는 것보다 교관이 대신 누르는 편이 안전하다(I6과 같은 생각). 깊은 잠에서 깬 첫 누름이 이 시간 안에 못 가면 버려진다. 그래서 훈련 중에는 잠들지 않게 한다.
- **heartbeat는 재전송하지 않는다.** 다음 heartbeat가 곧 온다. 누름 전송과 겹치면 누름을 먼저 보낸다.

## 5. 데이터 형식과 설정 키

### 5.1 press

```
POST /buttons/btn_01/press HTTP/1.1
Host: 192.168.0.10:8000
Content-Type: application/json
X-Button-Token: <BUTTON_TOKENS의 btn_01 토큰>

{"schema_version": 1, "boot": 42, "seq": 7, "held_ms": 640,
 "age_ms": 35, "prev_rtt_ms": 48, "battery_pct": 83, "fw": "fdbtn-1.0.0+a1b2c3d"}
```

| 칸 | 형식 | 뜻 | I5 |
| --- | --- | --- | --- |
| `schema_version` | 정수 | 1 | 있음 |
| `seq` | 정수 ≥1 | 이번 부팅에서 몇 번째 누름인가 | 있음 |
| `held_ms` | 정수 ≥0 | 누르고 있던 시간. 상한에서 보냈으면 `button.max_hold_ms` | 있음 |
| `battery_pct` | 정수 0~100 | 보낼 때의 배터리. 잴 수 없으면 `null` | 있음 |
| `fw` | 문자열 | `fdbtn-<버전>+<커밋 7자>` | 있음 |
| `boot` | 정수 ≥1 | 부팅 번호. 중복 키는 `(button_id, boot, seq)` | 있음 |
| `age_ms` | 정수 ≥0 (선택, 늘 보냄) | 뗀 순간(또는 상한 도달)부터 이 시도를 보낸 순간까지. 재전송마다 커진다. 서버는 `buttons.max_press_age_ms`를 넘으면 `too_old` | 있음 |
| `prev_rtt_ms` | 정수 ≥0 (선택) | 직전 요청(press·heartbeat)을 보내고 응답을 받기까지 걸린 시간. 부팅 뒤 첫 요청이면 뺀다. 지연 측정에만 쓴다 | 있음 |

응답 처리:

| 응답 | 버튼이 하는 일 |
| --- | --- |
| 200 `{accepted: true, routed, press_id, reason?}` | 성공. 초록 1번. `routed`는 LED로 구분하지 않는다. `routed: false`의 `reason`(`unpaired`, `no_active_run`, `debounced`, `device_offline`, `too_old`, `ambiguous`)은 교관 화면에서 본다. 버튼은 `press_id`, `routed`, `reason`을 시리얼 로그에 남긴다 |
| 200 `{accepted: false}` | 서버는 보내지 않는 값이다(I5). 오더라도 성공으로 치고 재전송하지 않는다. 시리얼 로그에 남긴다 |
| 401 `bad_token`(`BUTTON_TOKENS`에 없는 버튼 포함), 422 `invalid`, 그 밖의 4xx(409·429 빼고) | 재전송 안 함. 설정 오류 표시. 시리얼 로그에 `error.code` |
| 409, 429, 5xx | 재전송 |
| 시간 초과(`button.http_timeout_ms`), 연결 실패, 응답을 못 읽음 | 재전송. 서버가 처리했는데 응답만 잃었을 수 있으므로 같은 `boot`·`seq`로 보낸다. 서버는 같은 키에 처음 응답(같은 `press_id`)을 그대로 돌려준다 |

### 5.2 heartbeat

```
POST /buttons/btn_01/heartbeat
X-Button-Token: <토큰>

{"schema_version": 1, "boot": 42, "uptime_s": 3600, "battery_pct": 83, "rssi": -58,
 "fw": "fdbtn-1.0.0+a1b2c3d"}
```

- `rssi`: dBm 정수(`WiFi.RSSI()`).
- `boot`, `uptime_s`: 교관 화면이 "재부팅됨(배터리 끊김 의심)"을 알 수 있다.
- 응답 `{ok, heartbeat_s, stay_awake}`.
  - `heartbeat_s`: 다음 heartbeat부터 이 간격을 쓴다. 펌웨어 기본값(5.4)은 응답을 받기 전에만 쓴다.
  - `stay_awake`: true인 동안 `button.idle_sleep_s`가 지나도 깊은 잠에 들지 않는다. 언제 true인지는 서버가 정한다(L2).
  - 칸이 빠졌거나 응답을 못 받으면 마지막으로 받은 값을 그대로 쓴다.
- 오류 응답 처리는 press와 같다. 다만 재전송은 하지 않는다.

### 5.3 장치 설정 (NVS)

장치마다 다른 값이다. 설정 도구(`tools/button_config.py`)가 USB 시리얼로 넣는다.

| NVS 키 | 뜻 | 출처 |
| --- | --- | --- |
| `button_id` | `btn_[a-z0-9_]+` | 사람이 정함(이름표와 같게) |
| `token` | `X-Button-Token` 값 | 서버 `server/.env`의 `BUTTON_TOKENS`에서 도구가 읽어 넣음 |
| `server_url` | 예 `http://192.168.0.10:8000` | `config/site.local.json` |
| `wifi_ssid`, `wifi_pass` | 훈련용 공유기 | `config/site.local.json` |
| `static_ip`, `gateway`, `netmask` | 비우면 DHCP | `config/site.local.json` (선택) |
| `boot` | 부팅 번호 | 펌웨어가 씀 |
| `over.<키>` | 5.4 기본값을 이 장치만 바꿈 | 시리얼 `set` (시험용) |

설정 모드의 시리얼 명령(한 줄 텍스트, 응답은 `ok` 또는 `err <이유>`):

| 명령 | 하는 일 |
| --- | --- |
| `info` | `button_id`, `fw`, `boot`, `server_url`, `wifi_ssid`, 배터리, 토큰 끝 4자만 |
| `set <키> <값>` | 값 넣기(저장 전) |
| `save` | NVS에 저장 |
| `test` | 공유기 접속 → heartbeat 1회 → 결과(상태 코드, RSSI, 왕복 시간) |
| `reboot` | 다시 켜기 |
| `setup` | (대기 상태에서도 받음) 설정 모드로 들어가기 |

- 비밀번호와 토큰은 **어떤 명령으로도 다시 출력하지 않는다.**
- 설정 도구 사용 예:

```powershell
uv run --project firmware/button/tools python firmware/button/tools/button_config.py --port COM5 --button-id btn_01
```

도구는 `server/.env`에서 `btn_01`의 토큰을, `config/site.local.json`에서 Wi‑Fi와 서버 주소를 읽는다. `setup` → `set` 여러 번 → `save` → `test` → `reboot`를 차례로 보내고 결과를 출력한다.

### 5.4 펌웨어 기본값 (`firmware/button/config/button_defaults.json`)

값은 제안이다. 9절 측정 후 고친다.

| 키 | 제안 값 | 뜻 |
| --- | --- | --- |
| `buttons.heartbeat_s` | 30 | heartbeat 간격. INTERFACES의 서버·버튼 공용 키. 서버가 heartbeat 응답으로 주면 그 값을 쓴다 |
| `button.switch_debounce_ms` | 30 | 스위치 떨림 제거. 서버의 `buttons.debounce_s`(연타 무시)와 다르다 |
| `button.max_hold_ms` | 3000 | 이만큼 누르고 있으면 떼기 전에 보낸다 |
| `button.http_timeout_ms` | 800 | 한 번 시도의 응답 대기 |
| `button.retry_backoff_ms` | [0, 150, 300, 600, 1000] | 재시도 사이 대기. 마지막 값을 계속 쓴다 |
| `button.max_press_age_ms` | 4000 | 뗀 뒤 이 시간이 지나면 버림 |
| `button.press_queue_max` | 8 | 보내기를 기다리는 누름 최대 수 |
| `button.idle_sleep_s` | 1800 | 누름이 없으면 깊은 잠에 드는 시간 |
| `button.wifi_connect_timeout_s` | 15 | 한 번 접속 시도의 상한 |
| `button.wifi_fail_sleep_s` | 600 | 이만큼 계속 접속 못 하면 깊은 잠 |
| `button.setup_hold_ms` | 5000 | 누른 채 켜서 설정 모드로 가는 시간 |
| `button.setup_timeout_s` | 600 | 설정 모드에서 명령이 없으면 나가는 시간 |
| `button.battery_low_pct` | 20 | 배터리 부족 표시 |
| `button.battery_critical_pct` | 5 | 이 아래면 깊은 잠(배터리 보호) |
| `button.battery_critical_samples` | 5 | 위험 문턱 아래가 1초 간격으로 이만큼 이어져야 잠든다. Wi‑Fi 전송 순간의 전압 강하 한 번으로 훈련 중에 꺼지지 않게 한다 |
| `button.battery_absent_mv` | 2500 | 이 아래면 배터리가 없는 것(USB만 연결)으로 보고 `battery_pct`를 `null`로 보낸다 |
| `button.battery_divider` | 2.0 | 분압비 |
| `button.battery_curve_mv` | [[3300,0],[3600,10],[3700,30],[3800,55],[3900,70],[4000,85],[4150,100]] | 전압 → % 표. 실측 후 고침 |
| `button.lowbatt_blink_s` | 60 | 배터리 부족일 때 주황 깜박임 간격 |
| `button.led_brightness_pct` | 60 | LED 밝기(PWM) |
| `button.rssi_warn_dbm` | -75 | 설치 확인 때 경고 문턱. 설정 도구와 시험 도구가 씀 |

LED 모양의 시간, 작업 스택, 시리얼 값도 같은 파일에 있다(`button.fast_ms`, `button.net_stack` 등). 뜻은 이름과 5.5 표를 따른다.

### 5.5 LED 표시

| 상황 | 모양 |
| --- | --- |
| 누르고 있는 동안 | 흰색 켜짐 |
| 서버가 받음(`accepted`) | 초록 0.3초 1번 |
| 보내지 못하고 버림 | 빨강 빠르게 3번 |
| 설정 오류(401·422, Wi‑Fi 비밀번호 틀림) | 빨강·파랑 번갈아 3초. 누를 때마다 다시 |
| 접속 중 | 파랑 천천히 깜박 |
| 접속 완료(켜진 직후 한 번) | 초록 1초 |
| 배터리 부족 | 결과 표시 뒤 주황 2번, 그리고 `button.lowbatt_blink_s`마다 주황 짧게 1번 |
| 설정 모드 | 파랑 빠르게 계속 |
| 깊은 잠 들기 직전 | 보라 천천히 1번 |

- 대기 중에는 LED를 끈다. 배터리를 아끼고, 촬영 화면에서 눈에 거슬리지 않게 한다.

### 5.6 공유기 설정 (D4, L3가 요구하는 것)

| 항목 | 값 | 이유 |
| --- | --- | --- |
| 대역 | 2.4 GHz 켬 | ESP32‑C3는 2.4 GHz만 된다 |
| 보안 | WPA2‑PSK(개인용) | 기업용 인증은 안 한다 |
| 클라이언트 격리(AP isolation, 게스트 망) | 끔 | 켜져 있으면 버튼이 노트북에 닿지 않는다 |
| DTIM | 1 | 응답이 버튼에 늦게 닿지 않게 |
| 서버 노트북 | DHCP 예약으로 IP 고정 | `server_url`을 바꾸지 않아도 된다 |

## 6. 저장소에 둘 것

```
firmware/button/
  README.md                       만들기(배선 사진), 설정, 올리기, 설치 절차
  FireDrillButton/
    FireDrillButton.ino           진입점 (setup/loop은 작업 시작만)
    src/ board.h, input.*, net.*, led.*, battery.*, config.*, power.*, press_queue.*
  config/
    button_defaults.json          5.4 기본값 (커밋)
    site.example.json             Wi‑Fi·서버 주소 예시 (커밋)
    site.local.json               실제 값 (git 제외)
  tools/
    pyproject.toml                pyserial, esptool, httpx (uv로 관리)
    gen_defaults.py               기본값 JSON → defaults_gen.h
    build.py                      gen_defaults + arduino-cli compile (CI·로컬 공용)
    flash.py                      python -m esptool로 올리기
    button_config.py              설정 모드 시리얼 도구
    fake_server.py                가짜 서버 (8절)
    button_sim.py                 버튼 흉내 = 동작 참조 구현 (8절)
    tests/                        pytest: sim ↔ fake_server, 형식 검사
.github/workflows/firmware.yml    firmware/** 바뀔 때 빌드 + tools 테스트, .bin을 산출물로
```

- `.gitignore`에 `firmware/button/config/site.local.json`, `firmware/button/**/defaults_gen.h`, `firmware/button/build/`를 더한다.
- 토큰은 저장소에 두지 않는다. 서버 `.env`의 `BUTTON_TOKENS` 한 곳에만 둔다. 형식은 `btn_id:token,...`이다(INTERFACES 공통 규칙). 토큰이 경로의 버튼 것이 아니면 401 `bad_token`이다.
- I5의 스키마 파일(`contracts/button_press.schema.json` 등)은 계약 변경 커밋에서 만든다. L3 도구 테스트가 그 스키마로 본문을 검사한다.
- 명령(저장소 루트에서, 처음 venv는 AGENTS.md처럼 시스템 Python으로 만든다):

| 작업 | 명령 |
| --- | --- |
| 도구 테스트 | `uv run --project firmware/button/tools python -m pytest firmware/button/tools/tests` |
| 빌드(CI 또는 막히지 않는 환경) | `python firmware/button/tools/build.py` → `firmware/button/build/FireDrillButton.merged.bin` |
| 올리기 | `uv run --project firmware/button/tools python firmware/button/tools/flash.py --port COM5 --bin <파일>` |
| 가짜 서버 | `uv run --project firmware/button/tools python firmware/button/tools/fake_server.py --port 8100` |
| 버튼 흉내 | `uv run --project firmware/button/tools python firmware/button/tools/button_sim.py --server http://127.0.0.1:8100 --button btn_01 press` |

- 산출물 이름과 오프셋(병합 파일이면 0x0, 나뉘면 부트로더 0x0·파티션 0x8000·앱 0x10000)은 첫 빌드에서 확인해 README에 적는다.

## 7. 오류 처리

| 상황 | 알아채는 방법 | 버튼이 하는 일 | 사람이 보는 것 |
| --- | --- | --- | --- |
| 설정 없음, NVS 깨짐 | 켜질 때 읽기 실패 | 설정 모드로 | 파랑 빠르게 |
| Wi‑Fi 비밀번호 틀림, 공유기 없음 | 접속 실패 사유 | `wifi_connect_timeout_s`마다 다시. `wifi_fail_sleep_s` 넘으면 깊은 잠 | 파랑 천천히(오래) → 보라. 비밀번호 오류면 설정 오류 모양 |
| 서버 꺼짐, 주소 틀림 | 연결 실패 | 누름은 재전송 후 버림 | 누를 때마다 빨강 3번. 교관 화면에서 heartbeat 끊김 |
| 토큰 틀림 (401) | 응답 | 재전송 안 함 | 설정 오류 모양 |
| 모르는 버튼 (`BUTTON_TOKENS`에 없음 → 401 `bad_token`) | 응답 | 재전송 안 함 | 설정 오류 모양 |
| 본문 오류 (422) | 응답 | 재전송 안 함. 펌웨어 버그로 보고 로그 | 설정 오류 모양. 시리얼 로그 |
| 서버 바쁨·내부 오류 (409, 429, 5xx) | 응답 | 재전송 | 늦으면 빨강 |
| 응답 잃음(서버는 처리함) | 시간 초과 | 같은 `seq`로 재전송. 서버가 중복으로 거른다 | 없음 |
| 누름이 너무 오래됨 | `age_ms` > `max_press_age_ms` | 버림 | 빨강 3번. 교관이 대신 누른다 |
| 누름 큐 넘침 | 큐 길이 | 가장 새 누름 버림 | 빨강 3번 |
| 버튼이 끼어 계속 눌림 | `max_hold_ms` 도달 | 한 번만 보내고 뗄 때까지 무시 | 흰색이 계속 켜짐 |
| 배터리 부족 | `battery_pct` ≤ `battery_low_pct` | 그대로 동작 | 주황. 교관 화면 배터리 |
| 배터리 위험 | ≤ `battery_critical_pct`가 `battery_critical_samples`번 이어짐 | 깊은 잠 | 보라 후 꺼짐 |
| 갑작스런 재부팅(전압 강하) | 리셋 사유 | `boot`가 올라 새 `seq`로 시작. 다음 heartbeat에 리셋 사유 로그 | 교관 화면 "재부팅됨"(heartbeat `boot`) |
| 깊은 잠에서 깬 첫 누름 | 깨어난 이유 | 접속 후 보냄. `age_ms`가 크게 나감 | 1~3초 늦음. 너무 늦으면 버림 |

- 시리얼 로그는 한 줄에 하나, `t_ms 상태 사건 값` 꼴로 남긴다. USB를 꽂으면 언제든 읽을 수 있다.

## 8. 따로 시험하는 방법

L2·L4가 없어도 L3를 시험할 수 있고, 반대로 버튼 없이 L2·L4·L6를 시험할 수 있게 한다.

### 8.1 가짜 서버 (`tools/fake_server.py`)

- 표준 라이브러리만 쓴다(`http.server`). 설치 없이 돈다.
- I5 두 끝점을 흉내 낸다. 토큰 검사, `(button_id, boot, seq)` 중복 거르기, `debounce_s` 연타 처리를 L2와 같은 규칙으로 한다.
- 받은 요청을 `out/button-test/<날짜>.csv`에 남긴다: 받은 시각, `button_id`, `boot`, `seq`, `age_ms`, `held_ms`, 처음인지 중복인지, 응답.
- 고장 주입 옵션:

| 옵션 | 효과 |
| --- | --- |
| `--delay-ms N` | 응답을 N ms 늦춤 |
| `--status 503 --rate 0.3` | 30% 요청에 503 |
| `--drop-response 0.3` | 30% 요청을 처리한 뒤 응답 없이 연결을 끊음(중복 시험) |
| `--down-after S --up-after S` | 일정 시간 서버를 멈췄다 살림 |
| `--stay-awake` | heartbeat 응답에 `stay_awake: true` |

- `GET /`: 누름이 들어올 때마다 화면 전체가 0.2초 하얗게 바뀌는 페이지. 지연 촬영용(8.3).

### 8.2 버튼 흉내 (`tools/button_sim.py`)

- 펌웨어의 전송 규칙(큐, 재전송, `boot`·`seq`, `age_ms`, 버림)을 Python으로 똑같이 구현한 **참조 구현**이다. 펌웨어와 동작이 다르면 둘 중 하나가 틀린 것이다.
- 다른 계층이 버튼 없이 쓴다.

| 명령 | 하는 일 |
| --- | --- |
| `press [--held-ms 800]` | 한 번 누름 |
| `press --repeat 10 --interval 0.1` | 연타 |
| `press --dup` | 같은 `seq`를 두 번 보냄(서버 중복 거르기 시험) |
| `reboot` | `boot`를 올리고 `seq`를 1부터 |
| `heartbeat [--battery 15 --rssi -80]` | heartbeat 한 번 |
| `run --buttons buttons.json` | 여러 버튼을 띄워 heartbeat를 계속 보냄(교관 화면 시험) |

- 토큰은 인자 또는 `server/.env`의 `BUTTON_TOKENS`에서 읽는다.

### 8.3 펌웨어 시험 (실물)

| 시험 | 방법 |
| --- | --- |
| 지연(빠름) | 펌웨어가 시리얼 로그에 "뗌 → 응답" 왕복 시간을 남긴다. 100번 눌러 분포를 본다 |
| 지연(정확) | 휴대폰 슬로모션(240 fps)으로 버튼과 가짜 서버 `GET /` 화면을 한 화면에 찍는다. 손가락이 떨어진 프레임 → 화면이 하얘진 프레임 수로 잰다. 같은 방법으로 버튼과 AR 폰 화면을 함께 찍으면 I5 전체 지연(L2 측정)도 된다 |
| 중복 | 가짜 서버 `--drop-response 0.3` 상태로 200번 누른다 |
| 재접속 | 공유기를 껐다 켠다. 가짜 서버를 `--down-after`로 멈춘다 |
| 배터리 | 배터리와 BAT+ 사이에 멀티미터를 넣어 대기·깊은 잠 전류를 잰다. 완충 후 heartbeat 기록으로 `battery_pct`가 떨어지는 곡선을 얻는다 |
| 설정 | 새 보드에 `button_config.py`를 처음부터 돌린다. 틀린 토큰을 넣어 본다 |

### 8.4 CI

- `firmware.yml`이 빌드가 되는지, `tools/tests`(sim ↔ fake_server, 스키마 검사)가 통과하는지 본다.
- 실물 시험은 CI에 없다. 결과는 `out/button-test/`에 남기고 HANDOFF에 요약한다.

## 9. 검수 기준

| # | 항목 | 기준 | 시험 |
| --- | --- | --- | --- |
| B1 | 지연(대기 상태) | 뗌 → 서버 도착 p95 ≤ 150 ms, 최대 ≤ 300 ms (100회). 전체 목표 `buttons.max_latency_ms`(500 ms)에서 서버·폰 몫을 남긴다 | 8.3 슬로모션 |
| B2 | 왕복 | 뗌 → 응답 p95 ≤ 250 ms (100회). 서버 쪽에서는 다음 요청의 `prev_rtt_ms`로도 본다 | 8.3 시리얼 로그, 서버 기록 |
| B3 | 깊은 잠 뒤 첫 누름 | 서버 도착 ≤ 3 s, `age_ms`가 실제와 ±100 ms 안 | 8.3 슬로모션 |
| B4 | 중복 없음 | 응답 끊김 30%에서 200회 → 서버가 새 누름으로 처리한 수 정확히 200, 잃음 0 | 8.1 `--drop-response` |
| B5 | 재부팅 뒤 | 전원을 껐다 켠 직후 첫 누름이 새 누름으로 처리됨(옛 `seq`와 겹쳐도) | 8.1 |
| B6 | 연타 | 0.1초 간격 10회 → 10개가 `seq` 순서대로 서버 도착, 잃음 0 | 8.1 |
| B7 | 끼임 | 10초 눌러 둠 → 정확히 1번 전송, `held_ms` = `max_hold_ms` | 8.1 |
| B8 | 재접속 | 공유기가 다시 켜진 뒤 15 s 안에 heartbeat 재개 | 8.3 |
| B9 | 대기 전류 | modem sleep 평균 ≤ 30 mA, 깊은 잠 ≤ 100 µA (보드 전체) | 멀티미터 |
| B10 | 사용 시간 | 1000 mAh 완충 → 대기 + 30초 heartbeat + 분당 1회 누름으로 ≥ 24시간 | heartbeat 기록 |
| B11 | 배터리 표시 | `battery_pct`가 멀티미터 전압을 표로 바꾼 값과 ±10%p 안. 20% 아래에서 주황 | 멀티미터 |
| B12 | 설정 | 새 버튼 하나 설정 ≤ 2분. 토큰·비밀번호가 시리얼 출력에 없음. 틀린 토큰이면 설정 오류 모양 | 8.3 |
| B13 | 현장 | 설치한 모든 버튼이 교관 화면에서 "방금 눌림", 설치 자리 RSSI ≥ `rssi_warn_dbm` | 흐름 3a |
| B14 | 참조 일치 | `button_sim.py`와 펌웨어가 같은 고장 주입에서 같은 요청 순서(`boot`, `seq`, 재시도 횟수)를 낸다 | 8.1 로그 비교 |

## 10. 미결정

| # | 항목 | 지금 생각 | 정할 때 |
| --- | --- | --- | --- |
| U1 | 보드 최종 | XIAO ESP32C3. 구하기 어렵거나 B9를 못 맞추면 XIAO ESP32C6 | 첫 보드로 B1·B9 측정 후 |
| U2 | 자동 light sleep | 배터리가 10배쯤 오래가지만 응답 지연과 깨어남이 불안정할 수 있다. 기본은 modem sleep | B1·B9를 두 방식으로 재서 |
| U3 | 펌웨어 언어 | Arduino C++. CI 빌드 길이 막히면 MicroPython(미리 빌드된 펌웨어를 올리고 `.py`만 복사, 개발 PC에서 컴파일 없음)이 대안이다. 대신 깨어남이 느리고 절전 제어가 덜 세밀하다 | 3.7의 1안·2안 시도 결과로 |
| U4 | 개발 PC 빌드 | 1안(직접) → 2안(WSL2) 순서로 시도 | 첫 작업일 |
| U5 | Web Serial로 올리는 페이지 | 저장소에 정적 페이지로 둘지. Python이 되면 필요 없다 | U4 뒤 |
| U6 | 휴대폰으로 설정(버튼이 자체 Wi‑Fi를 열고 설정 페이지) | 처음에는 USB 시리얼만. 학교마다 공유기를 바꾸게 되면 추가 | 시연 뒤 |
| U7 | 서버 주소 | DHCP 예약 IP. mDNS(`firedrill.local`)는 노트북 쪽 설정이 늘어 보류 | L2와 함께 |
| U8 | 누르고 있기 판정 위치 | **정함(INTERFACES v1)**: `held_ms`를 판정에 쓴다. L5가 수도·손잡이 최소 누름(`interact.button_handle_min_hold_s` 등)과 비교한다. 그래서 `held_ms`는 실제 누른 시간을 정확히 보내야 한다(B7) | 끝남 |
| U9 | 케이스 | 정션박스 가공 vs 3D 출력 | 부품 받은 뒤 |
| U10 | 부저 | 넣지 않는다. 밤 연출 중 LED가 안 보인다는 의견이 나오면 추가 | 첫 리허설 뒤 |
| U11 | 버튼 수와 대상 | 7~9개 + 여분. 시나리오가 정해지면 확정 | L1 시나리오 뒤 |
| U12 | 평문 HTTP | 훈련용 닫힌 공유기(WPA2)라 받아들인다. 토큰이 망 안에서는 보인다 | 승인 때 |

## 11. 인터페이스 변경 요청

초안(v0.1)의 요청 1~8과 U8은 **INTERFACES v1(커밋 02c9e6e)에 모두 반영됐다.** 이 문서는 v1의 이름과 모양을 따른다.

| 초안 요청 | v1 반영 |
| --- | --- |
| 1 `boot`, 중복 키 `(button_id, boot, seq)` | I5 |
| 2 `age_ms`, `buttons.max_press_age_ms` | I5 (`reason: too_old`) |
| 3 heartbeat `boot`, `uptime_s` | I5 |
| 4 heartbeat 응답 `heartbeat_s`, `stay_awake` | I5 |
| 5 `BUTTON_TOKENS`(`btn_id:token,...`), 401 `bad_token` | 공통 규칙 |
| 6 지연 시작점 = 뗀 순간(또는 상한 도달) | I5 |
| 7 `routed: false`의 `reason` | I5 (값 이름은 v1: `unpaired`, `no_active_run`, `debounced`, `device_offline`, `too_old`, v1.1에서 `ambiguous`) |
| 8 설정 키 | 설정 키 표 (`buttons.max_press_age_ms`, 펌웨어 키 `button.max_hold_ms`) |

v1에서 더해진 것도 따른다: press 응답의 `press_id`, press 본문의 `prev_rtt_ms`(L2 요청).

**남은 차이: 없음.** 펌웨어 안 수치(`button.*`, 5.4)는 L3 안에만 두고, INTERFACES 표에는 `button.max_hold_ms`만 올린다.

## 참고 자료

- [Seeed Studio XIAO ESP32C3 시작하기](https://wiki.seeedstudio.com/XIAO_ESP32C3_Getting_Started/): 배터리 충전, 깊은 잠 약 44 µA, 모드별 전류
- [ESP-IDF: ESP32-C3 Wi‑Fi 저전력 모드](https://docs.espressif.com/projects/esp-idf/en/latest/esp32c3/api-guides/low-power-mode/low-power-mode-wifi.html): DTIM별 modem sleep·자동 light sleep 평균 전류
- [esptool 문서 (ESP32-C3)](https://docs.espressif.com/projects/esptool/en/latest/esp32c3/): `write-flash`, 오프셋
- [WebSerial ESPTool](https://github.com/Jason2866/WebSerial_ESPTool): 브라우저로 올리기(대안)

> 12/17: INTERFACES **v1.2**에 맞춰 본문을 고쳤다. 무엇이 바뀌었는지는 INTERFACES "v1.2에서 정한 것"에 있다.
