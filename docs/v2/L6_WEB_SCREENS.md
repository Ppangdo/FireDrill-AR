# L6 웹 화면 — 계층 명세서 (초안)

> **상태: 초안 (2026-12-11), INTERFACES 확정안 v1에 맞춤, 사람 승인 전.** [README.md](README.md)의 결정 D1~D8과 [INTERFACES.md](INTERFACES.md) 확정안 v1을 따른다. 둘이 다르면 INTERFACES.md가 맞다. 승인 전까지 저장소의 단일 기준은 `docs/SPEC.md`다.
> 흐름은 [../mobile/FLOW.md](../mobile/FLOW.md) 3a(버튼 설치), 6a(훈련 중 조작), 7(훈련 끝), 10(레포트 확인)을 따른다.

## 1. 목적과 범위

**선생님이 PC 브라우저 하나로 훈련을 지켜보고 막힌 조작을 대신 해 주며, 끝난 훈련을 학생과 함께 되짚게 한다.**

L6는 PC 웹 화면 두 개다.

| 화면 | 쓰는 때 | 하는 일 |
| --- | --- | --- |
| 교관 화면 | 버튼 설치(3a), 훈련 중(6~7) | 맵별 진행 중인 run과 폰 상태, 비상 중단, 버튼 목록과 짝 관리, 설치 확인, 기물별 대신 누르기, 경고 |
| 레포트 뷰어 | 수업 뒤(10) | 반 목록 → 학생별 레포트 상세 → 반 요약 |

**전제**
- 선생님과 학생이 같은 화면을 함께 본다(D8). 학생 로그인은 없다.
- 학생은 학번(학년-반-번호)으로만 나온다. 이름은 없다(D6). L6에는 이름을 넣는 칸을 만들지 않는다.
- 망은 훈련용 공유기 하나다(D4). **인터넷이 없을 수 있다.** 그래서 외부 CDN, 웹 글꼴, 외부 라이브러리를 쓰지 않는다.
- 화면은 노트북(가로 1280px 이상)과 프로젝터를 기준으로 한다. 폰 브라우저에서도 깨지지 않게만 한다.

**하지 않는 것**
- 맵·시나리오 편집, 맵 올리기·검사(L1).
- API와 저장(L2). L6는 필요한 응답 모양만 요구한다(5절, 11절).
- 점수 계산. L6는 받은 점수를 보여 주기만 한다. 반 요약의 평균도 서버가 낸다(I10).
- LLM 호출. 레포트 문장은 서버에 저장된 것을 보여 준다.
- 학생 개인 열람, 학생 로그인(D8).
- 레포트 지우기, 학번 고치기(10절 미결정).
- 버튼 펌웨어 설정, 버튼 토큰 발급(L3·L2).
- 훈련 시작. run은 폰이 만든다(I12). 교관 화면은 중단만 한다.

## 2. 쓰는 경계

| 경계 | 방향 | L6가 쓰는 요청 | 어디에 |
| --- | --- | --- | --- |
| I4 맵 목록·내려받기 | L2 → L6 | `GET /maps`, `GET /maps/{fm}/versions/{v}` | 맵 이름, 짝 정할 대상 목록, 레포트 경로를 그릴 바탕 |
| I10 레포트 조회 | L2 → L6 | `GET /reports`, `GET /reports/{run_id}`, `GET /reports/summary` | 레포트 뷰어 전체 |
| I11 교관 명령·상태 | L6 ↔ L2 | `GET /staff/devices`, `POST /staff/abort/{device_id}`, `GET /staff/runs/active`, `POST /staff/runs/{rid}/close`, `GET /staff/buttons`, `PUT`·`DELETE /maps/{fm}/buttons/{button_id}`, `POST /staff/press`, `GET /staff/ui-config` | 교관 화면 전체, 화면 설정(5.3의 `web.*`와 `buttons.ack_timeout_s`) |
| (있음) 내보내기 | L2 → L6 | `GET /runs/{rid}/export` | 레포트 상세의 "CSV 내려받기" 링크 |

- L6는 I5(버튼 신호), I6(기물 작동), I12(훈련 세션)를 직접 쓰지 않는다. 그 결과(`reason`, ack `result`, `phase`, run 상태와 `closed_by`)를 I10·I11 응답으로 본다.
- **인증**은 기존 기기 토큰이다(INTERFACES 공통 규칙). 교관용 토큰을 `DEVICE_TOKENS`에 하나 둔다(예: `staff:<토큰>`). 화면 주소의 `?token=`으로 받아 모든 요청에 `X-Device-Token` 헤더로 보낸다.
- **오류 응답**은 기존 `ErrorResponse {error: {code, message}}`다. v1에서 더한 code 가운데 L6가 받는 것은 `unknown_button`, `unknown_target`이다. L6는 모르는 `code`라도 `message`를 보여 준다.

## 3. 구성 요소 (페이지)

기술은 **기존과 같이 FastAPI가 내주는 정적 HTML/JS/CSS**다. 빌드 도구, 프레임워크, 외부 라이브러리를 쓰지 않는다.

이유는 다음과 같다.
- 지금 `/staff`가 이 방식이고 시험(`test_staff_page`)도 있다.
- 개발 PC는 서명 없는 실행 파일이 막힌다(AGENTS.md). Node 기반 빌드 도구는 설치·실행이 막힐 수 있다.
- 망에 인터넷이 없어도 돌아야 한다(D4).
- 화면이 두 개뿐이고 상태가 단순하다. 경로 그리기는 SVG로 충분하다.

JS는 브라우저 기본 모듈(`<script type="module">`)로 나눈다. 최신 Chrome·Edge를 기준으로 한다.

| 파일 (`server/app/static/`) | 주소 | 하는 일 |
| --- | --- | --- |
| `staff.html` | `GET /staff?token=` (있음) | 교관 화면 뼈대 |
| `staff.js` | `/static/staff.js` | 교관 화면: 주기 갱신, 경고 계산, 중단, 짝 관리, 설치 확인, 대신 누르기 |
| `reports.html` | `GET /staff/reports?token=` (새로) | 레포트 뷰어 뼈대 |
| `reports.js` | `/static/reports.js` | 레포트 뷰어: 주소 해시로 화면 전환(반 목록·반·상세), 요약 |
| `mapview.js` | `/static/mapview.js` | 맵 묶음(I4)을 SVG로 그림. 경로, 시점 표시, 다시 보기 |
| `common.js` | `/static/common.js` | 토큰, `api()`(헤더·시간 제한·오류 변환), 글자 이스케이프, 시각·경과 표시, 설정 읽기 |
| `labels_ko.js` | `/static/labels_ko.js` | 화면 글자: 결과, 등급, 기물 종류, 구역 종류, 경고, 거절 이유, 근거(evidence) 키의 한국어 |
| `common.css` | `/static/common.css` | 지금 `staff.html`의 색 변수·어두운 모드를 옮긴 것, 인쇄용 규칙, "크게 보기" |
| `selftest.html` | `/static/selftest.html` | 순수 함수 자체 시험(8절). 서버를 부르지 않는다 |

- `/static/`의 파일에는 데이터가 없다. 그래서 토큰 없이 내준다(INTERFACES 공통 규칙). 데이터 요청은 모두 토큰을 검사한다.
- 두 화면은 위쪽 막대에서 서로 연결한다. 연결할 때 토큰을 같이 넘긴다.
- **토큰 다루기**: 페이지가 열리면 `?token=`을 `sessionStorage`에 옮기고 `history.replaceState`로 주소에서 지운다. 프로젝터에 주소가 비치지 않게 하기 위해서다. 새로 고침하면 `sessionStorage`에서 다시 읽는다.
- 학생 데이터는 브라우저에 저장하지 않는다(`localStorage` 안 씀). `sessionStorage`에는 토큰과 화면 상태(필터, 점수 가리기, 설치 확인 시작 시각)만 둔다.

