using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 설정: 왼쪽 훈련(제한 시간)·대국(길이, 훈수 보는 때)·보기(다크, 말투), 오른쪽 캐릭터 10명
//  원래(v3.10): 제목 15, 설명 12, 묶음 이름 12 에 흐린 색
public sealed class SettingsView : Grid
{
    private readonly MainWindow _window;
    private readonly Dictionary<string, Ellipse> _rings = new();
    private readonly Dictionary<int, RadioButton> _seconds = new();
    private readonly Dictionary<bool, RadioButton> _south = new(), _after = new(), _strong = new();
    private readonly ToggleButton _dark, _voice;
    private readonly TextBlock _timeNote = Note(), _lengthNote = Note(), _coachNote = Note(), _darkNote = Note(), _voiceNote = Note(), _dataNote = Note();
    private readonly TextBlock _screenNote = Note(), _strongNote = Note();
    private readonly Control _screenLine;
    private bool _rendering;

    public Grid Bar { get; }                    // 창 제목 줄에 놓는 것 (MainWindow)

    private static TextBlock Note() => Ui.Text("", Ui.Foot, "SecondaryBrush", margin: new Thickness(0, 2, 0, 0)).Wrap();

    public SettingsView(MainWindow window)
    {
        _window = window;
        Margin = new Thickness(44, 0, 64, 40);
        Bar = Ui.Bar("뒤로 (Esc)", _window.CloseSettings, new Panel());

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("440,*"), RowDefinitions = new RowDefinitions("Auto,*"), Margin = new Thickness(20, 18, 0, 0) };
        body.Children.Add(Ui.Text("설정", Ui.Large, "TextBrush", FontWeight.Bold, new Thickness(-1, 0, 0, 24)));
        var left = new StackPanel();

        left.Children.Add(Header("훈련"));
        left.Children.Add(Line("한 문제 제한 시간", _timeNote, Pick("seconds", _seconds, Settings.SecondChoices, v => v == 0 ? "없음" : $"{v}초", v => Settings.Current.Seconds = v)));

        left.Children.Add(Header("대국", top: 20));
        left.Children.Add(Line("길이", _lengthNote, Pick("length", _south, new[] { false, true }, v => v ? "반장전" : "동풍전", v => Settings.Current.South = v)));
        left.Children.Add(Line("상대", _strongNote, Pick("strong", _strong, new[] { false, true }, v => v ? "고수" : "보통", v => Settings.Current.Strong = v)));
        left.Children.Add(Line("훈수", _coachNote, Pick("coachWhen", _after, new[] { false, true }, v => v ? "고른 뒤 보기" : "바로 보기", v => Settings.Current.CoachAfter = v)));

        // 작혼 같이 보기에서 고쳐 준 것이 있을 때만 보임
        var forget = new Button { Content = "지우기", FontSize = Ui.Sub }.Themed("TextButton");
        forget.Click += (_, _) => { Watch.Forget(); Render(); };
        left.Children.Add(_screenLine = Line("작혼 화면에서 배운 것", _screenNote, forget));

        _dataNote.Margin = new Thickness(0, 26, 0, 0);
        left.Children.Add(_dataNote);
        var version = Ui.Text($"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", Ui.Foot, "SecondaryBrush", margin: new Thickness(0, 4, 0, 0));
        ToolTip.SetTip(version, AppInfo.OneLine);
        left.Children.Add(version);
        body.Children.Add(left.At(1));

