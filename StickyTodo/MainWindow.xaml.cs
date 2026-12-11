using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using StickyTodo.Services;

namespace StickyTodo;

// 위젯 창 하나. 왼쪽 달력, 날짜 누르면 오른쪽으로 할 일 패널이 펼쳐짐
public partial class MainWindow : Window
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    private bool _panelOpen;
    private double _shiftedLeft;   // 화면 오른쪽 끝이라 패널 펼칠 때 왼쪽으로 민 거리. 접을 때 되돌림

    public bool IsPanelOpen => _panelOpen;

    public MainWindow()
    {
        TodoStore.Load();   // 달력이 그려지기 전에 데이터부터
        InitializeComponent();

        var data = TodoStore.Data;
        SetTopmost(data.Topmost);
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (data.WidgetLeft is double l && data.WidgetTop is double t && IsOnScreen(l, t))
        {
            Left = l; Top = t;
        }
        else
        {
            // 처음 실행: 화면 오른쪽 위
            Left = SystemParameters.WorkArea.Right - 580;   // v1.4: 520 (달력 448 기준)
            Top = SystemParameters.WorkArea.Top + 24;
        }

        UpdateTodayText();

        CalView.DateClicked += Calendar_DateClicked;
        CalView.TodayChanged += CalView_TodayChanged;
        DayView.CollapseRequested += ClosePanel;
        DayView.DayNavigateRequested += delta => ShowDay(DayView.Date.AddDays(delta));
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // 화면 캡처/점검 모드 (CI 전용, 실제 데이터는 건드리지 않음)
        if (App.SnapshotDir is { } dir)
        {
            _ = Snapshot.RunAsync(this, dir);
            return;
        }

        // 지난번에 패널 열어둔 채 껐으면 오늘 패널 열고 시작
        if (TodoStore.Data.PanelOpen) ShowDay(CalView.Today);
    }

    private static bool IsOnScreen(double left, double top)
    {
        return left >= SystemParameters.VirtualScreenLeft - 50
            && top >= SystemParameters.VirtualScreenTop - 10
            && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80
            && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
    }

    private void UpdateTodayText()
        => TodayText.Text = DateTime.Today.ToString("M월 d일 dddd", Ko);

    // ---------- 키보드 ----------
    //  ← →        전날 / 다음날 (패널 닫혀 있으면 오늘부터 열기)
    //  ↑ ↓        한 주 앞 / 뒤
    //  PgUp PgDn  이전 달 / 다음 달
    //  T          오늘
    //  Enter      선택한 날짜 패널 열기
    //  Esc        패널 닫기
    //  Ctrl+N     새 할 일 입력 (어디서든)
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if (key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (!_panelOpen) ShowDay(CalView.SelectedDate ?? CalView.Today);
            DayView.FocusNewItem();
            e.Handled = true;
            return;
        }

        // 글자 입력 중에는 방향키/문자를 입력칸에 양보
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return;

        var current = _panelOpen ? DayView.Date : (CalView.SelectedDate ?? CalView.Today);
        switch (key)
        {
            case Key.Left: ShowDay(current.AddDays(-1)); break;
            case Key.Right: ShowDay(current.AddDays(1)); break;
            case Key.Up: ShowDay(current.AddDays(-7)); break;
            case Key.Down: ShowDay(current.AddDays(7)); break;
            case Key.PageUp: CalView.MoveMonth(-1); break;
            case Key.PageDown: CalView.MoveMonth(1); break;
            case Key.T: ShowDay(CalView.Today); break;
            case Key.Enter: ShowDay(current); break;
            case Key.Escape when _panelOpen: ClosePanel(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---------- 패널 열고 닫기 ----------

    // 자정 지나면: 어제(=그때 오늘) 패널을 보고 있었으면 새 오늘로 넘어감. 이어지는 일이 따라옴
    private void CalView_TodayChanged(DateOnly oldToday, DateOnly newToday)
    {
        UpdateTodayText();
        if (!_panelOpen) return;
        if (DayView.Date == oldToday) ShowDay(newToday);
        else DayView.Reload();
    }

    private void Calendar_DateClicked(DateOnly date)
    {
        // 열려 있는 날짜를 또 누르면 접음
        if (_panelOpen && DayView.Date == date) ClosePanel();
        else ShowDay(date);
    }

    public void ShowDay(DateOnly date)
    {
        int direction = _panelOpen ? date.CompareTo(DayView.Date) : 0;
        DayView.Load(date, direction);
        CalView.ShowMonthOf(date);
        CalView.SelectedDate = date;
        if (!_panelOpen) OpenPanel();
    }

    private void OpenPanel()
    {
        _panelOpen = true;
        Divider.Visibility = Visibility.Visible;
        DayView.Visibility = Visibility.Visible;

        // 살짝 밀려 나오는 애니메이션
        var slide = new TranslateTransform(-16, 0);
        DayView.RenderTransform = slide;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-16, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        DayView.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));

        // 폭이 늘어난 뒤에 화면 밖으로 나갔는지 확인
        Dispatcher.BeginInvoke(new Action(KeepOnScreen), DispatcherPriority.Loaded);
    }

    public void ClosePanel()
    {
        DayView.Commit();
        _panelOpen = false;
        DayView.Visibility = Visibility.Collapsed;
        Divider.Visibility = Visibility.Collapsed;
        CalView.SelectedDate = null;

        // 펼칠 때 왼쪽으로 밀었으면 원래 자리로
        Left += _shiftedLeft;
        _shiftedLeft = 0;
    }

    // 오른쪽으로 펼치다 화면 밖으로 나가면 그만큼 왼쪽으로 밀기
    private void KeepOnScreen()
    {
        UpdateLayout(); // SizeToContent로 늘어난 폭을 바로 반영
        double overflow = Left + ActualWidth - SystemParameters.WorkArea.Right;
        if (overflow > 0)
        {
            Left -= overflow;
            _shiftedLeft += overflow;
        }
    }

    // ---------- 상단 바 ----------

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        DragMove();
        _shiftedLeft = 0; // 사용자가 직접 옮겼으면 자동으로 밀었던 건 잊음
        SaveWindowState();
    }

    private void Pin_Click(object sender, RoutedEventArgs e)
    {
        SetTopmost(!Topmost);
        SaveWindowState();
    }

    private void SetTopmost(bool value)
    {
        Topmost = value;
        // 고정되면 꽉 찬 핀(E840) + 강조색, 아니면 빈 핀(E718)
        // v1.3: 📌 이모지를 반투명으로 -> 켜졌는지 구분이 어려웠음
        PinButton.Content = value ? "" : "";
        PinButton.Foreground = value ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("MutedBrush");
        PinButton.ToolTip = value ? "항상 위에 표시 끄기" : "항상 위에 표시";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (App.SnapshotDir != null) return;   // 점검 모드는 저장 안 함
        DayView.Commit();
        SaveWindowState();
    }

    private void SaveWindowState()
    {
        var data = TodoStore.Data;
        data.WidgetLeft = Left + _shiftedLeft;   // 패널 접힌 상태 기준 위치로 저장
        data.WidgetTop = Top;
        data.Topmost = Topmost;
        data.PanelOpen = _panelOpen;
        TodoStore.Save();
    }
}
