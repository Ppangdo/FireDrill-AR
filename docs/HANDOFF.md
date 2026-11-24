# 인수인계 (2026-11-12)

다른 AI(ChatGPT/Codex 등)나 새 팀원이 이 저장소만 보고 이어서 작업할 수 있도록 정리한 문서다.
지침은 `AGENTS.md`, 명세서는 `docs/SPEC.md`, 계약은 `contracts/README.md`.

## 스마트폰 AR 개발 재개 지점 (2026-11-24)

- 작업 브랜치: codex/mobile-foundation. 기준 커밋 867f322. 로컬 작업 폴더는 저장소 루트 기준 out/mobile-foundation. 별도 PC에서는 이 브랜치를 체크아웃해야 한다. stage8/polish의 미커밋 Unity 수정은 이 기준에 포함되지 않았다.
- 요구사항은 SPEC.md의 11/22 확정 조건, 일정·실기 게이트·모듈 설계는 MOBILE_AR_PLAN.md 참조. 최종 시연은 S26 Ultra 한 대를 수동 케이스에 착용하고 마커 없이 실제 층을 정렬한다.
- 구현: GameFlow에 PauseReason 집합을 도입했다. 서버 연결 복구는 ServerDisconnected만 해제한다. 중복 해제와 겹친 두 사유의 해제 순서, Abort 후 늦은 통지를 EditMode 테스트로 고정했다. 기존 PausedChanged는 전체 상태 전이만 통지하며 기존 실행 로그 형식은 유지한다.
- BuildingRoot 1차: SceneBuilder가 원래 만드는 BuildingView 루트를 재사용한다. 정적 구조물·표지판·문 경첩은 로컬 좌표로 생성/애니메이션한다. 기물 초기화·내려놓기·거리 판정은 이 루트를 통해 건물↔월드 변환한다. 이동+회전한 부모 아래에서 생성한 뒤 재정렬해도 닫힌 문 손잡이와 구역 바닥 충돌이 일치하는 PlayMode 테스트를 추가했다.
- 검증: 앞선 정지 사유 커밋 EditMode 110/110. 이번 Runtime과 PlayMode 테스트 어셈블리는 Unity Bee 응답 파일과 Roslyn으로 컴파일 확인했다. PlayMode 재시도는 라이선스 오류 198(out/root-play.log)로 테스트 시작 전 중단됐다. 라이선스 활성화 후 AGENTS.md의 PlayMode 명령부터 재실행한다.
- 동적 정렬: NPC 이동·경로·구역·거리와 화재·연기·공간 음원·분사선을 건물 루트에 연결했다. NPC 이름표는 월드 카메라를 향한다. 동적 재정렬 테스트를 추가했고 Runtime·PlayMode 어셈블리는 Roslyn 컴파일 성공. Unity 실행은 out/dynamic-play.log에서 라이선스 198로 중단됐다.
- 다음: 라이선스 활성화 뒤 전체 PlayMode 재실행. 카메라용 BuildingView.ToBuildingPose 및 선택적 IAimSource 분사 경로까지 구현. 손 광선 유실 시 분사 중단, PC는 중앙 광선 유지. 두 경로와 회전·이동 루트 자세 역변환 테스트를 추가했다. 이번 Runtime/PlayMode 컴파일 성공, 실행은 aim-play.log 라이선스 198. 다음 구현은 실제 모바일 플랫폼 어댑터에서 추적 프레임의 pose/시각/유효성을 넘기고 정지 사유와 연결하는 단계다. PC 브랜치 병합 시 Bootstrap·상호작용 변경 대조 필요.
- 모바일 추적 입력 뼈대: TrackedBuildingSpace는 세션별 단조 나노초 시각과 월드 카메라 자세를 받아 건물 좌표로 제공한다. 추적 상실 후에는 새 프레임과 정렬 확인이 모두 필요하다. Bootstrap은 추적·정렬 정지 사유를 한 번에 갱신하고, 정지 중 구역·자세 샘플 및 탈출 판정을 보류한다. Runtime과 PlayMode 어셈블리는 Roslyn으로 컴파일했다. 새 복구 테스트는 Unity 라이선스 오류 198로 실행 전 중단(out/tracking.log).
- 다음 연결 지점: 실제 모바일 플랫폼에서 ARCore 세션마다 TrackedBuildingSpace를 생성해 Space로 노출한다. 촬영 시각과 대응하는 자세를 Observe에 전달하고 프레임 중단·추적 상실 시 LoseTracking을 호출한다. A·B 정렬 및 독립 문틀 교관 확인 뒤 ConfirmAlignment를 호출한다. 현재 이 공급자와 화면은 아직 없고 S26 APK 실측 전이다.
- 남은 실기: 케이스 확보, 0단계 광학/중단·자세, 0b 손 깊이 실험. 모바일 카메라·렌즈·손 추론은 아직 미구현이다. 기존 마커 APK는 이 검수에 사용하지 않는다.
## 한 줄 요약
명세서 15장의 0~7단계를 모두 끝내 main에 병합했다. **PC 데모는 처음부터 끝까지(시작 화면 → 튜토리얼 → 화재 → 결말 → 리포트) 자동 테스트로는 돈다.** 남은 것은 8단계(사람이 직접 플레이하며 다듬기)다. 마감은 2026-12-18.

