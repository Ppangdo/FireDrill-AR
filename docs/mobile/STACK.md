# 스마트폰 AR — 상세 기술 스택

> **상태: 초안 v0.1 (2026-11-24).** 요구사항은 [SPEC_MOBILE.md](SPEC_MOBILE.md), 일정과 검수 게이트는 [PLAN.md](PLAN.md)를 따른다. 이 문서는 "무엇으로, 어떻게 만드는가"만 다룬다.
> 버전은 이 저장소에서 실제로 빌드·설치에 성공한 조합만 "고정"으로 적는다. 그 밖의 버전은 "후보"이고, 실기에서 함께 동작한 뒤 고정한다.

## 1. 계층 한눈에 보기

```text
┌──────────────────────────── S26 Ultra (Android, ARM64) ────────────────────────────┐
│ 표시 경로                                     추론 경로                              │
│ ARCameraBackground ─┐                        XRCpuImage(축소 RGBA) ── JNI ──┐        │
│ 가상 장면(BuildingRoot) ┼─▶ 메인 RT ─┐        MediaPipe Hand Landmarker ◀───┘        │
│ UI Toolkit(투명 RT) ────┘          │         └▶ 관절 + 촬영 시각                     │
│                         렌즈 합성 셰이더      AROcclusionManager 깊이(평활 끔)        │
│                         (좌우 복제·왜곡)          └▶ 손 3D 복원 → 건물 좌표          │
│                                ▼                          ▼                        │
│                            화면 출력          모바일 어댑터: IPlayerRig·IInteraction  │
│                                               Source·IAimSource·ISpaceProvider     │
│ ─────────────────────────── 기존 Runtime / Core (PC와 공유) ─────────────────────── │
│ GameFlow(정지 사유 집합) · FireDirector · RunRecorder · NPC · 리포트 · Evaluator     │
│ 저장: persistentDataPath/{floor_map, runs/*.jsonl, diag/*.jsonl}                    │
└───────────────────────────────────────┬────────────────────────────────────────────┘
                                        │ (선택) Wi-Fi
                              시연 노트북 FastAPI 서버 (SPEC 9장, 그대로)
```

## 2. 패키지와 버전

| 영역 | 선택 | 버전 | 상태 |
| --- | --- | --- | --- |
| 엔진 | Unity | 6000.6.8f1 | 고정 (PC와 같음) |
| 렌더 | URP | 17.6.0 | 고정. 단, 정렬 실험 앱은 빌드 시 렌더 파이프라인을 비워 내장 렌더러로 빌드함 → 본 앱 통합 때 URP의 AR 배경 렌더러 기능으로 전환 |
| AR | `com.unity.xr.arfoundation` | 6.6.2 | 고정 (S26 설치·실행 확인) |
| AR | `com.unity.xr.arcore` (ARCore XR Plug-in) | 6.6.2 | 고정 |
| XR 관리 | `com.unity.xr.management` / `core-utils` | 4.4.0 / 2.6.0 | 고정 (위 패키지 의존성) |
| 녹화·재생 | ARCore Extensions for AR Foundation | 미정 | 후보. 0b 실험용. 6.6 호환 버전을 확인한 뒤 고정 |
| 손 인식 | MediaPipe Tasks Vision (Android AAR) + `hand_landmarker.task` 모델 | 미정 | 후보. Gradle 의존성으로 넣고 Unity와는 JNI로 연결 |
| 입력 | Input System | 1.20.1 | 고정 |
| JSON | Newtonsoft.Json (`com.unity.nuget.newtonsoft-json`) | 3.2.2 | 고정 (계약 직렬화) |
| 빌드 | Android, IL2CPP, ARM64, minSdk 26, OpenGLES3 | — | 고정 (정렬 실험 앱 기준) |
| Quest용 | `com.unity.xr.openxr` | 1.19.0 | 매니페스트에 있음. Android 빌드에서 ARCore 로더와 섞이지 않게 빌드 스크립트가 로더를 고정·검사 |

