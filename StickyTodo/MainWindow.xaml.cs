using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using StickyTodo.Services;

namespace StickyTodo;

// 위젯 창 하나. 왼쪽 달력, 날짜 누르면 오른쪽으로 할 일 패널이 펼쳐짐
public partial class MainWindow : Window
{
    private bool _panelOpen;
    private double _shiftedLeft;   // 화면 오른쪽 끝이라 패널 펼칠 때 왼쪽으로 민 거리. 접을 때 되돌림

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
            Left = SystemParameters.WorkArea.Right - 500; // v5: 380 (달력 키움)
            Top = SystemParameters.WorkArea.Top + 30;
        }

        TodayText.Text = DateTime.Today.ToString("M월 d일 dddd", CultureInfo.GetCultureInfo("ko-KR"));

        CalView.DateClicked += Calendar_DateClicked;
        CalView.TodayChanged += CalView_TodayChanged;
        DayView.CollapseRequested += ClosePanel;
        DayView.DayNavigateRequested += delta => ShowDay(DayView.Date.AddDays(delta));

        // Ctrl+N: 할 일 추가 (패널 닫혀 있으면 선택 날짜/오늘 패널 열고 추가)
        InputBindings.Add(new KeyBinding(new RelayCommand(() =>
        {
            if (!_panelOpen) ShowDay(CalView.SelectedDate ?? CalView.Today);
            DayView.AddNewItem();
        }), Key.N, ModifierKeys.Control));
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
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

    // ---------- 패널 열고 닫기 ----------

    // 자정 지나면: 어제(=그때 오늘) 패널을 보고 있었으면 새 오늘로 넘어감. 이어지는 일이 따라옴
    private void CalView_TodayChanged(DateOnly oldToday, DateOnly newToday)
    {
        TodayText.Text = DateTime.Today.ToString("M월 d일 dddd", CultureInfo.GetCultureInfo("ko-KR"));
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

    private void ShowDay(DateOnly date)
    {
        DayView.Load(date);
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
        var slide = new TranslateTransform(-14, 0);
        DayView.RenderTransform = slide;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-14, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        DayView.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));

        // 폭이 늘어난 뒤에 화면 밖으로 나갔는지 확인
        Dispatcher.BeginInvoke(new Action(KeepOnScreen), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ClosePanel()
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
        PinButton.Opacity = value ? 1.0 : 0.45;
        PinButton.ToolTip = value ? "항상 위에 표시 끄기" : "항상 위에 표시";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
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

// Ctrl+N 단축키용 최소 커맨드
public class RelayCommand(Action execute) : ICommand
{
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => execute();
}
