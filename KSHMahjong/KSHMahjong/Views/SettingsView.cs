using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 설정: 왼쪽 훈련(제한 시간)·대국(길이, 훈수 보는 때)·보기(다크, 말투), 오른쪽 캐릭터 10명
public sealed class SettingsView : Grid
{
    private readonly MainWindow _window;
    private readonly Dictionary<string, Ellipse> _rings = new();
    private readonly Dictionary<int, RadioButton> _seconds = new();
    private readonly Dictionary<bool, RadioButton> _south = new(), _after = new();
    private readonly ToggleButton _dark, _voice;
    private readonly TextBlock _timeNote = Note(), _lengthNote = Note(), _coachNote = Note(), _darkNote = Note(), _voiceNote = Note(), _dataNote = Note();
    private readonly TextBlock _screenNote = Note();
    private readonly Control _screenLine;
    private bool _rendering;

    private static TextBlock Note() => Ui.Text("", 12, "MutedBrush", margin: new Thickness(0, 3, 0, 0)).Wrap();

    public SettingsView(MainWindow window)
    {
        _window = window;
        Margin = new Thickness(44, 0, 64, 40);
        RowDefinitions = new RowDefinitions("52,*");

        var back = new Button { Content = "\uE72B", Margin = new Thickness(-8, 0, 0, 0), FontSize = 14, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }.Themed("IconButton");
        ToolTip.SetTip(back, "뒤로 (Esc)");
        back.Click += (_, _) => _window.CloseSettings();
        Children.Add(back);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("400,*"), RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(20, 6, 0, 0) };
        body.Children.Add(Ui.Text("설정", 34, "TextBrush", FontWeight.Bold, new Thickness(-1, 0, 0, 30)));
        var left = new StackPanel();

        left.Children.Add(Header("훈련"));
        left.Children.Add(Line("한 문제 제한 시간", _timeNote, Segments("seconds", _seconds, Settings.SecondChoices, v => v == 0 ? "없음" : $"{v}초", v => Settings.Current.Seconds = v)));

        left.Children.Add(Header("대국", top: 20));
        left.Children.Add(Line("길이", _lengthNote, Segments("length", _south, new[] { false, true }, v => v ? "반장전" : "동풍전", v => Settings.Current.South = v)));
        left.Children.Add(Line("훈수", _coachNote, Segments("coachWhen", _after, new[] { false, true }, v => v ? "고른 뒤 보기" : "바로 보기", v => Settings.Current.CoachAfter = v)));

        // 작혼 같이 보기에서 고쳐 준 것이 있을 때만 보임
        var forget = new Button { Content = "지우기", FontSize = 13 }.Themed("TextButton");
        forget.Click += (_, _) => { Watch.Forget(); Render(); };
        left.Children.Add(_screenLine = Line("작혼 화면에서 배운 것", _screenNote, forget));

        left.Children.Add(Header("보기", top: 20));
        _dark = Switch(v => _window.SetTheme(ThemeManager.Current.Key, v));
        left.Children.Add(Line("다크 모드", _darkNote, _dark));
        _voice = Switch(v => _window.SetVoice(v));
        left.Children.Add(Line("캐릭터 말투", _voiceNote, _voice));

        _dataNote.Margin = new Thickness(0, 26, 0, 0);
        left.Children.Add(_dataNote);
        var version = Ui.Text($"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", 11, "WaitingBrush", margin: new Thickness(0, 6, 0, 0));
        ToolTip.SetTip(version, AppInfo.OneLine);
        left.Children.Add(version);
        body.Children.Add(left.At(1));

