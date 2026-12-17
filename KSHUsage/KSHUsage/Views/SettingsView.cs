using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using KshUsage.Services;

namespace KshUsage.Views;

// 설정 화면 (위젯 카드 안에서 사용량 자리를 바꿔 보여줌. KSH Note 설정 패널과 같은 방식)
//   테마: 작품별 다섯 얼굴 + 다크 모드
//   위젯: 항상 위 / 사용량 알림 / 새로고침 간격
//   계정: 연결된 claude.ai 조직 · 로그아웃 (조직이 여럿이면 고르기)
//   맨 아래: 버전, 원본 위젯 표시 (MIT)
public sealed class SettingsView : StackPanel
{
    public const string OriginalUrl = "https://github.com/SlavomirDurej/claude-usage-widget";

    private readonly MainWindow _window;
    private readonly Dictionary<string, Ellipse> _rings = new();
    private readonly ToggleButton _dark;
    private readonly ToggleButton _topmost;
    private readonly ToggleButton _alerts;
    private readonly Dictionary<int, RadioButton> _refresh = new();
    private readonly StackPanel _account = new();
    private bool _rendering;

    public SettingsView(MainWindow window)
    {
        _window = window;

        // ----- 테마 -----
        Children.Add(Header("테마", top: 2));
        foreach (var series in ThemePalette.SeriesOrder)
        {
            var name = new TextBlock { Text = series, FontSize = 11, Margin = new Thickness(0, 2, 0, 8) };
            name.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            Children.Add(name);
            var grid = new UniformGrid { Columns = 5, Margin = new Thickness(-4, 0, -4, 10) };
            foreach (var theme in ThemePalette.All.Where(t => t.Series == series)) grid.Children.Add(Face(theme));
            Children.Add(grid);
        }
        _dark = Switch(v => _window.SetTheme(ThemeManager.Current.Key, v));
        Children.Add(Row("다크 모드", "캐릭터 그림은 그대로, 바탕만 어둡게", _dark));

        // ----- 위젯 -----
        Children.Add(Header("위젯", top: 18));
        _topmost = Switch(v => _window.SetPinned(v));
        Children.Add(Row("항상 위에 표시", null, _topmost));
        _alerts = Switch(v =>
        {
            UsageSettings.Current.Alerts = v;
            UsageSettings.Save();
        });
        Children.Add(Row("사용량 알림", "75%, 90% 를 넘으면 알림 영역에서 알려 줌", _alerts));

        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var minutes in new[] { 1, 5, 10 })
        {
            var radio = new RadioButton { Content = $"{minutes}분", GroupName = "refresh-" + GetHashCode() };
            radio.SetResourceReference(StyleProperty, "Segment");
            radio.Checked += (_, _) =>
            {
                if (_rendering) return;
                _window.SetRefreshMinutes(minutes);
            };
            _refresh[minutes] = radio;
            segments.Children.Add(radio);
        }
        var segmentBox = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = segments };
        segmentBox.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        Children.Add(Row("새로고침", "이 간격마다 claude.ai 에서 다시 읽음", segmentBox));

        // ----- 계정 -----
        Children.Add(Header("계정", top: 18));
        Children.Add(_account);

        // ----- 맨 아래 -----
        var version = new TextBlock { Text = $"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", FontSize = 11, Margin = new Thickness(0, 22, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        version.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        version.ToolTip = AppInfo.OneLine;
        Children.Add(version);
        var credit = new TextBlock
        {
            Text = "원본 claude-usage-widget · MIT · Slavomir Durej", FontSize = 11, Margin = new Thickness(0, 3, 0, 0),
            Cursor = Cursors.Hand, ToolTip = OriginalUrl, TextTrimming = TextTrimming.CharacterEllipsis,
        };
        credit.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        credit.MouseLeftButtonDown += (_, e) => e.Handled = true;
        credit.MouseLeftButtonUp += (_, _) => Open(OriginalUrl);
        Children.Add(credit);
    }

    public void Render()
    {
        _rendering = true;
        try
        {
            var s = UsageSettings.Current;
            foreach (var (key, ring) in _rings)
                ring.SetResourceReference(Shape.StrokeProperty, key == ThemeManager.Current.Key ? "AccentBrush" : "TransparentBrush");
            _dark.IsChecked = ThemeManager.IsDark;
            _topmost.IsChecked = _window.Topmost;
            _alerts.IsChecked = s.Alerts;
            foreach (var (minutes, radio) in _refresh) radio.IsChecked = minutes == s.RefreshMinutes;
            RenderAccount(s);
        }
        finally
        {
            _rendering = false;
        }
    }

    public bool ThemeSelectedForTest(string key) => _rings.TryGetValue(key, out var r) && r.Stroke == (Brush)FindResource("AccentBrush");

    private void RenderAccount(UsageSettings s)
    {
        _account.Children.Clear();
        var org = s.Organization;
        if (org == null)
        {
            var none = new TextBlock { Text = "연결 안 됨", FontSize = 13, Margin = new Thickness(0, 4, 0, 0) };
            none.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            _account.Children.Add(none);
            return;
        }

        var signOut = new Button { Content = "로그아웃", Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(0, 0, -8, 0) };
        signOut.SetResourceReference(StyleProperty, "TextButton");
        signOut.SetResourceReference(Control.ForegroundProperty, "HoldTextBrush");
        signOut.Click += async (_, _) => await _window.SignOutAsync();
        _account.Children.Add(Row(PlanLine(org), "claude.ai 에 연결됨", signOut));

        if (s.Organizations.Count > 1)
        {
            var label = new TextBlock { Text = "볼 조직", FontSize = 11, Margin = new Thickness(0, 4, 0, 6) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            _account.Children.Add(label);
            foreach (var o in s.Organizations) _account.Children.Add(OrgChoice(o, o.Id == s.OrganizationId));
        }
    }

    private static string PlanLine(UsageSettings.SavedOrganization org)
    {
        var name = string.IsNullOrWhiteSpace(org.Name) ? "Claude" : org.Name;
        return org.Plan != null ? $"{org.Plan} · {name}" : name;
    }

    private UIElement OrgChoice(UsageSettings.SavedOrganization org, bool selected)
    {
        var check = new TextBlock { Text = selected ? "\uE73E" : "", FontSize = 12, Width = 22, VerticalAlignment = VerticalAlignment.Center };
        check.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        check.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
        var text = new TextBlock { Text = PlanLine(org), FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        text.SetResourceReference(TextBlock.ForegroundProperty, selected ? "TextBrush" : "SecondaryBrush");
        var dock = new DockPanel();
        dock.Children.Add(check);
        dock.Children.Add(text);
        var row = new Border { Child = dock, CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 6, 8, 6), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonDown += (_, e) => e.Handled = true;
        row.MouseLeftButtonUp += (_, _) => { if (!selected) _window.PickOrganization(org.Id); };
        return row;
    }

    // 얼굴 하나 (44 원 + 이름). 고른 것은 강조색 고리
    private FrameworkElement Face(CharacterTheme theme)
    {
        var photo = new Ellipse { Width = 44, Height = 44, Fill = new ImageBrush(ThemePalette.Image(theme, "profile-144.png")) { Stretch = Stretch.UniformToFill } };
        RenderOptions.SetBitmapScalingMode(photo, BitmapScalingMode.HighQuality);
        var ring = new Ellipse { Width = 52, Height = 52, StrokeThickness = 2 };
        ring.SetResourceReference(Shape.StrokeProperty, "TransparentBrush");
        _rings[theme.Key] = ring;
        var faceGrid = new Grid { Width = 52, Height = 52, HorizontalAlignment = HorizontalAlignment.Center };
        faceGrid.Children.Add(photo);
        faceGrid.Children.Add(ring);
        var name = new TextBlock { Text = theme.Name, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        var cell = new StackPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = theme.FullName, Margin = new Thickness(0, 0, 0, 4) };
        cell.Children.Add(faceGrid);
        cell.Children.Add(name);
        cell.MouseEnter += (_, _) => { if (theme != ThemeManager.Current) ring.SetResourceReference(Shape.StrokeProperty, "LineBrush"); };
        cell.MouseLeave += (_, _) => ring.SetResourceReference(Shape.StrokeProperty, theme == ThemeManager.Current ? "AccentBrush" : "TransparentBrush");
        cell.MouseLeftButtonDown += (_, e) => e.Handled = true;
        cell.MouseLeftButtonUp += (_, _) => _window.SetTheme(theme.Key, ThemeManager.IsDark);
        return cell;
    }

    private static TextBlock Header(string text, double top)
    {
        var header = new TextBlock { Text = text, Margin = new Thickness(0, top, 0, 10) };
        header.SetResourceReference(StyleProperty, "SectionHeader");
        return header;
    }

    // [제목 / 설명] ............ [오른쪽 컨트롤]
    private static Grid Row(string title, string? detail, FrameworkElement control)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var t = new TextBlock { Text = title, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        text.Children.Add(t);
        if (detail != null)
        {
            var d = new TextBlock { Text = detail, FontSize = 11, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            text.Children.Add(d);
        }
        grid.Children.Add(text);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        grid.Children.Add(control);
        return grid;
    }

    private ToggleButton Switch(Action<bool> changed)
    {
        var toggle = new ToggleButton();
        toggle.SetResourceReference(StyleProperty, "Switch");
        toggle.Checked += (_, _) => { if (!_rendering) changed(true); };
        toggle.Unchecked += (_, _) => { if (!_rendering) changed(false); };
        return toggle;
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }
}
