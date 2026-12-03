# FireDrill-AR 개발 인수인계

2026-12-03 · 팀 우리는한다스 · 시연 목표 2026-12-18

Unity와 FastAPI로 만드는 화재 대피 훈련이다. Unity Core가 훈련 로그로 평가하고, 서버는 저장·요원 중단·Claude 문장 생성을 맡는다. 데모용 개발은 `LLM_MODE=fake`로 가능하다. 실제 Claude 검수에는 팀에서 관리하는 키가 필요하다.

## 시작할 때 확인할 기준

1. `AGENTS.md`, 해당 워크트리의 `docs/HANDOFF.md`, `docs/SPEC.md`, `contracts/README.md` 순서로 읽는다. 명세 14장이 다른 장보다 우선하며, 계약이 다르면 저장소 계약 코드가 기준이다.
2. 아래 Git 상태는 12월 3일에 로컬에서 읽은 기록이다. `origin/main`도 로컬에 저장된 원격 추적 참조다. 작업을 시작할 때 상태와 커밋을 다시 확인한다.
3. 저장소의 PC 전용 지침, 루트의 미커밋 문서에 적힌 11월 22일 스마트폰 최종 조건, 모바일 브랜치의 11월 28일 핸드헬드 시연 결정이 함께 존재한다. 시연 범위나 명세를 변경하는 결정은 사람에게 확인한다.

## 작업 위치와 보존할 변경

| 위치 | 확인한 상태 | 이어받을 내용 |
| --- | --- | --- |
| `C:\dev\FireDrill-AR` | `stage8/polish` · `867f322` · 로컬 `origin/stage8/polish`보다 1커밋 앞 | PC 상호작용·PlayMode 테스트·공통 설정 로딩·OpenXR 및 Unity 설정 수정. 미추적 `docs/MOBILE_AR_PLAN.md`, `docs/QUEST2_SETUP.md`, `mobile-door-test/`, Unity XR·Settings 파일도 있다. |
| `C:\dev\FireDrill-AR\out\mobile-foundation` | `codex/mobile-foundation` · `d3dbdd3` · 수정 및 미추적 파일 있음 | 모바일 앱과 핸드헬드 조작. 미커밋 `MobileLauncher.cs`와 메타 파일, `BuildMobile`, `FloorMapEditor`, `MobileHands` 수정에 본 앱 내 교관 등록 흐름이 들어 있다. |
| `C:\dev\FireDrill-AR\out\mobile-hands` | `codex/mobile-hands` · `26da41f` · 작업 트리 변경 없음 | 손 인식과 깊이 실험의 비교 지점. `26da41f`는 `d3dbdd3`의 조상 커밋이다. |

모바일 초기 구현 이력은 `claude/mobile-platform-7f142f` (`7dc5ec7`), `claude/mobile-floormap-6c2b96` (`74def55`), `claude/mobile-display-1a130c` (`02d2591`)에서도 확인할 수 있다. 별도 컴퓨터나 클라우드로 넘길 때는 필요한 로컬 브랜치, 미커밋 변경과 미추적 소스 파일을 각각 전달해야 한다. APK·리포트·진단 로그 등은 필요한 항목만 골라 전달하고, `server/.env`와 기기 토큰은 제외한다.

## PC 데모

- 0~7단계가 main에 병합됐다. 8단계 PC 개선 커밋 `e8bc8f6`도 로컬 `origin/main`의 PR #10 병합 커밋 `b445ccb`에 들어 있다. 루트의 로컬 `main`은 `ea19b86`에 있다.
- 8단계 개선에는 낮은 아이템 조준, 벽·닫힌 문 너머 선택 차단, 소화기 연속 분사, 가방 슬롯 교체, NPC 겹침 완화와 UI 개선이 포함된다.
- `e8bc8f6`의 당시 기록은 EditMode 107/107, PlayMode 20개와 스크린샷 테스트 2/2, Python 94/94, PC 빌드 성공이다. 로컬 배포 ZIP은 `out/FireDrill-PC-Demo-Windows-x64.zip`에 있다. 배포 ZIP을 받은 환경에서의 실행 결과는 `out/pc-release-notes.md`에 별도 확인 항목으로 남아 있다.
- 완료 판정은 명세 15.4 및 16.13을 따른다. 실제 Claude 서버 연결과 오프라인에서 각각 끝까지 플레이하고, 사람이 시연 체크리스트를 확인하며, 시연 노트북에서 연기가 가장 짙은 구간을 포함해 평균 60fps 이상인지 측정한다.

