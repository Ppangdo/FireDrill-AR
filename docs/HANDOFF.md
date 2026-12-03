# 인수인계 (2026-11-12)

다른 AI(ChatGPT/Codex 등)나 새 팀원이 이 저장소만 보고 이어서 작업할 수 있도록 정리한 문서다.
지침은 `AGENTS.md`, 명세서는 `docs/SPEC.md`, 계약은 `contracts/README.md`.

## 스마트폰 AR 개발 재개 지점 (2026-11-24)

- **새 문서 묶음 (11/24, 승인 전 초안)**: `docs/mobile/`에 스마트폰판 명세서 `SPEC_MOBILE.md`, 상세 기술 스택 `STACK.md`, 구현 계획서 `PLAN.md`, 목록·근거 `README.md`를 새로 썼다. 승인 전까지 기준은 `docs/SPEC.md`다. 계획서 HWP 본문 추출본은 `out/sources/`(git 제외, 연락처 포함)에 있다.

- **Unity 오류 198 해결 (11/24)**: 이 PC의 패키지형 Hub와 같은 환경에서 에디터를 실행하면 기존 라이선스를 인식한다. Windows PowerShell에서 `Invoke-CommandInDesktopPackage -PackageFamilyName 'UnityTechnologies.UnityHub_2vrhnee42bhxm' -AppId UnityHub -Command 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe' -Args '<기존 Unity 배치 인자>'`를 사용한다. 프로젝트·로그·결과 경로는 절대경로로 주고 XML 생성 및 로그 종료 코드를 확인한다. 추적 복구 PlayMode 테스트 1/1 통과(out/tracking-hub.xml, 종료 코드 0). 전체 PlayMode는 별도 검증 대상이다.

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
### 교관 등록을 본 앱에 통합 (11/29, 사람 결정: 별도 앱 대신 본 앱 메뉴)

- **이유**: 교관 앱(`com.firedrill.mobile.instructor`)과 본 앱(`com.firedrill.mobile`)은 앱 ID가 달라 서로의 `persistentDataPath`를 읽지 못한다. 그래서 등록 지도를 본 앱이 읽으려면 같은 앱이어야 한다.
- **구조**: `Build.Mobile`이 빌드 때 임시 시작 메뉴 씬(0번, `MobileLauncher` 하나)을 만들고 `[메뉴, Bootstrap.unity]`로 빌드한다. 메뉴에는 저장 지도 요약(판본·구역·문·A–B)이 나오고 버튼이 두 개다. **Training**은 Bootstrap(1번 씬)을 연다. **Floor registration (instructor)**는 메뉴 씬 안에서 AR Session·XR Origin·평면/레이캐스트 관리자와 `FloorMapEditor`를 실행 중에 만든다. 설정은 압축 해제한 `mobile_probe.json`·`mobile_instructor.json`, 카메라 수치는 `mobile_runtime.json`에서 읽는다. NPC id는 템플릿 `scenario.json`의 id(npc_minji, npc_junho)를 쓴다. 저장 위치는 `files/floormap/`(floor_map.json, floor_zone_graph.json, draft, v{n} 백업, photos/)이고, 이제 본 앱과 같은 공간이다. 편집기의 **Menu** 버튼(시작 화면, 편집 메뉴)은 임시본을 남기고 메뉴 씬을 다시 연다.
- **손 인식 연결 수정**: `MobileHands`는 `AfterSceneLoad`(첫 씬 한 번)에 붙었다. 그런데 이제 첫 씬이 메뉴라 훈련에서는 손잡이 확인이 사라진다(검토에서 발견). 그래서 `sceneLoaded`마다 붙도록 바꾸고 중복 부착을 막았다.
- **11/28 교훈 반영 (FloorMapEditor)**:
  - 모든 캡처를 **화면 중앙 십자선**에서 한다. 손가락 위치는 쓰지 않고, 버튼에서 시작한 터치는 캡처하지 않는다.
  - 손잡이는 그 문의 **"Door is closed" 버튼을 누르기 전에는 거부**한다.
  - 상단을 겨눌 때 **문 높이를 실시간 표시**하고, 상단과 문 등록이 끝나면 **폭×높이**를 띄워 줄자와 바로 비교하게 한다.
  - 문 등록 Undo를 한 단계씩 되돌리게 했다.
  - 버튼은 좌우 좁은 열에만 두어 십자선과 하단을 가리지 않는다.
  - 새 **Start point** 도구를 넣었다. 출발 지점이 있는 구역의 `spawn` 하나만 남긴다.
  - 편집 메뉴 요약에 "훈련에 아직 필요한 것"을 표시한다(출구 구역, 발화 구역, 출발점, 서류, NPC 2명, 문). 저장을 막지는 않는다.
  - 저장 실패 문구가 머리말에서 잘리지 않게 했다.
  - B 전에 끊긴 새 지도 임시본을 이어서 할 수 있게 고쳤다.