- 패키지를 바꾸거나 추가하면 `packages-lock.json`을 함께 커밋하고, 빌드 로그와 실기 설치 결과를 HANDOFF에 적는다.
- 서버 쪽은 SPEC 1장과 같다(Python, FastAPI, SQLite, Anthropic SDK).

## 3. 어셈블리와 폴더

| 어셈블리 | 폴더 | 내용 | 규칙 |
| --- | --- | --- | --- |
| `FireDrill.Core` | `Assets/FireDrill/Core/` | 화재·노출·로그·평가, **추가: 두 점 정렬 계산, 층 지도 → 구역 그래프 변환, 관측 시각 타이머, 문 통과 판정** | UnityEngine 참조 금지, EditMode 시험 |
| `FireDrill.Runtime` | `Assets/FireDrill/Runtime/` | GameFlow(정지 사유), BuildingView(루트 정렬), TrackedBuildingSpace, IAimSource, 표현 모드 | PC·모바일 공용 |
| `FireDrill.Platform.Pc` | `Platform/Pc/` | 키보드·마우스 | 기존 |
| `FireDrill.Platform.Mobile` (새로) | `Platform/Mobile/` | ARCore 세션, 프레임 공급원, 손 어댑터, 렌즈 합성, 볼륨 키, 교관 편집기, 팩터리 등록 | Android 전용 코드는 `#if UNITY_ANDROID` |
| `FireDrill.Platform.Mobile.Editor` | `Platform/Mobile/Editor/` | 빌드 스크립트(`BuildFloorProbe`, 이후 `Build.Mobile`) | 수작업 설정 금지 규칙 준수 |
| Android 네이티브 | `Assets/Plugins/Android/` | MediaPipe 브리지(Java/Kotlin), 볼륨 키 Activity | Gradle로 빌드 |

## 4. 공간 관측 (AR Foundation + ARCore)

- 쓰는 구성 요소: `ARSession`, `XROrigin`(카메라), `ARPlaneManager`(수평·수직 평면), `ARRaycastManager`(터치 광선), `ARCameraManager`(CPU 이미지, 카메라 내부 파라미터), `AROcclusionManager`(환경 깊이와 신뢰도).
- 등록·정렬:
  - A: 위를 향한 평면(`PlaneAlignment.HorizontalUp`)과 터치 광선의 교점. 평면 id와 높이, 그리고 가장 낮은 수평면 높이를 진단 로그에 남긴다.
  - B와 바닥 점: A 높이의 수평면과 광선의 교점(수학 계산).
  - 문 위쪽: 문틀 두 바닥 점이 만드는 수직면과 광선의 교점.
  - 정렬 행렬: `BuildingRoot`를 A에 두고 A→B 수평 방향을 +Z로 향하게 한다(축척 1).
- 추적 상태: `ARSession.state`가 `SessionTracking`이 아니면 `TrackedBuildingSpace.LoseTracking()` → `PauseReason.TrackingLost`.
- 시각: 정렬 실험 앱은 화면 갱신 시각(`realtimeSinceStartup`)을 쓴다. **손 판정에는 카메라 프레임의 촬영 시각**(`XRCameraFrame.timestampNs`)을 써야 한다.

## 5. 손 인식 (MediaPipe + 깊이)

```text
ARCameraManager.TryAcquireLatestCpuImage
  → XRCpuImage.ConvertAsync (축소 RGBA, 회전·크롭 정보 보관) → 버퍼 풀
  → JNI NewDirectByteBuffer → Java: ByteBufferImageBuilder → HandLandmarker(LIVE_STREAM, 단조 ms 시각)
  → 결과 콜백: 21관절 × (x,y,z) + 손 방향 + 시각 → 재사용 float 배열
  → Unity 메인 스레드: 프레임 id로 당시 카메라 자세·정렬 세대와 짝지음
  → 관절 화면 좌표 → 깊이 이미지 좌표(한 함수) → 깊이 + 신뢰도
  → 역투영 → 월드 → 건물 좌표 → 손등 중심·법선
  → 손잡이(층 지도 handle)와 거리·방향 → 관측 시각 타이머 → Intent(HandleCheck)
```