## 4. 동작

### 4.1 공통

- **갱신**: 교관 화면은 `web.staff_poll_s`마다 읽는다. 앞 요청이 안 끝났으면 이번 차례를 건너뛴다(요청이 쌓이지 않게). 요청마다 `web.request_timeout_s` 시간 제한을 둔다.
- **시각**: "n초 전"은 응답의 `server_time`과 응답 안의 시각의 차이로 낸다. 브라우저 시계는 쓰지 않는다(INTERFACES: 장치 사이 시각은 서버 시각). 화면에 보이는 시각은 브라우저 지역 시간 `HH:MM:SS`다.
- **글자**: 서버에서 온 글자는 모두 이스케이프한다. 학번에도 사람이 친 글자가 들어 있다.
- **색만으로 구분하지 않는다**: 등급·경고·결과는 글자와 같이 나온다. 프로젝터는 색이 흐리다.
- **크게 보기**: 위쪽 막대의 단추로 글자를 `web.large_scale`배로 키운다. 함께 볼 때 쓴다.

### 4.2 교관 화면 (`/staff`)

한 페이지에 위에서 아래로 놓는다.

```
┌ 위쪽 막대: 교관 화면 | 서버: 연결됨 (12:03:41 갱신) | 경고 2 | [레포트 보기] [크게 보기] ┐
├ 경고 띠 (경고가 있을 때만) ────────────────────────────────────────────┤
├ A. 진행 중인 훈련 (맵마다 카드) ─────────────────────────────────────────┤
├ B. 훈련에 묶이지 않은 폰 ─────────────────────────────────────────────┤
└ C. 버튼 (표, 짝 관리, 설치 확인) ────────────────────────────────────────┘
```

**갱신할 때 읽는 것**

| 요청 | 주기 | 어디에 쓰나 |
| --- | --- | --- |
| `GET /staff/runs/active` | `web.staff_poll_s` | A, 경고 |
| `GET /staff/devices` | `web.staff_poll_s` | A(폰 상태), B |
| `GET /staff/buttons` | `web.staff_poll_s` | C, A의 대상 상태, 경고 |
| `GET /maps` | `web.maps_poll_s` | 맵 이름, 짝 정할 맵 선택 |
| `GET /maps/{fm}/versions/{v}` | 처음 한 번 (버전은 바뀌지 않으므로 메모리에 보관) | 대상 이름 만들기 |

세 요청은 동시에 보낸다. 하나가 실패해도 나머지 영역은 그린다.

**A. 진행 중인 훈련 (맵 카드)**

맵마다 카드 하나다. 맵은 `GET /staff/runs/active`의 `maps` 순서대로다. 진행 중인 run이 없는 맵은 접힌 한 줄("대기 중")로 줄인다.

run이 있는 카드에 나오는 것은 다음과 같다.

| 칸 | 출처 | 비고 |
| --- | --- | --- |
| 맵 이름·버전, 시나리오 | `active_run` | |
| 학번 | `active_run.participant_code` | 이름 없음 |
| 기기 | `active_run.device_id` + `/staff/devices`의 `connected` | "연결 끊김"이면 빨강 |
| 단계 | `status.phase` (I12: `align`, `student`, `put_on`, `lens_fit`, `standing`, `door_check`, `briefing`, `training`, `abort_confirm`, `tracking_hold`, `end`) | 한국어로 보여 준다. 착용·브리핑 중인지 여기서 안다. 없으면 "-" |
| 상태, 경과, 구역, 신체 단계 | `/staff/devices`의 `status` (`state`, `t`, `zone`, `stage`) | 구역은 맵 묶음의 구역 이름으로 바꿔 보여 준다 |
| FED 막대 | `status.fed` | `web.fed_mid`, `web.fed_high`로 색을 바꾼다(지금 JS의 0.3/0.6을 옮김) |
| 상태 수신 | `status_age_s` | `web.status_stale_s` 넘으면 "상태 수신 없음" |
| [비상 중단] | `POST /staff/abort/{device_id}` | 확인 창 → 보냄. 지금 동작 그대로 |
| [맵 잠금 풀기] | `POST /staff/runs/{rid}/close` | 폰이 꺼지거나 끊겨 run이 남아 맵이 잠겼을 때 쓴다. 확인 창("이 run을 닫습니다. 레포트에는 닫힘(교관)으로 남습니다") → 보냄. run은 `closed`(`closed_by: staff`)가 된다 |
| 대신 누르기 | 아래 | |
| 최근 조작 | `active_run.presses` | 시각, 대상, 출처(버튼/교관), 넘김 여부·`reason`, ack `result`·`reason` |

**맵 잠김과 409 `map_busy`**
- 한 맵에는 진행 중인 run이 하나뿐이다(I12). 다음 학생의 폰이 run을 만들 때 그 맵에 run이 남아 있으면 폰은 409 `map_busy`와 `busy {run_id, device_id, participant_code, started_at}`를 받아 "맵 사용 중"을 띄운다.
- 그 `busy`는 이 카드의 학번·기기·시작 시각과 같다. 선생님은 카드를 보고 남은 run이 정말 끝난 것인지 판단한다.
- 끝난 것이면 [맵 잠금 풀기]를 누른다. 같은 기기가 새 run을 만들면 서버가 옛 run을 스스로 닫으므로(`closed_by: replaced`) 이 단추가 필요 없다. 다른 폰으로 바꿨을 때 쓴다.
- 서버가 `runs.stale_s` 동안 신호 없는 run을 닫으면(`closed_by: stale`) 카드는 다음 갱신에서 "대기 중"으로 돌아간다.

**대신 누르기 (기물별)**
- 카드 안에 대상마다 단추 하나를 둔다. 대상은 **그 run의 맵 버전에 있는 기물(`o_`, `window` 제외)과 손잡이가 있는 문(`e_`)**이다. 짝이 없어도 된다(I11, 버튼이 죽은 경우). 짝 있는 대상을 위에, 짝 없는 대상은 "버튼 없는 대상"으로 접어 아래에 둔다.
- 단추 글자: 짝 표의 `label`, 짝이 없으면 4.2 짝 정하기의 기본 이름. 아래 작은 글자로 그 대상의 마지막 조작 결과(반영됨, 무시됨, 거절됨, ack 안 옴, 안 보냄)를 보인다.
- 실수로 누르는 것을 막는다. 첫 클릭에 단추가 "한 번 더 눌러 확인"으로 바뀐다. `web.confirm_window_s` 안에 다시 누르면 `POST /staff/press {floor_map_id, target_id}`를 보낸다. 시간이 지나면 원래대로 돌아간다. 모달 창은 쓰지 않는다(훈련 중에는 빨라야 한다).
- 보낸 뒤: 응답의 `press_id`로 그 조작을 "최근 조작"에서 따라간다. ack의 `result`가 `applied`면 "반영됨", `ignored`면 "폰이 무시함", `rejected`면 "훈련이 거절함"과 `reason`을 보인다. `buttons.ack_timeout_s` 안에 ack가 없으면 경고 띠에 올린다.
- 대신 누르기는 레포트에 횟수로 남는다(`source: staff`). 단추 옆에 "레포트에 표시됨"을 작게 적어 둔다.

**B. 훈련에 묶이지 않은 폰**
- `/staff/devices` 가운데 A에 나오지 않은 폰이다. `kind: web`인 기기(교관 화면)는 뺀다(I11).
- 지금 카드(상태, 구역, 경과, FED, [비상 중단])를 작게 그대로 쓴다. 착용·정렬 중인 폰을 보는 데 쓴다.

