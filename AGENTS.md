# FireDrill-AR — AI 에이전트 작업 지침

AR 화재 대피 훈련 플랫폼(캡스톤, 팀 우리는한다스). 코드는 AI가 구현하고 사람은 결정·기기 확인·에셋을 맡는다.
이 파일은 도구와 상관없이(ChatGPT/Codex, Claude Code 등) 이 저장소에서 일하는 AI가 먼저 읽는 지침이다.

**처음이면 순서대로 읽는다**: 이 파일 → `docs/v2/README.md` → `docs/v2/INTERFACES.md` → 자기 계층 명세서 `docs/v2/L?_*.md`(6절 바꿀 것, 8절 시험, 9절 검수 기준) → `docs/HANDOFF.md`(현재 상태). 팀 분담은 `docs/v2/TEAM.md`.

## 단일 기준 (v2)
- 지금 하는 일은 **v2**(12/11 전면 수정)다. 기준 브랜치는 `v2/main`이다. 작업 브랜치는 `v2/main`에서 따고 PR도 `v2/main`으로 낸다. `main`은 PC 데모(v1) 기록이다.
- 기준 문서는 `docs/v2/`다. 우선순위: **저장소의 계약 코드** > `docs/v2/INTERFACES.md` > 계층 명세서 `L1~L6` > `docs/mobile/`, `docs/SPEC.md`(v1).
  - `docs/v2/` 문서 머리의 "사람 승인 전 초안"은 팀 승인 절차가 남았다는 뜻이다. v2 작업에서는 그래도 `docs/v2/`를 따른다. "승인 전까지 기준은 `docs/SPEC.md`"라는 문구는 v1(PC 데모) 코드를 고칠 때에만 해당한다.
- 계약 코드: `contracts/schemas/`, `unity/Assets/FireDrill/Core/Contracts/`, `unity/Assets/FireDrill/Runtime/Contracts/`, `server/app/schemas.py`.
- **경계(I1~I15)의 경로·메시지 종류·칸 이름·값·형식은 `INTERFACES.md`와 계약 코드를 글자 그대로 따른다.** 비슷한 이름으로 바꾸거나, 칸을 빼거나 더하거나, 응답을 HTTP 오류 코드로 대신하지 않는다. 다르게 해야 하면 코드를 쓰기 전에 멈추고 사람에게 묻는다.
- 경계 변경은 혼자 하지 않는다. 계약 담당(D)에게 요청하고, `INTERFACES.md`와 계약 파일을 같은 PR에서 고친다.

## 0단계 전에는 경계 코드를 만들지 않는다
- 0단계(계약 고정, 담당 D)는 INTERFACES의 형식을 계약 코드로 옮기는 일이다. 새 스키마(`map_bundle`, `button_press`, `button_heartbeat` 등), `schemas.py` 모델(`WsObjectUsed`, `WsObjectUsedAck` 등), `Intent`의 출처 칸, `ITrainingLifecycle`·`RunContext` 껍데기, `runtime.json` 새 키(`tracking.lost_grace_s`, `network.lost_abort_s` 등)가 들어간다.
- **확인법**: `contracts/schemas/button_press.schema.json`이 없거나 `unity/Assets/FireDrill/Runtime/Contracts/`에 `ITrainingLifecycle`이 없으면 0단계가 `v2/main`에 아직 안 들어온 것이다.
- 0단계 전에는 경계에 닿지 않는 일만 한다(`docs/v2/TEAM.md` 6.2 "0단계를 기다리는 동안"). 경계 코드(I번호 경로·메시지·모델)를 직접 만들어야 하는 일이면 멈추고 사람에게 묻는다. 0단계 뒤에는 계약 코드의 모델·스키마를 import해서 쓴다. 같은 모양을 다시 정의하지 않는다.