- 진행 중 추론은 하나만 두고, 새 프레임이 오면 최신 것만 남긴다(밀린 프레임은 버림).
- 초기 목표 15Hz, 낮은 입력 해상도. 처음에는 CPU 대리자로 정확도와 재현성을 보고, 발열·지연을 실측한 뒤 GPU를 비교한다.
- 깊이: `AROcclusionManager`에 시간 평활을 끄도록 요청하고 실제 적용 여부를 확인한다. 평활을 켜 두면 움직이는 손의 깊이가 배경 쪽으로 번진다. 신뢰도가 없거나 시각이 어긋나거나 손과 배경 경계가 섞인 값은 고신뢰로 쓰지 않는다.
- MediaPipe의 3D 좌표(world landmarks)는 손 중심 기준 상대값이라 절대 거리로 쓰지 않는다.
- 0b 실험에서는 ARCore Extensions 녹화로 같은 장면을 반복 재생해 비교한다. 녹화 재생값이 실시간 관측과 같다고 가정하지 않고, 실시간 관측값을 진단 로그에 따로 남긴다.

## 6. 착용 화면

- 메인 카메라 → 렌더 텍스처: AR 배경(URP AR 배경 렌더러 기능), `BuildingRoot`의 가상 장면, 가림막.
- UI Toolkit: 모바일에서는 `PanelSettings.targetTexture`를 투명 UI 텍스처로 지정한다(`UiPanel`이 런타임에 PanelSettings를 만듦).
- 표시 카메라 하나가 렌즈 합성 셰이더로 화면 좌·우 영역에 그린다. 파라미터(눈 사이 중심 간격, 배율, 왜곡 계수 k1·k2, 장착 오프셋)는 `Config/mobile_lens.json`.
- 가림막: `SceneBuilder`의 표현 모드 설정(PC 가시 메시 / 모바일 깊이 전용)으로 벽을 색 없이 깊이만 쓰게 그린다. 실제 출입구는 비워 둔다.
- AR Foundation과 Cardboard XR 플러그인을 한 앱에서 동시에 구동하는 방식은 쓰지 않는다.

## 7. 입력과 기기 기능

| 기능 | 구현 |
| --- | --- |
| 볼륨 키 중단 | Unity Activity를 상속한 Java 클래스에서 `onKeyDown/onKeyUp`(볼륨) 처리 → `UnitySendMessage` 또는 폴링 플래그 → `GameFlow.Abort`. 시스템 볼륨 변경은 소비해서 막음 |
| 선택지 (시선 + 손) | 시선: 화면 중앙 광선과 UI 선택지 교차, 관측 시각으로 1.5초 머무름. 손: 검지 끝 광선이 선택지를 가리킨 채 누르는 동작. 먼저 완료된 쪽을 쓴다. 수치는 `Config/mobile_input.json` |
| 손잡이 확인 | 손등 중심이 등록 손잡이 0.15m 이내, 손바닥이 반대쪽, 0.5초 (`mobile_input.json`, 결정 11/24) |
| 소화기 조준 | `IAimSource.TryGetAimRay`(손 방향). false면 분사 중단 |
| 자세 | 카메라 높이(건물 좌표 Y) − 장착 오프셋 |
| 화면 꺼짐 방지 | `Screen.sleepTimeout = NeverSleep`, 가로 고정 |

## 8. 데이터와 저장

| 파일 | 위치 (폰) | 형식 | 비고 |
| --- | --- | --- | --- |
| 층 지도 | `persistentDataPath/floor_map/{id}_v{n}.json` + 사진 | `floor_map.schema.json` (새 계약) | 판본별 보관, 교체 저장 |
| 실행 로그 | `persistentDataPath/runs/{run_id}.jsonl` | 기존 `log_event.schema.json` | 바꾸지 않음 |
| 진단 로그 | `persistentDataPath/diag/{session}.jsonl` | `diag_event.schema.json` (새로) | 평가와 분리 |
| 설정 | StreamingAssets의 `Config/*.json` + `mobile_lens.json` | 기존 규칙 | 수치는 코드에 쓰지 않음 |

