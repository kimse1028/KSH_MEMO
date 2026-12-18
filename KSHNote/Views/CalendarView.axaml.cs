using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using KSHNote.Services;
using StickyTodo.Models;
using StickyTodo.Services;

namespace KSHNote.Views;

// 왼쪽 월간 달력 (WPF 판 StickyTodo/Views/CalendarView.xaml.cs 를 그대로 옮김. 규칙·숫자 같음)
// 할 일은 시작한 날 점 -> 끝난 날(안 끝났으면 오늘) 점까지 얇은 선으로 이어서 그림. 날짜를 누르면 DateClicked
public partial class CalendarView : UserControl
{
    private const int MaxLanes = 8;          // 선 줄 수 상한
    private int _lanes = 7;                  // 이번 달 주 높이에 들어가는 선 줄 수. 넘치면 "+n"
    private const double NumberRow = 40;     // 날짜 숫자 줄 높이
    private const double WeekBottom = 11;    // 주 아래 여백
    private const double LaneRow = 10;       // 선 한 줄 높이
    private const int MaxDots = 6;           // 하루짜리 점을 한 줄에 몇 개까지 (넘치면 +n)

    private DateOnly _month;        // 보고 있는 달의 1일
    private DateOnly _today;
    private DateOnly? _selected;    // 오른쪽 패널에 열린 날짜
    private readonly DispatcherTimer _midnightTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly TranslateTransform _weeksShift = new();

    public event Action<DateOnly>? DateClicked;
    public event Action<DateOnly, DateOnly>? TodayChanged;   // (이전 오늘, 새 오늘)

    public DateOnly Today => _today;
    public DateOnly Month => _month;

    public DateOnly? SelectedDate
    {
        get => _selected;
        set { _selected = value; Render(); }
    }

    public CalendarView()
    {
        InitializeComponent();
        WeeksHost.RenderTransform = _weeksShift;
        _today = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(_today.Year, _today.Month, 1);
        Render();

        // 할 일이 저장될 때마다, 테마를 바꿀 때마다 다시 그림 (칸/선/점은 코드로 만들어서 그때의 색이 박혀 있음)
        TodoStore.Changed += Render;
        ThemeManager.Changed += Render;

        // 자정 지나면 오늘 표시 옮김
        _midnightTimer.Tick += (_, _) =>
        {
            var now = DateOnly.FromDateTime(DateTime.Today);
            if (now != _today)
            {
                var old = _today;
                _today = now;
                Render();
                TodayChanged?.Invoke(old, now);
            }
        };
        _midnightTimer.Start();

        // 휠: 그냥 휠은 달 넘기기 (Ctrl/⌘ + 휠 크기 조절은 창이 먼저 가져감)
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        // 머리("12월 2026" 줄) 빈 곳을 잡고 끌면 창 이동
        Header.PointerPressed += (_, e) => MainWindow.Of(this)?.BeginDrag(e);

    }

    public void ShowMonthOf(DateOnly date)
    {
        var target = new DateOnly(date.Year, date.Month, 1);
        int direction = target.CompareTo(_month);
        _month = target;
        Render();
        if (direction != 0) AnimateMonth(direction);
    }

    public void MoveMonth(int delta) => ShowMonthOf(_month.AddMonths(delta));

    // 달 넘김: 넘기는 방향에서 살짝 밀려 들어오며 나타남 (아래 달은 아래에서, 위 달은 위에서)
    private void AnimateMonth(int direction)
    {
        double from = direction > 0 ? 14 : -14;
        Tween.Run(WeeksHost, WeeksHost, "month", 200, Tween.Linear, t =>
        {
            _weeksShift.Y = Tween.Lerp(from, 0, Tween.EaseOut(t));
            WeeksHost.Opacity = Tween.Lerp(0.2, 1, t);
        });
    }

    // ---------- 그리기 ----------

    private record TodoSpan(TodoItem Item, DateOnly Start, DateOnly End, int Order);
    private record Segment(TodoSpan Span, int Col, int Length, bool OpenLeft, bool OpenRight);

    private void Render()
    {
        MonthRun.Text = $"{_month.Month}월";
        YearRun.Text = $" {_month.Year}";
        // 이번 달을 보고 있으면 "오늘" 버튼은 흐리게 (눌러도 변화 없음을 미리 알려줌)
        TodayButton.Opacity = _month.Year == _today.Year && _month.Month == _today.Month ? 0.55 : 1;

        var spans = BuildSpans();

        // 첫 칸 = 1일이 있는 주의 일요일. 그 달 마지막 날이 든 주까지만 (4~6주)
        var start = _month.AddDays(-(int)_month.DayOfWeek);
        int weeks = WeeksIn(_month);
        double weekHeight = WeeksHost.Height / weeks;
        _lanes = Math.Clamp((int)((weekHeight - NumberRow - WeekBottom) / LaneRow), 3, MaxLanes);
        WeeksHost.Rows = weeks;
        WeeksHost.Children.Clear();
        for (int w = 0; w < weeks; w++)
            WeeksHost.Children.Add(BuildWeek(start.AddDays(w * 7), spans));
    }

