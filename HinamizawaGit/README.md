# Hinamizawa Git

히나미자와 테마 Git 클라이언트. 노트 앱(Hinamizawa Note)과 같은 캐릭터 테마 5개 + 다크 모드를 씀. 기본 캐릭터는 리카.

PC 에 깔린 `git.exe` 를 그대로 불러서 동작함. 그래서 Git for Windows 의 로그인(Credential Manager), SSH 키, `.gitconfig`, 훅이 평소처럼 적용됨.

## 할 수 있는 것 (v0.1)

- 저장소 열기 / 클론 / 새로 만들기, 여러 저장소를 탭으로 (폴더를 창에 끌어다 놓아도 열림)
- 변경사항: 파일 / 덩어리 / 줄 단위로 올리기·내리기·버리기, 커밋, 마지막 커밋 고치기, 커밋하고 바로 푸시
- 히스토리: 브랜치 그래프, 커밋 상세와 파일별 diff, 검색, 우클릭으로 체크아웃·새 브랜치·태그·체리픽·되돌리기·리셋
- 사이드바: 브랜치 / 원격 / 태그 / 스태시 (누르면 히스토리에서 그 커밋, 두 번 누르면 체크아웃)
- 페치 / 풀(병합 또는 리베이스) / 푸시, 진행률 표시. 처음 푸시할 땐 원격 브랜치 연결까지
- 병합 / 리베이스, 충돌 나면 파일별로 내 것·상대 것 고르기, 이어가기·그만두기
- 실행한 git 명령 기록 (Ctrl+L)

## 단축키

| 키 | 동작 |
| --- | --- |
| Ctrl+1 / Ctrl+2 | 변경사항 / 히스토리 |
| Ctrl+Enter | 커밋 |
| Ctrl+Shift+F / L / P | 페치 / 풀 / 푸시 |
| Ctrl+B | 브랜치 바꾸기 |
| Ctrl+Shift+N | 새 브랜치 |
| Ctrl+Shift+S | 스태시 |
| Ctrl+F | 히스토리 검색 |
| Ctrl+T / Ctrl+O / Ctrl+W | 새 탭 / 폴더 열기 / 탭 닫기 |
| F5 | 새로 읽기 |
| Ctrl+, | 설정 (테마) |

## 구조

- `HinamizawaGit.Core/` git 호출과 출력 해석 (상태, 로그, diff, 줄 단위 패치, 그래프). 화면과 상관없는 net10.0 라이브러리
- `HinamizawaGit.Tests/` Core 테스트. 임시 폴더에 진짜 저장소를 만들어 확인
- `HinamizawaGit/` WPF 앱. 테마 그림은 `StickyTodo/Assets/Themes` 를 그대로 씀 (복사본 없음)
- `installer/` Inno Setup 설치 파일

## 빌드 / 배포

- Actions `git-client.yml` 이 테스트 → 단일 exe → 점검 모드 실행(화면 캡처 + 동작 확인) → 설치 파일까지 만듦
- `git-v0.1.0` 같은 태그를 올리면 Releases 에 설치 파일과 zip 이 붙음 (노트 앱 태그 `v*` 와 따로)
