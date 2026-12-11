using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 왼쪽 월간 달력. 할 일은 시작한 날부터 끝난 날(안 끝났으면 오늘)까지 가로 막대로 이어서 그림.
// 날짜를 누르면 DateClicked 이벤트를 MainWindow로 보냄
public partial class CalendarView : UserControl
{
    private const int MaxLanes = 3;          // 칸 하나에 쌓이는 막대 줄 수. 넘치면 "+n"
    private const double NumberRow = 27;     // 날짜 숫자 줄 높이
    private const double LaneRow = 14;       // 막대 한 줄 높이 (막대 12 + 위아래 1)

    private DateOnly _month;        // 보고 있는 달의 1일
    private DateOnly _today;
    private DateOnly? _selected;    // 오른쪽 패널에 열린 날짜
    private readonly DispatcherTimer _midnightTimer = new() { Interval = TimeSpan.FromMinutes(1) };

    public event Action<DateOnly>? DateClicked;
    public event Action<DateOnly, DateOnly>? TodayChanged;   // (이전 오늘, 새 오늘)

    public DateOnly Today => _today;

    public DateOnly? SelectedDate
    {
        get => _selected;
        set { _selected = value; Render(); }
    }

    public CalendarView()
    {
        InitializeComponent();
        _today = DateOnly.FromDateTime(DateTime.Today);
        _month = new DateOnly(_today.Year, _today.Month, 1);
        Render();

        // 할 일이 저장될 때마다 다시 그림
        TodoStore.Changed += Render;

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
    }

    public void ShowMonthOf(DateOnly date)
    {
        _month = new DateOnly(date.Year, date.Month, 1);
        Render();
    }

    // ---------- 그리기 ----------

    // 할 일 하나가 달력에서 차지하는 기간
    private record TodoSpan(TodoItem Item, DateOnly Start, DateOnly End, int Order);

    // 막대 한 조각 (주 하나 안에서)
    private record Segment(TodoSpan Span, int Col, int Length, bool OpenLeft, bool OpenRight);

    private void Render()
    {
        MonthText.Text = $"{_month.Year}년 {_month.Month}월";
        var spans = BuildSpans();

        // 첫 칸 = 1일이 있는 주의 일요일
        var start = _month.AddDays(-(int)_month.DayOfWeek);
        WeeksHost.Children.Clear();
        for (int w = 0; w < 6; w++)
            WeeksHost.Children.Add(BuildWeek(start.AddDays(w * 7), spans));
    }

    // 모든 할 일의 기간 계산. 패널의 "이어지는 일" 규칙과 같음
    //  - 시작: 만든 날짜
    //  - 끝: 종료했으면 끝낸 날, 안 끝났으면 오늘 (미래 날짜에 만든 건 그 날 하루)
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

