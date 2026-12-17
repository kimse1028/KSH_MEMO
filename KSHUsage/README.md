# KSH Usage

Claude 사용량(현재 세션 · 이번 주 · 모델별 주간 한도)을 바탕화면 위젯으로 보는 앱 (v3.1.0 부터). KSH Note, KSH Source, KSH Client 와 같은 캐릭터 테마 10개 + 다크 모드를 씀. 기본 캐릭터는 레나.

[claude-usage-widget](https://github.com/SlavomirDurej/claude-usage-widget) (Slavomir Durej, MIT) 의 동작 방식(로그인, 읽는 주소, 계산)을 참고해서 C# WPF 로 새로 짬. 화면과 코드는 KSH 것이고, 원본 저작권 문구는 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 에 그대로 둠.

> Anthropic 과 관계없는 비공식 앱. claude.ai 웹 화면이 쓰는 주소를 그대로 읽기 때문에 claude.ai 가 바뀌면 갑자기 안 될 수 있음 (그럴 땐 위젯 아래 줄에 이유가 나오고, 마지막 값은 남아 있음)

설치는 [KSH Client](../README.md#설치) 에서 고르거나 `KSHUsage-Setup-x.y.z.exe` 를 바로 실행. Microsoft Edge WebView2 런타임이 필요함 (Windows 10/11 에 보통 깔려 있음. 없으면 첫 화면에 [WebView2 설치] 버튼)

## 화면

- **요약 한 줄**: 점 색 + "여유 있음 (지금 속도면 이번 주 초기화 때 약 82%)" / "이번 주 한도가 빠듯함 (지금 속도면 목 오후 3:00쯤 다 씀)" / "세션 한도를 다 씀" 처럼 지금 어떤지 먼저
- **현재 세션**, **이번 주**: 퍼센트, 막대, "오후 6:40 초기화 · 3시간 44분 남음". 막대 위 작은 세로 눈금은 기간이 얼마나 지났는지 (눈금보다 막대가 길면 평소보다 빨리 쓰는 중)
- **모델별 주간 한도** (Fable, Opus 같은 것): 있는 것만 아래에 따로
- **추가 사용량**: 켜 둔 계정만 "$12.30 / $50.00 · 이번 달"
- 색: 75% 부터 노랑, 90% 부터 빨강. 나머지는 캐릭터 강조색
- 아래 줄: "방금 업데이트" / "3분 전 업데이트". 못 읽으면 이유("인터넷 연결을 확인해 줘 · 5분 전 값")와 [다시] 또는 [로그인 창] (지난 값은 그대로 보여줌)

## 사용법

- 처음 켜면 **[claude.ai 로그인]**: 앱 안에 claude.ai 로그인 창이 뜸. 로그인이 끝나면 창은 저절로 닫히고 바로 사용량이 나옴
  - 이메일 코드 로그인이 가장 확실함. Google 로그인은 Google 이 앱 안 브라우저를 막으면 안 될 수 있음
  - 안 되면 **세션 키로 연결**: 평소 브라우저에서 claude.ai 에 로그인 → `F12` → Application(애플리케이션) → Cookies → `https://claude.ai` 의 `sessionKey` 값을 복사해서 붙여넣기
- 카드 빈 곳을 잡고 끌어 이동 (위치 기억). 화면 밖으로 나가면 안으로 들여 놓음
- 새로고침: 30초 / 1분 / 5분 / 10분마다 (기본 5분, v3.1.1 부터 30초), 초기화 시각이 지나면 바로 한 번 더. 직접은 ↻ 버튼 또는 `F5`. 원본의 15초는 claude.ai 에 너무 자주 물어서 뺌 (원본은 한 번에 요청 3개, 여기는 1개)
- 알림: 한도가 75%, 90% 를 넘을 때 한 번씩 (같은 기간에는 다시 안 함, 초기화되면 다시)
- 오른쪽 위 숨기기 버튼 또는 `Esc` 는 알림 영역으로 숨기기. 알림 영역 아이콘을 누르면 다시 뜸, 마우스를 올리면 "세션 17% · 이번 주 69% · Fable 77%"
- 알림 영역 아이콘은 세 개 (v3.1.1): 캐릭터 얼굴 + 이번 주 % (파랑) + 현재 세션 % (보라). 원본처럼 75% 부터 노랑, 90% 부터 빨강, 99% 부터 X. 숫자 아이콘은 설정 "알림 영역 % 아이콘" 으로 끔. Windows 11 은 새 아이콘을 처음엔 `^` 안에 숨기니, 끌어서 꺼내거나 설정 > 개인 설정 > 작업 표시줄 > 기타 시스템 트레이 아이콘에서 켬
- 오른쪽 클릭 / 알림 영역 메뉴: 새로고침, 항상 위, 설정, 숨기기, 종료
- 설정 (톱니바퀴 또는 `Ctrl + ,`): 테마(지금 캐릭터 한 줄, 누르면 10명 고르는 테마 화면) + 다크 모드, 항상 위, 사용량 알림, 알림 영역 % 아이콘, 새로고침 간격, 계정(플랜 · 조직, 조직이 여럿이면 고르기, 로그아웃), 버전. 뒤로는 머리 화살표 또는 `Esc`
- 화면 아래쪽에 둔 위젯은 설정처럼 긴 화면을 열면 잠깐 위로 올라가고, 돌아오면 원래 자리로 내려옴
- 테마는 KSH Client 의 KSH Usage 카드에서도 바꿀 수 있음 (켜져 있으면 바로, 꺼져 있으면 다음에 켤 때)
- 새 버전이 나오면 위쪽에 `3.1.1 업데이트` 알약. 누르면 KSH Client 가 열려 바로 업데이트하고 다시 켬

## 어떻게 읽나

1. 앱 안의 브라우저(WebView2)로 claude.ai 에 로그인 → 로그인 쿠키(`sessionKey`)가 생기면 로그인 완료로 봄
2. 같은 브라우저 프로필로 보이지 않는 창에서 `https://claude.ai/api/organizations` 를 열어 채팅을 쓰는 조직을 고름 (개인 유료 플랜 먼저, 그다음 팀)
3. `https://claude.ai/api/organizations/{조직}/usage` 를 열어 `five_hour`(현재 세션), `seven_day`(이번 주), `limits[]` 의 모델별 주간 한도, `extra_usage`(추가 사용량)를 읽음

평범한 HTTP 요청 대신 브라우저로 여는 건 claude.ai 앞의 Cloudflare 확인 화면 때문 (원본 위젯과 같은 방식). 확인 화면이 뜨면 잠깐 기다렸다 다시 읽고 (계속 막히면 [로그인 창] 으로 사람이 한 번 통과), 너무 자주 읽으면(429) 간격을 늘림.

## 개인 정보

- 로그인 정보와 쿠키는 이 PC 의 `%LocalAppData%\KSHUsage\WebView2` 에만 남음. 앱은 claude.ai 말고 다른 곳으로 보내지 않음 (새 버전 확인만 GitHub 릴리스를 봄)
- 비밀번호는 앱이 보지도 저장하지도 않음 (claude.ai 로그인 화면에 직접 입력)
- 설정은 `%LocalAppData%\KSHUsage\settings.json`, 마지막 사용량은 `last-usage.json` (켤 때 바로 보여주려고)
- 로그아웃하면 쿠키와 브라우저 저장소, 마지막 사용량을 지움. 앱을 지워도 이 폴더는 남으니 완전히 지우려면 폴더도 지우면 됨

## 원본과 다른 점

- Electron 대신 WPF (다른 KSH 앱과 같은 스택, 실행 파일 하나)
- KSH 테마 10명 + 다크 모드, 알림 영역 아이콘도 캐릭터
- 한국어 화면, 시각은 "오후 6:40", "금 오전 2:00" 처럼
- 요약 한 줄(지금 속도면 언제 다 쓰는지), 75/90% 알림, 경과 눈금
- 빠진 것 (v3.1): 사용량 그래프, 세션 예약 시작, 여러 계정

## 개발

```
KSHUsage/
  KSHUsage.Core/     net10.0. 응답 읽기(UsageParser), 계산(UsageMath), 한국어 표기(KoreanFormat). 창 없음
  KSHUsage.Tests/    xunit. 컨테이너/리눅스에서도 돌아감
  KSHUsage/          WPF 앱
    Services/ClaudeWeb.cs     WebView2 환경, 보이지 않는 창으로 읽기, 쿠키
    Services/UsageSource.cs   IUsageSource (실제 / 점검용 가짜)
    LoginWindow.cs            claude.ai 로그인 창
    MainWindow.xaml(.cs)      위젯
    Views/UsageRow.cs         막대 한 줄, Views/SettingsView.cs 설정
    TrayHost.cs               알림 영역
    Snapshot.cs               점검 모드 (가짜 응답으로 화면 전부 캡처 + 동작 점검)
  installer/KSHUsage.iss
```

- 테스트: `dotnet test KSHUsage/KSHUsage.Tests`
- 점검 모드: `KSHUsage.exe --snapshot <폴더>` (% 아이콘 그림 12-tray-badges → 로그인 → 세션 키 → 사용량 → 높은 사용량/알림 → 오프라인 → 업데이트 알약 → 설정·테마 화면·창 위치 → 테마 10개 → 다크 → 조직 바꾸기 → 로그인 만료 → WebView2 없음). Usage 를 고친 PR 마다 CI 가 실행
- 하나만 실행 (Mutex `KSHUsage.Instance`, 두 번째로 켜면 떠 있는 위젯을 앞으로). Client 가 업데이트할 때는 이벤트 `KSHUsage.Quit` 으로 닫음
