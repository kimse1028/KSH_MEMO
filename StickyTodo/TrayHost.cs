using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H.NotifyIcon;
using StickyTodo.Models;
using StickyTodo.Services;

namespace StickyTodo;

// 작업표시줄 오른쪽 아래(알림 영역)의 마스코트 얼굴 아이콘 (v2.7, v2.8부터 미온)
//  - 왼쪽 클릭: 위젯 보이기 / 숨기기
//  - 오른쪽 클릭: 열기 · 새 할 일 · 검색 · 항상 위에 표시 · 종료 (앱과 같은 어두운 메뉴, App.xaml 의 ContextMenu/MenuItem 스타일)
//  - 마우스 올리면: "Mion's Note / 오늘 남은 일 3개 · 진행 중 2개"
//  - 창의 닫기(X)는 숨기기 (앱은 여기서 계속 실행). 완전히 끄려면 메뉴의 종료
public sealed class TrayHost : IDisposable
{
    private readonly MainWindow _window;
    private readonly TaskbarIcon _icon;

    public TrayHost(MainWindow window)
    {
        _window = window;
        var menu = CreateMenu(window);

        _icon = new TaskbarIcon
        {
            Icon = LoadIcon(),
            ContextMenu = menu,
            NoLeftClickDelay = true,   // 더블클릭 기다리지 않고 바로 반응
            LeftClickCommand = new Command(() => _window.ToggleWidget())
        };
        UpdateTooltip();
        TodoStore.Changed += UpdateTooltip;
        _icon.ForceCreate(false);   // false: 효율 모드(Efficiency mode) 끔. 켜면 위젯이 느려짐
    }

    // 오른쪽 클릭 메뉴. 점검 모드에서도 같은 걸 열어서 캡처함 (Snapshot.cs)
    public static ContextMenu CreateMenu(MainWindow window)
    {
        bool shown = false;   // 메뉴 열 때 창이 보였으면 "숨기기"
        var show = Item("열기", null, (_, _) => { if (shown) window.HideToTray(); else window.ShowWidget(); });
        show.FontWeight = FontWeights.SemiBold;
        // 체크 표시는 Opened 에서 직접 맞춤 (IsCheckable 이면 누를 때 한 번 더 바뀜)
        var topmost = Item("항상 위에 표시", null, (_, _) => window.SetPinned(!window.Topmost));

        var menu = new ContextMenu();
        menu.Items.Add(show);
        menu.Items.Add(Item("새 할 일", "Ctrl+N", (_, _) => { window.ShowWidget(); window.StartNewItem(); }));
        menu.Items.Add(Item("검색", "Ctrl+F", (_, _) => { window.ShowWidget(); window.OpenSearch(); }));
        menu.Items.Add(new Separator());
        menu.Items.Add(topmost);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("종료", null, (_, _) => window.ExitApp()));
        menu.Opened += (_, _) =>
        {
            shown = window.IsVisible && window.WindowState != WindowState.Minimized;
            show.Header = shown ? "숨기기" : "열기";
            topmost.IsChecked = window.Topmost;
        };

        return menu;
    }

    public void ShowHint(string title, string message)
    {
        try { _icon.ShowNotification(title, message, sound: false); }
        catch { /* 알림이 꺼져 있거나 지원 안 되면 조용히 넘어감 */ }
    }

    public void UpdateTooltip()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (carried, own) = TodoStore.GetDayView(today, today);
        var all = carried.Concat(own).ToList();
        int left = all.Count(i => i.Status != TodoStatus.Done);
        int doing = all.Count(i => i.Status == TodoStatus.InProgress);
        int held = all.Count(i => i.Status == TodoStatus.Hold);
        string line = all.Count == 0 ? "오늘 할 일 없음"
            : left == 0 ? $"오늘 {all.Count}개 모두 완료"
            : $"오늘 남은 일 {left}개";
        if (doing > 0) line += $" · 진행 중 {doing}개";
        if (held > 0) line += $" · 홀드 {held}개";
        _icon.ToolTipText = $"{AppInfo.Name}\n{line}";
    }

    public void Dispose()
    {
        TodoStore.Changed -= UpdateTooltip;
        _icon.Dispose();
    }

    private static MenuItem Item(string header, string? gesture, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
        item.Click += click;
        return item;
    }

    // 알림 영역 아이콘 크기(배율 100% 16px, 150% 24px ...)에 맞는 그림을 mion.ico 안에서 골라 씀 (흐려지지 않게)
    // IconSource(ImageSource) 대신 Icon 을 직접 넣음: 라이브러리가 ImageSource 를 주소(Uri)로만 풀어서 크기를 못 고름
    private static System.Drawing.Icon LoadIcon()
    {
        int size = GetSystemMetrics(SM_CXSMICON);
        if (size <= 0) size = 16;
        var info = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/mion.ico"))
                   ?? throw new InvalidOperationException("mion.ico 없음");
        using var stream = info.Stream;
        return new System.Drawing.Icon(stream, size, size);   // ico 안에서 가장 가까운 크기를 고름
    }

    private const int SM_CXSMICON = 49;
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);

    private sealed class Command(Action run) : ICommand
    {
        public event EventHandler? CanExecuteChanged { add { } remove { } }
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => run();
    }
}
