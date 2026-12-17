# 0b 손 관측 실험

Unity Hub 환경에서 Android 빌드 메서드 `FireDrill.Platform.Mobile.Editor.BuildHandProbe.Run`을 실행한다. 앱 ID는 `com.firedrill.mobile.handprobe`다. 에디터가 임시 씬을 생성하고 빌드 뒤 삭제한다.

## 입력과 통합

후면 AR 카메라의 자르지 않은 CPU 영상과 같은 촬영 시점의 자세·intrinsics·깊이·신뢰도 이미지를 사용한다. 가로 왼쪽 고정, 미러링 없는 센서 좌표가 기준이다. 축소 RGBA 변환 요청이 소유한 네이티브 버퍼를 추론 완료까지 유지하고 JNI direct ByteBuffer로 빌린다. 동시에 하나만 제출하고, 완료 후 ARCore의 최신 영상부터 다시 받는다. 관절과 handedness는 재사용 direct 결과 버퍼에서 읽는다. 미터 단위 위치는 등록된 깊이를 역투영해 계산한다. 손바닥 방향은 손목·검지 MCP·새끼 MCP와 handedness로 계산한다.

`HandProbe.SetHandle(edgeId, buildingPoint, alignmentGeneration)`으로 선택한 문과 건물 좌표를 전달한다. `building`은 실제 BuildingView 루트, `SetInputEnabled`는 일시정지 입력 게이트다. 판정은 `IInteractionSource.IntentRaised`로 전달된다. `IHandPointer.TryGetPointer(out Ray, out bool, out long)`의 광선은 월드 좌표이며 시각은 촬영 시각 ns다. 통합 때 교체할 임시 인터페이스는 HandProbe.cs에 있다. 실험 설정은 hand_probe.json에 있다. 본 앱에서는 mobileInput 필드에 mobile_input.json을 연결한다. handle_check_radius_m, handle_hold_s를 공유하고 probeMode는 독립 실험 씬에서만 켠다.

## Android 의존성

Google Maven의 `com.google.mediapipe:tasks-vision:0.10.26`을 mainTemplate.gradle에 고정했다. Unity 패키지 추가는 없다. Google 모델 float16 v1을 Android StreamingAssets의 hand_landmarker.task로 패키징한다. SHA-256은 `fbc2a30080c3c557093b5ddfc334698132eb341044ccee322ccf8bcf3607cde1`이다. [모델 원본](https://storage.googleapis.com/mediapipe-models/hand_landmarker/hand_landmarker/float16/1/hand_landmarker.task)

## 실험과 집계

폰을 제자리에 두고 닫힌 문의 손잡이를 화면에서 터치한다. 등록 대상 깊이가 유효해야 한다. 손등을 줄자로 잰 거리에 두고 해당 cm 버튼으로 시행을 시작한다. 손바닥은 손잡이 반대쪽을 향하게 한다. 0.5초 이상 유지한 뒤 End trial을 누르고 다음 위치로 이동한다. 각 시행의 독립 라벨은 버튼이 기록한다. 손잡이 등록 오차는 별도로 실측한다. 추적이 끊기면 다시 등록한다.

`persistentDataPath/hand-diag.jsonl`을 복사해 `python scripts/hand_diag_summary.py hand-diag.jsonl`로 집계한다. 성공·오인식·누락은 시행 단위이며 15cm는 양성이다. 깊이 결측은 손이 없거나 손목·양 MCP의 깊이가 무효인 관측의 비율이다. result_hz는 관측 간격에서 구하고 latency는 CPU 영상 획득부터 Unity가 추론 결과를 소비할 때까지다. 분모가 없으면 null이다. 설정의 15Hz는 목표값이다.

## 검증

2026-11-28 전체 EditMode 116/116 통과. 손 판정 신규 테스트 6개를 포함한다. XML은 작업 폴더의 out/editmode.xml에 있다. 합성 로그로 집계 스크립트의 양성·음성·무표본 구간과 결측률을 확인했다.

0b ARM64 APK 빌드 성공, Unity 종료 코드 0. out/build-retry.log와 unity/Builds/Mobile/HandProbe.apk 참조. APK의 DEX 브리지, MediaPipe ARM64 JNI 라이브러리, 모델 해시를 확인했다. 설치 시점에 R5KL503TWFP가 ADB 목록에서 사라져 실기 추론 Hz·지연, 손 관절 표시, 좌우 손의 법선 방향과 거리별 오인식·누락률은 미측정이다. 정지 상태에서 손등·손바닥을 각각 보여 주며 확인한 뒤 거리 라벨별 시행을 수집한다.
