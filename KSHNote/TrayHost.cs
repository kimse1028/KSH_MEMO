using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform;
using KSHNote.Services;
using StickyTodo.Models;
using StickyTodo.Services;

namespace KSHNote;

// 캐릭터 얼굴 아이콘 (WPF 판 StickyTodo/TrayHost.cs 자리). Windows = 작업표시줄 오른쪽 아래 알림 영역, Mac = 화면 위 메뉴 막대
//  - 왼쪽 클릭 (Windows): 위젯 보이기 / 숨기기. Mac 은 누르면 메뉴가 뜨는 게 관례라 메뉴만
//  - 메뉴: 열기(숨기기) · 새 할 일 · 검색 · 항상 위에 표시 · 설정 · 종료
//  - 마우스 올리면: "KSH Note / 오늘 남은 일 3개 · 진행 중 2개"
//  - 창의 닫기(X)는 숨기기 (앱은 여기서 계속 실행). 완전히 끄려면 메뉴의 종료 (Mac 은 ⌘Q 도)
public sealed class TrayHost : IDisposable
{
    private readonly MainWindow _window;
    private readonly TrayIcon _icon;
    private readonly NativeMenuItem _show;
    private readonly NativeMenuItem _topmost;

    public TrayHost(MainWindow window)
    {
        _window = window;
        _show = new NativeMenuItem("열기");
        _show.Click += (_, _) =>
        {
            if (Shown) _window.HideToTray();
            else _window.ShowWidget();
        };
        _topmost = new NativeMenuItem("항상 위에 표시") { ToggleType = MenuItemToggleType.CheckBox };
        _topmost.Click += (_, _) => _window.SetPinned(!_window.Topmost);

        var menu = new NativeMenu();
        menu.Add(_show);
        menu.Add(Item("새 할 일", Key.N, () => { _window.ShowWidget(); _window.StartNewItem(); }));
        menu.Add(Item("검색", Key.F, () => { _window.ShowWidget(); _window.OpenSearch(); }));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(_topmost);
        menu.Add(Item("설정", Key.OemComma, () => _window.ShowSettings()));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("종료", null, () => App.Quit()));
        menu.Opening += (_, _) => UpdateMenu();

        _icon = new TrayIcon { Menu = menu, Icon = LoadIcon(), IsVisible = true };
        if (!Platform.IsMac) _icon.Clicked += (_, _) => _window.ToggleWidget();
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _icon });

        UpdateMenu();
        UpdateTooltip();
        TodoStore.Changed += UpdateTooltip;
        KshVoice.Changed += UpdateTooltip;   // 툴팁 한 줄도 캐릭터 말투
    }

    private bool Shown => _window.IsVisible && _window.WindowState != WindowState.Minimized;

    // 메뉴 글자를 지금 상태에 맞춤 (열 때 + 창을 보이고 숨길 때)
    public void UpdateMenu()
    {
        _show.Header = Shown ? "숨기기" : "열기";
        _topmost.IsChecked = _window.Topmost;
    }

    // 테마를 바꾸면 아이콘도 그 캐릭터 얼굴로
    public void UpdateIcon()
    {
        try { _icon.Icon = LoadIcon(); }
        catch { /* 못 바꾸면 이전 아이콘 그대로 */ }
    }

    public void UpdateTooltip()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var (carried, own) = TodoStore.GetDayView(today, today);
        var all = carried.Concat(own).ToList();
        int left = all.Count(i => i.Status != TodoStatus.Done);
        int doing = all.Count(i => i.Status == TodoStatus.InProgress);
        int held = all.Count(i => i.Status == TodoStatus.Hold);
        string line = all.Count == 0 ? KshVoice.Say("note.tray.none")
            : left == 0 ? KshVoice.Say("note.tray.allDone", all.Count)
            : KshVoice.Say("note.tray.left", left);
        if (doing > 0) line += $" · 진행 중 {doing}개";
        if (held > 0) line += $" · 홀드 {held}개";
        _icon.ToolTipText = $"{AppInfo.Name}\n{line}";
    }

    public void Dispose()
    {
        TodoStore.Changed -= UpdateTooltip;
        KshVoice.Changed -= UpdateTooltip;
        _icon.IsVisible = false;
        TrayIcon.SetIcons(Application.Current!, new TrayIcons());
        _icon.Dispose();
    }

    // 메뉴 줄. 단축키는 글자로만 보여줌 (Ctrl+N / ⌘N). 실제 단축키는 창의 키 처리
    private static NativeMenuItem Item(string header, Key? key, Action click)
    {
        var item = new NativeMenuItem(header);
        if (key is { } k) item.Gesture = new KeyGesture(k, Platform.Command);
        item.Click += (_, _) => click();
        return item;
    }

    // Windows: 테마 icon.ico (여러 크기가 들어 있어 알림 영역 크기에 맞춰 골라 씀). Mac: 얼굴 그림 (메뉴 막대 높이에 맞춰 줄여 씀)
    private static WindowIcon LoadIcon()
    {
        var theme = ThemeManager.Current;
        var uri = Platform.IsMac ? ThemePalette.PackUri(theme, "head-48.png") : ThemePalette.IconUri(theme);
        using var stream = AssetLoader.Open(uri);
        return new WindowIcon(stream);
    }
}
