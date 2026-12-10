# KSH_MEMO (StickyTodo)

바탕화면 위젯형 할 일 관리. 월간 달력 + 날짜별 할 일 패널, 대기/작업중/종료 상태와 실행 기록, 메모.

## 실행
1. `StickyTodo.slnx` 를 Visual Studio 2026으로 열기
2. F5 실행 (.NET 10, WPF)

## 설치
[Releases](https://github.com/kimse1028/KSH_MEMO/releases/latest)에서 받기
- `StickyTodo-Setup-x.y.z.exe` : 설치 프로그램 (관리자 권한 불필요, 시작 메뉴/바탕화면/자동 실행 선택)
- `StickyTodo-x.y.z-win-x64-portable.zip` : 설치 없이 압축 풀고 실행
- 서명 안 된 프로그램이라 SmartScreen 경고가 뜨면 `추가 정보` > `실행`

## 배포 (새 버전 올리기)
- 태그를 올리면 GitHub Actions가 빌드해서 Releases에 설치파일과 zip을 붙임
  ```
  git tag v1.0.1
  git push origin v1.0.1
  ```
- `main`에 push만 하면 빌드 확인만 함 (Actions > 실행 > Artifacts에서 받을 수 있음)
- 설치 프로그램 스크립트: `installer/StickyTodo.iss` (Inno Setup 6)

## 사용법
- 테두리 없는 둥근 위젯 하나. 상단 바를 잡고 끌어 이동
- 왼쪽 달력: 오늘은 노란 동그라미, 할 일이 있는 날은 아래에 점 (노랑=작업중, 회색=대기, 초록=종료)
- ‹ 오늘 › 버튼 또는 마우스 휠로 달 이동
- 날짜 클릭 -> 오른쪽으로 할 일 패널이 펼쳐짐. 같은 날짜 다시 누르거나 » 누르면 접힘
- 화면 오른쪽 끝이라 펼칠 공간이 없으면 위젯이 왼쪽으로 밀렸다가, 접으면 제자리로
- 패널: ‹ › 로 전날/다음날, + 또는 Ctrl+N 으로 추가, Enter/Esc로 입력 끝, 빈 칸이면 자동 삭제
- 오른쪽 원형 버튼: 대기(▶) -> 작업중(■ 노랑) -> 종료(✓ 초록, 취소선) -> 대기
- 카드에 마우스 올리면 ✕ 로 삭제
- 카드 ▾ 버튼: 펼치면 메모 칸(Enter로 줄바꿈)과 실행 기록(시작/종료/대기로 시각)이 보임. 메모가 있으면 카드에 ✎ 표시
- 제목 아래 줄: 작업중이면 시작 시각, 종료면 시작~종료 시각과 걸린 시간
- 제목/메모 입력 중 Alt + ↑/↓ : 순서 바꾸기
- 달력 점은 패널 목록 순서 그대로 (최대 5개)
- 상단 📌: 항상 위에 표시, —: 최소화, ✕: 종료
- 패널 연 채로 끄면 다음 실행 때 오늘 패널이 열린 채 시작

## 저장 위치
`%LocalAppData%\StickyTodo\data.json`
- 날짜별 할 일, 위젯 위치, 핀, 패널 열림 여부
- v1/v2 파일 그대로 읽음 (v1은 만든 날짜 기준으로 나눔, 원본은 `.v1_backup`)

## 파일 구조
- `App.xaml` : 공통 색상과 버튼 스타일 (색 바꾸려면 여기만 고치면 전체에 적용)
- `MainWindow.xaml(.cs)` : 위젯 틀, 상단 바, 패널 펼치기/접기
- `Views/CalendarView.xaml(.cs)` : 왼쪽 달력 (v2 CalendarWindow를 위젯 크기로 줄임)
- `Views/DayPanel.xaml(.cs)` : 오른쪽 할 일 패널 (v2 NoteWindow를 패널로 바꿈)
- `Models/` : TodoItem, TodoStatus(그대로), AppData(저장 구조)
- `Services/TodoStore.cs` : 저장/불러오기, 저장 시 달력 갱신 이벤트