## 모바일 AR

- **최종 요구사항**은 루트 작업 사본의 `docs/SPEC.md` 개요에 있다. 갤럭시 S26 울트라 한 대, 수동 착용 케이스, 마커 없는 층 등록, 건물의 고정 모서리 A·B로 정렬하고 별도의 실제 문틀로 검수한다. 11월 28일 기록은 케이스 확보 전 핸드헬드 시연을 목표로 한다. Quest 2는 중간 실험으로 기록돼 있다.
- **최근 커밋** `d3dbdd3`에는 십자선 A·B 캡처, 터치 안내, 중단 버튼과 가방 버튼이 들어 있다. 모바일 워크트리의 `docs/mobile/{README,SPEC_MOBILE,STACK,PLAN}.md`와 그곳의 `docs/HANDOFF.md`를 함께 읽는다. 모바일 문서 묶음의 README에는 승인 전 초안이라고 명시돼 있다.
- **최근 미커밋 구현**은 본 앱(`com.firedrill.mobile`) 시작 메뉴에서 Training과 Floor registration을 제공한다. 같은 앱의 `files/floormap/`을 공유한다. 모바일 HANDOFF 기록상 컴파일 오류 0건, EditMode 171/171, PlayMode 37/37, APK 빌드와 S26 설치가 확인됐다. 실제 메뉴와 등록 화면은 사람이 확인해야 한다. 훈련은 여전히 데모 `zone_graph.json`과 임시 A–B 2.00m를 사용한다고 기록돼 있다.
- **이어갈 작업**은 모바일 워크트리에서 등록본을 훈련에 연결하는 지점을 확인하는 것이다. 저장한 지도와 A–B 길이를 읽는 경로, 시나리오에 필요한 구역·기물·NPC 참조 검사, 지도 누락 시 시작 동작을 확인한다. 이후 앱을 완전히 종료하고 다시 실행해 A·B로 정렬하고, 복도 왕복 후 정렬에 쓰지 않은 문틀의 오차를 기록한다. 11월 28일 M1 로그에는 독립 오차 측정과 앱 완전 재시작 뒤 재정렬 기록이 없다.
- **실기 확인 항목**은 핸드헬드 흐름, 손 깊이·손잡이 판정, 착용 케이스의 시야와 화면 접촉 없는 선택·중단, 추적 상실 시 훈련 시간과 입력·평가의 보류다. 루트의 `mobile-door-test/`는 별도 인쇄 마커 실험으로, 최종 무마커 시연 검수에는 해당하지 않는다.

## 개발과 검증

- Unity 6000.6.8f1과 Windows PowerShell을 사용한다. 컴파일·EditMode·PlayMode·PC 빌드 명령은 `AGENTS.md`에 있다. 동일 프로젝트를 Unity 에디터에서 연 상태라면 닫은 뒤 배치 작업을 실행한다. 모바일 빌드 진입점과 라이선스 오류 198이 발생했을 때의 Hub 실행 환경은 모바일 `docs/mobile/STACK.md` 및 `docs/HANDOFF.md`를 확인한다.
- Python 서버·계약 테스트는 저장소 루트에서 `uv run --project server python -m pytest server/tests`로 실행한다. 이 PC는 Windows 스마트 앱 컨트롤 때문에 시스템 Python 3.15와 `python -m` 진입점을 사용한다.
- 수치는 Unity Config JSON 및 `server/app/settings.py`에 둔다. 씬·프리팹은 에디터 스크립트로 만들고, `FireDrill.Core`의 UnityEngine 비참조 원칙을 유지한다. 계약 변경은 명세와 같은 커밋에 반영한다.
- 이 인수인계에서 새 빌드·테스트·기기 검사는 실행하지 않았다. 위의 결과는 해당 커밋 메시지와 로컬 작업 문서에 기록된 당시 결과다.
