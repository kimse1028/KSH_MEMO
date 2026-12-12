using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace StickyTodo.Models;

// 펼친 카드의 기록 한 줄 (화면 표시용)
public record LogRow(string Time, string Action, TodoStatus Status);

// 실행 기록 한 줄: 언제 어떤 상태로 바꿨는지
public class TodoLog
{
    public DateTime Time { get; set; }
    public TodoStatus Status { get; set; }   // 바뀐 뒤 상태 (InProgress=시작, Done=종료, Hold=홀드, Waiting=대기로)
}

// 할 일 한 건. 값이 바뀌면 PropertyChanged를 쏴서 화면(XAML 바인딩)이 자동 갱신됨
public class TodoItem : INotifyPropertyChanged
{
    private string _title = "";
    private string _memo = "";
    private TodoStatus _status = TodoStatus.Waiting;
    private bool _isExpanded;

    public Guid Id { get; set; } = Guid.NewGuid();
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? StartedAt { get; set; }   // 마지막으로 작업중이 된 시각
    public DateTime? DoneAt { get; set; }      // 마지막으로 종료된 시각

    // v4: 실행 기록 (상태 바꿀 때마다 한 줄씩 쌓임, 지우지 않음)
    public List<TodoLog> Log { get; set; } = new();

    // v2.6: "이어지는 일" 묶음 안에서 끌어서 정한 순서. 정한 적 없으면 null (= 날짜 순, 파일에 안 써짐)
    public int? CarryRank { get; set; }

    public string Title
    {
        get => _title;
        set { if (_title != value) { _title = value; OnPropertyChanged(); } }
    }

    // v4: 자유 메모
    public string Memo
    {
        get => _memo;
        set
        {
            if (_memo != value)
            {
                _memo = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasMemo));
            }
        }
    }

    public TodoStatus Status
    {
        get => _status;
        set
        {
            if (_status != value)
            {
                _status = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(StatusLine));
            }
        }
    }

    // ---------- 화면 표시용 (저장 안 함) ----------

    [JsonIgnore] public bool IsNew { get; set; }

    // 카드 펼침 여부 (메모/기록 보이기)
    [JsonIgnore]
    public bool IsExpanded
    {
        get => _isExpanded;
        set { if (_isExpanded != value) { _isExpanded = value; OnPropertyChanged(); } }
    }

    [JsonIgnore] public bool HasMemo => !string.IsNullOrWhiteSpace(Memo);

    [JsonIgnore] public string? CarryTip { get; set; }   // "12/10부터 이어지는 일" (툴팁)

    // 다른 날 패널에 이어서 보일 때 표시 ("2일째"). 원래 날짜에서 볼 땐 null
    private string? _carryText;
    [JsonIgnore]
    public string? CarryText
    {
        get => _carryText;
        set
        {
            if (_carryText != value)
            {
                _carryText = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsCarried));
            }
        }
    }

    [JsonIgnore] public bool IsCarried => CarryText != null;

    // 제목 아래 한 줄: "작업중 · 14:02 시작" / "종료 · 14:02~15:30 (1시간 28분)"
    [JsonIgnore]
    public string StatusLine => Status switch
    {
        TodoStatus.InProgress when StartedAt is { } s => $"작업중 · {Clock(s)} 시작",
        TodoStatus.InProgress => "작업중",
        TodoStatus.Done when StartedAt is { } s && DoneAt is { } d => $"종료 · {Clock(s)}~{Clock(d)} ({Duration(d - s)})",
        TodoStatus.Done when DoneAt is { } d => $"종료 · {Clock(d)}",
        TodoStatus.Done => "종료",
        TodoStatus.Hold when HeldSince is { } h => $"홀드 · {Clock(h)}부터",
        TodoStatus.Hold => "홀드",
        _ => Log.Count > 0 ? "대기 (다시)" : "대기"
    };

    // 홀드한 시각 (마지막 홀드 기록)
    [JsonIgnore]
    public DateTime? HeldSince => Status == TodoStatus.Hold ? Log.LastOrDefault(l => l.Status == TodoStatus.Hold)?.Time : null;

    // 펼쳤을 때 보이는 실행 기록 줄들 (최근 것이 위)
    [JsonIgnore]
    public List<LogRow> LogRows => Log
        .OrderByDescending(l => l.Time)
        .Select(l => new LogRow(
            l.Time.ToString("M/d HH:mm", CultureInfo.InvariantCulture),
            l.Status switch
            {
                TodoStatus.InProgress => "시작",
                TodoStatus.Done => "종료",
                TodoStatus.Hold => "홀드",
                _ => "대기로 되돌림"
            },
            l.Status))
        .ToList();

    [JsonIgnore] public bool HasLog => Log.Count > 0;

    // > 버튼 누를 때 호출. 대기 -> 작업중 -> 종료 -> 홀드 -> 대기. 바꿀 때마다 기록 남김
    // v2.6까지: 종료 -> 대기
    public void MoveNext()
    {
        var now = DateTime.Now;
        switch (Status)
        {
            case TodoStatus.Waiting:
                StartedAt = now;
                DoneAt = null;
                Status = TodoStatus.InProgress;
                break;
            case TodoStatus.InProgress:
                DoneAt = now;
                Status = TodoStatus.Done;
                break;
            case TodoStatus.Done:
                // 홀드: 안 끝난 일로 돌아감 (종료 시각 지움, 시작 시각은 남김). 다음 날로 다시 이어짐
                // 홀드하려고 종료를 거쳐 바로 누른 거면(5초 안) 그 종료 기록은 지움 (끝낸 적 없는 일이라)
                if (Log.Count > 0 && Log[^1].Status == TodoStatus.Done && now - Log[^1].Time < TimeSpan.FromSeconds(5))
                    Log.RemoveAt(Log.Count - 1);
                DoneAt = null;
                Status = TodoStatus.Hold;
                break;
            default:   // 홀드 -> 대기
                // v3까지는 시각을 지웠지만, 이제 기록(Log)에 남으므로 표시만 초기화
                StartedAt = null;
                DoneAt = null;
                Status = TodoStatus.Waiting;
                break;
        }
        Log.Add(new TodoLog { Time = now, Status = Status });
        OnPropertyChanged(nameof(StatusLine));
        OnPropertyChanged(nameof(LogRows));
        OnPropertyChanged(nameof(HasLog));
    }

    private static string Clock(DateTime t)
        => t.Date == DateTime.Today ? t.ToString("HH:mm") : t.ToString("M/d HH:mm", CultureInfo.InvariantCulture);

    private static string Duration(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "1분 미만";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}분";
        return span.Minutes == 0 ? $"{(int)span.TotalHours}시간" : $"{(int)span.TotalHours}시간 {span.Minutes}분";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
