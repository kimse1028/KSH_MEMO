namespace StickyTodo.Models;

// 날짜 하나의 할 일 목록
public class DayNote
{
    public List<TodoItem> Items { get; set; } = new();
}

// 저장 파일 전체
public class AppData
{
    public int Version { get; set; } = 3;

    // 위젯 창 위치 (패널 닫힌 상태 기준)
    public double? WidgetLeft { get; set; }
    public double? WidgetTop { get; set; }
    public bool Topmost { get; set; }
    public bool PanelOpen { get; set; } = true;   // 끌 때 패널이 열려 있었으면 다음엔 오늘 패널을 열고 시작

    // 화면 크기 배율 (Ctrl+휠, Ctrl +/-). null = 기본 100% (화면이 작으면 들어가게 줄임)
    public double? UiScale { get; set; }

    // 닫기(X)로 처음 숨겼을 때 "실행 중입니다" 안내를 이미 보여줬는지 (한 번만)
    // v2.8.1: 문구를 바꾸면서 이름도 바꿈 -> 예전 TrayHintShown(v2.7)은 읽을 때 무시돼서 새 안내가 한 번 더 뜸
    public bool TrayNoticeShown { get; set; }

    // v2.10 테마 (설정 화면): 캐릭터 이름(mion, rena, rika, hanyu, satoko, v3.0~ nina, momoka, subaru, tomo, rupa). null = 미온
    // v3.0: KSH Client 에서 바꾸면 편지(Shared/ThemeRequest.cs)로 와서 여기에 저장됨
    // DarkMode: 그림은 캐릭터 그대로, 색만 원래(v2.9까지) 어두운 색
    public string? Theme { get; set; }
    public bool DarkMode { get; set; }

    // v3.2 캐릭터 말투 (빈 날, 다 끝냈을 때, 삭제 알림, 알림 영역 툴팁 ...). 기본 켬, 끄면 v3.1 글자 그대로
    public bool Voice { get; set; } = true;

    // 키: "2026-12-10" 형식 날짜
    public Dictionary<string, DayNote> Days { get; set; } = new();

    // v1 형식(날짜 구분 없는 목록) 읽기용. 옮긴 뒤엔 null이라 파일에 안 써짐
    // v2에 있던 CalendarBounds, DayNote.Bounds/IsOpen 등은 읽을 때 그냥 무시됨
    public List<TodoItem>? Items { get; set; }
}
