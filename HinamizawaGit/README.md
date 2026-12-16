# Hinamizawa Git

히나미자와 테마 Git 클라이언트. 노트 앱(Hinamizawa Note)과 같은 캐릭터 테마 5개 + 다크 모드를 씀. 기본 캐릭터는 하뉴 (노트 앱은 미온).

PC 에 깔린 `git.exe` 를 그대로 불러서 동작함. 그래서 Git for Windows 의 로그인(Credential Manager), SSH 키, `.gitconfig`, 훅이 평소처럼 적용됨.

## 할 수 있는 것

- 저장소 열기 / 클론 / 새로 만들기, 여러 저장소를 탭으로 (폴더를 창에 끌어다 놓아도 열림)
- 변경사항: 파일 / 덩어리 / 줄 단위로 올리기·내리기·버리기, 커밋, 마지막 커밋 고치기, 커밋하고 바로 푸시
- 히스토리: 브랜치 그래프, 커밋 상세와 파일별 diff, 검색, 우클릭으로 체크아웃·새 브랜치·태그·체리픽·되돌리기·리셋
- 사이드바: 브랜치 / 원격 / 태그 / 스태시 (누르면 히스토리에서 그 커밋, 두 번 누르면 체크아웃)
- 페치 / 풀(병합 또는 리베이스) / 푸시, 진행률 표시. 처음 푸시할 땐 원격 브랜치 연결까지
- 병합 / 리베이스, 충돌 나면 파일별로 내 것·상대 것 고르기, 이어가기·그만두기
- 실행한 git 명령 기록 (Ctrl+L)

## v0.3 에서 더한 것

- **자동 페치**: 열어 둔 저장소를 뒤에서 주기적으로 페치해서(기본 10분, 설정에서 끔/5/10/30분) 원격에 새 커밋이 오면 알려줌.
  브랜치 카드에 "3분 전 확인", 풀 버튼과 탭에 받을 커밋 수(↓n), 알림의 [풀] 로 바로 받기.
  내 브랜치와 파일은 안 바뀜. 로그인 창은 안 띄우고, 로그인이 필요하면 그 저장소만 쉬고 한 번 알려줌 (직접 페치 한 번이면 다시 켜짐)
- **설정 탭**: 일반(원격, 연결) / 테마(캐릭터, 다크 모드). 설정은 항상 일반 탭으로 열림
- **기본 캐릭터 하뉴**: 앱 아이콘과 처음 켤 때 테마가 하뉴. v0.2 까지 리카로 저장돼 있던 설정은 하뉴로 바뀜 (그 뒤에 리카를 고르면 그대로)

## v0.2 에서 더한 것

- **PR 만들기** (GitHub / Bitbucket Cloud / Bitbucket Server(Data Center), GitLab 은 브라우저로): 툴바 PR 버튼 또는 브랜치 우클릭.
  받는 브랜치 자동 선택(feature/ 는 develop, 아니면 원격 기본 브랜치), 들어갈 커밋 미리보기, 제목·설명 자동 채움,
  안 올린 커밋은 먼저 푸시, Bitbucket 저장소 기본 리뷰어 자동 추가. 앱에서 안 되면 "브라우저에서 열기"
- **열린 PR 목록**: 사이드바 PR 묶음 (두 번 누르면 브라우저, 우클릭으로 그 브랜치로 바꾸기)
- **푸시 미리보기**: 푸시를 누르면 올라갈 커밋을 먼저 보여줌 (IntelliJ 식. 설정에서 끌 수 있음, Ctrl+Shift+K 는 항상)
- **저장소를 모아 둔 폴더 열기**: 저장소가 아닌 폴더를 열면 안의 저장소를 찾아 골라서 한꺼번에 탭으로
- **SourceTree 에서 쓰던 환경 그대로**: SourceTree 내장 git 자동 찾기, SSH 키가 거절되면 PuTTY(Pageant) 키로 다시 시도

### PR 로그인

git 이 기억하는 로그인(Git Credential Manager, SourceTree)을 먼저 써 보고, 안 되면 PR 시트에서 토큰을 한 번 물어봄.
토큰은 Windows 자격 증명 관리자에 `HinamizawaGit:서버` 이름으로 저장됨.

- GitHub: `repo` 권한 토큰
- Bitbucket Cloud: Atlassian API 토큰 (Atlassian 계정 > 보안 > API 토큰, Bitbucket 권한에서 pull request 읽기·쓰기 + repository 읽기) + 계정 이메일
- Bitbucket Server: HTTP 액세스 토큰 (프로필 > 계정 관리 > HTTP 액세스 토큰, 저장소 쓰기)

## 단축키

| 키 | 동작 |
| --- | --- |
| Ctrl+1 / Ctrl+2 | 변경사항 / 히스토리 |
| Ctrl+Enter | 커밋 |
| Ctrl+Shift+F / L / P | 페치 / 풀 / 푸시 |
| Ctrl+Shift+K | 푸시 미리보기 (올라갈 커밋 보고 푸시) |
| Ctrl+K | 커밋 메시지 칸으로 |
| Ctrl+Alt+P | PR 만들기 |
| Ctrl+B | 브랜치 바꾸기 |
| Ctrl+Shift+N | 새 브랜치 |
| Ctrl+Shift+S | 스태시 |
| Ctrl+F | 히스토리 검색 |
| Ctrl+T / Ctrl+O / Ctrl+W | 새 탭 / 폴더 열기 / 탭 닫기 |
| F5 | 새로 읽기 |
| Ctrl+, | 설정 (일반 / 테마 탭) |

## 구조

- `HinamizawaGit.Core/` git 호출과 출력 해석 (상태, 로그, diff, 줄 단위 패치, 그래프). 화면과 상관없는 net10.0 라이브러리
- `HinamizawaGit.Tests/` Core 테스트. 임시 폴더에 진짜 저장소를 만들어 확인
- `HinamizawaGit/` WPF 앱. 테마 그림은 `StickyTodo/Assets/Themes` 를 그대로 씀 (복사본 없음)
- `installer/` Inno Setup 설치 파일

## 빌드 / 배포

- Actions `git-client.yml` 이 테스트 → 단일 exe → 점검 모드 실행(화면 캡처 + 동작 확인) → 설치 파일까지 만듦
- `git-v0.3.0` 같은 태그를 올리면 Releases 에 설치 파일과 zip 이 붙음 (노트 앱 태그 `v*` 와 따로)
