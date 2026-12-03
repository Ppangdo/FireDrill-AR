# Quest 2 개발 준비 가이드

Quest 2에 Unity 빌드를 설치하려면 두 가지가 필요하다.

1. **헤드셋 개발자 모드**: 이게 켜져야 PC가 `adb`로 헤드셋을 인식한다.
2. **Unity Android Build Support 모듈**: 이게 있어야 Unity가 Quest용(Android) 빌드를 만든다.

둘은 서로 의존하지 않으니 순서와 상관없이 해도 된다. 기준 날짜는 2026-11-21, 기기는 Quest 2(시리얼 끝 …1221), 개발 PC는 Windows 11에 스마트 앱 컨트롤이 켜져 있다.

> 지금 범위는 **PC 데모만**이다(`AGENTS.md`). 아래 3장(Unity 프로젝트에서 Quest로 빌드하기)은 Quest 빌드를 하기로 결정한 뒤에 진행한다. 1·2장은 지금 해 둬도 프로젝트에 영향이 없다.

---

## 1. 개발자 모드 켜기와 adb 인식

### 1-1. 개발자 조직 만들기 (PC 브라우저, 사람이 직접)
1. https://developers.meta.com/horizon/ 에 **헤드셋과 같은 Meta 계정**으로 로그인한다.
2. 오른쪽 위 계정 메뉴 또는 대시보드에서 **Create Organization(조직 만들기)**을 누른다.
   - 이름은 아무거나 된다. 예: `우리는한다스`
   - 개발자 약관에 동의한다.
3. **계정 인증**을 요구하면 휴대폰 번호(SMS)나 결제 수단을 등록한다. 인증을 안 하면 개발자 모드 스위치가 나오지 않는다.
   - 결제 수단은 인증용이고 요금은 나가지 않는다. 그래도 걱정되면 휴대폰 번호 인증을 쓴다.

### 1-2. 개발자 모드 켜기 (휴대폰 Meta Horizon 앱)
1. 헤드셋을 켜 두고 휴대폰을 가까이 둔다.
2. 앱에서 **메뉴(또는 기기) → Quest 2 → 헤드셋 설정 → 개발자 모드**를 켠다.
   - 메뉴가 보이지 않으면 1-1의 조직 생성과 인증이 끝났는지, 같은 계정인지 확인한다.
3. 헤드셋을 **재시작**한다. 전원 버튼을 길게 누르고 Restart를 고른다.

### 1-3. USB 디버깅 허용 (헤드셋)
1. **데이터 전송이 되는 USB‑C 케이블**로 헤드셋을 PC에 연결한다. 지금 쓰는 USB 2.0 케이블도 adb에는 충분하다.
2. 헤드셋 안에 **"USB 디버깅을 허용하시겠습니까?"** 창이 뜨면 **이 컴퓨터에서 항상 허용**에 체크하고 **허용**을 누른다.
   - 창이 안 보이면 헤드셋 아래쪽 메뉴의 **알림**을 연다.
   - "데이터 접근 허용"(파일 전송) 창은 별개다. 허용해도 되고 안 해도 된다.

### 1-4. PC에서 확인
adb는 이미 이 PC에 있다(Android SDK platform-tools 37.0.1, Google 서명이 있어 스마트 앱 컨트롤에 막히지 않음).

```powershell
& "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" devices -l
```

| 결과 | 뜻 | 할 일 |
| --- | --- | --- |
| `1WMHH865JY1221  device ...` | 성공 | 끝 |
| `1WMHH865JY1221  unauthorized` | 헤드셋에서 허용을 안 누름 | 헤드셋을 쓰고 1-3의 허용 창을 누른다. 안 뜨면 케이블을 뺐다 꽂는다 |
| 목록이 비어 있음 | 개발자 모드가 꺼져 있거나, 드라이버나 케이블 문제 | 아래 "문제 해결" |

### 문제 해결
- **개발자 모드를 켰는데 목록이 비어 있다**
  1. 헤드셋을 재시작했는지 확인한다.
  2. 케이블이 충전 전용이 아닌지 확인한다. Link가 되는 케이블이면 데이터 케이블이 맞다.
  3. 장치 관리자에서 Quest가 노란 느낌표로 보이면 **Meta(Oculus) ADB 드라이버**를 설치한다.
     - developers.meta.com의 Downloads에서 "Oculus ADB Drivers"를 받는다.
     - 압축을 풀고 `android_winusb.inf`를 오른쪽 클릭해 **설치**를 누른다.
     - 서명된 드라이버라 보통 스마트 앱 컨트롤에 막히지 않는다. 막히면(오류 4551) 사람에게 알린다.
  4. adb 서버를 다시 시작한다.
     ```powershell
     & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" kill-server
     ```
     ```powershell
     & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" devices -l
     ```