**C. 버튼**

표 한 줄이 버튼 하나다. 서버가 아는 버튼(토큰이 있는 버튼)은 신호를 한 번도 안 보냈어도 나온다.

| 칸 | 출처 | 보이는 모양 |
| --- | --- | --- |
| 버튼 ID | `button_id` | |
| 짝 | `pairs[]` (`floor_map_id`, `target_id`, `label`) | "3층 맵: 소화기1". 맵마다 한 줄. 최신 맵 버전에 그 대상이 없으면 "최신 버전에 없음" 표시 |
| 마지막 신호 | `last_seen_at`, `boot` | "12초 전". `web.button_silent_s` 넘으면 "응답 없음". `boot`가 바뀌면 "다시 켜짐"을 작게 |
| 배터리 | `battery_pct` | `web.battery_low_pct` 이하이면 "배터리 낮음" |
| 신호 세기, 펌웨어 | `rssi`, `fw` | 작은 글자 |
| 마지막 누름 | `last_press` (`routed`, `reason`, `ack.result`, `ack.reason`) | "3초 전 · 반영됨" / "3초 전 · 폰이 무시함(훈련 중 아님)" / "넘기지 않음: 진행 중인 훈련 없음" 등 |
| 조작 | | [짝 정하기] [풀기] |

- **방금 눌림**: `last_press`가 `web.just_pressed_s` 안이면 그 줄을 밝게 칠하고 "방금 눌림"을 크게 띄운다. 짝이 없는 버튼도 띄운다. 그래서 손에 든 버튼이 표의 어느 ID인지 눌러서 찾을 수 있다.
- **정렬**: 기본은 "짝 있는 맵 → 대상 이름" 순이다. 단추 하나로 "마지막 누름 최근 순"으로 바꾼다.
- **맵 거르기**: 맵 선택 상자로 그 맵에 짝이 있는 버튼만 보인다. "짝 없음"도 고를 수 있다.

**짝 정하기·바꾸기·풀기**
1. [짝 정하기]를 누르면 그 줄 아래에 편집 줄이 열린다.
2. 맵을 고른다(`GET /maps`). 그 맵의 최신 버전 묶음(I4)에서 대상 목록을 만든다.
   - 기물: `floor_map.objects` 가운데 `window`를 뺀 것. 이름은 "기물 종류(구역 이름)"이다. 예: "소화기(3층 복도)".
   - 문 손잡이: `edges` 가운데 `type: door`인 것. 이름은 "문 손잡이(구역 A ↔ 구역 B)"이다.
   - 이미 다른 버튼과 짝인 대상은 "버튼 n개 있음"을 붙인다. 한 대상에 버튼 여러 개는 허용한다(I11).
3. `label`은 위 이름을 기본으로 채운다. 고칠 수 있다(예: "소화기1"). 폰 화면과 대신 누르기 단추에 쓰인다.
4. [저장] → `PUT /maps/{fm}/buttons/{button_id} {target_id, label}`. 이미 그 맵에 짝이 있으면 바꾸기가 된다.
5. [풀기] → 확인 창 → `DELETE /maps/{fm}/buttons/{button_id}`.

- 편집 줄 위에 "짝을 바꿔도 맵 버전은 그대로입니다"를 적어 둔다.
- 그 맵에 진행 중인 run이 있으면 저장 전에 확인 창을 한 번 더 띄운다. "훈련 중입니다. 바꾸면 지금 학생의 버튼이 바로 바뀝니다"(10절 Q4).

**설치 확인 (흐름 3a)**
1. 맵을 고르고 [설치 확인 시작]을 누른다. 그 시각(서버 시각, 마지막 응답의 `server_time`)을 `sessionStorage`에 둔다.
2. 그 맵에 짝이 있는 버튼이 체크 목록으로 나온다. 대상 이름 순이다.
3. 선생님이 버튼을 하나씩 누른다. `last_press.received_at`이 시작 시각 뒤인 버튼에 "확인됨"이 붙는다. 위에 "n / m 확인"이 나온다.
4. 확인 중에 짝이 없는 버튼이 눌리면 "짝 없는 버튼 btn_… 눌림"을 띄운다. 그 자리에서 짝을 정할 수 있다.
5. 진행 중인 run이 없으면 신호는 폰에 가지 않는다(`routed: false`, 이유 `no_active_run`). 이 경우는 정상으로 보고 "확인됨"으로 친다.

설치 확인은 화면 안의 상태일 뿐 서버에 남기지 않는다.

**경고**

경고는 위쪽 막대의 개수와 경고 띠에 나온다. 띠의 줄을 누르면 해당 카드나 표 줄로 간다.

| 경고 | 조건 | 무게 | 같이 주는 조작 |
| --- | --- | --- | --- |
| 버튼 응답 없음 | 마지막 신호가 `web.button_silent_s`보다 오래됨 | 그 버튼의 맵에 진행 중인 run이 있으면 빨강, 없으면 노랑 | 대신 누르기 단추로 이동 |
| ack 안 옴 | `routed: true`인 조작에 `buttons.ack_timeout_s` 안에 ack가 없음 | 빨강 | 같은 대상 대신 누르기 |
| 폰이 무시함 | ack `result: ignored`. `reason`(`not_training`, `paused`, `other_run`, `unknown_target`)을 한국어로 | `not_training`·`paused`는 노랑, `other_run`·`unknown_target`은 빨강 | `unknown_target`이면 짝 확인으로 이동 |
| 훈련이 거절함 | ack `result: rejected`. `reason`(L5가 줌, 예 `no_towel`, `already_done`)을 보임 | 노랑 (학생 행동 순서 문제일 수 있음) | 없음 |
| 넘기지 않음 | 진행 중인 run이 있는 맵의 버튼인데 `routed: false` (이유 `device_offline`, `unpaired`, `too_old`) | 빨강 | 같은 대상 대신 누르기 |
| 맵 잠김 | 진행 중인 run의 기기가 `connected: false`이고 상태도 `web.status_stale_s` 넘게 없음 | 빨강 | 맵 잠금 풀기 |
| 배터리 낮음 | `battery_pct` ≤ `web.battery_low_pct` | 노랑 | 없음 |
| 폰 연결 끊김 | 진행 중인 run의 기기가 `connected: false` | 빨강 | 없음 |
| 폰 상태 수신 없음 | `status_age_s` > `web.status_stale_s` | 노랑 | 없음 |
| 서버 연결 실패 | 요청 실패 | 빨강, 위쪽 막대에 | 없음 (자동 재시도) |

- 연타 무시(`debounced`)는 경고가 아니다. 진행 중 run이 없는 맵의 `no_active_run`도 경고가 아니다(설치 확인). 최근 조작에 회색으로만 남긴다.
- 조건이 풀리면 경고는 다음 갱신에서 사라진다. 소리는 내지 않는다(10절 Q5).

### 4.3 레포트 뷰어 (`/staff/reports`)

주소 해시로 화면을 바꾼다. 뒤로 가기가 그대로 동작한다.

| 해시 | 화면 |
| --- | --- |
| `#/` | 반 목록 |
| `#/class/{학년}-{반}` | 반 화면: [학생] [반 요약] 탭 |
| `#/class/{학년}-{반}/summary` | 반 요약 탭 |
| `#/run/{run_id}` | 레포트 상세 |

위쪽 막대에 필터를 둔다: 맵(`GET /maps`, "전체" 포함), 기간(`from`, `to`, 기본은 오늘부터 `web.reports_default_days`일 전까지). 필터는 모든 요청의 쿼리로 간다.

