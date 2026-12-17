using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H.NotifyIcon;
using KshUsage.Services;

namespace KshUsage;

// 작업표시줄 오른쪽 아래(알림 영역)의 캐릭터 얼굴 아이콘 (KSH Note TrayHost 와 같은 방식)
//  - 왼쪽 클릭: 위젯 보이기 / 숨기기
//  - 오른쪽 클릭: 열기 · 새로고침 · 항상 위에 표시 · 설정 · 종료
//  - 마우스 올리면: "KSH Usage / 세션 17% · 이번 주 69% · Fable 77%"
//  - 75% / 90% 알림도 여기서 (Windows 알림)
public sealed class TrayHost : IDisposable
{
    private readonly TaskbarIcon _icon;

    public TrayHost(MainWindow window)
    {
        _icon = new TaskbarIcon
        {
            Icon = LoadIcon(),
            ContextMenu = CreateMenu(window),
            NoLeftClickDelay = true,
            LeftClickCommand = new Command(window.ToggleWidget),
            ToolTipText = AppInfo.Name,
        };
        _icon.ForceCreate(false);   // false: 효율 모드 끔 (켜면 위젯이 느려짐)
    }

    public static ContextMenu CreateMenu(MainWindow window)
    {
        bool shown = false;
        var show = Item("열기", null, (_, _) => { if (shown) window.HideToTray(); else window.ShowWidget(); });
        show.FontWeight = FontWeights.SemiBold;
        var refresh = Item("새로고침", "F5", (_, _) => { window.ShowWidget(); _ = window.RefreshAsync(userAsked: true); });
        var topmost = Item("항상 위에 표시", null, (_, _) => window.SetPinned(!window.Topmost));

        var menu = new ContextMenu();
        menu.Items.Add(show);
        menu.Items.Add(refresh);
        menu.Items.Add(new Separator());
        menu.Items.Add(topmost);
        menu.Items.Add(Item("설정", "Ctrl+,", (_, _) => window.ShowSettings()));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("종료", null, (_, _) => window.ExitApp()));
        menu.Opened += (_, _) =>
        {
            shown = window.IsVisible && window.WindowState != WindowState.Minimized;
            show.Header = shown ? "숨기기" : "열기";
            topmost.IsChecked = window.Topmost;
            refresh.IsEnabled = UsageSettings.Current.OrganizationId != null;
        };
        return menu;
    }

    // 마우스 올렸을 때 한 줄 (알림 영역 글자는 127자까지)
    public static string TooltipFor(UsageSnapshot? snapshot)
    {
        if (snapshot == null) return AppInfo.Name;
        var parts = new List<string>();
        foreach (var limit in snapshot.Limits)
            parts.Add($"{(limit.Kind == LimitKind.Session ? "세션" : limit.Label)} {KoreanFormat.Percent(limit.Percent)}");
        var text = $"{AppInfo.Name}\n{string.Join(" · ", parts)}";
        return text.Length > 127 ? text[..126] + "…" : text;
    }

    public void UpdateTooltip(UsageSnapshot? snapshot)
    {
        try { _icon.ToolTipText = TooltipFor(snapshot); } catch { }
    }

    public void UpdateIcon()
    {
        try
        {
            var old = _icon.Icon;
            _icon.Icon = LoadIcon();
            old?.Dispose();
        }
        catch
        {
            // 못 바꾸면 이전 아이콘 그대로
        }
    }

    public void ShowHint(string title, string message)
    {
        try { _icon.ShowNotification(title, message, sound: false); }
        catch { /* 알림이 꺼져 있거나 지원 안 되면 조용히 */ }
    }

    public void Dispose() => _icon.Dispose();

    private static MenuItem Item(string header, string? gesture, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
        item.Click += click;
        return item;
    }

    // 알림 영역 크기(배율 100% 16px, 150% 24px ...)에 맞는 그림을 테마 icon.ico 에서 골라 씀 (흐려지지 않게)
    private static System.Drawing.Icon LoadIcon()
    {
        int size = GetSystemMetrics(SM_CXSMICON);
        if (size <= 0) size = 16;
        var info = Application.GetResourceStream(ThemeManager.IconUri(ThemeManager.Current))
                   ?? throw new InvalidOperationException($"{ThemeManager.Current.Key} 아이콘 없음");
        using var stream = info.Stream;
        return new System.Drawing.Icon(stream, size, size);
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