## 진행 상황
| 단계 | 내용 | PR | 테스트 (완료 시점 누적) |
| --- | --- | --- | --- |
| 0 계약 | JSON 스키마, 데모 설정, 표준 로그 3종, 참조 평가기·화재 모델, CI | #1 | Python 27, EditMode 9 |
| 1 Core | ZoneGraph, FireEngine(참조 모델과 오차 5e-7), Exposure, EventLog, Evaluator | #2 | EditMode 84, Python 28 |
| 2 서버 | REST·DB(SQLite), LLM 중계(가짜/Claude, 대체 응답), WebSocket 중단, 요원 화면 | #3 | Python 91 |
| 3 걸을 수 있는 데모 | Bootstrap, 씬 코드 생성, PC 조작, GameFlow, 로그 기록, 서버 연결, PC 빌드 | #4 | EditMode 99, PlayMode 5 |
| 4 화재 데모 | 실제 화재 엔진, FED·신체 효과, 아이템·문·소화기, 연기·불·소리(임시) | #5 | EditMode 103, PlayMode 9, Python 93 |
| 5 리포트 | 리포트 화면(UI Toolkit), 서버 리포트 10초 제한, 문장 틀 대체 | #6 | EditMode 106, PlayMode 13 |
| 6 NPC | NpcBrain(캐시→서버→예비 대사), NpcAgent 이동·행동, 캐시 생성기 | #7 | PlayMode 17 |
| 7 튜토리얼·UI | 대화, 시작 안내·HUD·결말·중단 화면, Boot→Report 전체 흐름 | #8 | EditMode 106, PlayMode 20, Python 94 |
| **8 다듬기** | **아직 시작 전** | — | — |

각 단계의 자세한 변경은 해당 커밋 메시지(`git log --format=%B <커밋>`)에 있다.

## 다음 할 일: 8단계 (다듬기)
완료 판정은 명세서 15.4: ① 자동 테스트 전부 통과 ② 서버를 켜고 한 번, 끄고 한 번 끝까지 플레이 ③ 16.13 시연 체크리스트 통과 ④ 노트북에서 평균 60fps.

**가장 먼저 할 것: 사람이 직접 플레이해 보기.** 지금까지는 자동 플레이와 스크린샷으로만 확인했다. 새 화면을 손으로 눌러 본 사람은 아직 없다.

1. 서버 실행 (AGENTS.md "서버 실행"), PC 빌드 또는 Unity 에디터에서 Play.
   - 에디터: `Assets/FireDrill/Scenes/Bootstrap.unity`를 열면 Hierarchy에 `Bootstrap` 하나만 있다. "No cameras rendering"은 Play 전이라 정상이다. Game 탭을 16:9로 두고 ▶ → 참가자 코드(예: `T01`) → "요원 확인 · 훈련 시작" → 화면 클릭으로 마우스 잡기.