    public static int WeeksIn(DateOnly month)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        int days = DateTime.DaysInMonth(month.Year, month.Month);
        return ((int)first.DayOfWeek + days + 6) / 7;
    }

    // 모든 할 일의 기간. 시작 = 만든 날짜, 끝 = 종료했으면 끝낸 날, 안 끝났으면 오늘 (미래 날짜에 만든 건 그 날 하루)
    private List<TodoSpan> BuildSpans()
    {
        var list = new List<TodoSpan>();
        int order = 0;
        foreach (var (key, note) in TodoStore.Data.Days.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", out var origin)) continue;
            foreach (var item in note.Items)
            {
                if (string.IsNullOrWhiteSpace(item.Title)) continue;
                DateOnly end;
                if (item.Status == TodoStatus.Done && item.DoneAt is { } d)
                    end = DateOnly.FromDateTime(d);
                else
                    end = origin > _today ? origin : _today;
                if (end < origin) end = origin;
                list.Add(new TodoSpan(item, origin, end, order++));
            }
        }
        return list;
    }

    private Control BuildWeek(DateOnly weekStart, List<TodoSpan> spans)
    {
        var weekEnd = weekStart.AddDays(6);
        var grid = new Grid();
        for (int c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        grid.RowDefinitions.Add(new RowDefinition(NumberRow, GridUnitType.Pixel));
        for (int l = 0; l < _lanes; l++) grid.RowDefinitions.Add(new RowDefinition(LaneRow, GridUnitType.Pixel));
        grid.RowDefinitions.Add(new RowDefinition(1, GridUnitType.Star));

        var segments = spans
            .Where(s => s.Start <= weekEnd && s.End >= weekStart)
            .Select(s =>
            {
                var from = s.Start < weekStart ? weekStart : s.Start;
                var to = s.End > weekEnd ? weekEnd : s.End;
                return new Segment(s, from.DayNumber - weekStart.DayNumber, to.DayNumber - from.DayNumber + 1,
                                   OpenLeft: s.Start < weekStart, OpenRight: s.End > weekEnd);
            })
            .OrderBy(g => g.Col).ThenBy(g => g.Span.Order)
            .ToList();

        // 하루짜리 일은 줄을 따로 주지 않고 그 날 칸의 선들 바로 아래 한 줄에 점으로 가로로 모음
        var singles = segments.Where(g => g.Length == 1 && !g.OpenLeft && !g.OpenRight).ToList();
        var lines = segments.Where(g => !singles.Contains(g)).ToList();

        // 줄 배정: 위에서부터 비어 있는 줄에 넣음. _lanes 넘치면 숨기고 날짜별 개수 셈
        var laneLastCol = new List<int>();
        var hidden = new int[7];
        var placed = new List<(Segment Seg, int Lane)>();
        foreach (var seg in lines)
        {
            int lane = laneLastCol.FindIndex(last => last < seg.Col);
            if (lane < 0) { lane = laneLastCol.Count; laneLastCol.Add(0); }
            laneLastCol[lane] = seg.Col + seg.Length - 1;

            if (lane < _lanes) placed.Add((seg, lane));
            else for (int c = seg.Col; c < seg.Col + seg.Length; c++) hidden[c]++;
        }

        var nextLane = new int[7];
        foreach (var (seg, lane) in placed)
            for (int c = seg.Col; c < seg.Col + seg.Length; c++) nextLane[c] = Math.Max(nextLane[c], lane + 1);
        for (int c = 0; c < 7; c++) if (hidden[c] > 0) nextLane[c] = _lanes;

        var dotRows = new List<(int Col, int Lane, List<TodoSpan> Spans)>();
        foreach (var group in singles.GroupBy(g => g.Col))
        {
            int col = group.Key;
            var day = group.Select(g => g.Span).OrderBy(sp => sp.Order).ToList();
            if (nextLane[col] >= _lanes) { hidden[col] += day.Count; continue; }
            if (day.Count > MaxDots) { hidden[col] += day.Count - MaxDots; day = day.Take(MaxDots).ToList(); }
            dotRows.Add((col, nextLane[col], day));
        }

        // 0) 격자: 주 위쪽 가로선 + 날짜 사이 세로선 (1px, 아주 희미하게). 바깥 테두리는 없음
        var gridLine = Res("GridLineBrush");
        var top = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Top, Background = gridLine, IsHitTestVisible = false };
        Grid.SetColumnSpan(top, 7);
        Grid.SetRowSpan(top, _lanes + 2);
        grid.Children.Add(top);
        for (int c = 1; c < 7; c++)
        {
            var v = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Background = gridLine, IsHitTestVisible = false };
            Grid.SetColumn(v, c);
            Grid.SetRowSpan(v, _lanes + 2);
            grid.Children.Add(v);
        }

        // 1) 날짜 칸 (누를 수 있는 바탕)
        for (int c = 0; c < 7; c++)
        {
            var cell = BuildDayCell(weekStart.AddDays(c), hidden[c], spans);
            Grid.SetColumn(cell, c);
            Grid.SetRowSpan(cell, _lanes + 2);
            grid.Children.Add(cell);
        }

        // 2) 선 (클릭은 아래 날짜 칸으로 통과)
        foreach (var (seg, lane) in placed)
        {
            var track = BuildTrack(seg);
            Grid.SetRow(track, lane + 1);
            Grid.SetColumn(track, seg.Col);
            Grid.SetColumnSpan(track, seg.Length);
            grid.Children.Add(track);
        }

        // 3) 하루짜리 점 (가로로 나란히, 칸 가운데 정렬)
        foreach (var (col, lane, day) in dotRows)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal, IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };
            foreach (var sp in day)
            {
                var brush = StatusBrush(sp.Item.Status);
                bool live = sp.Item.Status == TodoStatus.InProgress && sp.End == _today;
                var dot = new Ellipse
                {
                    Width = 5, Height = 5, Fill = brush, Margin = new Thickness(1.5, 0, 1.5, 0),
                    Opacity = StatusOpacity(sp.Item.Status)
                };
                if (live && brush is ISolidColorBrush sc)
                    dot.Effect = new DropShadowEffect { Color = sc.Color, BlurRadius = 6, OffsetX = 0, OffsetY = 0, Opacity = 0.8 };
                row.Children.Add(dot);
            }
            Grid.SetRow(row, lane + 1);
            Grid.SetColumn(row, col);
            grid.Children.Add(row);
        }
        return grid;
    }

    // 날짜 칸. 선택한 날 = 노란 원 + 진한 글자, 오늘(선택 안 됨) = 노란 굵은 글자
    private Button BuildDayCell(DateOnly date, int hiddenCount, List<TodoSpan> spans)
    {
        bool isToday = date == _today;
        bool isSelected = date == _selected;
        bool inMonth = date.Month == _month.Month;

        IBrush numberBrush = isSelected ? Res("OnAccentBrush")
            : isToday ? Res("AccentBrush")
            : date.DayOfWeek == DayOfWeek.Sunday ? Res("SunBrush")
            : date.DayOfWeek == DayOfWeek.Saturday ? Res("SatBrush")
            : Res("TextBrush");

        var badge = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 5, 0, 0),
            Background = isSelected ? Res("AccentBrush") : Brushes.Transparent,
            Opacity = inMonth || isSelected ? 1 : 0.3,
            Child = new TextBlock
            {
                Text = date.Day.ToString(), FontSize = 16, Foreground = numberBrush,
                FontWeight = isToday || isSelected ? FontWeight.Bold : FontWeight.Normal,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };

        var content = new Panel { Background = Brushes.Transparent };
        content.Children.Add(badge);
        if (hiddenCount > 0)
        {
            // 선이 줄 수보다 많이 겹치면 숨긴 개수를 날짜 숫자 오른쪽 위에 작게
            content.Children.Add(new TextBlock
            {
                Text = $"+{hiddenCount}", FontSize = 10, FontWeight = FontWeight.SemiBold, Foreground = Res("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 13, 7, 0)
            });
        }

        var button = new Button { Theme = (ControlTheme)Resources["DayCellButton"]!, Content = content, Tag = date };

        // 마우스 올리면 그날 할 일 목록
        var dayItems = spans.Where(sp => sp.Start <= date && sp.End >= date).OrderBy(sp => sp.Order).ToList();
        if (dayItems.Count > 0)
        {
            ToolTip.SetTip(button, BuildDayTooltip(date, dayItems));
            ToolTip.SetShowDelay(button, 350);
            ToolTip.SetPlacement(button, PlacementMode.Bottom);
        }
        button.Click += Day_Click;
        return button;
    }

    // 할 일 하나의 선 조각. 칸을 반으로 나눈 격자 위에 시작 날짜 가운데 점 -> 선 -> 끝 날짜 가운데 점
    private Grid BuildTrack(Segment seg)
    {
        var item = seg.Span.Item;
        var color = StatusBrush(item.Status);
        double opacity = StatusOpacity(item.Status);

        int halves = seg.Length * 2;
        var track = new Grid { IsHitTestVisible = false, Opacity = opacity, VerticalAlignment = VerticalAlignment.Center, Height = LaneRow };
        for (int i = 0; i < halves; i++) track.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));

        int from = seg.OpenLeft ? 0 : 1;
        int to = seg.OpenRight ? halves : halves - 1;
        if (to > from)
        {
            var line = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = color, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(line, from);
            Grid.SetColumnSpan(line, to - from);
            track.Children.Add(line);
        }

        bool startDot = !seg.OpenLeft;
        bool endDot = !seg.OpenRight && (seg.Length > 1 || seg.OpenLeft);

        // 작업중인 일의 오늘 끝점은 조금 크게 + 은은한 빛 (아직 이어지는 중이라는 표시)
        bool live = item.Status == TodoStatus.InProgress && !seg.OpenRight && seg.Span.End == _today;

        if (startDot) AddDot(track, 0, color, live && !endDot ? 7 : 5, glow: live && !endDot);
        if (endDot) AddDot(track, halves - 2, color, live ? 7 : 5, glow: live);
        return track;
    }

    private static void AddDot(Grid track, int column, IBrush color, double size, bool glow)
    {
        var dot = new Ellipse
        {
            Width = size, Height = size, Fill = color,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        if (glow && color is ISolidColorBrush sc)
            dot.Effect = new DropShadowEffect { Color = sc.Color, BlurRadius = 8, OffsetX = 0, OffsetY = 0, Opacity = 0.9 };
        Grid.SetColumn(dot, column);
        Grid.SetColumnSpan(dot, 2);
        track.Children.Add(dot);
    }

    // 날짜 칸 툴팁: "12월 11일 금요일" + 할 일 목록 (상태 색 점 + 제목)
    private Control BuildDayTooltip(DateOnly date, List<TodoSpan> items)
    {
        var panel = new StackPanel { MaxWidth = 280 };
        panel.Children.Add(new TextBlock
        {
            Text = date.ToString("M월 d일 dddd", CultureInfo.GetCultureInfo("ko-KR")),
            FontWeight = FontWeight.Bold, FontSize = 12,
            Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 6)
        });
        foreach (var sp in items)
        {
            bool done = sp.Item.Status == TodoStatus.Done;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new Ellipse
            {
                Width = 6, Height = 6, Fill = StatusBrush(sp.Item.Status), VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0), Opacity = done ? 0.6 : 1
            });
            row.Children.Add(new TextBlock
            {
                Text = sp.Item.Title, FontSize = 12, MaxWidth = 250,
                Foreground = done ? Res("MutedBrush") : Res("TextBrush"),
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextDecorations = done ? TextDecorations.Strikethrough : null
            });
            panel.Children.Add(row);
        }
        return panel;
    }

    // 노랑=작업중, 초록=종료, 빨강=홀드, 회색=대기
    private static IBrush StatusBrush(TodoStatus status) => status switch
    {
        TodoStatus.InProgress => Res("ProgressBrush"),
        TodoStatus.Done => Res("DoneBrush"),
        TodoStatus.Hold => Res("HoldBrush"),
        _ => Res("MutedBrush")
    };

    private static double StatusOpacity(TodoStatus status) => status switch
    {
        TodoStatus.InProgress => 1.0,
        TodoStatus.Hold => 0.9,
        TodoStatus.Done => 0.5,
        _ => 0.75
    };

    private static IBrush Res(string key) => ThemeManager.Brush(key);

    // ---------- 달 이동 ----------

    private void Prev_Click(object? sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object? sender, RoutedEventArgs e) => MoveMonth(1);
    private void Today_Click(object? sender, RoutedEventArgs e) => ShowMonthOf(_today);

    // 휠: 한 칸마다 한 달. 터치패드는 작은 값을 연달아 보내므로 모아서 세고, 넘긴 직후 0.25초는 무시
    // Mac 트랙패드는 손을 뗀 뒤에도 관성으로 한참 더 보내서: 넘긴 뒤엔 휠이 0.25초 멈출 때까지 계속 무시 (한 번 쓸면 한 달)
    private double _wheelAccum;
    private DateTime _lastWheelMove = DateTime.MinValue;

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        e.Handled = true;
        var now = DateTime.Now;
        if ((now - _lastWheelMove).TotalMilliseconds < 250)
        {
            _wheelAccum = 0;
            if (Platform.IsMac) _lastWheelMove = now;
            return;
        }
        _wheelAccum += e.Delta.Y;
        if (Math.Abs(_wheelAccum) < 1) return;
        MoveMonth(_wheelAccum > 0 ? -1 : 1);
        _wheelAccum = 0;
        _lastWheelMove = now;
    }

    private void Day_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: DateOnly date })
            DateClicked?.Invoke(date);
    }
}
