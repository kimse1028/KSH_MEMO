using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KshMahjong.Services;
using KshMahjong.Views;

namespace KshMahjong;

// 창 하나 + 화면 여섯 (처음, 훈련, 결과, 설정, 대국, 작혼 같이 보기). 화면 바꾸기와 단축키만 여기서 함
public partial class MainWindow : Window
{
    public enum Screen { Home, Play, Result, Settings, Match, Watch }

    private readonly HomeView _home;
    private readonly PlayView _play;
    private readonly ResultView _result;
    private readonly SettingsView _settings;
    private readonly MatchView _match;
    private readonly WatchView _watch;
    private readonly Dictionary<Screen, Control> _bars;     // 화면마다 제목 줄에 놓는 것
    private Screen _before = Screen.Home;       // 설정에서 돌아갈 화면
    private Session? _finished;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private bool _opened;

    public Screen Showing { get; private set; } = Screen.Home;

    public MainWindow()
    {
        InitializeComponent();
        Title = AppInfo.Name;
        AppNameRun.Text = AppInfo.Name;
        VersionRun.Text = $"  v{AppInfo.Version}";
        ToolTip.SetTip(AppBadge, $"{AppInfo.Name} {AppInfo.Version}\n{AppInfo.BuildLine}\n{AppInfo.ExePath}");
        ToolTip.SetTip(SettingsButton, $"설정 ({Platform.Shortcut(",")})");

        TrafficSpace.IsVisible = Platform.IsMac;
        FakeTraffic.IsVisible = Platform.IsMac && App.SnapshotDir != null;
        CaptionSpace.IsVisible = !Platform.IsMac;
        if (!Platform.IsMac) AppBadge.Margin = new Thickness(16, 0, 0, 0);

        Stage.Children.Add(_home = new HomeView(this));
        Stage.Children.Add(_play = new PlayView(this));
        Stage.Children.Add(_result = new ResultView(this));
        Stage.Children.Add(_settings = new SettingsView(this));
        Stage.Children.Add(_match = new MatchView(this));
        Stage.Children.Add(_watch = new WatchView(this));
        _bars = new() { [Screen.Play] = _play.Bar, [Screen.Settings] = _settings.Bar, [Screen.Match] = _match.Bar, [Screen.Watch] = _watch.Bar };
        foreach (var bar in _bars.Values) BarHost.Children.Add(bar);
        RestorePlace();
        Go(Screen.Home, animate: false);

        UpdatePill.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            KshUpdate.OpenUpdater("mahjong");
        };
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => _held = Key.None;
        AddHandler(KeyUpEvent, (_, e) => { if (e.Key == _held) _held = Key.None; }, RoutingStrategies.Tunnel);
        KshVoice.Changed += RenderCurrent;
        PositionChanged += (_, _) => NotePlace();
        SizeChanged += (_, _) => NotePlace();
        Closing += (_, _) => RememberPlace();
        Closed += (_, _) => { _play.Stop(); _match.Stop(); _watch.Stop(); };
        Activated += (_, _) =>
        {
            if (App.SnapshotDir != null) return;
            if (Showing == Screen.Home) _home.RenderIfStale();
            if (DateTime.Now - _lastUpdateCheck > TimeSpan.FromHours(12)) _ = CheckForUpdateAsync();
        };
        Opened += (_, _) =>
        {
            if (_opened) return;
            _opened = true;
            if (App.SnapshotDir != null)
            {
                _ = Snapshot.RunAsync(this);
                return;
            }
            if (!_placed) FitToScreen();
            _ = Session.Factory.WarmUpAsync();
        };
    }

    // ================= 창 자리 =================
    private const double StageWidth = 1160, StageHeight = 716, BarHeight = 44;
    private bool _placed;                                   // 지난번에 두었던 자리로 열었음
    private (PixelPoint At, double Width, double Height)? _normal;      // 최대화하기 전 자리

    // 처음 켬: 모니터에 맞춰 화면 높이의 8할쯤으로. 화면이 통째로 커지는 앱이라 창이 크면 글자도 큼
    //  원래(v3.10): 늘 1160x760 으로 열고, 그보다 작은 화면(노트북)에서만 줄였음 -> 큰 모니터에선 글자가 작게 시작했음
    private void FitToScreen()
    {
        var area = KshUi.WorkArea(this);
        double w = area.Width / DesktopScaling, h = area.Height / DesktopScaling;
        double k = Math.Min(Math.Min(w * 0.82 / StageWidth, (h * 0.84 - BarHeight) / StageHeight), 1.5);
        if (k < 1) k = Math.Min(1, Math.Min((w - 24) / StageWidth, (h - 40 - BarHeight) / StageHeight));       // 작은 화면은 되도록 꽉 차게
        Width = Math.Max(MinWidth, Math.Round(StageWidth * k));
        Height = Math.Max(MinHeight, Math.Round(StageHeight * k + BarHeight));
        Position = new PixelPoint(area.X + (area.Width - KshUi.Px(this, Width)) / 2, area.Y + (area.Height - KshUi.Px(this, Height)) / 2);
    }

    // 창을 옮기거나 키워 두면 다음에도 그 자리에 그 크기로 (v3.11). 모니터를 뺐으면 처음처럼
    private void RestorePlace()
    {
        if (App.SnapshotDir != null || Settings.Current.Place is not { } p || p.Width < MinWidth || p.Height < MinHeight || !KshUi.OnSomeScreen(this, new PixelPoint(p.X, p.Y))) return;
        _placed = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Width, Height, Position) = (p.Width, p.Height, new PixelPoint(p.X, p.Y));
        if (p.Maximized) WindowState = WindowState.Maximized;
    }

    private void RememberPlace()
    {
        if (App.SnapshotDir != null) return;
        if (WindowState == WindowState.Normal) _normal = (Position, Width, Height);
        if (_normal is not { } n) return;
        Settings.Current.Place = new Settings.WindowPlace(n.At.X, n.At.Y, n.Width, n.Height, WindowState == WindowState.Maximized);
        Settings.Save();
    }

    // 최대화하면 크기가 먼저 바뀌고 상태가 나중에 바뀜 (Windows) -> 한숨 돌린 뒤에 봐서, 최대화한 크기를 원래 크기로 적지 않게
    private void NotePlace() => Dispatcher.UIThread.Post(() =>
    {
        if (WindowState == WindowState.Normal && IsVisible) _normal = (Position, Width, Height);
    }, DispatcherPriority.Background);

    // ================= 화면 =================
    private void Go(Screen screen, bool animate = true)
    {
        Showing = screen;
        Control[] all = { _home, _play, _result, _settings, _match, _watch };
        for (int i = 0; i < all.Length; i++) all[i].IsVisible = i == (int)screen;
        // 앱 이름과 설정은 처음·결과 화면에만. 나머지는 그 화면의 줄 (원래: 앱 이름은 늘, 화면 안에 또 한 줄)
        SettingsButton.IsVisible = AppBadge.IsVisible = !_bars.ContainsKey(screen);
        foreach (var (key, bar) in _bars) bar.IsVisible = key == screen;
        RenderCurrent();
        var now = all[(int)screen];
        if (animate) Tween.Run(this, now, "in", 160, Tween.EaseOut, t => now.Opacity = t);
        else now.Opacity = 1;
    }

    private void RenderCurrent()
    {
        if (Showing == Screen.Home) _home.Render();
        else if (Showing == Screen.Settings) _settings.Render();
        else if (Showing == Screen.Result && _finished != null) _result.Show(_finished);
        else if (Showing == Screen.Match) _match.Render();
        else if (Showing == Screen.Watch) _watch.Render();
    }

    public void ShowHome() => Go(Screen.Home);

    public void StartSet(Mode? only) => Play(Session.Start(only));

    public void StartReview()
    {
        if (Session.StartReview(DateTimeOffset.Now) is { } session) Play(session);
        else ShowHome();
    }

    private void Play(Session session)
    {
        Go(Screen.Play);
        _ = _play.StartAsync(session);
    }

    public void ShowResult(Session session)
    {
        _finished = session;
        Go(Screen.Result);
        if (App.SnapshotDir == null) _ = Session.Factory.WarmUpAsync();
    }

    public void Look(Answer answer)
    {
        Go(Screen.Play);
        _play.Look(answer);
    }

    public void BackToResult() => Go(Screen.Result);

    // 훈련 그만하기: 하나라도 풀었으면 결과, 아니면 처음으로
    public void LeavePlay()
    {
        var session = _play.Session;
        _play.Stop();
        if (session == null && _finished != null) BackToResult();          // 다시 보던 문제
        else if (session is { Answers.Count: > 0 }) ShowResult(session);
        else ShowHome();
    }

    // ----- 컴퓨터와 대국 -----
    public void StartMatch()
    {
        // 상대 셋: 지금 테마가 아닌 캐릭터 중에서
        int seed = MatchSeed?.Invoke() ?? Random.Shared.Next();
        var rivals = ThemePalette.All.Where(t => t.Key != ThemeManager.Current.Key).Select(t => t.Key).ToArray();
        new Random(seed).Shuffle(rivals);
        Go(Screen.Match);
        _match.Start(Game.Start(seed, Settings.Current.South, rivals.Take(3), Settings.Current.Strong));
    }

    public void ResumeMatch()
    {
        if (Game.Load() is not { } game) { StartMatch(); return; }
        Go(Screen.Match);
        _match.Start(game);
    }

    // 두던 자리는 고를 때마다 저장돼 있음
    public void LeaveMatch()
    {
        _match.Stop();
        ShowHome();
    }

    // ----- 작혼 AI 방 같이 보기 -----
    public void StartWatch()
    {
        Go(Screen.Watch);
        _watch.Start();
    }

    public void LeaveWatch()
    {
        _watch.Stop();
        ShowHome();
    }

    public static Func<int>? MatchSeed { get; set; }         // 점검 모드: 늘 같은 판

    public void OpenSettings()
    {
        if (Showing == Screen.Settings) return;
        if (Showing == Screen.Match) LeaveMatch();
        if (Showing == Screen.Watch) LeaveWatch();
        // 문제를 푸는 중이면 그 묶음은 여기서 끝냄 (시간이 뒤에서 흐르지 않게)
        if (Showing == Screen.Play) LeavePlay();
        _before = Showing;
        Go(Screen.Settings);
    }

    public void CloseSettings() => Go(_before);

    private void Settings_Click(object? sender, RoutedEventArgs e) => OpenSettings();

    private Key _held;

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        // Enter·Space 를 꾹 누르고 있으면 고르자마자 설명을 건너뛰고 다음 문제로 넘어가 버림 -> 한 번 뗐다 눌러야 다시 먹음
        if (e.Key is Key.Enter or Key.Space)
        {
            if (_held == e.Key) { e.Handled = true; return; }
            _held = e.Key;
        }
        if (e.KeyModifiers.HasFlag(Platform.Command) && e.Key == Key.OemComma)
        {
            OpenSettings();
            e.Handled = true;
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None) return;
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (Showing == Screen.Play) LeavePlay();
            else if (Showing == Screen.Match) LeaveMatch();
            else if (Showing == Screen.Watch) LeaveWatch();
            else if (Showing == Screen.Settings) CloseSettings();
            else if (Showing == Screen.Result) ShowHome();
            return;
        }
        e.Handled = Showing switch
        {
            Screen.Play => _play.OnKey(e.Key),
            Screen.Result => _result.OnKey(e.Key),
            Screen.Match => _match.OnKey(e.Key),
            Screen.Watch => _watch.OnKey(e.Key),
            Screen.Home when e.Key == Key.Enter => Start(),      // 첫 화면의 큰 단추. 원래(v3.10): 10문제 시작
            _ => false,
        };
        bool Start() { StartWatch(); return true; }
    }

    // ================= 테마 · 말투 =================
    public void SetTheme(string key, bool dark)
    {
        Settings.Current.Theme = key;
        Settings.Current.DarkMode = dark;
        Settings.Save();
        ThemeManager.Apply(key, dark);
        RenderCurrent();
    }

    public void SetVoice(bool on)
    {
        Settings.Current.Voice = on;
        Settings.Save();
        KshVoice.Use(null, on);
        RenderCurrent();
    }

    // KSH Client 에서 바꾼 테마 (켜져 있을 때)
    public void ApplyThemeLetter(ThemeRequest.Letter letter)
        => SetTheme(ThemePalette.TryFind(letter.Theme)?.Key ?? ThemeManager.Current.Key, letter.DarkMode);

    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    // ================= 새 버전 =================
    private async Task CheckForUpdateAsync()
    {
        _lastUpdateCheck = DateTime.Now;
        ShowUpdate(await KshUpdate.CheckAsync(OperatingSystem.IsMacOS() ? "KSHMahjong-mac" : "KSHMahjong", AppInfo.Version));
    }

    public void ShowUpdate(string? version)
    {
        UpdatePill.IsVisible = version != null;
        VersionRun.Text = version != null ? "" : $"  v{AppInfo.Version}";
        UpdateText.Text = version != null ? $"{version} 업데이트" : "";
        ToolTip.SetTip(UpdatePill, version != null
            ? $"지금 {AppInfo.Version} · {(KshUpdate.ClientExe() != null ? "KSH Client 에서 업데이트" : "릴리스 페이지에서 받기")}" : null);
    }

    // ---------- 점검 모드 ----------
    public HomeView HomeForTest => _home;
    public PlayView PlayForTest => _play;
    public SettingsView SettingsForTest => _settings;
    public MatchView MatchForTest => _match;
    public WatchView WatchForTest => _watch;
    public Session? FinishedForTest => _finished;
}
