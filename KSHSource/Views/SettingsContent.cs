using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 설정 시트 안쪽: [일반] [테마] 탭 (v0.3, 사용자 "설정에서 바로 테마 변경이 아니라 테마 탭을 눌러서")
//  - 일반: 원격(자동 페치, 풀 방식, 풀/푸시 미리보기) + 연결(SSH, git 위치) + 버전
//  - 테마: 캐릭터 10명 (노트 앱 설정과 같은 카드, v3.0 작품별 두 줄) + 다크 모드
// 탭 줄은 시트의 Pinned 자리 (본문을 스크롤해도 늘 보임). 탭을 바꾸면 맨 위부터, 시트 높이는 그대로 (짧은 쪽은 아래가 빔)
public sealed class SettingsContent : StackPanel
{
    private readonly List<(CharacterTheme Theme, Border Card, Ellipse Ring, Border Check)> _cards = new();
    private readonly ToggleButton _dark, _voice;
    private readonly TextBlock _voiceDetail = new();
    // v3.3.1 말투: 설명 줄 (말투 스위치·캐릭터가 바뀌면 Sync 에서 다시 씀)
    private readonly List<(TextBlock Text, Func<string> Make)> _said = new();
    private readonly StackPanel _general = new(), _theme = new();
    private readonly Grid _pages = new();
    private readonly RadioButton _generalTab, _themeTab;

    // 시트 제목 아래 고정 줄에 넣을 [일반][테마]
    public Border TabBar { get; }