**반 목록 (`#/`)**
- `GET /reports?floor_map_id=&from=&to=`를 한 번 읽어 학번 앞부분 `학년-반-`으로 묶는다.
- 학번이 `학년-반-번호` 모양이 아니면 "기타"로 묶는다.
- 반 카드: "2학년 3반", 학생 수, 훈련 수, 마지막 훈련 날짜.
- 반 앞부분은 늘 끝의 `-`까지 붙여 거른다(`2-1-`). 그래야 `2-1-`이 `2-10-`을 잡지 않는다.

**반 화면 · 학생 탭**
- `GET /reports?participant=2-3-&...`.
- 표 한 줄이 학생 한 명이다. 번호 순이다.

| 칸 | 내용 |
| --- | --- |
| 번호 | 학번의 마지막 부분 |
| 훈련 횟수 | 그 학생의 run 수 |
| 최근 훈련 | 날짜·시각, 맵 이름·버전 |
| 결과 | 탈출 성공·구조됨·실패·시간 초과·중단·진행 중(`ended_at: null`)·평가 없음(`outcome: null`) |
| 총점 | `total_pct`. 평가가 없으면 "-" |
| 표시 | `server_check_status`가 `mismatch`면 "서버 재계산 다름", `missing_events`면 "서버 기록 모자람", `error`면 "서버 재계산 오류". `staff_input_count`가 0보다 크면 "대신 누르기 n회" |

- 취소된 run(`cancelled`)은 서버가 목록에서 뺀다. 그래서 훈련 횟수는 RUN_START가 있었던 run만 센다.
- 줄을 누르면 최근 run의 상세로 간다. 줄 끝 [이전 기록]을 펴면 그 학생의 다른 run이 나온다.
- **점수 가리기**: 탭 위의 토글로 총점과 결과 칸을 가린다. 반 전체가 보는 화면에서 다른 학생의 점수가 비치지 않게 하기 위해서다. 상태는 `sessionStorage`에 둔다(기본값은 10절 Q3).

**레포트 상세 (`#/run/{run_id}`)**

`GET /reports/{run_id}`를 읽고, 그 run의 맵 버전 묶음 `GET /maps/{fm}/versions/{v}`를 읽는다.

왼쪽에 맵, 오른쪽에 점수를 놓는다. 좁은 화면과 인쇄에서는 위아래로 놓는다.

머리 부분
- 학번, 날짜·시각, 맵 이름·버전, 시나리오, 시도 번호, 걸린 시간(`evaluation.elapsed_s`).
- 결과(크게, 글자로). 중단이면 `run.abort`의 주체와 이유를 붙인다. 예: "중단 — 시스템(추적 상실)".
- 서버가 닫은 run(`closed_by`)이면 결과 밑에 이유를 적는다: `stale` "신호가 끊겨 서버가 닫음", `replaced` "같은 폰이 새 훈련을 시작해 닫힘", `staff` "교관이 맵 잠금을 풀어 닫힘".
- 총점(크게).
- 알림 줄(해당할 때만):
  - **서버 재계산** (`server_check.status`): `match`면 표시하지 않는다. `mismatch`면 노란 띠 "서버 재계산과 다름", 펴면 `diff`를 항목별 "폰 / 서버"로 보여 준다. `missing_events`면 "서버에 이벤트가 다 오지 않아 비교하지 못함", `error`면 "서버 재계산 오류". 어느 경우든 "점수는 폰 결과가 정본입니다"를 적는다(I9).
  - **선생님 대신 누르기 n회**: 펴면 `staff_inputs`(시각 t, 대상 이름, 남은 이벤트)를 보여 준다.
  - **버튼 기록**: 펴면 `button_log`(시각, 대상, 출처, 넘김 여부·`reason`, ack `result`·`reason`, `latency_ms`)를 표로 보여 준다. 학생이 버튼을 눌렀는데 반영되지 않은 경우를 되짚을 때 쓴다.
  - **기본 문장 사용**: `report_text.fallback_used == true`이면 "LLM 대신 기본 문장"을 작게 적는다.

항목 표 (`evaluation.items` 순서, 10개)

| 칸 | 출처 |
| --- | --- |
| 항목 이름 | `items_meta[id].name` (I10) |
| 등급 | 좋음·보통·미흡·해당 없음 (글자 + 색) |
| 점수 | `points / max`. 해당 없음이면 "-" |
| 근거 | `evidence`의 키·값. 키는 `labels_ko.js`로 바꾸고, 모르는 키는 그대로 보인다 |
| 문장 | `report_text.items[id]`의 잘한 점·고칠 점·행동요령 |
| 근거 조항 | `rule_ref` (작은 글자) |

- 해당 없음 항목은 표 아래로 모으고 흐리게 한다.
- 위에 `report_text.summary`를 놓는다. 그 밑에 "문장은 AI가 썼고 점수는 규칙으로 계산했습니다"를 작게 적는다.

맵 위 경로 (`mapview.js`)
- 위에서 내려다본 그림이다. 건물 좌표 `x`는 오른쪽, `z`는 위쪽이다(SVG의 y = −z). 그래서 A→B 방향이 화면 위쪽이다.
- 그리는 것: 구역 다각형(종류별 색, 이름), 문·통로(문틀 `jamb_left`–`jamb_right` 선, 처음에 닫힌 문은 굵게), 기물 점(종류 글자), 불 시작 구역 표시, 출구 구역 표시, `weak_zones` 빗금.
- 경로: `path`의 `[x, z]`를 선으로 잇는다. 시각에 따라 색이 옅음→짙음으로 바뀐다. 이웃한 두 점의 `t` 차이가 `web.path_gap_s`보다 크면 선을 끊는다(추적이 잠깐 끊긴 곳).
- 표시: 출발점, 끝점, 대신 누르기 시점(그 `t`에 가장 가까운 경로 점).
- **다시 보기**: 맵 아래 시간 막대. 끌면 점이 경로를 따라 움직이고 그때의 구역과 `c_head`(evaluation.timeline)가 나온다. [재생]은 `web.replay_speed`배로 돈다. 시간 막대 밑에 `c_head` 그래프를 얇게 그린다.
- 맵 범위는 구역 다각형 전체에 `web.map_margin_m`을 더한 것이다.
- **맵 버전이 다르면 그림이 틀린다.** 그래서 반드시 run의 `floor_map_version`을 내려받는다. `latest`를 쓰지 않는다.

아래 단추
- [CSV 내려받기] → `/runs/{rid}/export?token=`(있음).
- [인쇄] → 브라우저 인쇄. 인쇄용 CSS가 위쪽 막대와 단추를 숨긴다.
- [반으로] [이전 학생] [다음 학생] (같은 반의 번호 순).

**반 요약 탭**
- `GET /reports/summary?participant=2-3-&floor_map_id=&from=&to=&basis=latest`.
- 맵 필터가 "전체"이고 그 반이 맵 여러 개에서 훈련했으면 "맵이 섞여 있습니다"를 띄운다. 시나리오가 달라 항목 평균의 뜻이 달라지기 때문이다.

| 영역 | 내용 |
| --- | --- |
| 머리 | 학생 수, 훈련 수, 기준("학생별 최근 1회" / "모든 훈련") 전환 |
| 결과별 인원 | 탈출 성공·구조됨·실패·시간 초과·중단, 숫자와 가로 막대 |
| 총점 | 평균, 가장 낮음, 가장 높음 |
| 항목별 평균 | 항목마다 가로 막대 하나(득점률 %). 해당 없음은 빼고 낸 값이고 "n명 중 m명 해당"을 붙인다. 낮은 순 |
| 많이 놓친 항목 | 위에서 `web.missed_top_n`개. 미흡 인원과 `items_meta[id].guideline`(행동요령) 문장 |

- 요약에는 학번을 쓰지 않는다. 반 전체가 봐도 된다.
- 막대를 누르면 학생 탭으로 가서 그 항목 등급으로 거른다(상세를 학생 수만큼 부르지 않고, 목록의 `grades` 칸을 쓴다).

