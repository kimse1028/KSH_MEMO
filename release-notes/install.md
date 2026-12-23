## 설치
**KSHClient-Setup-{version}.exe** 하나만 받아서 실행하면 됨 (관리자 권한 필요 없음, 묻는 화면 없이 바로 설치되고 켜짐).
KSH Client 에서 KSH Note, KSH Source, KSH Usage, KSH Mahjong 중 필요한 것만 골라 설치·업데이트·제거하고, 앱마다 캐릭터 테마를 바꿀 수 있음.

| 앱 | 설명 |
| --- | --- |
| KSH Note | 달력 위에 붙여 두는 할 일 메모 (예전 Hinamizawa Note) |
| KSH Source | SourceTree 처럼 쓰는 Git 클라이언트 (예전 Hinamizawa Git) |
| KSH Usage | Claude 사용량(현재 세션 · 이번 주 · 모델별)을 바탕화면 위젯으로 |
| KSH Mahjong | 작혼 실력 훈련. 제한 시간 안에 버릴 패를 고르면 정답과 이유를 알려 줌. 컴퓨터 셋과 대국하면서 선택마다 확률과 이유 보기 (Windows 전용) |
| KSH Client | 위 앱을 골라 설치·업데이트·테마 관리 |

- 예전 Hinamizawa Note / Hinamizawa Git 이 깔려 있으면 Client 에 "업데이트"로 보임. 할 일 데이터, 설정, 작업표시줄 고정은 그대로
- 앱마다 버전이 따로라 새 버전도 앱마다 따로 나옴 (KSH Note 3.9.1 처럼). Client 카드에 [업데이트] 가 뜬 앱만 누르면 됨
- Client 없이 앱 하나만: [Releases](https://github.com/kimse1028/KSH_MEMO/releases) 에서 그 앱의 가장 새 릴리스를 열어 `-Setup-` 파일을 바로 실행해도 됨. 설치 없이 쓰려면 `portable.zip`
- KSH Source 는 [Git for Windows](https://git-scm.com/install/windows) 가 있어야 함
- KSH Usage 는 claude.ai 에 로그인해서 사용량을 읽음 (claude.ai 내부 주소라 claude.ai 가 바뀌면 잠시 안 될 수 있음). 원본 [claude-usage-widget](https://github.com/SlavomirDurej/claude-usage-widget) (MIT) 방식을 WPF 로 다시 짬
- KSH Mahjong 은 혼자 하는 훈련 앱. 작혼에 접속하거나 사람과 두는 대국 화면을 읽지 않음
- 서명 안 된 프로그램이라 "Windows의 PC 보호" 창이 뜨면 `추가 정보` > `실행`

## Mac
**KSHClient-{version}-mac-arm64.dmg** (Apple Silicon, M1 이후) / **-mac-x64.dmg** (Intel) 하나만 받아서 KSH Client 를 Applications 로 끌어다 놓고 켜면 됨.
KSH Note, KSH Source, KSH Usage 는 Client 에서 골라 설치·업데이트·제거 (Windows 와 같은 화면, 앱마다 캐릭터 테마). KSH Mahjong 은 Windows 에서만 지원함.

- Apple 개발자 서명이 없는 무료 앱이라 브라우저로 받은 dmg 는 처음 켤 때 "열 수 없음" 창이 뜸: `시스템 설정` > `개인정보 보호 및 보안` > 맨 아래 `그래도 열기` (한 번만). Client 가 받아서 넣은 앱은 이 창 없이 켜짐
- Client 없이 앱 하나만: 그 앱 릴리스의 `-mac-arm64.dmg` (Intel 은 `-mac-x64.dmg`) 를 열어 Applications 로 끌어다 놓기
- KSH Source 는 git 이 있어야 함. 없으면 첫 화면 [Git 받기] 가 Xcode 명령줄 도구 설치 창을 엶 (Homebrew git 도 찾음)
- KSH Note · Usage 의 닫기는 숨기기. Dock 아이콘이나 메뉴 막대 얼굴 아이콘으로 다시 열고, 끝내기는 ⌘Q
- 데이터: `~/Library/Application Support/` 아래 StickyTodo (Note) · HinamizawaGit (Source) · KSHUsage (Usage) · KSH (Client). claude.ai 로그인·GitHub 토큰은 키체인

데이터: `%LocalAppData%\StickyTodo\data.json` (Note), `%LocalAppData%\HinamizawaGit\settings.json` (Source), `%LocalAppData%\KSHUsage` (Usage 설정·로그인), `%LocalAppData%\KSHMahjong` (Mahjong 설정·훈련 기록). 지우거나 업데이트해도 남음.
