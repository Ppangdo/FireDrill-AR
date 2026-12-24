# 스마트폰 AR 문서 묶음 (docs/mobile)

2026-11-24에 새로 작성한 스마트폰 착용형 AR 훈련 문서다. **사람 승인 전 초안**이다. 승인 전까지 저장소의 단일 기준은 `docs/SPEC.md`다.

| 문서 | 내용 |
| --- | --- |
| [SPEC_MOBILE.md](SPEC_MOBILE.md) | 구현 명세서: 목적, 장비, 사용 흐름, 공간(좌표·기준점·층 지도·정렬·정확도), 착용 화면·안전, 입력, 상태 머신, 로그, 평가 연결, 모바일 계약, 검수 기준, 미결정 사항, 계획서 대비 변경 |
| [STACK.md](STACK.md) | 상세 기술 스택: 계층, 패키지·버전, 어셈블리, 공간·손·화면·입력 구현, 저장, 빌드, 시험 |
| [PLAN.md](PLAN.md) | 구현 계획서: 현재 위치, 단계·게이트(M0b~M5), 통합 작업 목록, 컷 라인, 위험, 문서 운영 |
| [FLOW.md](FLOW.md) | 12/11 전면 수정 흐름: 모듈·경계(I1~I10), 준비·훈련·결과 절차, 절차별 논리 점검, 명세서 전에 정할 것(D1~D8). 명세서 재작성의 바탕 |
| [notes/field-check.md](notes/field-check.md) | S26 실기 점검표 (12/07): 한글 표시 → 층 등록 → 재정렬 → 착용 화면 → 착용 보행 M2 → 중단·성능, 단계별 기록·통과 기준·멈출 조건 |

## 위치

- 브랜치: `codex/mobile-foundation`
- 작업 폴더: `C:\dev\FireDrill-AR\out\mobile-foundation` (저장소 루트 `C:\dev\FireDrill-AR`는 PC 브랜치 `stage8/polish`)
- 이 폴더: `out/mobile-foundation/docs/mobile/`

## 근거 자료

| 자료 | 위치 | 쓴 곳 |
| --- | --- | --- |
| 과제계획서 (10/28) | `C:\Users\rnzus\OneDrive\Desktop\11조. 우리는한다스_과제계획서.hwp` | 목적, 정량 목표(1개 층, 30cm, 8항목) |
| 산학협력프로젝트 계획서 (10/14) | `C:\Users\rnzus\OneDrive\Desktop\11팀_우리는한다스_팀_산학협력프로젝트 계획서.hwp` | 손잡이 앵커·손등 판정, 안전 설계, 평가 항목 |
| 위 두 문서의 본문 추출본 | `out/mobile-foundation/out/sources/*.txt` (git 제외, 팀원 연락처 포함이라 커밋하지 않음) | 위와 같음 |
| 명세서 | `docs/SPEC.md` (11/22 스마트폰 조건, 14장 계약) | 유지되는 장의 참조 |
| 이전 모바일 설계안 | `docs/MOBILE_AR_PLAN.md` | 반례·0b·착용·정지 설계를 옮김 |
| 인수인계 | `docs/HANDOFF.md` "스마트폰 AR 개발 재개 지점", "S26 정지 상태 정렬 실험" | 현재 상태, 실측값 |
| 계약·설정 | `contracts/`, `unity/Assets/FireDrill/Config/*.json` | 평가 규칙, 손잡이 0.5초, 자세 0.7 |
| 코드 | `Runtime/Flow/GameFlow.cs`, `Runtime/World/BuildingView.cs`, `Runtime/Platform/TrackedBuildingSpace.cs`, `Platform/Mobile/` | 구현된 계약 |
| 실기 기록 | `out/map-backup/` (지도 2판, 진단 로그), `out/diag-build.log` | 정렬 실측 |

## 승인되면 할 일

1. `docs/SPEC.md`에서 플랫폼·공간·입력·검수 장을 SPEC_MOBILE로 대체하고, 유지되는 장은 그대로 둔다.
2. `AGENTS.md` "현재 범위"를 고친다(PC 데모만 → 스마트폰 최종 + PC 기준 구현).
3. SPEC_MOBILE 10장의 새 계약(`floor_map`, `diag_event`, `mobile_lens`)을 `contracts/`에 추가한다.
4. `docs/MOBILE_AR_PLAN.md`는 이 묶음으로 대체됐다고 표시한다.