## 5. 데이터 형식과 설정 키

### 5.1 L6가 쓰는 응답 모양 (I11)

이름과 모양은 INTERFACES v1 I11·I5·I6·I12를 따른다. 아래는 L6가 읽는 칸만 모은 것이다. 모든 응답에 `schema_version`과 `server_time`(ISO 8601)이 있다(공통 규칙). 시각은 모두 서버 시각이다.

**조작 기록 한 건 (`press`)**: `presses[]`와 `last_press`가 같은 모양이다.
```
{ "press_id": "p_...", "source": "button" | "staff", "button_id": "btn_ext1" | null,
  "target_id": "o_ext_1", "received_at": "...",
  "routed": true,
  "reason": null | "unpaired" | "no_active_run" | "debounced" | "device_offline" | "too_old",   // I5
  "ack": null | { "result": "applied" | "ignored" | "rejected",                                   // I6
                  "reason": null | "...", "t": 12.3 | null, "received_at": "..." } }
```
- `ack: null`이고 `routed: true`이면 아직 ack가 없는 것이다. `server_time − received_at`이 `buttons.ack_timeout_s`를 넘으면 L6가 "ack 안 옴"으로 본다.
- `routed: false`이면 ack를 기다리지 않는다.
- `ack.received_at`은 서버가 ack를 받은 시각이다. 이름은 11절 N1.

`GET /staff/runs/active` (맵마다 한 줄, run 없는 맵도 넣음)
```
{ "schema_version": 1, "server_time": "...",
  "maps": [
    { "floor_map_id": "fm_3f", "name": "본관 3층", "latest_version": 4,
      "active_run": null | {
        "run_id": "...", "session_id": "...", "participant_code": "2-3-15",
        "device_id": "phone-01", "floor_map_version": 4, "scenario_id": "s_day",
        "attempt": 1, "started_at": "...",
        "presses": [ press, ... ] } } ] }      // 새것부터, web.recent_presses_n개
```
- `active_run`의 학번·기기·시작 시각은 폰이 409 `map_busy`로 받는 `busy {run_id, device_id, participant_code, started_at}`와 같은 값이다. 그래서 폰 화면의 "맵 사용 중"과 교관 화면의 카드를 맞춰 볼 수 있다(4.2 A).

`GET /staff/buttons` (신호가 없던 버튼도 넣음)
```
{ "schema_version": 1, "server_time": "...",
  "buttons": [
    { "button_id": "btn_ext1",
      "pairs": [ { "floor_map_id": "fm_3f", "target_id": "o_ext_1", "label": "소화기1",
                   "in_latest_version": true } ],
      "last_seen_at": "..." | null, "boot": 12 | null, "battery_pct": 87 | null,
      "rssi": -55 | null, "fw": "1.0.2" | null,
      "last_press": null | press } ] }
```

`GET /staff/devices` (있음, 칸 추가): `devices[]`에 `kind: "phone" | "web"`, `status`에 선택 칸 `phase`(I12의 11값).

| 요청 | 응답 | L6가 보이는 오류 |
| --- | --- | --- |
| `POST /staff/press {floor_map_id, target_id}` | `{schema_version, routed, press_id, reason?}` | 404 맵 없음, 422 `unknown_target` |
| `POST /staff/runs/{rid}/close` | `{schema_version, ok}` | 404 run 없음, 이미 닫힌 run이면 오류 `message` (11절 N3) |
| `PUT /maps/{fm}/buttons/{button_id} {target_id, label}` | `{schema_version, ok, ...}` | 404 맵 없음, 422 `unknown_button`·`unknown_target` |
| `DELETE /maps/{fm}/buttons/{button_id}` | `{schema_version, ok}` | 404 |
| `GET /staff/ui-config` | `{schema_version, web: {...5.3...}, buttons: {ack_timeout_s}}` | 404면 화면을 그리지 않음(7절) |

### 5.2 L6가 쓰는 응답 모양 (I10)

`GET /reports?participant=&floor_map_id=&from=&to=`
```
{ "schema_version": 1, "server_time": "...",
  "reports": [   // started_at 새것부터
    { "run_id": "...", "participant_code": "2-3-15",
      "floor_map_id": "fm_3f", "floor_map_version": 4, "scenario_id": "s_day", "attempt": 1,
      "started_at": "...", "ended_at": "..." | null,
      "outcome": "escaped" | ... | null, "total_pct": 72 | null,
      "grades": { "alert": "good", "door_check": "na", ... } | null,
      "staff_input_count": 1,
      "server_check_status": "match" | "mismatch" | "missing_events" | "error" | null } ] }
```
- `participant`는 `G-`, `G-C-`, `G-C-N` 세 모양만 쓴다(I10).
- `cancelled` run(RUN_START 전에 취소)은 목록에 없다. 진행 중(`active`), 끝남(`finished`), 닫힘(`closed`) run은 있다.
- 평가가 없으면 `outcome`, `total_pct`, `grades`가 `null`이다. 닫힌 run이 대개 이렇다.
- `ended_at: null`은 진행 중이다.
- `server_check_status: null`은 평가가 없어 비교하지 않은 것으로 본다(11절 N2).

`GET /reports/{run_id}`
```
{ "schema_version": 1, "server_time": "...",
  "run": { "run_id", "session_id", "participant_code", "device_id",
           "floor_map_id", "floor_map_version", "scenario_id", "attempt",
           "started_at", "ended_at", "outcome",
           "abort": null | { "by": "trainee" | "staff" | "system", "reason": "..." },
           "closed_by": null | "stale" | "replaced" | "staff" },
  "evaluation": { ...evaluation_result.schema.json... } | null,
  "items_meta": [ { "id": "door_check", "name": "문 손잡이 확인", "weight": 10, "mvp": true,
                    "guideline": "..." } ],
  "report_text": null | { "summary": "...", "items": [ {id, good, improve, guideline} ],
                          "model": "...", "fallback_used": false },
  "path": [ [t, x, z, zone], ... ],
  "staff_inputs": [ { "t": 41.2, "target_id": "o_ext_1", "event": "PICKUP", "press_id": "p_..." } ],
  "button_log": [ { ...press..., "latency_ms": 310 | null } ],
  "server_check": null | { "status": "match" | "mismatch" | "missing_events" | "error",
                           "diff": [ { "path": "items[3].grade", "phone": "good", "server": "normal" } ] } }
```
- `closed_by`가 있으면 run은 서버가 닫은 것이다. `stale`은 신호가 `runs.stale_s` 동안 없어서, `replaced`는 같은 기기가 새 run을 만들어서, `staff`는 교관이 맵 잠금을 풀어서다.
- 닫힌 뒤 늦게 온 finish가 있으면 `evaluation`과 `outcome`이 채워져 있다(I12). 그때도 `closed_by`는 남는다.
- `items_meta`는 서버의 `evaluation.json`에서 온다. 항목 이름과 행동요령을 웹에 따로 두지 않는다.
- `button_log`는 그 run으로 간 누름(버튼·교관)과 ack, 지연이다. `latency_ms`는 L2가 재는 "서버가 받음 → ack" 길이로 본다.
- `server_check: null`은 아직 비교하지 않았거나 평가가 없는 것이다.