        // ----- 캐릭터 -----
        var right = new StackPanel { Margin = new Thickness(84, 0, 0, 0) };
        foreach (var series in ThemePalette.SeriesOrder)
        {
            right.Children.Add(Header(series, top: right.Children.Count == 0 ? 0 : 22));
            var grid = new UniformGrid { Columns = 5, Margin = new Thickness(-14, 0, 0, 0) };
            foreach (var theme in ThemePalette.All.Where(t => t.Series == series)) grid.Children.Add(Face(theme));
            right.Children.Add(grid);
        }
        body.Children.Add(right.At(1, 1));
        Children.Add(body.At(1));
    }

    public void Render()
    {
        _rendering = true;
        var s = Settings.Current;
        foreach (var (key, ring) in _rings) ring.Res(Shape.StrokeProperty, key == ThemeManager.Current.Key ? "AccentBrush" : "TransparentBrush");
        foreach (var (value, radio) in _seconds) radio.IsChecked = value == s.Seconds;
        foreach (var (value, radio) in _south) radio.IsChecked = value == s.South;
        foreach (var (value, radio) in _after) radio.IsChecked = value == s.CoachAfter;
        _dark.IsChecked = ThemeManager.IsDark;
        _voice.IsChecked = s.Voice;
        _timeNote.Text = KshVoice.Say("mahjong.set.time");
        _lengthNote.Text = KshVoice.Say("mahjong.set.length");
        _coachNote.Text = KshVoice.Say("mahjong.set.coach");
        var (tiles, names) = Watch.Remembered();
        _screenLine.IsVisible = tiles + names > 0;
        _dataNote.Margin = new Thickness(0, tiles + names > 0 ? 6 : 26, 0, 0);
        _screenNote.Text = string.Join(", ", new[] { tiles > 0 ? $"고쳐 준 패 {tiles}개" : "", names > 0 ? $"확인한 상대 이름 {names}개" : "" }.Where(t => t != ""));
        _darkNote.Text = KshVoice.Say("mahjong.set.dark");
        _voiceNote.Text = s.Voice ? $"“{KshVoice.Sample(ThemeManager.Current.Key)}”" : "정답, 결과, 안내 글을 캐릭터 말투로";
        _dataNote.Text = Platform.MacWords(KshVoice.Say("mahjong.set.data"));
        _rendering = false;
    }

    private Control Face(CharacterTheme theme)
    {
        var photo = new Ellipse { Width = 64, Height = 64, Fill = new ImageBrush(ThemePalette.Image(theme, "profile-144.png")) { Stretch = Stretch.UniformToFill } };
        var ring = new Ellipse { Width = 74, Height = 74, StrokeThickness = 2.5 };
        ring.Res(Shape.StrokeProperty, "TransparentBrush");
        _rings[theme.Key] = ring;
        var name = Ui.Text(theme.Name, 12, "SecondaryBrush", margin: new Thickness(0, 5, 0, 0));
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var cell = new StackPanel { Children = { new Panel { Width = 74, Height = 74, Children = { photo, ring } }, name }, Margin = new Thickness(0, 0, 0, 6) };
        ToolTip.SetTip(cell, theme.FullName);
        cell.PointerEntered += (_, _) => { if (theme != ThemeManager.Current) ring.Res(Shape.StrokeProperty, "LineBrush"); };
        cell.PointerExited += (_, _) => ring.Res(Shape.StrokeProperty, theme == ThemeManager.Current ? "AccentBrush" : "TransparentBrush");
        return cell.Clickable(() => _window.SetTheme(theme.Key, ThemeManager.IsDark), hoverBrush: null);
    }

    private static TextBlock Header(string text, double top = 0) => Ui.Text(text, 12, "MutedBrush", FontWeight.SemiBold, new Thickness(0, top, 0, 14));

    private static Control Line(string title, TextBlock note, Control control)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Children = { Ui.Text(title, 15), note } };
        control.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 18) };
        grid.Children.Add(text);
        grid.Children.Add(control.At(0, 1));
        return grid;
    }

    // 여러 개 중 하나 (고르면 바로 저장)
    private Control Segments<T>(string group, Dictionary<T, RadioButton> radios, IEnumerable<T> choices, Func<T, string> name, Action<T> set) where T : notnull
    {
        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var choice in choices)
        {
            var radio = new RadioButton { Content = name(choice), GroupName = group }.Themed("Segment");
            radio.IsCheckedChanged += (_, _) =>
            {
                if (_rendering || radio.IsChecked != true) return;
                set(choice);
                Settings.Save();
            };
            radios[choice] = radio;
            segments.Children.Add(radio);
        }
        var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = segments };
        box.Res(Border.BackgroundProperty, "HoverBrush");
        return box;
    }

    private ToggleButton Switch(Action<bool> changed)
    {
        var toggle = new ToggleButton().Themed("Switch");
        toggle.IsCheckedChanged += (_, _) => { if (!_rendering) changed(toggle.IsChecked == true); };
        return toggle;
    }

    public void PickSecondsForTest(int seconds) => _seconds[seconds].IsChecked = true;
    public void ToggleDarkForTest() => _dark.IsChecked = !_dark.IsChecked;
}