    public SettingsContent(string? tab = null)
    {
        // ---------- 탭 ----------
        _generalTab = TabButton("일반", () => ShowTab("general"));
        _themeTab = TabButton("테마", () => ShowTab("theme"));
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        tabs.Children.Add(_generalTab);
        tabs.Children.Add(_themeTab);
        TabBar = new Border
        {
            CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = tabs, HorizontalAlignment = HorizontalAlignment.Center,
        };
        TabBar.SetResourceReference(Border.BackgroundProperty, "HoverBrush");

        _pages.Children.Add(_general);
        _pages.Children.Add(_theme);
        Children.Add(_pages);

        // ---------- 일반 ----------
        _general.Children.Add(Header("Remote"));
        var autoFetch = Segments(new[] { ("끔", 0), ("5분", 5), ("10분", 10), ("30분", 30) }, AppSettings.Current.AutoFetchMinutes, minutes =>
        {
            AppSettings.Current.AutoFetchMinutes = minutes;
            AppSettings.Save();
            MainWindow.Current.AutoFetchSettingChanged();
        });
        // 원래 설명: "열어 둔 저장소를 뒤에서 Fetch해서 Remote에 새 Commit이 오면 알려줌. 내 Branch와 파일은 그대로, 로그인 창은 안 띄움"
        _general.Children.Add(Row("자동 Fetch", "", autoFetch, null, Said(() => KshVoice.Say("source.set.autoFetch"))));

        var rebase = Switch(AppSettings.Current.PullRebase);
        void SetRebase(bool on)
        {
            AppSettings.Current.PullRebase = on;
            rebase.IsChecked = on;
            AppSettings.Save();
        }
        rebase.Click += (_, _) => SetRebase(rebase.IsChecked == true);
        // 원래 설명: "끄면 Merge. 켜면 내 Commit을 받아온 Commit 위로 다시 올림 (기록이 한 줄로)"
        _general.Children.Add(Spaced(Row("Pull 할 때 Rebase", "", rebase, () => SetRebase(!AppSettings.Current.PullRebase), Said(() => KshVoice.Say("source.set.rebase")))));

        var pullPreview = Switch(AppSettings.Current.PullPreview);
        void SetPullPreview(bool on)
        {
            AppSettings.Current.PullPreview = on;
            pullPreview.IsChecked = on;
            AppSettings.Save();
        }
        pullPreview.Click += (_, _) => SetPullPreview(pullPreview.IsChecked == true);
        // 원래 설명: "Pull을 누르면 먼저 받아 보고 들어올 Commit과 바뀌는 파일 수를 보여줌. 끄면 바로 받아서 합침"
        _general.Children.Add(Spaced(Row("Pull 전에 받을 Commit 보기", "", pullPreview, () => SetPullPreview(!AppSettings.Current.PullPreview), Said(() => KshVoice.Say("source.set.pullPreview")))));

        var preview = Switch(AppSettings.Current.PushPreview);
        void SetPreview(bool on)
        {
            AppSettings.Current.PushPreview = on;
            preview.IsChecked = on;
            AppSettings.Save();
        }
        preview.Click += (_, _) => SetPreview(preview.IsChecked == true);
        // 원래 설명: "IntelliJ 처럼 Push를 누르면 목록을 먼저 보여줌. Ctrl+Shift+K 는 이 설정과 상관없이 항상 보여줌"
        _general.Children.Add(Spaced(Row("Push 전에 올라갈 Commit 보기", "", preview, () => SetPreview(!AppSettings.Current.PushPreview), Said(() => KshVoice.Say("source.set.pushPreview")))));

        _general.Children.Add(Header("연결", 22));
        // SSH: 자동 / OpenSSH / PuTTY
        var plink = App.Git?.PlinkPath;
        var current = App.Git?.Ssh ?? Core.SshClient.Auto;
        var ssh = Segments(new[] { ("자동", Core.SshClient.Auto), ("OpenSSH", Core.SshClient.OpenSsh), ("PuTTY", Core.SshClient.Putty) }, current,
            App.ApplySsh, value => value != Core.SshClient.Putty || plink != null);
        // 원래: "자동: 보통은 OpenSSH(~/.ssh 키). 키가 거절되면 SourceTree 처럼 PuTTY(Pageant 키)로 다시 해봄. "
        //       + (plink 있으면 $"plink: {plink}" : "plink 를 못 찾음 (SourceTree 나 PuTTY 를 깔면 생김)")  - 경로 줄은 그대로
        string SshText() => KshVoice.Say("source.set.ssh") + " "
                      + (plink != null ? $"plink: {plink}" : KshVoice.Say("source.set.noPlink"));
        // Mac 판: SSH 는 OpenSSH 하나라 고를 것이 없어서 줄을 숨김 (PuTTY 는 Windows 것)
        if (!Platform.IsMac) _general.Children.Add(Row("SSH 연결", "", ssh, null, Said(SshText)));

        // 원래: Row("git 위치", App.Git?.GitPath ?? "찾지 못함 · Git for Windows 를 설치해야 함", null, null) - 글자만 있고 바꿀 수 없었음
        _general.Children.Add(Spaced(GitRow()));

        _general.Children.Add(Muted($"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", new Thickness(2, 18, 0, 0)));

        // ---------- 테마 ----------
        _theme.Children.Add(Header("캐릭터"));
        // v3.0: 작품별로 한 줄씩 (쓰르라미 울 적에 5 / 걸즈 밴드 크라이 5). 원래: 카드 5개 한 줄
        foreach (var series in ThemePalette.SeriesOrder)
        {
            _theme.Children.Add(Muted(series, new Thickness(2, series == ThemePalette.SeriesOrder[0] ? 0 : 12, 0, 4)));
            var grid = new UniformGrid { Columns = 5, Margin = new Thickness(-4, 0, -4, 0) };
            foreach (var theme in ThemeManager.All.Where(t => t.Series == series)) grid.Children.Add(BuildCard(theme));
            _theme.Children.Add(grid);
        }
        // 원래: "색, 그림, 창 아이콘이 같이 바뀜. 기본은 하뉴 (노트 앱 Hinamizawa Note 는 미온)"
        // v3.3.1 말투. 원래: "색, 그림, 창 아이콘이 같이 바뀜. 기본은 하뉴 (KSH Note 는 미온). KSH Client 에서도 바꿀 수 있음"
        _theme.Children.Add(Said(() => KshVoice.Say("source.set.theme"), Muted("", new Thickness(0, 8, 0, 0))));

        _theme.Children.Add(Header("화면", 22));
        _dark = Switch(false);
        _dark.Click += (_, _) => SetDark(_dark.IsChecked == true);
        // 원래 설명: "캐릭터 그림은 그대로, 색만 어두운 노트 앱 원래 모습으로" (말투 대사는 Note·Client 다크 설명과 같은 Dark())
        _theme.Children.Add(Row("다크 모드", "", _dark, () => SetDark(!ThemeManager.IsDark), Said(() => KshVoice.Say("source.set.dark"))));
        // v3.2 캐릭터 말투: 켜져 있으면 아래 줄이 지금 캐릭터의 한 마디, 꺼져 있으면 설명
        _voice = Switch(KshVoice.Enabled);
        _voice.Click += (_, _) => SetVoice(_voice.IsChecked == true);
        _theme.Children.Add(Spaced(Row("캐릭터 말투", "", _voice, () => SetVoice(!KshVoice.Enabled), _voiceDetail)));

        ShowTab(tab ?? "general");
        ThemeManager.Changed += Sync;
        KshVoice.Changed += Sync;
        Unloaded += (_, _) => { ThemeManager.Changed -= Sync; KshVoice.Changed -= Sync; };
        Sync();
    }