`GET /reports/summary?participant=&floor_map_id=&basis=latest|all` (+ `from`, `to`, 11절 N4)
```
{ "schema_version": 1, "server_time": "...", "basis": "latest",
  "student_count": 28, "run_count": 28, "floor_map_ids": ["fm_3f"],
  "outcomes": { "escaped": 20, "rescued": 1, "failed": 3, "timeout": 2, "aborted": 2 },
  "total_pct": { "avg": 68.4, "min": 20, "max": 100 },
  "items_meta": [ ... ],
  "items": [ { "id": "door_check", "graded_n": 24, "na_n": 4,
               "avg_ratio": 0.42, "good_n": 8, "normal_n": 4, "poor_n": 12 } ],
  "most_missed": [ "door_check", "nose_mouth", "low_posture" ] }
```
- `basis=latest`는 학생마다 마지막 run만 센다(I10). 해당 없음은 평균에서 빼고 `graded_n`, `na_n`을 준다.
- `avg_ratio`는 해당 run들의 `points / max` 평균이다. `most_missed`는 `poor_n / graded_n`이 큰 순이다. 계산은 서버가 한다. L6는 그리기만 한다.
- 평가가 없는 run은 `outcomes`에도 항목 평균에도 넣지 않는 것으로 본다(서버가 정함).

### 5.3 설정 키

L6의 수치는 모두 서버 설정(`server/app/settings.py`, 환경 변수)에 둔다. 페이지는 열릴 때 `GET /staff/ui-config`로 한 번 읽는다(I11). 읽기 전에는 화면을 그리지 않는다. 설정 파일 필드 이름은 점을 밑줄로 바꾼 것이다(`web.staff_poll_s` → `web_staff_poll_s`, 환경 변수 `WEB_STAFF_POLL_S`).

| 키 | 뜻 | 초깃값(제안) |
| --- | --- | --- |
| `web.staff_poll_s` | 교관 화면 갱신 주기 | 1 |
| `web.maps_poll_s` | 맵 목록 갱신 주기 | 10 |
| `web.request_timeout_s` | 요청 하나의 시간 제한 | 3 |
| `web.status_stale_s` | 폰 상태가 이보다 오래되면 "상태 수신 없음" | 5 (지금 JS의 `STATE_STALE_S`) |
| `web.fed_mid`, `web.fed_high` | FED 막대 색이 바뀌는 값 | 0.3, 0.6 (지금 JS 값) |
| `web.button_silent_s` | 버튼 마지막 신호가 이보다 오래되면 "응답 없음" | `buttons.heartbeat_s`의 3배 |
| `web.battery_low_pct` | 배터리 낮음 경고 | 20 |
| `web.just_pressed_s` | "방금 눌림"을 띄워 두는 시간 | 5 |
| `web.confirm_window_s` | 대신 누르기 두 번째 클릭을 기다리는 시간 | 3 |
| `web.recent_presses_n` | run 카드의 최근 조작 개수 (서버가 자름) | 10 |
| `web.reports_default_days` | 레포트 기간 필터 기본 범위(일) | 30 |
| `web.missed_top_n` | 반 요약의 많이 놓친 항목 수 | 3 |
| `web.path_gap_s` | 경로 선을 끊는 시각 차이 | 3 |
| `web.replay_speed` | 다시 보기 재생 배속 | 4 |
| `web.map_margin_m` | 맵 그림 둘레 여백(m) | 1 |
| `web.large_scale` | "크게 보기" 글자 배율 | 1.5 |

ack를 기다리는 시간은 `web.*`가 아니라 서버의 `buttons.ack_timeout_s`(L2, L6 공용, v1 설정 키)를 쓴다. 서버가 같은 값으로 ack 기록을 다루기 때문이다.

`GET /staff/ui-config` 응답: `{schema_version, web: {staff_poll_s, ...}, buttons: {ack_timeout_s}}`(11절 N5). 키를 빠뜨리면 그 기능은 끄고 화면 위에 "설정 빠짐: 키 이름"을 띄운다. 코드 안에 대신 쓸 값을 두지 않는다.

### 5.4 화면 글자 (`labels_ko.js`)

숫자가 아닌 표시용 글자만 둔다.
- 결과: `escaped` 탈출 성공, `rescued` 구조됨, `failed` 실패, `timeout` 시간 초과, `aborted` 중단 (서버 `templates.py`의 `OUTCOME_KO`와 같게).
- 등급: 좋음·보통·미흡·해당 없음.
- 기물 종류, 구역 종류, 중단 주체·이유, 넘기지 않은 이유(I5 `reason`), ack `result`와 `ignored`의 `reason`(`not_training`, `paused`, `other_run`, `unknown_target`), 착용 단계 `phase` 11값, `closed_by` 3값, `server_check.status` 4값.
- `rejected`의 `reason`은 L5가 정한다. 모르는 값은 그대로 보인다.
- 근거 키: 예 `checked` 확인한 문, `opened` 연 문, `delay_s` 지연(초). 모르는 키는 그대로 보인다.

항목 이름과 행동요령은 여기 두지 않는다(서버의 `items_meta`를 쓴다).

## 6. 지금 코드에서 쓰는 것·바꿀 것·버릴 것

| 구분 | 파일 | 내용 |
| --- | --- | --- |
| 쓰는 것 | `server/app/factory.py` `device_token` | `X-Device-Token` 또는 `?token=` 검사. 그대로 |
| 쓰는 것 | `server/app/factory.py` `GET /staff`, `GET /staff/devices`, `POST /staff/abort/{device_id}` | 그대로. `/staff/devices`에 `kind`, `status.phase` 추가(I11, I12) |
| 쓰는 것 | `server/app/factory.py` `GET /runs/{rid}/export` | 레포트 상세의 CSV 링크 |
| 쓰는 것 | `server/app/devices.py` `DeviceHub.snapshot` | 폰 상태의 출처 |
| 쓰는 것 | `server/app/static/staff.html`의 CSS 변수·어두운 모드, `esc()`, 카드 모양, FED 막대 | `common.css`, `common.js`로 옮긴다 |
| 바꿀 것 | `server/app/static/staff.html` | 제목 "요원 화면" → "교관 화면". 기기 카드 한 줄 → 4.2의 A·B·C. 스크립트는 `staff.js`로 뺀다 |
| 바꿀 것 | `staff.html`의 `STATE_STALE_S = 5`, FED 0.3/0.6 | 코드 안 수치. `web.status_stale_s`, `web.fed_mid`, `web.fed_high`로 옮긴다 |
| 바꿀 것 | `server/tests/test_server.py::test_staff_page` | 지금은 HTML 안에 `"/staff/abort/"`가 있는지 본다. 스크립트를 빼면 그 글자가 `staff.js`로 간다. 시험을 "HTML에 `비상 중단`, `staff.js` 참조" + "`/static/staff.js`에 `/staff/abort/`"로 고친다 |
| 바꿀 것 (L2) | `server/app/factory.py` | `GET /staff/reports`(HTML), `/static` 정적 경로, `GET /staff/ui-config`, `POST /staff/runs/{rid}/close` 추가(I11) |
| 바꿀 것 (L2) | `server/app/settings.py` | 5.3의 `web_*` 필드 추가 |
| 새로 | `server/app/static/` `staff.js`, `reports.html`, `reports.js`, `mapview.js`, `common.js`, `common.css`, `labels_ko.js`, `selftest.html` | 3절 표 |
| 새로 | `server/tests/web_fake/` | 8절의 가짜 서버와 응답 파일 |
| 버릴 것 | `staff.html`의 기기 카드만 있는 화면 구성 | 맵 카드 중심으로 바뀐다. 카드 자체는 B 영역에 남는다 |
| 버릴 것 | "요원" 용어 | 화면 글자는 "교관"으로 쓴다. `docs/SPEC.md` 9장 표의 `/staff` 설명은 승인 때 같이 고친다 |

- `server/app/static/`에는 지금 `staff.html` 하나뿐이다. 다른 정적 파일은 없다.
- `/staff` 주소는 AGENTS.md "요원 화면" 명령과 같게 둔다. 주소는 바꾸지 않는다.