        // ----- 캐릭터 -----
        var right = new StackPanel { Margin = new Thickness(76, 0, 0, 0) };
        foreach (var series in ThemePalette.SeriesOrder)
        {
            right.Children.Add(Header(series, top: right.Children.Count == 0 ? 0 : 22));
            var grid = new UniformGrid { Columns = 5, Margin = new Thickness(-14, 0, 0, 0) };
            foreach (var theme in ThemePalette.All.Where(t => t.Series == series)) grid.Children.Add(Face(theme));
            right.Children.Add(grid);
        }
        // 원래(v3.11): 왼쪽 맨 아래. 대국 상대 줄이 생기면서 왼쪽이 창 밖으로 넘쳐서, 자리가 남고 뜻도 통하는 캐릭터 밑으로
        right.Children.Add(Header("보기", top: 22));
        _dark = Switch(v => _window.SetTheme(ThemeManager.Current.Key, v));
        right.Children.Add(Line("다크 모드", _darkNote, _dark));
        _voice = Switch(v => _window.SetVoice(v));
        right.Children.Add(Line("캐릭터 말투", _voiceNote, _voice));
        body.Children.Add(right.At(1, 1));
        Children.Add(body);
    }

    public void Render()
    {
        _rendering = true;
        var s = Settings.Current;
        foreach (var (key, ring) in _rings) ring.Res(Shape.StrokeProperty, key == ThemeManager.Current.Key ? "AccentBrush" : "TransparentBrush");
        foreach (var (value, radio) in _seconds) radio.IsChecked = value == s.Seconds;
        foreach (var (value, radio) in _south) radio.IsChecked = value == s.South;
        foreach (var (value, radio) in _after) radio.IsChecked = value == s.CoachAfter;
        foreach (var (value, radio) in _strong) radio.IsChecked = value == s.Strong;
        _strongNote.Text = "고수는 훈수와 같은 AI. 다음 대국부터";
        _dark.IsChecked = ThemeManager.IsDark;
        _voice.IsChecked = s.Voice;
        _timeNote.Text = KshVoice.Say("mahjong.set.time");
        _lengthNote.Text = KshVoice.Say("mahjong.set.length");
        _coachNote.Text = KshVoice.Say("mahjong.set.coach");
        int tiles = Watch.Remembered();
        _screenLine.IsVisible = tiles > 0;
        _dataNote.Margin = new Thickness(0, tiles > 0 ? 6 : 26, 0, 0);
        _screenNote.Text = $"고쳐 준 패 {tiles}개";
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
        var name = Ui.Text(theme.Name, Ui.Sub, "SecondaryBrush", margin: new Thickness(0, 5, 0, 0));
        name.HorizontalAlignment = HorizontalAlignment.Center;
        var cell = new StackPanel { Children = { new Panel { Width = 74, Height = 74, Children = { photo, ring } }, name }, Margin = new Thickness(0, 0, 0, 6) };
        ToolTip.SetTip(cell, theme.FullName);
        cell.PointerEntered += (_, _) => { if (theme != ThemeManager.Current) ring.Res(Shape.StrokeProperty, "LineBrush"); };
        cell.PointerExited += (_, _) => ring.Res(Shape.StrokeProperty, theme == ThemeManager.Current ? "AccentBrush" : "TransparentBrush");
        return cell.Clickable(() => _window.SetTheme(theme.Key, ThemeManager.IsDark), hoverBrush: null);
    }

    private static TextBlock Header(string text, double top = 0) => Ui.Text(text, Ui.Sub, "SecondaryBrush", FontWeight.SemiBold, new Thickness(0, top, 0, 12));

    private static Control Line(string title, TextBlock note, Control control)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 16, 0), Children = { Ui.Text(title, Ui.Body), note } };
        control.VerticalAlignment = VerticalAlignment.Center;
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 18) };
        grid.Children.Add(text);
        grid.Children.Add(control.At(0, 1));
        return grid;
    }

    // 여러 개 중 하나 (고르면 바로 저장)
    private Control Pick<T>(string group, Dictionary<T, RadioButton> radios, IEnumerable<T> choices, Func<T, string> name, Action<T> set) where T : notnull =>
        Ui.Segments(group, radios, choices.Select(c => (c, name(c), (string?)null)), v =>
        {
            if (_rendering) return;
            set(v);
            Settings.Save();
        });

    private ToggleButton Switch(Action<bool> changed)
    {
        var toggle = new ToggleButton().Themed("Switch");
        toggle.IsCheckedChanged += (_, _) => { if (!_rendering) changed(toggle.IsChecked == true); };
        return toggle;
    }

    public void PickSecondsForTest(int seconds) => _seconds[seconds].IsChecked = true;
    public void ToggleDarkForTest() => _dark.IsChecked = !_dark.IsChecked;
}
