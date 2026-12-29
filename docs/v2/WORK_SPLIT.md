# 1인 체제 작업 분담 (사람 1명 + Claude + Codex)

> 12/22 작성, 승인 전 초안. Claude와 Codex가 두 차례 상의해 합의한 안이다. 승인하면 `TEAM.md`의 4인 분배(A·B·C·D)를 대신한다. 경계(I1~I15)와 계층 명세의 내용은 바꾸지 않는다.

## 1. 누가 무엇을

| 담당 | 맡는 것 | 이유 |
| --- | --- | --- |
| **Claude** | L4 폰 앱, L5 훈련 엔진, 전체 통합 | 둘 다 Unity이고 같은 실행 흐름을 고친다. 이 PC에서 Unity는 한 번에 하나만 돌릴 수 있다 |
| **Codex** | L1 맵 편집기, L2 서버, L3 버튼 펌웨어, L6 웹 화면, 평가 기준 Python(`ref_eval.py`, 표준 로그) | 모두 서버와 맞물리고 Unity 없이 시험할 수 있다 |
| **사람** | 결정과 승인, 부품 구매·납땜·설치, LiDAR 스캔, S26 착용 확인, PR 병합 | AI가 할 수 없다 |

평가기는 일부러 나눴다. Codex가 Python 기준을, Claude가 C# 평가기를 각자 명세에서 만들고 결과를 맞춰 본다.

## 2. 첫 시연 범위

- 공간: 교실 하나 → 복도 → 계단실 출구. 낮 시나리오 하나.
- 버튼 3개: 경보기, 수건, 수도. 여분 1개. 문에는 붙이지 않는다(12/28).
  - 수건이 없으면 짙은 연기를 지날 때 "코·입 보호"가 반드시 0점이 되고, 수도가 없으면 만점이 안 나온다. 그래서 더 줄이지 않는다.
  - 다음에 더한다면 엘리베이터다. 엘리베이터와 소지품은 버튼이 없으면 자동으로 "잘함"이 된다. 레포트를 읽을 때 주의한다.
- 맵: 편집기에서 손으로 그려 먼저 완주한다. 실제 스캔 변환은 표본 파일이 생긴 뒤에 붙인다. 최종 목표에서는 빼지 않는다.
- 뒤로 미룸: 밤 연출, 반 통계, 인쇄, 긴 복도 자동 나누기, 절전·24시간 배터리.
- `PRIORITY.md`(12/18)와 다른 점: 버튼 7~9개 → 4개, 스캔 변환기는 편집기 뒤로.

## 3. 작업 꾸러미

꾸러미 하나가 PR 하나다. `U/` = `unity/Assets/FireDrill/`, `S/` = `server/app/`, `C/` = `contracts/`.

| 번호 | 꾸러미 | 담당 | 브랜치 | 주로 고치는 곳 | 먼저 끝날 것 | 통과 조건 |
| --- | --- | --- | --- | --- | --- | --- |
| 01 | 저장소 규칙 정리, 부품 주문, 스캔 앱 찾기 | 사람 | - | GitHub 설정, 실물 | - | 4절 |
| 02 | 폰 1단계 정리·병합 | Claude | `v2/c-phone` | `U/Platform/Mobile/` | - | EditMode·PlayMode 전부 통과 |
| 03 | 맵 초안 형식(I2) 확정 | Codex | `v2/d-draft` | `C/schemas/floor_map_draft.schema.json`, `C/examples/` | - | 정상·오류 표본 시험, 사람 승인 |
| 04 | 평가 기준과 새 표준 로그 3종 | Codex | `v2/d-golden` | `C/tools/ref_eval.py`, `gen_golden.py`, `C/golden/` | - | 기존 3종 그대로, 새 기대값은 사람 승인 |
| 05 | 훈련 수명·중단·추적(I13·I14) | Claude | `v2/d-flow` | `U/Runtime/Flow/`, `Bootstrap` | 02 | 준비·시작·초기화, 추적·망 상실 시험 |
| 06 | 맵 검사·저장·내려받기(I3·I4) | Codex | `v2/a-maps` | `S/maps.py`, `db.py`, `C/tools/ref_floor_map.py` | 03 | 버전 불변, C# 변환 결과와 일치 |
| 07 | 버튼 의도·문 통과·C# 평가(I7~I9) | Claude | `v2/d-interact` | `U/Runtime/Interact/`, `U/Core/Evaluation/` | 04, 05 | 표준 로그 6종이 Python 기준과 일치 |
| 08 | 세션·run·맵 잠금(I8·I9·I12) | Codex | `v2/a-runs` | `S/runs.py`, `db.py` | 06 | 동시 시작·취소·재전송, 기존 시험 통과 |
| 09 | 폰 맵 목록·캐시·정렬(I4·I13) | Claude | `v2/c-maps` | `U/Runtime/Net/`, `U/Platform/Mobile/` | 02, 06 | 실제 서버에서 받아 정렬 |
| 10 | 버튼 짝·중계·ack·교관 API(I5·I6·I11) | Codex | `v2/a-buttons` | `S/buttons.py`, `devices.py` | 08 | 가짜 버튼·폰으로 중복·연타·ack 시험 |
| 10s | 연기 값 중계(I15, 12/29 추가) | Codex | `v2/a-smoke` | `S/smoke.py`, `devices.py`, `scripts/fake_smoke.py` | 10 | 가짜 계산기·폰으로 넘기기·재연결, 버튼 지연 그대로 |
| 11 | 앱 셸·학생 번호·세션·결과 전송, 연기 값 받기(I15) | Claude | `v2/c-session` | `U/Platform/Mobile/`, `ServerClient.cs` | 05, 08, 09, 10s | 연속 2회 훈련, 재전송, 가짜 계산기의 값이 엔진 경계까지 옴 |
| 12 | 버튼 펌웨어·버튼 흉내(I5) | Codex | `v2/a-firmware` | `firmware/button/` | - | 빌드, 재시도·재부팅 시험 |
| 13 | 폰 버튼 수신 → 의도 → ack | Claude | `v2/c-buttons` | `U/Platform/Mobile/`, `U/Runtime/Net/` | 07, 10, 11 | 수건 의도 2개에 ack 1번, 실제 서버 PlayMode |
| 14 | 맵 편집기(손으로 그리기, 다시 열기) | Codex | `v2/b-editor2` | `S/static/map_editor/`, `S/mapdraft/to_building.py` | 03, 06 | 빈 맵 → 저장, JS·Python 좌표 일치 |
| 15 | 레포트 API·재평가(I9·I10) | Codex | `v2/a-reports` | `S/reports.py` | 04, 08, 10 | 스키마 통과, 재평가 일치 |
| 16 | 교관 화면·개인 레포트(I10·I11) | Codex | `v2/b-staff` | `S/static/staff.*`, `reports.*` | 10, 15 | 버튼 짝 설정, 비상 중단, 결과 조회 |
| 17 | 실제 스캔 변환기(I1·I2) | Codex | `v2/b-scan` | `S/mapdraft/readers/` | 03, 14, 실제 표본 | 실제 파일 → 쓸 수 있는 초안, 실측 대조 |
| 18 | 설치·착용 보행 최종 확인 | 사람 | - | 현장 | 12~17 | 스캔부터 레포트까지 완주 |