    // git 위치 + 버전 (v0.7.1). 없거나 오래됐으면 [받기], 언제나 [고르기]. 찾거나 고르면 바로 글자가 바뀜
    private Border GitRow()
    {
        static string Describe() => App.Git == null
            ? KshVoice.Say("source.set.gitMissing")   // 원래: "찾지 못함 · Git for Windows 를 설치하면 알아서 찾음"
            : App.Git.GitPath
              + (App.GitVersion != null ? $" · {App.GitVersion}" : "")
              + App.GitState switch { GitHealth.Old => $" · {Core.GitLocator.MinimumVersion} 이상 필요", GitHealth.Broken => " · 실행 안 됨", _ => "" };

        var textButton = KshUi.Theme("TextButton");   // 원래(WPF): (Style)FindResource("TextButton")
        var get = new Button { Content = "받기", Theme = textButton };
        get.Click += (_, _) => Ui.OpenUrl(App.GitDownloadUrl);
        var pick = new Button { Content = "고르기", Theme = textButton, Margin = new Thickness(2, 0, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(get);
        buttons.Children.Add(pick);

        var row = Row("git 위치", Describe(), buttons, null);
        var description = (TextBlock)((StackPanel)((Grid)row.Child).Children[0]).Children[1];
        void Update()
        {
            description.Text = Describe();
            get.Visibility = App.Git == null || App.GitState is GitHealth.Old or GitHealth.Broken ? Visibility.Visible : Visibility.Collapsed;
        }
        pick.Click += async (_, _) => { if (await App.PickGitExe(TopLevel.GetTopLevel(this))) Update(); };
        App.GitChanged += Update;
        App.GitChecked += Update;
        KshVoice.Changed += Update;   // v3.3.1: git 을 못 찾았을 때 글도 말투라서 같이 바꿈
        Unloaded += (_, _) => { App.GitChanged -= Update; App.GitChecked -= Update; KshVoice.Changed -= Update; };
        Update();
        return row;
    }

    public string CurrentTab => _theme.Visibility == Visibility.Visible ? "theme" : "general";

    public void ShowTab(string tab)
    {
        bool theme = tab == "theme";
        var scroll = FindParent<ScrollViewer>(this);
        // 지금 보이는 높이를 최소 높이로 잡아 둠: 짧은 탭으로 바꿔도 시트가 줄어들며 탭 줄이 움직이지 않게.
        // 화면에 보이는 만큼만 잡아서 빈 곳까지 스크롤되지는 않음
        if (_pages.IsLoaded)
        {
            double visible = scroll != null ? Math.Min(_pages.ActualHeight, scroll.ViewportHeight) : _pages.ActualHeight;
            _pages.MinHeight = Math.Max(_pages.MinHeight, visible);
        }
        _general.Visibility = theme ? Visibility.Collapsed : Visibility.Visible;
        _theme.Visibility = theme ? Visibility.Visible : Visibility.Collapsed;
        _generalTab.IsChecked = !theme;
        _themeTab.IsChecked = theme;
        scroll?.ScrollToTop();
    }

    private static RadioButton TabButton(string text, Action show)
    {
        var rb = new RadioButton { Content = new TextBlock { Text = text, HorizontalAlignment = HorizontalAlignment.Center }, GroupName = "settings-tab", MinWidth = 84 };
        rb.Theme = KshUi.Theme("Segment");
        rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) show(); };
        return rb;
    }