- **Meta Horizon Link 앱과 동시에 쓸 수 있나**: 된다. Link(XRSP)와 adb는 같은 케이블로 함께 동작한다.
- **무선 adb**(케이블 없이): USB로 한 번 인식된 뒤 `adb tcpip 5555`를 실행하고 `adb connect <헤드셋 IP>:5555`로 연결한다. 개발 PC가 2.4GHz Wi‑Fi라 빌드 설치가 느릴 수 있다.

---

## 2. Unity Android Build Support 모듈 설치

지금 Unity 6000.6.8f1에는 Android 모듈이 없다(`Editor\Data\PlaybackEngines\AndroidPlayer` 폴더가 없음).

### 2-1. Unity Hub에서 설치 (사람이 직접)
1. **Unity 에디터를 모두 닫는다.**
2. Unity Hub에서 **Installs(설치)**를 열고, **6000.6.8f1** 오른쪽의 톱니바퀴를 눌러 **Add modules(모듈 추가)**를 고른다.
3. 아래 세 개에 모두 체크한다.
   - **Android Build Support**
   - ↳ **OpenJDK**
   - ↳ **Android SDK & NDK Tools**
4. Android SDK 라이선스 동의 화면이 나오면 읽고 동의한다. 이건 사람이 한다.
5. 설치를 시작한다. 내려받는 양이 수 GB라 시간이 걸린다.

> Unity 6000.6.8f1을 Unity Hub로 설치하지 않았다면 Hub의 Installs 목록에 없을 수 있다. 그러면 **Locate(위치 찾기)**로 `C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe`를 등록한 뒤 모듈을 추가한다. 그래도 모듈 추가 메뉴가 없으면 Unity 다운로드 아카이브에서 같은 버전의 Android 지원 설치 파일을 받아 실행한다.

### 2-2. 설치 확인
```powershell
Test-Path "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Data\PlaybackEngines\AndroidPlayer"
```
`True`가 나오면 설치된 것이다. Unity 에디터에서는 **File → Build Profiles**에 Android가 설치된 플랫폼으로 보인다.

### 2-3. 스마트 앱 컨트롤 주의
Android 빌드는 Unity에 딸린 OpenJDK(`java.exe`), Gradle, Android SDK 도구(`aapt2` 등)를 실행한다.
- 이 중 서명이 없는 파일이 있으면 **빌드 도중** 오류 4551("애플리케이션 제어 정책")로 막힐 수 있다.
- 막히면 Unity 로그(`out/*.log`나 Editor.log)에서 어느 파일이 막혔는지 찾아 사람에게 알린다. 스마트 앱 컨트롤 설정을 바꾸는 일은 사람이 결정한다.
- 우회하는 방법은 CI나 다른 PC에서 빌드하는 것이다. 이 제약은 개발 PC에만 있다.

---

## 3. Unity 프로젝트에서 Quest로 빌드하기 (결정 후)

아래는 **"Quest 빌드를 한다"고 결정한 뒤**에 한다. 플랫폼을 Android로 바꾸면 `unity/ProjectSettings/`가 바뀌니, 별도 브랜치에서 작업한다.

1. 플랫폼 전환: **File → Build Profiles → Android → Switch Platform**.
2. 그대로 빌드하면 Quest에서 **평면 2D 창 앱**으로 뜬다. VR이나 패스스루로 보려면 XR 패키지가 필요하다.
   - Unity OpenXR + Meta OpenXR 기능, 또는 Meta XR SDK.
   - Unity 6000.6.8f1을 지원하는지 먼저 확인한다(`HANDOFF.md` "알아 둘 것").
   - 이건 `AGENTS.md`의 "Quest 패키지는 넣지 않는다"를 바꾸는 결정이다.
3. 헤드셋 설치와 실행: Build Profiles에서 **Run Device**로 Quest 2를 고르고 **Build and Run**을 누른다. 또는 만든 apk를 직접 설치한다.
   ```powershell
   & "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r <빌드한 파일>.apk
   ```
   설치한 앱은 헤드셋의 **앱 라이브러리 → 출처를 알 수 없는 앱(Unknown Sources)**에 나타난다.
4. **에디터에서 바로 미리 보기(Link)**: Android로 빌드하지 않아도 PC에서 Quest Link를 켜고 에디터의 Play로 확인할 수 있다. 이것도 XR 패키지가 필요하다.
   - 패스스루와 손 추적을 Link로 보려면 Meta Horizon Link 앱에서 **설정 → 베타 → 개발자 런타임 기능**과 **Link를 통한 패스스루**를 켠다.

## Quest 2로 할 수 있는 것 요약
자세한 비교는 `HANDOFF.md`의 "Quest 2" 절에 있다.
- **된다**: 흑백 패스스루, 공간 앵커, 손 추적, 수동 공간 설정 기반 장면(벽·가구 상자), Link로 PC VR 실행.
- **안 된다**: 컬러 패스스루, 깊이 기반 가림(Depth API), 자동 장면 메시.