기존 PR #12(버튼)와 #18(웹 미리보기)은 합치지 않는다. 입력 처리, 표본 JSON, 화면 배치만 참고하고 새로 만든다.

### 단계

| 단계 | Claude | Codex | 끝나면 볼 수 있는 것 |
| --- | --- | --- | --- |
| 0 준비 | 02 | 03 → 04 | 승인할 표준 로그 3종 |
| 1 기반 | 05 → 07 | 06 → 08 | PC 자동 훈련 결과, 서버에 저장된 맵 |
| 2 폰과 서버 | 09 → 11 | 10 → 10s → 12 | 폰이 맵을 받아 정렬하고, 버튼 신호가 서버에 남는다 |
| 3 첫 완주 | 13 | 14 → 15 | 손으로 그린 맵에서 버튼을 눌러 훈련하고 결과가 나온다 |
| 4 시연 화면 | 실기 결함 수정 | 16 | 착용 보행부터 웹 레포트까지. **시연 가능한 상태** |
| 5 최종 | 통합 확인 | 17 | 실제 스캔으로 시작해 레포트까지 |

## 4. 사람이 먼저 할 일

1. **버튼 부품 주문**: 이미 샀는지부터 확인. 4개 + 여분 1개. 보드 하나가 먼저 오면 12번을 앞당긴다.
2. **스캔 앱 찾기**: LiDAR 기기로 교실과 복도를 한 파일(JSON 또는 USDZ)로 내보내는 앱. 문 폭 하나를 줄자로 재 둔다.
3. **저장소 규칙**: 지금 `v2/main`은 승인 1명과 코드 소유자 승인을 요구한다. 혼자서는 자기 PR을 승인할 수 없어 매번 관리자 우회를 써야 한다. 승인 요구를 끄고 PR과 CI(`python-contracts`)만 필수로 두기를 권한다.

## 5. 두 AI의 규칙

- **파일 주인**: `unity/Assets/FireDrill/`은 Claude. `server/`, `firmware/`, `contracts/`는 Codex. 계약(`contracts/schemas/`, `INTERFACES.md`)을 바꾸는 PR은 반드시 상대가 검토한다.
- **짝 파일**: `ref_floor_map.py` ↔ `FloorMapConverter.cs`, `schemas.py` ↔ `ServerClient.cs`, `ref_eval.py` ↔ `Evaluator.cs`. 입력·출력·판정·좌표가 달라지면 고치기 전에 "I번호 / 경로 / 전후 / 공통 표본"을 상대에게 알리고, 양쪽 시험이 맞은 뒤 병합한다.
- **순서대로**: `factory.py`와 `db.py`를 고치는 PR은 한 번에 하나만 연다.
- **검토**: 상대 AI가 커밋 SHA, 찾은 문제, 시험 결과, 확인 못 한 것을 PR 본문에 적는다. Unity는 CI가 없으니 로컬 결과를 적는다.
- **작업 폴더**: Codex는 자기 worktree에서만 일한다. `server/.env`와 `out/sources`(연락처)는 넘기지 않는다.
- 병합은 사람이 한다.