- **검증**: Hub 환경에서 컴파일 `error CS` 0, EditMode 171/171(`out/launcher-editmode.xml`), PlayMode 37/37(`out/launcher-playmode.xml`). 빌드 성공(`out/launcher-build.log`, APK 57MB). 23:19에 S26에 `adb install -r`로 설치했고 앱 데이터는 유지했다. 실행 직후 Unity 예외 로그는 없었다. 폰 화면이 꺼져 있어 **메뉴 화면과 등록 화면은 아직 사람이 확인하지 않았다**. 독립 검토(3관점 + 반박 검증)에서 확인된 결함 4건은 모두 고쳤다.
- **아직 아닌 것**: 훈련은 여전히 데모 건물(`zone_graph.json`)과 임시 A–B 2.00m를 쓴다(다음 단계 2). 별도 교관 APK 빌드 스크립트 `BuildFloorInstructor`는 남겨 두었으나 쓰지 않는다. 화면 글자는 IMGUI 영어다.

### S26 정지 상태 정렬 실험

- **11/24 실측 대조와 진단 빌드**: 22:53 저장 지도를 `out/map-backup/probe-floor_2026-11-24_2253.json`에 백업했다(SHA-256 bf3d81ac…0170, 업데이트 설치 전후 동일). 줄자 실측은 문 너비 약 0.66m(±5%), 높이 약 1.90m(±5%), A–B 약 2.40m(±10%)다. 저장값 대비 비율은 너비 0.75, A–B 0.74, 높이 0.64다. 너비와 A–B가 같은 비율로 줄어든 것은 A 기준 수평면이 실제 바닥보다 높게 잡힌 경우(카메라 중심 축소)와 일치한다. 높이의 추가 부족분은 상단 지정 오차로 추정하며 미확정이다. 진단 빌드(23:16 설치, `out/diag-build.log`)는 화면에 카메라의 A 평면·조준 평면·최저 상향 평면 위 높이를 표시하고, 캡처·초기화·확인마다 `files/probe-diag.jsonl`(지도·평가 로그와 별도)에 시각, 터치 위치, 카메라 자세, 맞은 평면 ID·높이, 최저 평면 높이, 계산 좌표, 정렬 세대를 기록한다. 다음 현장 확인은 A만 찍고 "Cam above A"가 폰을 든 실제 높이와 맞는지 보는 것이다.
- **M1 정렬 재현 빌드 (11/24 23:42 빌드, 11/28 14:33 S26 설치, `out/m1-build.log`)**: 설치 전 지도·진단을 `out/map-backup/*_before-m1_20261128_1433.*`에 백업했고, 지도 해시(03b5ca3a…071c)는 설치 전후 같다. 등록에 손잡이(5번째 점, 문 평면 위 높이 `handleMinHeight`~`handleMaxHeight`)를 추가했다. 문틀 아래 두 점이 A·B에서 `minAnchorToDoor`(1.0m)보다 가까우면 거부한다. 정렬 뒤 **Measure error**로 BL·BR·TL·TR·H 실제 위치를 차례로 짚으면 저장점과의 3D 거리(cm)를 화면에 표시하고 진단 로그에 `check`·`check_summary`로 남긴다. 아래 모서리는 A 높이 바닥면, 나머지는 저장된 문 평면에서 교차한다. 앱 시작 때 `app_start`(저장 지도 내용)를 기록한다. 기존 지도(손잡이 없음)는 손잡이를 빼고 네 모서리만 측정한다.
- **11/28 앱 이름 구분**: 폰 런처에서 구분되도록 빌드 스크립트마다 `PlayerSettings.productName`을 임시로 바꾸고 빌드 뒤 되돌린다. 본 앱 "화재훈련"(`com.firedrill.mobile`), 정렬 실험 "정렬실험"(`…floorprobe`), 착용 화면 시험 "착용실험"(`…wearabletest`), 손 인식 실험 "손인식실험"(`…handprobe`). 21시에 화재훈련·정렬실험을 다시 설치했고, 정렬실험에는 14:36 지도를 다시 넣었다(자동 백업이 11/24 지도를 또 복원했었음). 착용실험은 사용자가 지운 상태로 둔다(손에 든 시연에는 불필요).
- **11/28 병렬 통합**: 브랜치 4개를 `codex/mobile-foundation`에 병합했다. 층 지도·교관 편집기 `74def55`, 플랫폼 어댑터 `7dc5ec7`, 착용 화면·볼륨 키·선택 `02d2591`, Codex 손 인식 `26da41f`. 충돌 정리: `Assets/Plugins` 폴더 `.meta`(착용 화면 쪽 GUID 유지), 손 인식의 임시 `IHandPointer`를 지우고 `FireDrill.Platform.Mobile.Input.IHandPointer` 사용, 플랫폼 쪽 `TwoPointAlignment`를 `RootAlignment`로 이름 변경(Core 정렬기로 합치는 일은 후속). 검증: EditMode 171/171, PlayMode 37/37, pytest 115. `ProjectSetup` 실행 후 본 앱 `Build.Mobile` 성공 → `unity/Builds/Mobile/FireDrill.apk`(앱 ID `com.firedrill.mobile`), S26에 설치함(16:5x). 설치 시점에 정렬 실험 앱 `com.firedrill.mobile.floorprobe`가 폰에서 사라져 있었다(사용자가 같은 이름 앱 정리 차 직접 지움, 21시에도 정렬실험·착용실험 앱을 지움). 마지막 지도는 `out/map-backup/probe-floor_m1_20261128_1438.json`에 있다. 17:00에 실험 앱을 다시 설치하고 이 지도를 `adb push`로 복구했다. 17:01 `app_start`에서 저장 지도(baseline 3.138m, 손잡이 포함)를 읽은 것을 확인했다. 재설치 직후 안드로이드 자동 백업이 11/24 23:19 지도와 로그를 되살려 놓았다. 앱 데이터가 재설치 때 저절로 바뀔 수 있으니, 시연 전에 `allowBackup`을 끌지 검토한다. `ProjectSetup`·빌드가 만든 `Assets/XR/Loaders`, `Assets/XR/Settings`, `Bootstrap.unity` 변경은 커밋하지 않았다.
- **11/28 M1 결과 (앱 완전 종료 후 재정렬, 14:43 `app_start`)**: 재정렬 A–B 3.268m(저장 3.138m, 차 13cm). 십자선 측정 2회. 깨끗한 2회차(14:46): BL 1.1, BR 1.6, TL 13.3, TR 15.6, 손잡이 30.2cm, 평균 12.4cm. 1회차: BL 4.1, BR 7.3, TL 9.3, 손잡이 29.5cm(TR 125.9cm는 잘못 짚음). 해석: 재시작 후 정렬은 바닥 모서리 기준 수 cm로 재현된다. 위 모서리 오차는 수직 성분(약 13cm)이다. 등록 높이 2.01m와 실측 1.90m의 차이와 같으므로, 정렬 오차가 아니라 위쪽 점 등록 오차다. 손잡이는 두 번 모두 수평 30cm로 같은 값이다. 열린 문짝의 손잡이를 문틀 평면에 투영해 등록한 탓으로 추정한다. **손잡이는 문을 닫은 상태에서 등록해야 한다.** 측정 중 바닥 모서리가 하단 버튼 줄에 가려 터치가 버튼으로 처리되는 UI 문제가 있었다(십자선 측정으로 우회).
- **11/28 M1 1차 현장 기록** (`out/map-backup/probe-diag_m1_*.jsonl`, `probe-floor_m1_*.json`): 14:36:53에 새 지도를 저장했다. A–B 3.138m, 문 너비 0.752m(실측 약 0.66m 대비 +14%), 높이 2.010m(실측 약 1.90m 대비 +6%), 손잡이 높이 1.128m. 문 모서리가 B에서 1m 안이라 거부된 시도가 여러 번 있었고, A·B를 다시 잡은 뒤 등록이 성공했다. 첫 시도에서는 A 평면이 이후 감지된 가장 낮은 평면보다 약 0.54m 낮게 잡혔다(camAboveA 2.22 vs 최저 평면 1.68). 평면 높이 불안정의 사례로 기록한다. **14:37:23 Measure error를 시작했지만 `check` 기록이 없고**, 14:37:44 재점검 → 14:37:56 일시중단·재개 뒤로 로그가 끝난다. 앱 완전 종료 후의 `app_start`, A·B 재정렬, 오차 측정은 기록되지 않았다. M1은 미완료다.
- **11/24 23:19 재등록 결과** (`out/map-backup/probe-diag.jsonl`, 새 지도 `probe-floor_2026-11-24_2319.json`): A·B 2.311m(실측 2.40±10%), 문 너비 0.709m(실측 0.66±5%, +7%), 높이 1.950m(실측 1.90±5%, +3%). A를 찍을 때 카메라는 A 평면 위 1.56m로, 손에 든 높이와 맞았다. 예전 지도의 약 25% 축소는 이번 등록에서 재현되지 않았다. 다만 이전 등록 당시의 진단 기록이 없어 원인은 확정하지 못했다. 이후 A·B 재정렬(정렬 세대 3)에서 A–B는 2.378m로 저장값과 6.7cm 차이가 났다. 이 재정렬은 앱 일시중단·재개 뒤의 같은 ARCore 세계 좌표였다(A 월드 좌표 2cm 이내). 따라서 **앱을 완전히 종료한 뒤의 재정렬은 아직 시험하지 않았다**. 주의: 이번 B는 문틀 오른쪽 아래와 2cm 거리다. 그래서 그 모서리의 일치는 독립 검수가 아니다. 다음 등록에서는 B를 문에서 떨어진 모서리로 잡고, 문틀 위 두 모서리의 화면 오차로 검수한다. 상단 캡처는 폰이 아래를 향한 채 8번 거부된 뒤 성공했다(문 평면 교차 높이 약 0.85m).

