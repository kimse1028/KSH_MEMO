using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using KshUsage.Services;

namespace KshUsage.Views;

// 설정 화면 (위젯 카드 안에서 사용량 자리를 바꿔 보여줌. WPF 판 Views/SettingsView.cs 와 같은 구성)
//   테마: 지금 캐릭터 한 줄(누르면 테마 화면) + 다크 모드 + 캐릭터 말투
//   위젯: 항상 위 / 사용량 알림 / 메뉴 막대(알림 영역) % 아이콘 / 새로고침 간격
//   계정: 연결된 claude.ai 조직 · 로그아웃 (조직이 여럿이면 고르기)
//   맨 아래: 버전, 원본 위젯 표시 (MIT)
// 테마 화면(한 단계 안쪽): 작품별 다섯 얼굴. 뒤로(머리 화살표 / Esc)는 설정으로
public sealed class SettingsView : StackPanel
{
    public const string OriginalUrl = "https://github.com/SlavomirDurej/claude-usage-widget";

    private readonly MainWindow _window;
    private readonly Dictionary<string, Ellipse> _rings = new();
    private string? _ringOn;
    private readonly ToggleButton _dark;
    private readonly ToggleButton _voice;
    private readonly TextBlock _voiceDetail = new() { FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _darkNote = Note(), _alertsNote = Note(), _trayNote = Note();
    private static TextBlock Note() => new() { FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleButton _topmost;
    private readonly ToggleButton _alerts;
    private readonly ToggleButton _trayPercent;
    private readonly Dictionary<int, RadioButton> _refresh = new();
    private readonly StackPanel _main = new();
    private readonly StackPanel _themes = new() { IsVisible = false };
    private readonly Ellipse _themeFace = new() { Width = 32, Height = 32 };
    private readonly TextBlock _themeName = new() { FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _themeSeries = new() { FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _account = new();
    private bool _rendering;

    public SettingsView(MainWindow window)
    {
        _window = window;
        Children.Add(_main);
        Children.Add(_themes);

        // ----- 테마: 지금 캐릭터 한 줄 (누르면 테마 화면) -----
        _main.Children.Add(Header("테마", top: 2));
        _main.Children.Add(ThemeRow());
        _dark = Switch(v => _window.SetTheme(ThemeManager.Current.Key, v));
        _main.Children.Add(Row("다크 모드", null, _dark, _darkNote));
        _voice = Switch(v => _window.SetVoice(v));
        _main.Children.Add(Row("캐릭터 말투", null, _voice, _voiceDetail));

        // ----- 위젯 -----
        _main.Children.Add(Header("위젯", top: 18));
        _topmost = Switch(v => _window.SetPinned(v));
        _main.Children.Add(Row("항상 위에 표시", null, _topmost));
        _alerts = Switch(v =>
        {
            UsageSettings.Current.Alerts = v;
            UsageSettings.Save();
        });
        _main.Children.Add(Row("사용량 알림", null, _alerts, _alertsNote));
        _trayPercent = Switch(v => _window.SetTrayPercent(v));
        _main.Children.Add(Row(Platform.Words("알림 영역 % 아이콘"), null, _trayPercent, _trayNote));

        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var seconds in UsageSettings.RefreshChoices)
        {
            var radio = new RadioButton { Content = KoreanFormat.Every(seconds), GroupName = "refresh-" + GetHashCode() }.Themed("Segment");
            radio.IsCheckedChanged += (_, _) =>
            {
                if (_rendering || radio.IsChecked != true) return;
                _window.SetRefreshSeconds(seconds);
            };
            _refresh[seconds] = radio;
            segments.Children.Add(radio);
        }
        var segmentBox = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = segments };
        segmentBox.Res(Border.BackgroundProperty, "HoverBrush");
        var refreshRow = Row("새로고침", null, segmentBox);
        ToolTip.SetTip(refreshRow, "이 간격마다 claude.ai 에서 다시 읽음");
        _main.Children.Add(refreshRow);

        // ----- 계정 -----
        _main.Children.Add(Header("계정", top: 18));
        _main.Children.Add(_account);

        // ----- 맨 아래 -----
        var version = new TextBlock { Text = $"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", FontSize = 11, Margin = new Thickness(0, 22, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        version.Res(TextBlock.ForegroundProperty, "WaitingBrush");
        ToolTip.SetTip(version, AppInfo.OneLine);
        _main.Children.Add(version);
        var credit = new TextBlock
        {
            Text = "원본 claude-usage-widget · MIT · Slavomir Durej", FontSize = 11, Margin = new Thickness(0, 3, 0, 0),
            Cursor = KshUi.Hand, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(credit, OriginalUrl);
        credit.Res(TextBlock.ForegroundProperty, "WaitingBrush");
        credit.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            KshUi.OpenUrl(OriginalUrl);
        };
        _main.Children.Add(credit);

        // ===== 테마 화면: 작품별 다섯 얼굴 =====
        bool first = true;
        foreach (var series in ThemePalette.SeriesOrder)
        {
            var name = new TextBlock { Text = series, FontSize = 11, Margin = new Thickness(0, first ? 4 : 8, 0, 8) };
            name.Res(TextBlock.ForegroundProperty, "SecondaryBrush");
            _themes.Children.Add(name);
            var grid = new UniformGrid { Columns = 5, Margin = new Thickness(-4, 0, -4, 6) };
            foreach (var theme in ThemePalette.All.Where(t => t.Series == series)) grid.Children.Add(Face(theme));
            _themes.Children.Add(grid);
            first = false;
        }
    }

    public bool OnThemePage => _themes.IsVisible;
    public string PageTitle => OnThemePage ? "테마" : "설정";

    // 설정 첫 화면 <-> 테마 화면
    public void ShowPage(bool themes)
    {
        _main.IsVisible = !themes;
        _themes.IsVisible = themes;
        Render();
        _window.SettingsPageChanged();
    }

    // [얼굴] 레나 / 쓰르라미 울 적에 ............ >
    private Border ThemeRow()
    {
        _themeName.Res(TextBlock.ForegroundProperty, "TextBrush");
        _themeSeries.Res(TextBlock.ForegroundProperty, "MutedBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(_themeName);
        text.Children.Add(_themeSeries);
        var chevron = KshUi.Icon("\uE76C", 11);
        var dock = new DockPanel();
        DockPanel.SetDock(_themeFace, Dock.Left);
        DockPanel.SetDock(chevron, Dock.Right);
        dock.Children.Add(_themeFace);
        dock.Children.Add(chevron);
        dock.Children.Add(text);
        var row = new Border
        {
            Child = dock, CornerRadius = new CornerRadius(10), Padding = new Thickness(6, 6, 8, 6), Margin = new Thickness(-6, -4, -6, 8),
        };
        ToolTip.SetTip(row, "캐릭터 테마 고르기");
        return row.Clickable(() => ShowPage(themes: true));
    }

    public void Render()
    {
        _rendering = true;
        try
        {
            var s = UsageSettings.Current;
            _ringOn = ThemeManager.Current.Key;
            foreach (var (key, ring) in _rings)
                ring.Res(Shape.StrokeProperty, key == _ringOn ? "AccentBrush" : "TransparentBrush");
            _dark.IsChecked = ThemeManager.IsDark;
            _voice.IsChecked = s.Voice;
            _voiceDetail.Text = VoiceDetail(s.Voice, ThemeManager.Current.Key);
            _darkNote.Text = KshVoice.Say("usage.set.dark");
            _alertsNote.Text = Platform.Words(KshVoice.Say("usage.set.alerts"));
            _trayNote.Text = KshVoice.Say("usage.set.trayPercent");
            _topmost.IsChecked = _window.Topmost;
            _alerts.IsChecked = s.Alerts;
            _trayPercent.IsChecked = s.TrayPercent;
            foreach (var (seconds, radio) in _refresh) radio.IsChecked = seconds == (s.RefreshSeconds ?? UsageSettings.DefaultRefreshSeconds);
            var theme = ThemeManager.Current;
            _themeFace.Fill = new ImageBrush(ThemePalette.Image(theme, "profile-144.png")) { Stretch = Stretch.UniformToFill };
            _themeName.Text = theme.Name;
            _themeSeries.Text = theme.Series;
            RenderAccount(s);
        }
        finally
        {
            _rendering = false;
        }
    }

    public string ThemeRowForTest => _themeName.Text + " / " + _themeSeries.Text;
    public string VoiceDetailForTest => _voiceDetail.Text ?? "";
    public bool ThemeSelectedForTest(string key) => _ringOn == key && _rings.ContainsKey(key);
    public void ToggleDarkForTest() => _dark.IsChecked = !_dark.IsChecked;

    // 켜짐: “하우~ 오늘도 같이 힘내자…” / 꺼짐: 무엇이 바뀌는지
    public static string VoiceDetail(bool on, string character)
        => on ? $"“{KshVoice.Sample(character)}”" : "요약, 오류, 알림 글을 캐릭터 말투로";

    private void RenderAccount(UsageSettings s)
    {
        _account.Children.Clear();
        var org = s.Organization;
        if (org == null)
        {
            var none = new TextBlock { Text = KshVoice.Say("usage.set.notConnected"), FontSize = 13, Margin = new Thickness(0, 4, 0, 0) };
            none.Res(TextBlock.ForegroundProperty, "SecondaryBrush");
            _account.Children.Add(none);
            return;
        }

        var signOut = new Button { Content = "로그아웃", Padding = new Thickness(8, 3), Margin = new Thickness(0, 0, -8, 0) }.Themed("TextButton");
        signOut.Res(Button.ForegroundProperty, "HoldTextBrush");
        signOut.Click += async (_, _) => await _window.SignOutAsync();
        _account.Children.Add(Row(PlanLine(org), KshVoice.Say("usage.set.connected"), signOut));

        if (s.Organizations.Count > 1)
        {
            var label = new TextBlock { Text = "볼 조직", FontSize = 11, Margin = new Thickness(0, 4, 0, 6) };
            label.Res(TextBlock.ForegroundProperty, "MutedBrush");
            _account.Children.Add(label);
            foreach (var o in s.Organizations) _account.Children.Add(OrgChoice(o, o.Id == s.OrganizationId));
        }
    }

    private static string PlanLine(UsageSettings.SavedOrganization org)
    {
        var name = string.IsNullOrWhiteSpace(org.Name) ? "Claude" : org.Name;
        return org.Plan != null ? $"{org.Plan} · {name}" : name;
    }

    private Control OrgChoice(UsageSettings.SavedOrganization org, bool selected)
    {
        var check = KshUi.Icon(selected ? "\uE73E" : "", 12, "AccentBrush");
        check.Width = 22;
        var text = new TextBlock { Text = PlanLine(org), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        text.Res(TextBlock.ForegroundProperty, selected ? "TextBrush" : "SecondaryBrush");
        var dock = new DockPanel();
        DockPanel.SetDock(check, Dock.Left);
        dock.Children.Add(check);
        dock.Children.Add(text);
        var row = new Border { Child = dock, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 6, 8, 6) };
        return row.Clickable(() => { if (!selected) _window.PickOrganization(org.Id); });
    }

    // 얼굴 하나 (44 원 + 이름). 고른 것은 강조색 고리
    private Control Face(CharacterTheme theme)
    {
        var photo = new Ellipse { Width = 44, Height = 44, Fill = new ImageBrush(ThemePalette.Image(theme, "profile-144.png")) { Stretch = Stretch.UniformToFill } };
        var ring = new Ellipse { Width = 52, Height = 52, StrokeThickness = 2 };
        ring.Res(Shape.StrokeProperty, "TransparentBrush");
        _rings[theme.Key] = ring;
        var faceGrid = new Grid { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Center };
        faceGrid.Children.Add(photo);
        faceGrid.Children.Add(ring);
        var name = new TextBlock { Text = theme.Name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        name.Res(TextBlock.ForegroundProperty, "SecondaryBrush");
        var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        ToolTip.SetTip(cell, theme.FullName);
        cell.Children.Add(faceGrid);
        cell.Children.Add(name);
        cell.PointerEntered += (_, _) => { if (theme != ThemeManager.Current) ring.Res(Shape.StrokeProperty, "LineBrush"); };
        cell.PointerExited += (_, _) => ring.Res(Shape.StrokeProperty, theme == ThemeManager.Current ? "AccentBrush" : "TransparentBrush");
        return cell.Clickable(() => _window.SetTheme(theme.Key, ThemeManager.IsDark), hoverBrush: null);
    }

    private static TextBlock Header(string text, double top)
        => new TextBlock { Text = text, Margin = new Thickness(0, top, 0, 10) }.Themed("SectionHeader");

    // [제목 / 설명] ............ [오른쪽 컨트롤]. detailBlock 을 주면 설명은 그 글상자 (글자를 나중에 바꾸는 줄)
    private static Grid Row(string title, string? detail, Control control, TextBlock? detailBlock = null)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12), ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var t = new TextBlock { Text = title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        t.Res(TextBlock.ForegroundProperty, "TextBrush");
        text.Children.Add(t);
        if (detail != null)
        {
            var d = new TextBlock { Text = detail, FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            d.Res(TextBlock.ForegroundProperty, "MutedBrush");
            text.Children.Add(d);
        }
        if (detailBlock != null)
        {
            detailBlock.Res(TextBlock.ForegroundProperty, "MutedBrush");
            text.Children.Add(detailBlock);
        }
        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    private ToggleButton Switch(Action<bool> changed)
    {
        var toggle = new ToggleButton().Themed("Switch");
        toggle.IsCheckedChanged += (_, _) => { if (!_rendering) changed(toggle.IsChecked == true); };
        return toggle;
    }
}
