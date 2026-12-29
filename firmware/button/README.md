# FireDrillButton · I5 훈련용 버튼

XIAO ESP32C3 후보용이다. 보드, 핀, 저항, 배터리 곡선, 절전 전류와 지연은 **실물 확인 전**이다. 실제 소방 설비에 연결하지 않는다.

## 만들기

| 보드 | 배선 |
| --- | --- |
| D2 / GPIO4 | 60 mm 스위치 NO와 GND, GPIO4에서 3V3로 100 kΩ 풀업 |
| D1 / GPIO3 | 스위치 뒤 BAT+와 GND 사이 220 kΩ 두 개의 중간점 |
| D3·D4·D5 / GPIO5·6·7 | 공통 음극 RGB의 R·G·B에 각각 330 Ω~1 kΩ 직렬, 음극은 GND |
| BAT+ / BAT− | 보호 회로가 있는 1S 3.7 V LiPo 1000 mAh 이상, 양극에 전원 스위치 |

극성과 절연을 확인하고 외장 안테나를 연결한다. 케이스에 훈련용 표시와 버튼 ID를 붙인다.

## 올리기와 설정

저장소 루트 기준이다. CI의 FireDrillButton 산출물에서 `FireDrillButton.merged.bin`을 꺼낸다. 별도 빌드는 esp32 3.2.1과 ArduinoJson 7.4.2가 있는 환경에서 `python firmware/button/tools/build.py`로 한다. 파일명과 기본 파티션 배치는 **첫 CI 빌드 확인 전**이다.

1. USB 데이터 케이블로 연결한다. 아래 예의 COM5와 파일 경로를 맞춘다. 도구는 병합 이미지의 0x9000~0xDFFF NVS를 보존하며 다른 배치는 거부한다. 전체 지우기를 하면 부팅 번호가 사라지므로 기존 ID를 재사용하지 않는다.
2. `firmware/button/config/site.example.json`을 같은 폴더의 `site.local.json`으로 복사한다. 닫힌 2.4 GHz WPA2 망, 격리 해제, 서버 고정 주소(끝에 / 없음)를 쓴다. DHCP면 IP 세 칸은 비운다. `server/.env`의 BUTTON_TOKENS에 해당 ID가 있어야 한다. HTTP는 평문이다.
3. 서버를 켜고 다음 순서로 실행한다.

```powershell
uv run --project firmware/button/tools python firmware/button/tools/flash.py --port COM5 --bin FireDrillButton.merged.bin
uv run --project firmware/button/tools python firmware/button/tools/button_config.py --port COM5 --button-id btn_01
```

처음이면 파랑이 빠르게 깜박인다. 다시 설정할 때는 켜면서 5초간 누르거나 USB 시리얼(115200, LF)로 `setup`을 보낸다. `info`는 토큰 끝 4자만 표시한다. 4자 이하는 모두 가린다. 시험용 예시는 `set over.button.idle_sleep_s 60` → `save` → `test` → `reboot`다. 표는 기본 길이의 JSON 배열을 넣는다. 큐 용량은 기본값 이하로 설정한다. 설정은 NVS settings JSON에, boot는 별도로 저장한다.

## 설치 확인

교관 화면에서 ID와 짝을 확인한다. 훈련 시작 전에 눌러 초록 1회와 ‘방금 눌림’을 확인한다. RSSI가 −75 dBm 미만이면 위치를 바꾼다. 실제 발신기와 떨어진 곳에 낙하 방지 끈으로 고정한다. 빨강·파랑 교대는 인증·설정 오류, 빨강 3회는 누름 유실이다.

## 모의 시험

```powershell
python firmware/button/tools/fake_server.py --port 8100 --drop-response 0.3 --stay-awake
# 다른 터미널
python firmware/button/tools/button_sim.py --server http://127.0.0.1:8100 --button btn_01 press --repeat 10 --interval 0.1
uv run --project server python -m pytest firmware/button/tools/tests -q
```

두 도구는 BUTTON_TOKENS를 읽는다. 실제 버튼과 다른 시험 ID를 쓴다. 가짜 서버는 연결된 폰과 활성 짝을 가정한다. 촬영용 화면은 `http://127.0.0.1:8100/`, CSV와 흉내 상태는 `out/button-test/`에 있다. `press --dup`, `reboot`, `heartbeat --battery 15 --rssi -80`, `run --buttons buttons.json`도 지원한다. run 파일은 ID 배열(예: `["btn_01","btn_02"]`)이다. 한 ID당 흉내 프로세스 하나만 실행한다.