## 7. 오류 처리

| 상황 | 화면 |
| --- | --- |
| 토큰 없음·틀림 (401 `bad_token`) | 화면 전체에 "토큰이 맞지 않습니다. 주소의 token= 을 확인하세요". 갱신을 멈춘다 |
| 서버에 닿지 않음, 시간 초과 | 위쪽 막대 빨강 "서버 연결 끊김 — 마지막 갱신 n초 전". 마지막 데이터를 흐리게 남기고 다음 주기에 다시 시도한다. 중단·대신 누르기 단추는 끈다 |
| 새 API가 없음 (404, 아직 L2가 안 만듦) | 그 영역에만 "서버가 아직 지원하지 않습니다". 나머지는 동작한다. 그래서 지금 서버에서도 기기 카드와 비상 중단은 쓸 수 있다 |
| 설정 읽기 실패 (`/staff/ui-config`) | 404면 "서버가 화면 설정을 주지 않습니다"를 띄우고 화면을 그리지 않는다. 수치를 코드에 두지 않기 위해서다 |
| 설정 키 빠짐 | 그 키를 쓰는 기능만 끄고 "설정 빠짐: 키"를 띄운다 |
| 비상 중단 실패 (404 기기 연결 안 됨) | 카드 아래 "실패: 기기가 연결돼 있지 않습니다"(지금 동작) |
| 대신 누르기 `routed: false` | 단추 아래 이유를 한국어로: 진행 중인 훈련 없음, 폰 연결 끊김, 연타로 무시됨, 너무 늦은 누름 |
| 대신 누르기 422 `unknown_target` | "이 맵 버전에 없는 대상입니다". 대상 목록을 다시 만든다 |
| 맵 잠금 풀기 실패 | 카드 아래 `message`. 이미 닫혔으면 다음 갱신에서 카드가 "대기 중"이 된다 |
| 대신 누르기 요청 실패 | 단추 아래 "보내지 못함: message". 자동으로 다시 보내지 않는다(I6와 같은 이유) |
| 짝 저장 실패 (422 `unknown_button`·`unknown_target`, 404 맵 없음) | 편집 줄 아래 `message`. 편집 줄은 닫지 않는다 |
| 응답의 `schema_version`이 1이 아님 | 위쪽 막대에 "서버 형식이 다릅니다(버전 n)". 아는 칸만 그린다 |
| 레포트에 평가 없음 (`evaluation: null`) | 총점·항목 표 자리에 "평가 결과가 없습니다(중단, 서버가 닫음, 또는 전송 실패)". 경로, 중단 이유, `closed_by`는 보인다 |
| 레포트 문장 없음 (`report_text: null`) | 문장 칸을 비우고 "문장 없음"을 작게 |
| 경로 없음 (`path` 빈 목록) | 맵만 그리고 "경로 기록 없음" |
| 맵 버전 내려받기 실패 | 경로만 빈 격자 위에 그리고 "맵 v4를 불러오지 못함" |
| 모르는 항목 ID, 모르는 근거 키 | 이름 대신 ID를 그대로 보인다. 빼지 않는다 |
| 진행 중인 run의 레포트 (`ended_at: null`) | "진행 중"만 보이고 상세는 끝난 뒤에 열린다 |
| 학번이 형식에 안 맞음 | 반 목록의 "기타"로 묶는다 |

## 8. 따로 시험하는 방법 (가짜 API 응답)

L2가 없어도 L6를 만들고 시험할 수 있어야 한다.

**가짜 서버** (`server/tests/web_fake/fake_api.py`)
- FastAPI 앱 하나. `server/app/static/`을 그대로 내주고, 5절의 요청에 `server/tests/web_fake/fixtures/<장면>/*.json`을 돌려준다.
- 토큰은 `fake-token` 하나다. 실제 `.env`를 읽지 않는다.
- 장면은 주소로 고른다: `/staff?token=fake-token&scene=alerts`. 가짜 서버가 `scene`을 쿠키로 기억한다.
- 시간이 흐르는 장면은 가짜 서버가 `server_time`과 `received_at`을 요청 시각에 맞춰 바꾼다(예: press 3초 뒤 ack).
- 실행: `uv run --project server python -m uvicorn web_fake.fake_api:app --app-dir server/tests --port 8010`.
- `POST`·`PUT`·`DELETE`는 메모리 안의 상태만 바꾼다. 다시 띄우면 처음 상태다.

**장면**

| 장면 | 화면 | 확인할 것 |
| --- | --- | --- |
| `idle` | 교관 | 맵 2개, run 없음, 버튼 4개(짝 3, 짝 없음 1) |
| `running` | 교관 | 맵 하나에 run, 폰 연결, 최근 조작에 버튼·교관 출처가 섞임 |
| `alerts` | 교관 | 응답 없는 버튼, 배터리 낮음, ack 안 옴, 폰이 무시함(`not_training`, `unknown_target`), 훈련이 거절함(`no_towel`), 넘기지 않음(`device_offline`, `too_old`), 맵 잠김, 폰 연결 끊김, 폰 상태 수신 없음이 한 번에 |
| `busy` | 교관 | 폰이 꺼진 채 run이 남은 맵. [맵 잠금 풀기] 뒤 "대기 중"으로 바뀜. 착용 단계 `phase`가 차례로 바뀌는 다른 맵 하나 |
| `install` | 교관 | 몇 초마다 짝 있는 버튼이 차례로 눌림, 중간에 짝 없는 버튼 하나 |
| `old_server` | 교관 | 새 API가 모두 404. 기기 카드와 비상 중단만 동작 |
| `offline` | 교관 | 몇 번 응답 뒤 연결 끊김, 다시 붙음 |
| `bad_token` | 둘 다 | 401 |
| `class` | 뷰어 | 반 2개 + "기타", 반마다 학생 여럿, 한 학생 3회 시도 |
| `report_edge` | 뷰어 | 평가 없음, 문장 없음, 기본 문장, `server_check.status` 4값, `closed_by` 3값(하나는 늦은 finish로 평가 있음), 대신 누르기 2회, `button_log`의 ignored·rejected, 경로 없음, 추적 끊김 구간, 모르는 항목 ID |
| `two_versions` | 뷰어 | 같은 맵의 v1·v2 구조가 다르고, run 하나씩 각 버전 위에서 함 |

**자동 시험**
- `server/tests/test_web_fixtures.py`(pytest): 모든 가짜 응답 파일이 계약 스키마(I10의 `report_list`, `report_detail`, `report_summary`, I11의 `server/app/schemas.py` 모델, `evaluation_result.schema.json`, `map_bundle.schema.json`)를 통과하는지 본다. 그래야 가짜와 진짜가 어긋나지 않는다. CI에서 돈다.
- 같은 파일: 가짜 서버로 `/staff`, `/staff/reports`, `/static/*.js`가 200인지, 모든 JS·CSS에 `http://`·`https://` 외부 주소가 없는지 본다.
- `selftest.html`: 순수 함수(경고 계산, 반 묶기, 학번 앞부분, "n초 전", 좌표 변환, 경로 끊기)를 브라우저에서 돌려 PASS/FAIL을 보인다. Node 없이 돈다. AI는 내장 브라우저로 열어 결과 글자를 읽는다.

**눈으로 보는 시험**
- AI가 가짜 서버를 띄우고 장면마다 화면을 찍어 `out/screenshots/web/<장면>.png`로 남긴다. 사람이 훑어본다.
- 실제 서버와 붙이는 시험은 L2가 생긴 뒤에 9절 E1~E4로 한다.

## 9. 검수 기준

가짜 서버로 확인 (L2 없이)