## 현재 범위
- v2: 고등학교 한 층, 폰(Galaxy S26) 착용 AR 훈련, IoT 버튼 입력, PC 웹 맵 편집·교관 화면·레포트. 계층 L1~L6과 담당은 `docs/v2/README.md`, `docs/v2/TEAM.md`.
- 카메라 손 인식은 하지 않는다(기물은 IoT 버튼). Quest 패키지는 넣지 않는다.
- 다빈소프트(연계기업) 연동, OPC UA, 군중, 창문 구조, 음성 대화는 범위 밖.

## 일하는 순서 (AI)
1. 위 순서로 문서를 읽는다.
2. 자기 계층 명세서 6절을 작은 단위로 나눈 계획을 먼저 보여 주고, 사람이 승인하면 시작한다. 계획에는 단위마다 닿는 I번호를 적는다.
3. 단위마다 명세서 8절의 방법으로 시험하고, 9절 검수 기준 중 무엇을 채웠는지 적는다.
4. 커밋은 단위마다 한다. 푸시와 PR은 사람이 하라고 할 때 한다.
5. 브랜치 이름은 `v2/<담당>-<일>`이다(`v2/a-server`, `v2/a-button`, `v2/b-editor`, `v2/b-web`, `v2/c-phone`, `v2/d-contracts`, `v2/d-core`).
6. PR 본문은 `.github/pull_request_template.md`를 채운다. 특히 "INTERFACES와 다른 점"을 빼지 않는다.

## 구조
```
contracts/   스키마(JSON Schema), 표준 로그(golden), 플레이 스크립트, 참조 모델(ref_eval.py, ref_fire.py)
docs/        v2/(v2 명세 묶음, 기준), mobile/(폰 AR 명세·현장 기록), SPEC.md(v1 PC 데모 명세서), HANDOFF.md(인수인계)
scripts/     build_npc_cache.py (NPC 대사 캐시 생성)
unity/       Unity 6000.6.8f1 프로젝트. 코드는 Assets/FireDrill/ (Core, Runtime, Platform, UI, Editor, Tests)
server/      Python FastAPI 서버 (uv로 관리)
firmware/    IoT 버튼 펌웨어(ESP32-C3)와 설정·시험 도구. 이 PC에서는 컴파일이 안 되고 CI가 빌드한다
out/         로컬 로그·테스트 결과·스크린샷 (git 제외)
```

## 규칙
- 수치는 코드에 쓰지 않는다 → `unity/Assets/FireDrill/Config/*.json`(설정 8종), `server/app/settings.py`.
- `FireDrill.Core`는 UnityEngine을 참조하지 않는다 (noEngineReferences).
- 씬·프리팹을 손으로 만들지 않는다. 필요하면 `-executeMethod`로 실행하는 에디터 스크립트로 만든다.
- LLM은 판정하지 않는다. 점수는 Core의 Evaluator만 만든다. 서버의 LLM 중계는 Anthropic(Claude) API를 쓴다.
- API 키는 `server/.env`의 `ANTHROPIC_API_KEY`에만 둔다 (커밋 금지). 키가 없으면 `LLM_MODE=fake`로 개발한다.
- 평가 규칙이나 표준 로그 기대값을 바꾸는 것은 사람이 승인한다.

## 명령
Unity 경로: `C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe` (이하 `Unity`)

