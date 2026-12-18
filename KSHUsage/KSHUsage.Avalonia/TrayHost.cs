using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using KshUsage.Services;
using KshUsage.Views;

namespace KshUsage;

// 캐릭터 얼굴 아이콘 + 숫자 아이콘 둘 (WPF 판 TrayHost.cs 자리). Windows = 알림 영역, Mac = 화면 위 메뉴 막대
//  - 왼쪽 클릭 (Windows): 위젯 보이기 / 숨기기. Mac 은 누르면 메뉴가 뜨는 게 관례라 메뉴만
//  - 메뉴: 열기(숨기기) · 새로고침 · 항상 위에 표시 · 설정 · 종료
//  - 마우스 올리면: "KSH Usage / 세션 17% · 이번 주 69% · Fable 77%"
//  - 숫자 아이콘: 왼쪽 주간 %, 오른쪽 세션 % (설정 "메뉴 막대 % 아이콘" 으로 끔. 사용량을 모르면 숨김)
//  - 75% / 90% 알림: Mac 알림 센터 (KshUi.Notify)
public sealed class TrayHost : IDisposable
{
    private readonly MainWindow _window;
    private readonly TrayIcon _icon;
    private readonly TrayIcon _weekly;
    private readonly TrayIcon _session;
    private string? _weeklyKey, _sessionKey;   // 같은 그림이면 다시 안 그림

    public TrayHost(MainWindow window)
    {
        _window = window;
        _icon = new TrayIcon { Menu = CreateMenu(), Icon = LoadIcon(), ToolTipText = AppInfo.Name, IsVisible = true };
        // 만든 순서대로: 얼굴 | 주간 | 세션 (Mac 메뉴 막대는 오른쪽부터 채워서 순서가 반대로 보일 수 있음)
        _weekly = new TrayIcon { Menu = CreateMenu(), ToolTipText = "이번 주", IsVisible = false };
        _session = new TrayIcon { Menu = CreateMenu(), ToolTipText = "현재 세션", IsVisible = false };
        if (!Platform.IsMac)
            foreach (var i in new[] { _icon, _weekly, _session }) i.Clicked += (_, _) => _window.ToggleWidget();
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _icon, _weekly, _session });
    }

    private NativeMenu CreateMenu()
    {
        var show = new NativeMenuItem("열기");
        show.Click += (_, _) =>
        {
            if (Shown) _window.HideToTray();
            else _window.ShowWidget();
        };
        var refresh = Item("새로고침", Platform.IsMac ? new KeyGesture(Key.R, KeyModifiers.Meta) : new KeyGesture(Key.F5),
            () => { _window.ShowWidget(); _ = _window.RefreshAsync(userAsked: true); });
        var topmost = new NativeMenuItem("항상 위에 표시") { ToggleType = MenuItemToggleType.CheckBox };
        topmost.Click += (_, _) => _window.SetPinned(!_window.Topmost);

        var menu = new NativeMenu();
        menu.Add(show);
        menu.Add(refresh);
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(topmost);
        menu.Add(Item("설정", new KeyGesture(Key.OemComma, Platform.Command), () => _window.ShowSettings()));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("종료", null, () => _window.ExitApp()));
        menu.Opening += (_, _) =>
        {
            show.Header = Shown ? "숨기기" : "열기";
            topmost.IsChecked = _window.Topmost;
            refresh.IsEnabled = UsageSettings.Current.OrganizationId != null;
        };
        return menu;
    }

    private bool Shown => _window.IsVisible && _window.WindowState != WindowState.Minimized;

    private static NativeMenuItem Item(string header, KeyGesture? gesture, Action click)
    {
        var item = new NativeMenuItem(header);
        if (gesture != null) item.Gesture = gesture;
        item.Click += (_, _) => click();
        return item;
    }

    // 마우스 올렸을 때 한 줄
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

    private static void UpdateBadge(TrayIcon icon, ref string? key, UsageLimit? limit, bool session)
    {
        try
        {
            if (limit == null)
            {
                icon.IsVisible = false;
                key = null;
                return;
            }
            int size = TrayBadge.IconSize;
            var next = $"{size}|{TrayBadge.TextFor(limit.Percent)}|{(int)UsageMath.Level(limit.Percent)}|{TrayBadge.IsMaxed(limit.Percent)}";
            if (next != key)
            {
                using var bitmap = TrayBadge.Render(limit.Percent, session, size);
                icon.Icon = TrayBadge.ToIcon(bitmap);
                key = next;
            }
            icon.ToolTipText = BadgeTooltip(limit, session);
            icon.IsVisible = true;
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

    public (bool Weekly, bool Session) BadgesShownForTest => (_weekly.IsVisible, _session.IsVisible);

    public void UpdateIcon()
    {
        try { _icon.Icon = LoadIcon(); }
        catch { /* 못 바꾸면 이전 아이콘 그대로 */ }
    }

    public void ShowHint(string title, string message) => KshUi.Notify(title, Platform.Words(message));

    public void Dispose()
    {
        foreach (var i in new[] { _icon, _weekly, _session }) i.IsVisible = false;
        TrayIcon.SetIcons(Application.Current!, new TrayIcons());
        _icon.Dispose();
        _weekly.Dispose();
        _session.Dispose();
    }

    // Windows: 테마 icon.ico (알림 영역 크기에 맞춰 골라 씀). Mac: 얼굴 그림 (메뉴 막대 높이에 맞춰 줄여 씀)
    private static WindowIcon LoadIcon()
    {
        var theme = ThemeManager.Current;
        var uri = Platform.IsMac ? ThemePalette.PackUri(theme, "head-48.png") : ThemePalette.IconUri(theme);
        using var stream = AssetLoader.Open(uri);
        return new WindowIcon(stream);
    }
}