- PC로 가져오기: `adb pull /sdcard/Android/data/<앱 ID>/files/...`. 앱 업데이트는 반드시 `adb install -r`(데이터 유지). 앱 데이터 삭제나 제거 후 재설치는 지도를 지운다.
- 정렬 실험 앱(`com.firedrill.mobile.floorprobe`)의 지도는 `files/probe-floor.json`, 진단은 `files/probe-diag.jsonl`이다(11/24 진단 빌드).

## 9. 빌드와 개발 PC 제약

- **Unity 라이선스 오류 198 우회**: Unity Hub(패키지형)와 같은 환경에서 에디터를 실행한다.

  ```powershell
  Invoke-CommandInDesktopPackage -PackageFamilyName 'UnityTechnologies.UnityHub_2vrhnee42bhxm' -AppId UnityHub -Command 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe' -Args '-batchmode -quit -nographics -projectPath "<절대경로>\unity" -buildTarget Android -executeMethod FireDrill.Platform.Mobile.Editor.BuildFloorProbe.Run -logFile "<절대경로>\out\build.log"'
  ```

  명령은 바로 돌아오므로 Unity 프로세스가 끝날 때까지 기다린 뒤 로그에서 `Build Finished, Result: Success`와 `return code 0`을 확인한다.
- 빌드 스크립트는 ARCore 로더, 앱 ID, IL2CPP·ARM64, 가로 고정을 임시로 적용하고 **성공·실패 모두 원래 설정으로 되돌린다**. 본 앱용 `FireDrill.Editor.Build.Mobile`도 같은 방식으로 만든다.
- Windows 스마트 앱 컨트롤: 서명 없는 실행 파일·DLL이 막힌다(오류 4551). Android SDK의 adb는 서명이 있어 동작한다. MediaPipe를 PC의 Python으로 돌리는 분석은 막힐 수 있으니 **손 추론은 폰에서** 하고 PC는 수치 로그만 집계한다.
- Unity 에디터가 프로젝트를 열고 있으면 batchmode가 실패한다.

## 10. 시험 방법

| 층 | 무엇을 | 도구 |
| --- | --- | --- |
| Core | 두 점 정렬, A·B 뒤바뀜 검출(독립 구조물 방향), 층 지도 변환, 관측 시각 타이머, 문 통과, 정지 사유 | EditMode |
| Runtime | 이동·회전한 `BuildingRoot`에서 같은 구역·문·손 거리·조준 결과, 추적 복구 중 이벤트 억제 | PlayMode |
| 공간 로직 | 실기 없이 평면·카메라 이동 | AR Foundation XR Simulation |
| 프레임 공급원 | 결측·역순 시각·추적 리셋 | 합성 입력(`IArFrameSource` 가짜 구현) |
| 손·깊이 | 같은 장면 반복 비교 | ARCore 녹화·재생 + 실시간 진단 로그 |
| 정확도·광학·안전 | 30cm, 배율, 지연, 중단, 보행 | 실기 + 줄자 + 진단 로그 |
| PC 회귀 | 기존 테스트 전부, 표준 로그 | EditMode, PlayMode, pytest, CI |

## 11. 기존 코드 변경점 요약

| 변경 | 상태 |
| --- | --- |
| `GameFlow` 정지 사유 집합 | 완료 |
| `BuildingRoot` 정렬(정적·동적 요소, NPC, 불, 연기, 음원, 분사선) | 완료 |
| `IAimSource` 분사 경로, 카메라 자세 역변환 | 완료 |
| `TrackedBuildingSpace`, 추적 정지 연결 | 완료 (실기 연결 전) |
| `SceneBuilder` 표현 모드(가림막) | 예정 |
| UI 렌더 텍스처 출력 | 예정 |
| 모바일 플랫폼 팩터리와 어댑터 | 예정 |
| 층 지도 계약·변환기·교관 편집기 | 구현됨. 교관 편집기는 본 앱 시작 메뉴에 통합(11/29), 실기 등록 전 |
| 손 브리지, 렌즈 합성, 볼륨 키 | 예정 |

이 변경은 `codex/mobile-foundation` 브랜치에 있고, PC 작업 브랜치(`stage8/polish`)와 합칠 때 `Bootstrap`과 상호작용 코드를 대조해야 한다.