| # | 기준 |
| --- | --- |
| W1 | `idle`·`running`에서 맵 카드, 기기 카드, 버튼 표가 4.2대로 나온다. 학번 외에 학생을 가리키는 칸이 없다 |
| W2 | `alerts`의 경고 아홉 가지(4.2 표에서 서버 연결 실패를 뺀 것)가 모두 경고 띠에 글자로 나오고, 조건이 풀린 다음 갱신에서 사라진다 |
| W2b | 폰이 무시함은 `ignored`의 `reason`별로, 훈련이 거절함(`rejected`)과 따로 나온다 |
| W2c | `busy`에서 [맵 잠금 풀기]가 확인 창 뒤 `POST /staff/runs/{rid}/close`를 보내고, 카드에 착용 단계(`phase`)가 한국어로 나온다 |
| W3 | `install`에서 짝 있는 버튼이 눌릴 때마다 "확인됨"과 "n / m"이 늘고, 짝 없는 버튼은 따로 알린다 |
| W4 | 대신 누르기는 두 번 눌러야 나가고, 응답의 `press_id`로 ack `result`까지 따라간다. 짝 없는 대상도 "버튼 없는 대상"에서 누를 수 있다 |
| W5 | 짝 정하기·바꾸기·풀기가 `PUT`·`DELETE`를 보내고, 다음 갱신에 표가 바뀐다 |
| W6 | `old_server`에서 기기 카드와 비상 중단이 동작하고, 나머지 영역은 "지원하지 않음"만 보인다 |
| W7 | `class`에서 반 목록 → 반 → 상세 → 반 요약을 해시 주소와 뒤로 가기로 오갈 수 있다. `2-1-`이 `2-10-` 학생을 잡지 않는다 |
| W8 | `report_edge`의 경우마다 7절 표의 문구가 나오고 화면이 깨지지 않는다 |
| W9 | `two_versions`에서 각 run의 경로가 자기 버전의 맵 위에 그려진다 |
| W10 | 반 요약의 막대 값이 가짜 응답의 숫자와 같다(L6가 다시 계산하지 않는다) |
| W11 | 점수 가리기를 켜면 학생 탭에서 총점·결과가 안 보인다. 새로 고침해도 유지된다 |
| W12 | 학번에 `<b>x</b>`를 넣은 가짜 응답이 글자 그대로 보인다(이스케이프) |
| W13 | 외부 주소를 부르지 않는다(인터넷을 끊고 동작). JS에 시간·임계값 숫자가 없다(모두 `web.*`) |
| W14 | 주소의 `token=`이 열린 뒤 주소 막대에서 사라지고, 새로 고침해도 동작한다 |
| W15 | `selftest.html`이 모두 PASS. `test_web_fixtures.py`가 통과 |
| W16 | 1280×720과 1920×1080, 어두운 모드, "크게 보기", 인쇄 미리 보기에서 글자가 겹치지 않는다 |

실제 서버와 폰으로 확인 (L2·L3·L4가 생긴 뒤)

| # | 기준 |
| --- | --- |
| E1 | 실제 버튼을 누르면 교관 화면에 "방금 눌림"이 `web.staff_poll_s` + `buttons.max_latency_ms` 안에 뜬다 |
| E2 | 훈련 중 대신 누르기가 폰에 반영되고("반영됨"), 그 run의 레포트에 대신 누르기 1회가 보인다 |
| E3 | 짝을 바꿔도 `GET /maps`의 `latest_version`이 그대로다 |
| E3b | 폰을 끈 채 남은 run을 [맵 잠금 풀기]로 닫으면 다른 폰이 그 맵으로 409 없이 run을 만든다. 그 run의 레포트에 "교관이 맵 잠금을 풀어 닫힘"이 나온다 |
| E4 | 비상 중단이 1초 안에 폰을 Aborted로 만든다(지금 기준 유지) |

## 10. 미결정

초안의 Q1(대신 누르기 대상)은 v1에서 "짝이 없어도 그 버전의 대상이면 된다"로 정해졌다(I11). Q2(반 요약 기준)는 v1 I10의 `basis=latest|all`(기본 latest)로 정해졌다. 남은 것은 다음과 같다.

| # | 질문 | 이 명세의 임시 선택 |
| --- | --- | --- |
| Q3 | 학생 탭의 점수 가리기 기본값 | 꺼짐 (선생님이 켬) |
| Q4 | 진행 중인 run이 있는 맵의 짝 바꾸기를 막을까 | 막지 않고 확인 창 한 번 더 |
| Q5 | 경고에 소리를 낼까 | 내지 않음. 선생님이 학생 옆에 있고 노트북은 떨어져 있을 수 있음. 필요하면 나중에 `web.alert_sound` |
| Q6 | 잘못 친 학번의 레포트를 웹에서 고치거나 지울까 | 범위 밖. 필요하면 L2 API와 같이 정함 |
| Q7 | 교관 화면을 폰 브라우저로도 쓸까 (선생님이 학생 옆에서 들고 다님) | PC 기준으로 만들고 좁은 화면에서 깨지지 않게만 함. 폰 전용 배치는 시연 뒤 |
| Q8 | 레포트 인쇄 양식(학생에게 나눠 줄 한 장) | 브라우저 인쇄만. 양식은 정하지 않음 |
| Q9 | 반 목록을 서버가 묶어 줄지(`GET /reports/classes`) | 지금은 L6가 목록을 받아 묶음. 학교 규모면 충분 |

## 11. 인터페이스 변경 요청

**INTERFACES v1에 모두 반영됨.** 초안의 R1~R13과 Q1(대신 누르기 대상)은 v1 "요청 처리 결과"에서 모두 채택됐다. 이 명세서 본문은 v1의 이름과 모양을 따른다(ack `result`, `server_check.status`, `server_check_status`, `closed_by`, `phase`, `POST /staff/runs/{rid}/close`, `buttons.ack_timeout_s`).

남은 작은 차이는 다음과 같다. 모두 v1이 이름이나 세부를 정하지 않은 곳이다. L2가 계약 파일을 쓸 때 정하면 된다.

| # | 경계 | 남은 점 | L6의 임시 가정 |
| --- | --- | --- | --- |
| N1 | I11 조작 기록의 ack | v1은 "ack(시각, `result`, `reason`)"이라고만 한다. 서버가 ack를 받은 시각의 칸 이름이 없다 | `ack.received_at` (ack 메시지의 `t`는 훈련 시각이라 따로 둔다) |
| N2 | I10 목록 `server_check_status` | 평가가 없어 비교하지 않은 run의 값이 없다 | `null` |
| N3 | I11 `POST /staff/runs/{rid}/close` | 응답과, 이미 끝났거나 닫힌 run을 닫을 때의 오류 code가 없다 | 응답 `{schema_version, ok}`. 오류는 `code`와 상관없이 `message`를 보인다 |
| N4 | I10 `GET /reports/summary` | v1 표의 쿼리에 `from`·`to`가 없다. 목록에는 있다 | 요약도 `from`·`to`를 받는다. 받지 않으면 L6는 기간 필터가 요약에 안 걸린다고 화면에 적는다 |
| N5 | I11 `GET /staff/ui-config` | v1은 "`web.*`"라고 한다. 교관 화면은 `buttons.ack_timeout_s`도 읽어야 한다(v1 설정 키 표에서 L2, L6) | 응답에 `buttons: {ack_timeout_s}`를 같이 넣는다 |
| N6 | I10 목록 | `closed_by`가 목록에 없다. 학생 표에서 닫힌 run은 "평가 없음"으로만 보인다 | 그대로 둔다. 이유는 상세에서 본다. 필요하면 목록에 `closed_by`를 더한다 |

> 12/12: 위에 남은 차이는 INTERFACES v1.1 "v1.1에서 정한 것"에서 모두 정했다. 구현은 INTERFACES를 따른다.