    private UIElement BuildWeek(DateOnly weekStart, List<TodoSpan> spans)
    {
        var weekEnd = weekStart.AddDays(6);
        var grid = new Grid();
        for (int c = 0; c < 7; c++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(NumberRow) });
        for (int l = 0; l < MaxLanes; l++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(LaneRow) });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        // 이 주에 걸치는 막대 조각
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

        // 줄 배정: 위에서부터 비어 있는 줄에 넣음. MaxLanes 넘치면 숨기고 날짜별 개수 셈
        var laneLastCol = new List<int>();
        var hidden = new int[7];
        var placed = new List<(Segment Seg, int Lane)>();
        foreach (var seg in segments)
        {
            int lane = laneLastCol.FindIndex(last => last < seg.Col);
            if (lane < 0) { lane = laneLastCol.Count; laneLastCol.Add(0); }
            laneLastCol[lane] = seg.Col + seg.Length - 1;

            if (lane < MaxLanes) placed.Add((seg, lane));
            else for (int c = seg.Col; c < seg.Col + seg.Length; c++) hidden[c]++;
        }

        // 1) 날짜 칸 (누를 수 있는 바탕)
        for (int c = 0; c < 7; c++)
        {
            var cell = BuildDayCell(weekStart.AddDays(c), hidden[c]);
            Grid.SetColumn(cell, c);
            Grid.SetRowSpan(cell, MaxLanes + 2);
            grid.Children.Add(cell);
        }

        // 2) 막대 (클릭은 아래 날짜 칸으로 통과)
        foreach (var (seg, lane) in placed)
        {
            var bar = BuildBar(seg);
            Grid.SetRow(bar, lane + 1);
            Grid.SetColumn(bar, seg.Col);
            Grid.SetColumnSpan(bar, seg.Length);
            grid.Children.Add(bar);
        }
        return grid;
    }

    private Button BuildDayCell(DateOnly date, int hiddenCount)
    {
        bool isToday = date == _today;
        bool isSelected = date == _selected;
        bool inMonth = date.Month == _month.Month;

        var numberBrush = isToday ? Res("OnAccentBrush")
            : date.DayOfWeek == DayOfWeek.Sunday ? Res("SunBrush")
            : date.DayOfWeek == DayOfWeek.Saturday ? Res("SatBrush")
            : Res("TextBrush");

        var badge = new Border
        {
            Width = 23, Height = 23, CornerRadius = new CornerRadius(11.5),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0),
            Background = isToday ? Res("AccentBrush") : Brushes.Transparent,
            Opacity = inMonth ? 1 : 0.35,
            Child = new TextBlock
            {
                Text = date.Day.ToString(), FontSize = 12.5, Foreground = numberBrush,
                FontWeight = isToday ? FontWeights.Bold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };

        var content = new Grid();
        content.Children.Add(badge);
        if (hiddenCount > 0)
        {
            // 막대가 3줄 넘게 겹치면 숨긴 개수 표시
            content.Children.Add(new TextBlock
            {
                Text = $"+{hiddenCount}", FontSize = 9.5, Foreground = Res("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 5, 0)
            });
        }

        var cell = new Border
        {
            CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1.5),
            Background = isSelected ? Res("AccentSoftBrush") : Brushes.Transparent,
            BorderBrush = isSelected ? Res("AccentBrush") : Brushes.Transparent,
            Child = content
        };

        var button = new Button { Style = (Style)FindResource("DayCellButton"), Content = cell, Tag = date };
        button.Click += Day_Click;
        return button;
    }

    private Border BuildBar(Segment seg)
    {
        var item = seg.Span.Item;
        var (bg, fg) = item.Status switch
        {
            TodoStatus.InProgress => (Res("AccentBrush"), Res("OnAccentBrush")),
            TodoStatus.Done => (Rgb(0x34, 0x48, 0x3A), Rgb(0x9C, 0xC5, 0xA4)),
            _ => (Rgb(0x4A, 0x46, 0x3F), Res("TextBrush"))
        };

        // 이전 주에서 이어지면 왼쪽을, 다음 주로 이어지면 오른쪽을 각지게 (끊김 없이 이어진 느낌)
        double l = seg.OpenLeft ? 0 : 3, r = seg.OpenRight ? 0 : 3;
        return new Border
        {
            Height = 12,
            Margin = new Thickness(seg.OpenLeft ? 0 : 3, 1, seg.OpenRight ? 0 : 3, 1),
            CornerRadius = new CornerRadius(l, r, r, l),
            Background = bg,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = item.Title, FontSize = 9, Foreground = fg,
                Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            }
        };
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    private static Brush Rgb(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    // ---------- 달 이동 ----------

    private void Prev_Click(object sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => MoveMonth(1);
    private void Today_Click(object sender, RoutedEventArgs e) => ShowMonthOf(_today);

    private void MoveMonth(int delta)
    {
        _month = _month.AddMonths(delta);
        Render();
    }

    private void UserControl_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        MoveMonth(e.Delta > 0 ? -1 : 1);
        e.Handled = true;
    }

    private void Day_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DateOnly date })
            DateClicked?.Invoke(date);
    }
}