- 11/24 두 번째 현장 사진은 Align/SessionTracking/Check green outline 단계이고 B는 선택됐다. S26 저장값은 A·B 1.775m, 문 너비 0.498m, 높이 1.223m다. 실제 치수는 미측정이다. 기존 IMGUI 피벗 회전을 교체해 카메라 투영 끝점으로 화면 선분을 직접 구성하고 검수 화면에 저장 치수를 표시한다. Android 빌드 중 2340×1080, 카메라 롤 5종, UI 배율 2종에서 선분 양 끝 80개를 검사해 최대 오차 0.000031px를 기록했다(out/door-pixels.log). 이 검사는 화면 선분 계산만 다루며 실제 문틀 오차나 AR 카메라 배경 방향을 검증하지 않는다. 저장한 방을 보존한 채 실기에서는 가로 자세로 기존 A·B 재정렬 후 초록 윤곽을 실제 문과 비교한다.

- 11/24 현장 재시도 후에도 이전의 평평한 문틀 JSON이 남았다. 새 등록이 끝까지 저장됐다는 증거가 없고 시연 게이트는 미통과다. 최신 검수 화면은 실물 화면 직접 터치, A/B/L/R 선택점 표시, 저장 직후 같은 세션에서 윤곽 미리보기를 지원한다. 첫 A는 위를 향한 AR 평면, B와 문틀 하단은 A 높이의 바닥, 상단은 문 수직면과의 광선 교차를 쓴다. 첫 화면의 New registration으로 새로 등록할 수 있고 완성할 때까지 기존 파일은 유지한다. 미리보기 뒤 Recheck saved door에서 A/B만 다시 찍어야 독립 재정렬 검수가 된다. 현장 점검 전 착용 보행 시연 금지.

