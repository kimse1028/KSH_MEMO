using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using H.NotifyIcon;
using KshUsage.Services;
using KshUsage.Views;

namespace KshUsage;

// 작업표시줄 오른쪽 아래(알림 영역)의 캐릭터 얼굴 아이콘 (KSH Note TrayHost 와 같은 방식)
//  - 왼쪽 클릭: 위젯 보이기 / 숨기기
//  - 오른쪽 클릭: 열기 · 새로고침 · 항상 위에 표시 · 설정 · 종료
//  - 마우스 올리면: "KSH Usage / 세션 17% · 이번 주 69% · Fable 77%"
//  - 75% / 90% 알림도 여기서 (Windows 알림)
// v3.1.1: 원본처럼 숫자 아이콘 두 개를 더 띄움 (사용자 "일간/주간 두 개 + 레나 얼굴 그대로" = 총 세 개)
//  - 왼쪽 주간 %, 오른쪽 세션 % (Views/TrayBadge.cs). 누르면 얼굴 아이콘과 같이 위젯 보이기/숨기기, 메뉴도 같음
//  - 설정 "알림 영역에 % 아이콘" 으로 끔. 사용량을 모르면(로그인 전·로그아웃·로그인 만료) 숨김
//  - Id 는 이름으로 고정 (Windows 가 아이콘마다 "작업 표시줄에 보이기" 설정을 기억하게). 얼굴 아이콘 Id 는 원래 그대로
public sealed class TrayHost : IDisposable
{
    private readonly TaskbarIcon _icon;
    private readonly TaskbarIcon _weekly;
    private readonly TaskbarIcon _session;
    private string? _weeklyKey, _sessionKey;   // 같은 그림이면 다시 안 그림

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

        // 만든 순서대로 왼쪽부터: 레나 | 주간 | 세션
        _weekly = Badge(window, "KSHUsage.Weekly", "이번 주");
        _session = Badge(window, "KSHUsage.Session", "현재 세션");
    }

    private static TaskbarIcon Badge(MainWindow window, string name, string label)
    {
        var icon = new TaskbarIcon
        {
            CustomName = name,
            ContextMenu = CreateMenu(window),
            NoLeftClickDelay = true,
            LeftClickCommand = new Command(window.ToggleWidget),
            ToolTipText = label,
            Visibility = Visibility.Collapsed,   // 사용량을 읽기 전엔 숨김
        };
        return icon;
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
        UpdateBadges(snapshot);
    }

    // 숫자 아이콘: 사용량을 알고 설정이 켜져 있을 때만
    public void UpdateBadges(UsageSnapshot? snapshot)
    {
        bool show = snapshot != null && UsageSettings.Current.TrayPercent;
        UpdateBadge(_weekly, ref _weeklyKey, show ? snapshot!.Weekly : null, session: false);
        UpdateBadge(_session, ref _sessionKey, show ? snapshot!.Session : null, session: true);
    }

    private static void UpdateBadge(TaskbarIcon icon, ref string? key, UsageLimit? limit, bool session)
    {
        try
        {
            if (limit == null)
            {
                if (icon.Visibility != Visibility.Collapsed) icon.Visibility = Visibility.Collapsed;
                key = null;
                return;
            }
            int size = IconSize();
            var level = UsageMath.Level(limit.Percent);
            var next = $"{size}|{TrayBadge.TextFor(limit.Percent)}|{(int)level}|{TrayBadge.IsMaxed(limit.Percent)}";
            if (next != key)
            {
                var old = icon.Icon;
                icon.Icon = TrayBadge.ToIcon(TrayBadge.Render(limit.Percent, session, size));
                old?.Dispose();
                key = next;
            }
            icon.ToolTipText = BadgeTooltip(limit, session);
            if (icon.Visibility != Visibility.Visible) icon.Visibility = Visibility.Visible;
            if (!icon.IsCreated) icon.ForceCreate(false);
        }
        catch
        {
            // 못 그리면 이전 그대로
        }
    }

    // "이번 주 82%\n금 오전 2:00 초기화 · 2일 3시간 남음"
    public static string BadgeTooltip(UsageLimit limit, bool session)
    {
        var text = $"{(session ? "현재 세션" : "이번 주")} {KoreanFormat.Percent(limit.Percent)}";
        if (limit.ResetsAt is { } r)
        {
            var now = MainWindow.Now();
            text += $"\n{KoreanFormat.When(r, now)} 초기화 · {KoreanFormat.Span(r - now)} 남음";
        }
        return text.Length > 127 ? text[..126] + "…" : text;
    }

    // 테스트용: 지금 보이는 숫자 아이콘 (주간, 세션)
    public (bool Weekly, bool Session) BadgesShownForTest => (_weekly.Visibility == Visibility.Visible, _session.Visibility == Visibility.Visible);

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

    public void Dispose()
    {
        _icon.Dispose();
        _weekly.Dispose();
        _session.Dispose();
    }

    private static MenuItem Item(string header, string? gesture, RoutedEventHandler click)
    {
        var item = new MenuItem { Header = header, InputGestureText = gesture ?? "" };
        item.Click += click;
        return item;
    }

    // 알림 영역 크기(배율 100% 16px, 150% 24px ...)에 맞는 그림을 테마 icon.ico 에서 골라 씀 (흐려지지 않게)
    private static int IconSize()
    {
        int size = GetSystemMetrics(SM_CXSMICON);
        return size <= 0 ? 16 : size;
    }

    private static System.Drawing.Icon LoadIcon()
    {
        int size = IconSize();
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