| 작업 | 명령 (저장소 루트에서) |
| --- | --- |
| 컴파일 확인 | `Unity -batchmode -quit -nographics -projectPath unity -logFile out/compile.log` 후 로그에서 `error CS` 검색 |
| EditMode 테스트 | `Unity -batchmode -nographics -projectPath unity -runTests -testPlatform EditMode -testResults ../out/editmode.xml -logFile out/editmode.log` (`-testResults`는 `unity/` 기준 경로) |
| PlayMode 테스트 | `Unity -batchmode -projectPath unity -runTests -testPlatform PlayMode -testResults ../out/playmode.xml -logFile out/playmode.log` (실제 서버를 띄운다. `-nographics`를 빼야 `out/screenshots/`에 스크린샷이 생긴다) |
| 프로젝트 설정 | `Unity -batchmode -quit -projectPath unity -executeMethod FireDrill.Editor.ProjectSetup.Run` (URP 에셋·Bootstrap 씬 생성) |
| PC 빌드 | `Unity -batchmode -quit -projectPath unity -executeMethod FireDrill.Editor.Build.Pc` → `unity/Builds/Pc/FireDrill.exe` |
| 계약·서버 테스트(Python) | `uv run --project server python -m pytest server/tests` |
| 버튼 도구 시험(Python) | `uv run --project server python -m pytest firmware/button/tools/tests` (펌웨어 빌드와 C++ 시험은 `.github/workflows/firmware.yml`) |
| 표준 로그 재생성 | `uv run --project server python contracts/tools/gen_golden.py` |
| 참조 평가기 / 화재 모델 | `uv run --project server python contracts/tools/ref_eval.py` / `ref_fire.py` |
| NPC 캐시 생성 | `uv run --project server python scripts/build_npc_cache.py` (fake, 기존 항목 유지). 키가 있으면 `--mode claude --overwrite` 후 사람이 검토 |
| 서버 실행 | `uv run --project server python -m uvicorn app.main:app --app-dir server --host 0.0.0.0 --port 8000 --ws wsproto` (설정은 `server/.env`, 예시 `server/.env.example`) |
| 교관 화면 | 브라우저로 `http://<노트북 IP>:8000/staff?token=<DEVICE_TOKENS의 토큰>`. 레포트는 `/staff/reports?token=<토큰>` |
| 교관·레포트 화면을 서버 없이 보기 | `uv run --project server python -m uvicorn web_fake.fake_api:app --app-dir server/tests --port 8010` 후 `/staff?token=fake-token&scene=alerts`, `/staff/reports?token=fake-token&scene=class` |
| 맵 편집기 | 브라우저로 `http://<노트북 IP>:8000/maps/editor?token=<토큰>`. `&fake=1`을 붙이면 서버에 저장하지 않는 시험 모드 |
| 웹 화면 계산 시험(JS) | `node --test server/tests/js/*.test.mjs` (Node가 있으면 pytest도 함께 돌린다) |
| 편집기 시험 표본 다시 만들기 | `server/`에서 `uv run python tests/editor_fixture.py` (설정·시나리오·스키마를 고쳤을 때) |

GitHub Actions(`.github/workflows/contracts.yml`)가 PR과 `main`·`v2/main` push마다 표준 로그 재생성 일치 여부와 Python 계약·서버 테스트를 돌린다. Unity 테스트는 라이선스가 필요해서 CI에 없으니 로컬에서 돌린다.

Unity 에디터가 같은 프로젝트를 열고 있으면 batchmode가 실패한다. 사람에게 에디터를 닫아 달라고 한다.

## 개발 PC의 제약 (Windows 스마트 앱 컨트롤)
- 서명 없는 실행 파일·DLL이 차단된다 (오류 4551 "애플리케이션 제어 정책").
- Python은 시스템 Python 3.15(`C:\Users\rnzus\AppData\Local\Python\pythoncore-3.15-64`)로 venv를 만든다. uv가 받는 Python은 차단된다. 처음 만들 때: `uv sync --project server --python <위 경로>\python.exe --python-preference only-system`
- 콘솔 스크립트(`pytest.exe`, `uvicorn.exe` 등)는 막히므로 `python -m <모듈>`로 실행한다.
- 소스 빌드가 필요한 패키지(Cython, `uvicorn[standard]` 등)는 설치가 안 된다. 휠이 있는 패키지만 쓴다.
- 새 PowerShell 창에서 uv가 안 잡히면 `$env:Path`를 사용자·시스템 PATH로 다시 읽는다.
- 다른 PC나 클라우드(CI 포함)에서는 이 제약이 없다. Python 3.12 이상이면 된다.