- 현장 오류 재현: 저장 파일에서 A·B 1.519m, 문 상·하단 높이차 0.00021m였다. 예전 빌드는 높이차가 양수면 저장해 평면 오검출이 문으로 남았다. 새 빌드는 두 하단 점이 정하는 수직면과 조준 광선의 교차점으로 상단을 계산한다. 기존 저장 파일도 높이 검사를 적용하며 너무 낮으면 같은 A·B 정렬 뒤 **Redo door**로 문 세 점만 교체한다. 새 점이 모두 유효할 때까지 기존 저장값은 유지된다. **Recheck saved door**는 저장값을 유지한 채 A·B 정렬부터 다시 점검한다. 카메라에 투영한 윤곽과 시야 밖 안내를 표시하며, 실제 문과의 일치는 현장 확인 대상이다.

- 11/24 S26 Ultra(SM-S948N)에서 APK 설치 성공, 런처 실행 성공, Android 권한 대화상자 진입 확인. 카메라 영상·실측 정합·추적 복구는 사용자가 현장에서 검수해야 한다.

- 빌드 명령은 위 Hub 환경에서 `-buildTarget Android -executeMethod FireDrill.Platform.Mobile.Editor.BuildFloorProbe.Run`을 사용한다. 산출물은 `unity/Builds/Mobile/FloorProbe.apk`, 앱 ID는 `com.firedrill.mobile.floorprobe`이다. 별도 실험 씬에서 AR Foundation과 ARCore 6.6.2, 기기 후면 카메라와 평면 레이캐스트를 사용한다.
- 손으로 들고 제자리에서 평면이 잡히도록 천천히 둘러본다. 화면 중앙 십자선을 실제 지점에 맞춰 `Capture at crosshair`로 등록한다. 같은 높이의 바닥 모서리 A → 1m 이상 떨어진 B → 별도 문틀 왼쪽 아래 → 오른쪽 아래 → 왼쪽 위 순이다. 지도는 앱 전용 공간에 저장된다. 이번 검수는 한 층 전체 지도 중 A·B와 문 하나만 다룬다.
- 등록 후 같은 순서로 A와 B를 다시 짚으면 독립 문틀의 초록 윤곽이 나타난다. 실물과 일치할 때만 `Door matches: confirm`을 누른다. 추적 상실이나 앱 일시중단 후에는 A·B부터 다시 확인한다. 거리 허용치는 등록용 임시 설정이며 평가·착용 보행 합격 기준으로 사용하지 않는다.
- 이 앱의 자세 시각은 화면 갱신 시각이다. 손 깊이 평가용 촬영 시각 동기화, 전체 GameFlow·PC 훈련 기능, 착용 보행 검증은 후속 통합 항목이다.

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