2. 16.13 모범 플레이·실패 플레이를 해 보고, 체크리스트 9개 항목을 확인한다.
3. 어색한 점은 스크린샷과 함께 기록 → AI가 `runtime.json`·`fire.json` 수치나 코드를 고친다.
4. 에셋 교체(아래 "사람이 할 일"), 60fps 측정 → 필요하면 AI가 최적화.

## 사람만 할 수 있는 일
| 일 | 넣는 곳 | 시점 |
| --- | --- | --- |
| 한글 글꼴 `NotoSansKR-Regular.ttf` (없으면 맑은 고딕으로 대체됨) | `unity/Assets/FireDrill/Fonts/` | 시연 전 |
| 소리 6종 (`fire_crackle`, `alarm`, `cough`, `breath_fast`, `door_hot`, `extinguisher` .wav, CC0) | `unity/Assets/FireDrill/Audio/` | 8단계 |
| 불·연기 이펙트, NPC 캐릭터 모델 (선택) | `unity/Assets/FireDrill/Prefabs/{kind}.prefab` | 8단계 |
| 행동요령 근거 원문 10개 (국민재난안전포털 기준, 소방청 대조) | `Config/evaluation.json`의 `rules.*.quote` | 리포트 시연 전 |
| 판정 기준(30·60초, 자세 80% 등) 지도교수 확인 | `Config/evaluation.json` `thresholds` | 8단계 |
| 튜토리얼 대본·NPC 이름·말투 검토 (현재 민지·준호 임시) | `Config/dialogue.json`, `scenario.json` `npcs` | 8단계 |
| Anthropic API 키 발급 → `server/.env`, 실제 NPC 캐시 생성 후 검토 | `server/.env`, `scripts/build_npc_cache.py --mode claude --overwrite` | 시연 전 |
| Quest 3 확보 여부 (기한 11/24, 없으면 PC 데모만). Quest 2는 확보함 → 아래 "Quest 2" | — | 결정 필요 |
| Quest 2 개발자 모드 켜기 (developers.meta.com 조직 생성 → 앱에서 개발자 모드 → 헤드셋에서 USB 디버깅 허용) | 헤드셋·Meta 계정 | Quest 빌드 전 |
| 실제 훈련 건물 확정 시 평면 → 구역 그래프 | `Config/zone_graph.json` (+ 시나리오·플레이 스크립트 id) | 12/18 이후 가능 |

바꿀 수 있는 값과 바꾸는 방법은 명세서 17장 표에 있다.

## Quest 2 (2026-11-21 확보)
- 상태: 중고 기기를 초기화하고 팀 계정으로 설정을 마쳤다. PC Meta Horizon Link 앱으로 Quest Link(케이블) 연결을 확인했다.
  - 지금 케이블은 USB 2.0이라 경고가 뜨지만 동작한다. 화질·지연을 위해 USB 3.0(5Gbps 이상, 3m) C 케이블을 권장한다.
  - Air Link는 PC와 헤드셋 모두 5GHz Wi‑Fi일 때만 쓸 만하다. 개발 PC는 현재 2.4GHz에 연결돼 있다.
- 미완료: 개발자 모드·adb 인식, Unity Android Build Support 모듈 설치.
- 명세서(Quest 3 전제)와 다른 점. 기능 지원 여부는 Meta 기기 사양 기준이고, 기기에서 직접 확인한 것은 Link뿐이다.

  | 기능 | Quest 3 (명세서 전제) | Quest 2 |
  | --- | --- | --- |
  | 패스스루 | 컬러 | 흑백(저해상도). Passthrough API는 지원 |
  | 깊이 기반 가림 (Depth API) | 지원 | 불가 (깊이 센서 없음) |
  | MR Utility Kit 장면 | 자동 스캔 + 장면 메시 | 수동 공간 설정(벽·가구 상자)만, 장면 메시 없음 |
  | 공간 앵커 | 지원 | 지원 |
  | 손 추적 | 지원 | 지원 (정확도는 낮음) |
  | Link로 PC VR 실행 | 지원 | 지원 (확인함) |