    // 고르기 칸 (자동 페치 간격, SSH 방식). 고르는 즉시 바뀜
    private static Border Segments<T>(IEnumerable<(string Label, T Value)> items, T current, Action<T> pick, Func<T, bool>? enabled = null)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "seg-" + Guid.NewGuid().ToString("N");
        foreach (var (label, value) in items)
        {
            var rb = new RadioButton
            {
                Content = new TextBlock { Text = label }, GroupName = group,
                IsChecked = EqualityComparer<T>.Default.Equals(value, current), IsEnabled = enabled?.Invoke(value) ?? true,
            };
            rb.Theme = KshUi.Theme("Segment");
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) pick(value); };
            panel.Children.Add(rb);
        }
        var frame = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = panel, VerticalAlignment = VerticalAlignment.Center };
        frame.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        return frame;
    }

    private static ToggleButton Switch(bool on)
    {
        var t = new ToggleButton { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, IsChecked = on };
        t.Theme = KshUi.Theme("Switch");
        return t;
    }

    private static Border Spaced(Border row)
    {
        row.Margin = new Thickness(0, 8, 0, 0);
        return row;
    }

    private static TextBlock Header(string text, double top = 0)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(2, top, 0, 10) };
        t.Theme = KshUi.Theme("SectionHeader");
        return t;
    }

    private static TextBlock Muted(string text, Thickness margin)
    {
        var t = new TextBlock { Text = text, FontSize = 11, Margin = margin, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        return t;
    }

    // detail: 아래 줄 글자를 나중에 바꿔야 하는 줄이면 그 TextBlock 을 넘김 (v3.2 캐릭터 말투)
    private static Border Row(string title, string description, FrameworkElement? right, Action? click, TextBlock? detail = null)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var t = new TextBlock { Text = title, FontSize = 13 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var d = detail ?? new TextBlock();   // 원래: new TextBlock { Text = description, FontSize = 11, ... }
        if (detail == null) d.Text = description;
        d.FontSize = 11;
        d.Margin = new Thickness(0, 3, 0, 0);
        d.TextWrapping = TextWrapping.Wrap;
        d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        text.Children.Add(t);
        text.Children.Add(d);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        if (right != null)
        {
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
        }
        var row = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 12, 12, 12), Child = grid };
        row.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        if (click != null)
        {
            row.Cursor = Cursors.Hand;
            row.PointerReleased += (_, e) =>
            {
                if (e.Source is DependencyObject d0 && FindParent<ToggleButton>(d0) != null) return;
                click();
            };
        }
        return row;
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    private Border BuildCard(CharacterTheme theme)
    {
        var ring = new Ellipse { Width = 68, Height = 68, StrokeThickness = 2, Stroke = Brushes.Transparent };
        var face = new Image
        {
            Source = ThemeManager.Image(theme, "profile-144.png"), Width = 56, Height = 56,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapInterpolationMode(face, BitmapInterpolationMode.HighQuality);
        var mark = new TextBlock { Text = "", FontSize = 9, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        mark.SetResourceReference(TextBlock.ForegroundProperty, "OnAccentBrush");
        var check = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Child = mark, Visibility = Visibility.Collapsed,
        };
        check.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        check.SetResourceReference(Border.BorderBrushProperty, "SurfaceBrush");

        var photo = new Grid { Width = 68, Height = 68, HorizontalAlignment = HorizontalAlignment.Center };
        photo.Children.Add(ring);
        photo.Children.Add(face);
        photo.Children.Add(check);

        var name = new TextBlock { Text = theme.Name, FontSize = 13, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var full = new TextBlock { Text = theme.FullName, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        full.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        // v3.0: 이름과 같으면(하뉴, 루파) 두 번 쓰지 않음. 자리는 남겨서 칸 높이를 맞춤 (원래: 항상 보임)
        if (theme.FullName == theme.Name) full.Visibility = Visibility.Hidden;

        var stack = new StackPanel();
        stack.Children.Add(photo);
        stack.Children.Add(name);
        stack.Children.Add(full);

        var card = new Border
        {
            Child = stack, CornerRadius = new CornerRadius(12), Padding = new Thickness(2, 12, 2, 10), Margin = new Thickness(4, 0, 4, 0),
            Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = $"{theme.FullName} 테마",
        };
        ToolTipService.SetInitialShowDelay(card, 600);
        card.PointerEntered += (_, _) => Paint(theme);
        card.PointerExited += (_, _) => Paint(theme);
        card.PointerReleased += (_, _) => Choose(theme.Key);
        _cards.Add((theme, card, ring, check));
        return card;
    }

    private void Paint(CharacterTheme theme)
    {
        var (_, card, ring, check) = _cards.First(c => c.Theme == theme);
        bool selected = theme == ThemeManager.Current;
        if (selected) card.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        else if (card.IsMouseOver) card.SetResourceReference(Border.BackgroundProperty, "HoverBrush");
        else card.Background = Brushes.Transparent;
        if (selected) ring.SetResourceReference(Shape.StrokeProperty, "AccentBrush");
        else ring.Stroke = Brushes.Transparent;
        check.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Sync()
    {
        foreach (var c in _cards) Paint(c.Theme);
        _dark.IsChecked = ThemeManager.IsDark;
        _voice.IsChecked = KshVoice.Enabled;
        _voiceDetail.Text = KshVoice.Enabled ? $"“{KshVoice.Sample(ThemeManager.Current.Key)}”" : "알림, 빈 화면 글을 캐릭터 말투로. Commit · Push 같은 단추와 이름은 그대로";
        foreach (var (text, make) in _said) text.Text = make();
    }

    // v3.3.1 말투: 설명 줄을 만들어 두고 Sync 때마다 다시 씀
    private TextBlock Said(Func<string> make, TextBlock? text = null)
    {
        text ??= new TextBlock();
        text.Text = make();
        _said.Add((text, make));
        return text;
    }

    public void SetVoice(bool on)
    {
        KshVoice.Use(ThemeManager.Current.Key, on);
        AppSettings.Current.Voice = on;
        AppSettings.Save();
        Sync();
    }

    public string VoiceDetailForTest => _voiceDetail.Text;

    public void Choose(string key)
    {
        if (ThemeManager.Current.Key != key) ThemeManager.Apply(key, ThemeManager.IsDark);
        Save();
    }

    public void SetDark(bool dark)
    {
        if (ThemeManager.IsDark != dark) ThemeManager.Apply(ThemeManager.Current.Key, dark);
        _dark.IsChecked = dark;
        Save();
    }

    private static void Save()
    {
        AppSettings.Current.Theme = ThemeManager.Current.Key;
        AppSettings.Current.DarkMode = ThemeManager.IsDark;
        AppSettings.Save();
    }
}
