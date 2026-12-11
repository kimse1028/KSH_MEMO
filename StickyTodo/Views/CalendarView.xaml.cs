using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo.Views;

// 달력 칸 하나에 보여줄 정보
public class DayCell
{
    public DateOnly Date { get; init; }
    public string DayText => Date.Day.ToString();
    public bool IsCurrentMonth { get; init; }
    public bool IsToday { get; init; }
    public bool IsSelected { get; init; }
    public Brush DayBrush { get; init; } = Brushes.White;
    public List<TodoStatus> Dots { get; init; } = new();   // 할 일 상태별 점
}

// 왼쪽 월간 달력. 날짜를 누르면 DateClicked 이벤트를 MainWindow로 보냄
public partial class CalendarView : UserControl
{
    private const int MaxDots = 5;   // v3: 4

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

        // 할 일이 저장될 때마다 점 다시 그림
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

    private void Render()
    {
        MonthText.Text = $"{_month.Year}년 {_month.Month}월";

        var sun = (Brush)FindResource("SunBrush");
        var sat = (Brush)FindResource("SatBrush");
        var normal = (Brush)FindResource("TextBrush");

        // 첫 칸 = 1일이 있는 주의 일요일
        var start = _month.AddDays(-(int)_month.DayOfWeek);
        var cells = new List<DayCell>(42);

        for (int i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            // v5: 이어지는 일 먼저, 그다음 이 날 할 일 (패널과 같은 순서)
            var (carried, own) = TodoStore.GetDayView(date, _today);
            var dots = carried.Concat(own)
                                // v3: 작업중 > 대기 > 종료 순으로 정렬했음 -> v4: 패널 목록 순서 그대로
                                .Take(MaxDots)
                                .Select(t => t.Status)
                                .ToList();

            cells.Add(new DayCell
            {
                Date = date,
                IsCurrentMonth = date.Month == _month.Month,
                IsToday = date == _today,
                IsSelected = date == _selected,
                DayBrush = date.DayOfWeek switch
                {
                    DayOfWeek.Sunday => sun,
                    DayOfWeek.Saturday => sat,
                    _ => normal
                },
                Dots = dots
            });
        }

        DaysGrid.ItemsSource = cells;
    }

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
        if (sender is FrameworkElement { DataContext: DayCell cell })
            DateClicked?.Invoke(cell.Date);
    }
}