- 프로젝트에 미치는 영향: 지금 PC 데모는 평면 화면 앱이라 Link를 켜도 VR로 보이지 않는다. 헤드셋에서 보려면 XR(OpenXR/Meta XR) 패키지를 넣어야 하는데, 현재 범위 규칙("Quest 패키지는 넣지 않는다")을 바꾸는 일이라 사람이 결정한다.

## 알아 둘 것
- **LLM 공급자**: 서버는 Anthropic(Claude) API를 쓴다 — NPC `claude-haiku-5-5`, 리포트 `claude-sonnet-5-5` (`server/app/llm.py`). 다른 공급자로 바꾸려면 이 파일과 `server/prompts/`를 고치고 `LLM_MODE`에 항목을 추가한다(계약은 그대로). 키가 없으면 `fake`로 모든 기능이 돈다.
- **평가는 클라이언트(Unity Core)가 한다.** 서버는 저장·LLM 문장·비상 중단 전달만 한다. LLM은 점수를 바꾸지 않는다.
- **참조 모델**: `contracts/tools/ref_eval.py`, `ref_fire.py`가 C# 구현의 기준이다. 평가 규칙이나 화재 공식을 바꾸면 둘 다 고치고 테스트로 일치를 확인한다.
- **화재 튜닝 목표**: 북쪽 복도 40초·중간 70초에 연기층 1.65 m 아래, 남쪽 150초까지 위 유지. `scenario.json` `tuning_targets`에 있고 CI가 확인한다.
- **개발 PC 제약**: Windows 스마트 앱 컨트롤 (AGENTS.md 참고). Unity를 열 때 `Unity.Properties.SourceGenerator.dll` 차단 알림이 뜰 수 있는데, 지금까지 빌드·테스트에는 영향이 없었다.
- **Unity 버전** 6000.6.8f1은 LTS가 아닐 수 있다. Quest 단계에서 Meta XR SDK 지원 버전을 확인한다.
- **인수인계 시점의 작업 폴더**: 누군가 Unity 에디터를 열면서 `unity/ProjectSettings/`의 일부 파일(GraphicsSettings, QualitySettings, PackageManagerSettings, URPProjectSettings)이 바뀌었고, 이 변경은 커밋하지 않았다. 의도한 변경인지 확인한 뒤 커밋하거나 되돌린다.

## ChatGPT(Codex)로 이어서 작업하는 방법
1. **저장소 연결**: ChatGPT의 Codex에 GitHub 계정을 연결하고 `Ppangdo/FireDrill-AR`(private) 접근을 허용한다. Codex는 `AGENTS.md`를 자동으로 읽는다.
   - 로컬 Codex CLI라면 `C:\dev\FireDrill-AR`에서 실행한다. 개발 PC의 제약은 그대로 적용된다.
   - 클라우드에서 돌리면 Unity가 없으므로 Python 테스트·서버 작업만 가능하다. Unity 작업은 개발 PC에서 한다.
2. **첫 요청 예시**:
   > `AGENTS.md`, `docs/HANDOFF.md`, `docs/SPEC.md`를 읽고 현재 상태를 요약해 줘. 그다음 8단계를 시작하자. 내가 직접 플레이한 피드백은 아래와 같아: …
3. **채팅만 쓰는 경우**: `docs/HANDOFF.md`, `docs/SPEC.md`, `AGENTS.md`를 첨부하고 시작한다. 코드는 필요한 파일만 붙인다.
4. 작업 규칙은 지금과 같다: 단계 브랜치 → 테스트 통과 → PR → main 병합. 계약을 바꾸면 `docs/SPEC.md` 14장도 같이 고친다.

## 결정 기록 위치
- 확정된 결정과 바꾸는 곳: `docs/SPEC.md` 12장("결정됨" 표), 17장
- 구현 중 확정된 세부 사항: `docs/SPEC.md` 부록 A
- 각 단계의 판단 이유: 커밋 메시지
