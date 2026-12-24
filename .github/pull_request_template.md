<!-- v2 작업 PR. 기준 브랜치는 v2/main이다. 모르면 AGENTS.md "단일 기준 (v2)"를 본다. -->

## 무엇을 했나
- 계층: L?  /  명세서: `docs/v2/L?_*.md` 6절의 어느 단위인지
- 

## 기본 확인
- [ ] base 브랜치가 `v2/main`이다 (`main` 아님)
- [ ] 브랜치 이름이 `v2/<담당>-<일>`이다
- [ ] `server/.env`, 토큰, 연락처를 커밋하지 않았다

## 경계 (INTERFACES I1~I14)
- 닿는 I번호: <!-- 예: I5, I6. 없으면 "없음" -->
- [ ] 경로·메시지 종류·칸 이름·값이 `docs/v2/INTERFACES.md`와 글자 그대로 같다
- [ ] 같은 모양을 새로 정의하지 않고 계약 코드(`contracts/schemas/`, `server/app/schemas.py`, `Core/Contracts/`, `Runtime/Contracts/`)를 썼다
- INTERFACES와 다른 점: <!-- "없음", 또는 무엇이 왜 다른지와 계약 담당(D)과 합의한 곳 -->

## 시험
- 명세서 8절 방법으로 돌린 것과 결과:
- 9절 검수 기준 중 채운 것:
- Python (`uv run --project server python -m pytest server/tests`): CI 결과
- Unity (EditMode/PlayMode, 로컬): <!-- 통과 수/전체, 안 돌렸으면 이유 -->
