using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 왼쪽 월간 달력. 할 일은 시작한 날 점 -> 끝난 날(안 끝났으면 오늘) 점까지 얇은 선으로 이어서 그림.
// 날짜를 누르면 DateClicked 이벤트를 MainWindow로 보냄
public partial class CalendarView : UserControl
{
    // 주 한 줄 높이 113 = 숫자 32 + 할 일 5줄 x 15 + 아래 여백 6 (CalendarView.xaml WeeksHost Height = 113 x 6)
    // v1.4: 3줄 x 8, v1.5: 5줄 x 9 (선만). v1.7: 칸이 넓어져(100) 줄마다 "점 + 제목 + 얇은 선"
    private const int MaxLanes = 5;          // 칸 하나에 쌓이는 줄 수. 넘치면 "+n"
    private const double NumberRow = 32;     // 날짜 숫자 줄 높이
    private const double LaneRow = 15;       // 할 일 한 줄 높이 (제목 11px)
    // v1.2.0: 제목 글자가 들어간 12px 막대 -> 투박하다는 피드백. v1.3부터 얇은 선 + 점 타임라인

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
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(200);
        WeeksShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(direction > 0 ? 14 : -14, 0, duration) { EasingFunction = ease });
        WeeksHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, duration));
    }

    // ---------- 그리기 ----------

    // 할 일 하나가 달력에서 차지하는 기간
    private record TodoSpan(TodoItem Item, DateOnly Start, DateOnly End, int Order);

    // 선 한 조각 (주 하나 안에서)
    private record Segment(TodoSpan Span, int Col, int Length, bool OpenLeft, bool OpenRight);

    private void Render()
    {
        MonthRun.Text = $"{_month.Month}월";
        YearRun.Text = $" {_month.Year}";
        // 이번 달을 보고 있으면 "오늘" 버튼은 흐리게 (눌러도 변화 없음을 미리 알려줌)
        TodayButton.Opacity = _month.Year == _today.Year && _month.Month == _today.Month ? 0.55 : 1;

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

        // 이 주에 걸치는 할 일 조각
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
            var cell = BuildDayCell(weekStart.AddDays(c), hidden[c], spans);
            Grid.SetColumn(cell, c);
            Grid.SetRowSpan(cell, MaxLanes + 2);
            grid.Children.Add(cell);
        }

        // 2) 할 일 줄: 점 + 제목 + 선 (클릭은 아래 날짜 칸으로 통과)
        foreach (var (seg, lane) in placed)
        {
            var track = BuildTrack(seg);
            Grid.SetRow(track, lane + 1);
            Grid.SetColumn(track, seg.Col);
            Grid.SetColumnSpan(track, seg.Length);
            grid.Children.Add(track);
        }

        return grid;
    }

    // 날짜 칸. 애플 캘린더 방식:
    //  - 선택한 날: 노란 원 + 진한 글자
    //  - 오늘(선택 안 됨): 노란 굵은 글자
    // v1.3: 오늘=노란 원, 선택=노란 테두리 칸 -> 두 표시가 겹치고 선과 테두리가 부딪혀 지저분했음
    private Button BuildDayCell(DateOnly date, int hiddenCount, List<TodoSpan> spans)
    {
        bool isToday = date == _today;
        bool isSelected = date == _selected;
        bool inMonth = date.Month == _month.Month;

        Brush numberBrush = isSelected ? Res("OnAccentBrush")
            : isToday ? Res("AccentBrush")
            : date.DayOfWeek == DayOfWeek.Sunday ? Res("SunBrush")
            : date.DayOfWeek == DayOfWeek.Saturday ? Res("SatBrush")
            : Res("TextBrush");

        var badge = new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 4, 0, 0),
            Background = isSelected ? Res("AccentBrush") : Brushes.Transparent,
            Opacity = inMonth || isSelected ? 1 : 0.3,
            Child = new TextBlock
            {
                Text = date.Day.ToString(), FontSize = 13, Foreground = numberBrush,
                FontWeight = isToday || isSelected ? FontWeights.Bold : FontWeights.Normal,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            }
        };

        var content = new Grid { Background = Brushes.Transparent };
        content.Children.Add(badge);
        if (hiddenCount > 0)
        {
            // 선이 5줄 넘게 겹치면 숨긴 개수를 날짜 숫자 오른쪽 위에 작게 (선 끝점과 안 부딪히게)
            // v1.4: 칸 오른쪽 아래 -> 마지막 줄 끝점에 붙어서 어색했음
            content.Children.Add(new TextBlock
            {
                Text = $"+{hiddenCount}", FontSize = 10, FontWeight = FontWeights.SemiBold, Foreground = Res("MutedBrush"),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 10, 7, 0)
            });
        }

        var button = new Button { Style = (Style)FindResource("DayCellButton"), Content = content, Tag = date };

        // 마우스 올리면 그날 할 일 목록
        var dayItems = spans.Where(sp => sp.Start <= date && sp.End >= date).OrderBy(sp => sp.Order).ToList();
        if (dayItems.Count > 0)
        {
            button.ToolTip = BuildDayTooltip(date, dayItems);
            ToolTipService.SetInitialShowDelay(button, 350);
            ToolTipService.SetPlacement(button, System.Windows.Controls.Primitives.PlacementMode.Bottom);
        }
        button.Click += Day_Click;
        return button;
    }

    // 할 일 하나의 줄 (주 하나 안에서):  ● 제목 ───────●
    //  - 시작 날짜 칸 왼쪽에서 점 + 제목(11px, 상자 없음), 이어서 얇은 선이 끝 날짜 칸까지, 끝에 점
    //  - 하루짜리는 "● 제목" 만 (애플 캘린더 월 보기의 일정 점처럼)
    //  - 지난주에서 이어지면 왼쪽 끝에서 짧은 선으로 시작, 다음 주로 이어지면 오른쪽 끝까지 선 (점 없음)
    //  - 칸보다 긴 제목은 … 으로 자름. 전체 제목은 날짜에 마우스 올리면 나오는 목록에서
    // v1.2: 12px 색 막대 안에 제목 -> 투박함("극혐"). v1.3~1.6: 제목 없이 선 + 점만 -> 칸이 커지니 정보가 너무 적음
    private FrameworkElement BuildTrack(Segment seg)
    {
        var item = seg.Span.Item;
        var color = StatusBrush(item.Status);
        double markOpacity = item.Status switch
        {
            TodoStatus.InProgress => 1.0,
            TodoStatus.Done => 0.5,
            _ => 0.75
        };
        // 작업중인 일의 오늘 끝점은 조금 크게 + 은은한 빛 (아직 이어지는 중이라는 표시)
        bool live = item.Status == TodoStatus.InProgress && !seg.OpenRight && seg.Span.End == _today;
        bool single = seg.Length == 1 && !seg.OpenLeft && !seg.OpenRight;

        var track = new DockPanel
        {
            IsHitTestVisible = false, LastChildFill = true, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(seg.OpenLeft ? 0 : 8, 0, seg.OpenRight ? 0 : 8, 0)
        };

        // 왼쪽: 시작 점 (이어진 줄이면 짧은 선)
        if (seg.OpenLeft)
            AddDocked(track, new Border { Width = 6, Height = 2, CornerRadius = new CornerRadius(1), Background = color,
                                     Opacity = markOpacity, VerticalAlignment = VerticalAlignment.Center }, Dock.Left);
        else
            AddDocked(track, Dot(color, single && live ? 7 : 5, single && live, markOpacity), Dock.Left);

        // 오른쪽: 끝 점 (여러 날짜에 걸칠 때만)
        if (!single && !seg.OpenRight)
            AddDocked(track, Dot(color, live ? 7 : 5, live, markOpacity), Dock.Right);

        // 제목: 작업중은 밝게, 대기는 보통, 종료는 흐리게
        var title = new TextBlock
        {
            Text = item.Title, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(5, 0, 0, 1),
            Foreground = item.Status switch
            {
                TodoStatus.InProgress => Res("TextBrush"),
                TodoStatus.Done => Res("MutedBrush"),
                _ => Res("SecondaryBrush")
            },
            Opacity = item.Status == TodoStatus.Done ? 0.8 : 1
        };
        AddDocked(track, title, Dock.Left);

        // 나머지: 선 (제목 뒤 ~ 끝 점, 또는 오른쪽 끝까지)
        if (!single)
            track.Children.Add(new Border
            {
                Height = 2, CornerRadius = new CornerRadius(1), Background = color, Opacity = markOpacity,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
                MinWidth = 0
            });
        return track;
    }

    private static void AddDocked(DockPanel panel, UIElement child, Dock side)
    {
        DockPanel.SetDock(child, side);
        panel.Children.Add(child);
    }

    private static Ellipse Dot(Brush color, double size, bool glow, double opacity)
    {
        var dot = new Ellipse
        {
            Width = size, Height = size, Fill = color, Opacity = opacity,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (glow && color is SolidColorBrush sc)
            dot.Effect = new DropShadowEffect { Color = sc.Color, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 };
        return dot;
    }

    // 날짜 칸 툴팁: "12월 11일 금요일" + 할 일 목록 (상태 색 점 + 제목)
    private object BuildDayTooltip(DateOnly date, List<TodoSpan> items)
    {
        var panel = new StackPanel { MaxWidth = 280 };
        panel.Children.Add(new TextBlock
        {
            Text = date.ToString("M월 d일 dddd", System.Globalization.CultureInfo.GetCultureInfo("ko-KR")),
            FontWeight = FontWeights.Bold, FontSize = 12,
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

    private Brush StatusBrush(TodoStatus status) => status switch
    {
        TodoStatus.InProgress => Res("AccentBrush"),
        TodoStatus.Done => Res("DoneBrush"),
        _ => Res("MutedBrush")
    };

    private Brush Res(string key) => (Brush)FindResource(key);

    // ---------- 달 이동 ----------

    private void Prev_Click(object sender, RoutedEventArgs e) => MoveMonth(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => MoveMonth(1);
    private void Today_Click(object sender, RoutedEventArgs e) => ShowMonthOf(_today);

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
