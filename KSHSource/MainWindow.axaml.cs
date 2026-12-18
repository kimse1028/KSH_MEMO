using System.ComponentModel;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Controls.Shapes;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using HinamizawaGit.Core;
using HinamizawaGit.Services;
using HinamizawaGit.Views;
using Path = System.IO.Path;

namespace HinamizawaGit;

public enum ToastKind { Info, Success, Error }

// 창 하나: 제목 줄(탭) + 저장소 화면 + 알림 + 시트
public partial class MainWindow : Window
{
    public static MainWindow Current { get; private set; } = null!;

    private readonly List<RepoView> _tabs = new();
    private RepoView? _active;

    public RepoView? ActiveRepo => _active;
    public IReadOnlyList<RepoView> Tabs => _tabs;

    public MainWindow()
    {
        Current = this;
        InitializeComponent();

        Title = $"{AppInfo.Name} {AppInfo.Version}";
        AppNameRun.Text = AppInfo.Name;
        VersionRun.Text = $"  v{AppInfo.Version}";
        AppBadge.ToolTip = $"{AppInfo.Name} {AppInfo.Version}\n{AppInfo.BuildLine}\n{AppInfo.ExePath}"
                           + (App.Git != null ? $"\ngit: {App.Git.GitPath}" : "\ngit 을 찾지 못함");

        // Mac 판: 위치는 화면 픽셀(Position), 크기는 논리 크기. 저장 값도 같은 단위 (Windows WPF 판과 data 파일이 다르니 섞이지 않음)
        var s = AppSettings.Current;
        if (s.WindowWidth is double w && s.WindowHeight is double h && s.WindowLeft is double l && s.WindowTop is double t
            && KshUi.OnSomeScreen(this, new PixelPoint((int)l, (int)t)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint((int)l, (int)t); Width = Math.Max(MinWidth, w); Height = Math.Max(MinHeight, h);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var area = KshUi.WorkArea(this);
            double scale = Math.Max(1, DesktopScaling);
            Width = Math.Max(MinWidth, Math.Min(Width, area.Width / scale - 40));
            Height = Math.Max(MinHeight, Math.Min(Height, area.Height / scale - 40));
        }
        if (s.Maximized) WindowState = WindowState.Maximized;

        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();
        Welcome.OpenRequested += path => _ = OpenRepoAsync(path);
        // 원래: if (App.Git != null) App.Git.Executed += ... (켤 때 한 번만 -> 나중에 찾거나 고른 git 은 기록 패널에 안 나왔음)
        HookGitLog();
        App.GitChanged += OnGitChanged;
        App.GitChecked += OnGitChecked;
        // 원래(WPF): SourceInitialized 에서 RoundCorners() + HookWorkArea() (테두리 없는 창이라 직접). Mac 은 운영체제 창 그대로라 필요 없음

        // WPF 는 XAML 에 적었던 창 이벤트들 (Loaded, Closing, Activated, PreviewKeyDown, DragOver, Drop)
        Opened += (_, _) =>
        {
            if (_opened) return;   // 숨겼다 다시 보이면 Opened 가 또 옴 -> 처음만
            _opened = true;
            RequestAnimationFrame(_ => Dispatcher.UIThread.Post(() => _firstFrame.TrySetResult(), DispatcherPriority.Background));
            Window_Loaded(this, new RoutedEventArgs());
        };
        Closing += Window_Closing;
        Activated += Window_Activated;
        AddHandler(KeyDownEvent, Window_PreviewKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, (_, e) => Keyboard.Track(e.KeyModifiers), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, (_, e) => Keyboard.Track(e.KeyModifiers), RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(DragDrop.DragOverEvent, Window_DragOver);
        AddHandler(DragDrop.DropEvent, Window_Drop);

        // 제목 줄: 빈 곳을 끌면 창 이동, 두 번 누르면 확대/되돌리기 (Mac 은 신호등 단추가 운영체제 것)
        TitleBar.PointerPressed += TitleBar_PointerPressed;
        TitleBar.DoubleTapped += (_, e) =>
        {
            if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        };
        bool macLook = Platform.IsMac;
        TrafficSpace.IsVisible = macLook;
        FakeTraffic.IsVisible = macLook && App.SnapshotDir != null;
        if (!macLook) AppBadge.Margin = new Thickness(14, 0, 10, 0);
    }

    private bool _opened;
    private readonly TaskCompletionSource _firstFrame = new();

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount > 1) return;
        if (e.Source is Visual v && (v.FindAncestorOfType<Button>(includeSelf: true) != null || v.FindAncestorOfType<Border>(includeSelf: true) is { Parent: StackPanel sp } && sp == TabStrip))
            return;
        BeginMoveDrag(e);
    }

    // Finder 메뉴 "저장소 열기…" (⌘O)
    public void OpenFolderFromMenu() => Welcome.BrowseAndOpen();

    private async void Window_Loaded(object? sender, RoutedEventArgs e)
    {
        _ = App.CheckGitAsync();
        WatchForGit();
        if (App.SnapshotDir is { } dir)
        {
            _ = Snapshot.RunAsync(this, dir);
            return;
        }

        // 시작 화면이 먼저 그려진 뒤에 저장소를 엶 (무거운 화면을 만드느라 첫 장면이 늦어지지 않게)
        await Task.WhenAny(_firstFrame.Task, Task.Delay(1500));
        // 무슨 일이 있어도 15초 뒤엔 본문을 보여줌 (네트워크 드라이브가 멈춰도 창이 시작 화면에 갇히지 않게)
        var safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        safety.Tick += (_, _) => { safety.Stop(); _ = FinishStartupAsync(); };
        safety.Start();
        try
        {
            var s = AppSettings.Current;
            // git 이 없으면 저장소는 열지 않고 바로 첫 화면 안내 카드 (원래: 탭마다 "git 을 찾지 못함" 알림이 겹쳐 떴음)
            var paths = App.Git == null ? new List<string>() : s.OpenTabs.Where(Directory.Exists).ToList();
            if (App.Git != null && App.StartPath != null && !paths.Contains(App.StartPath, StringComparer.OrdinalIgnoreCase)) paths.Add(App.StartPath);
            foreach (var p in paths)
            {
                Cover.SetStatus($"{Path.GetFileName(p.TrimEnd('\\', '/'))} 여는 중");
                await OpenRepoAsync(p, activate: false, remember: false);
            }
            if (_tabs.Count > 0)
            {
                var start = App.StartPath != null
                    ? _tabs.FirstOrDefault(t => string.Equals(t.Repo.Root, Path.GetFullPath(App.StartPath), StringComparison.OrdinalIgnoreCase))
                    : null;
                Activate(start ?? _tabs[Math.Clamp(s.ActiveTab, 0, _tabs.Count - 1)]);
            }
            else ShowWelcome();
        }
        finally
        {
            safety.Stop();
            // 원래(v0.6.0): Splash.Close() - 따로 뜬 창을 닫음 (큰 창이 먼저 뜬 뒤에 닫혀서 두 창이 겹쳐 보였음)
            await FinishStartupAsync();
        }
        StartAutoFetch();
        // v3.0: 새 버전 확인 (켜고 조금 뒤, 시작을 늦추지 않게)
        await Task.Delay(3000);
        await CheckUpdateAsync();
    }

    // ===================== 새 버전 (v3.0) =====================
    // 알약은 새 버전이 있는 동안 항상, 튀어나오는 알림은 버전마다 한 번만 (Shared/KshUpdate.cs)

    public string? NewVersion { get; private set; }

    private async Task CheckUpdateAsync()
    {
        var latest = await KshUpdate.CheckAsync("KSHSource", AppInfo.Version);
        if (latest == null) return;
        ShowUpdate(latest);
        if (KshUpdate.FirstNotice("KSHSource", latest)) ShowUpdateToast(latest);
    }

    public void ShowUpdate(string? version)
    {
        NewVersion = version;
        UpdateButton.Content = version != null ? $"{version} 업데이트" : null;
        UpdateButton.ToolTip = version != null ? $"KSH Source {version} 이 나왔음 · KSH Client 에서 업데이트" : null;
        UpdateButton.Visibility = version != null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void ShowUpdateToast(string version)
        // 원래 설명: "KSH Client 에서 업데이트. 누르면 Client 가 열리고 바로 받음 (지금 연 저장소는 다시 열림)"
        => ShowToast($"KSH Source {version} 이 나왔음", KshVoice.Say("source.tip.update"),
                     ToastKind.Info, "업데이트", () => KshUpdate.OpenUpdater("source"), say: KshVoice.SayOrNull("update.title", $"KSH Source {version}"));

    private void Update_Click(object? sender, RoutedEventArgs e) => KshUpdate.OpenUpdater("source");

    // 시작 화면 -> 본문 (저장소 화면이 살짝 커지며 나타나고 탭 줄도 같이)
    public Task FinishStartupAsync()
    {
        UpdateLayout();
        return Cover.FinishAsync(TabHost, TabArea);
    }

    public bool IsStartupCoverVisible => Cover.Visibility == Visibility.Visible;

    // ===================== 자동 페치 =====================
    // 1분마다 탭마다 "때가 됐나" 물어봄 (간격은 설정, 기본 10분). 처음은 켜고 15초 뒤 (켜자마자 네트워크를 쓰지 않게)

    private DispatcherTimer? _fetchTimer;

    private void StartAutoFetch()
    {
        _fetchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        _fetchTimer.Tick += (_, _) =>
        {
            _fetchTimer.Interval = TimeSpan.FromMinutes(1);
            AutoFetchTick();
        };
        _fetchTimer.Start();
    }

    private void AutoFetchTick()
    {
        _active?.OnMinuteTick();   // 보고 있는 저장소 먼저
        foreach (var t in _tabs.ToList())
            if (t != _active) t.OnMinuteTick();
    }

    // 설정에서 간격을 바꿈: 켜자마자 오래된 저장소부터 바로 확인
    public void AutoFetchSettingChanged()
    {
        if (App.SnapshotDir == null) AutoFetchTick();
        else foreach (var t in _tabs) t.OnMinuteTick();
    }

    // ===================== 탭 =====================

    public async Task<RepoView?> OpenRepoAsync(string path, bool activate = true, bool remember = true)
    {
        if (App.Git == null)
        {
            ShowWelcome();
            // 원래: "Git for Windows 를 설치한 뒤 다시 열어야 함"
            ShowError("git 을 찾지 못함", KshVoice.Say("source.tip.gitInstall"), say: KshVoice.SayOrNull("source.git.missing"));
            return null;
        }
        string full;
        try { full = Path.GetFullPath(path); }
        catch { full = path; }

        var existing = _tabs.FirstOrDefault(t => string.Equals(t.Repo.Root, full.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)
                                                 || full.StartsWith(t.Repo.Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (activate) Activate(existing);
            return existing;
        }

        var repo = await GitRepo.OpenAsync(App.Git, full);
        if (repo == null)
        {
            if (remember && !await OfferInsideReposAsync(full)) await OfferInitAsync(full);
            return null;
        }
        repo.DeleteFile = Ui.SendToRecycleBin;

        existing = _tabs.FirstOrDefault(t => string.Equals(t.Repo.Root, repo.Root, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (activate) Activate(existing);
            return existing;
        }

        var view = new RepoView(repo) { Visibility = Visibility.Collapsed };
        _tabs.Add(view);
        TabHost.Children.Add(view);
        AppSettings.Current.Touch(repo.Root);
        SaveTabs();
        BuildTabs();
        if (activate) Activate(view);
        return view;
    }

    // 저장소가 아닌 폴더 (C:\Project\CAS 처럼 저장소를 모아 둔 폴더): 안의 저장소를 찾아 탭으로 열기
    // 하나면 바로 열고, 여럿이면 골라서 한꺼번에. 하나도 없으면 false (-> 새 저장소 만들기 제안)
    private async Task<bool> OfferInsideReposAsync(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        List<string> found;
        try
        {
            found = await Task.Run(() => RepoScanner.Find(folder));
        }
        catch
        {
            return false;
        }
        if (found.Count == 0) return false;
        if (found.Count == 1)
        {
            var only = await OpenRepoAsync(found[0]);
            // 원래 설명: $"{folder} 는 저장소가 아니라서 안에 있는 {이름} 를 엶"
            if (only != null) ShowToast("안쪽 저장소를 열었음", KshVoice.Say("source.tip.innerRepo", folder, Path.GetFileName(found[0])), say: KshVoice.SayOrNull("source.inner"));
            return true;
        }

        var opened = _tabs.Select(t => t.Repo.Root).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sheet = new Sheet($"저장소 {found.Count}개를 찾음")
        {
            Message = KshVoice.Say("source.msg.found", Path.GetFileName(folder.TrimEnd('\\', '/'))),
            PrimaryText = "열기", Width = 520,
        };
        var list = new StackPanel();
        var checks = new List<(CheckBox Box, string Path)>();
        foreach (var path in found)
        {
            var rel = Path.GetRelativePath(folder, path);
            var name = new TextBlock { Text = Path.GetFileName(path), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var stack = new StackPanel();
            stack.Children.Add(name);
            var parent = Path.GetDirectoryName(rel);
            if (!string.IsNullOrEmpty(parent))
            {
                var sub = new TextBlock { Text = parent, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                sub.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
                stack.Children.Add(sub);
            }
            bool already = opened.Contains(path);
            var box = new CheckBox { Content = stack, IsChecked = true, Margin = new Thickness(0, 0, 0, 8), ToolTip = path };
            if (already)
            {
                var tag = new TextBlock { Text = "열려 있음", FontSize = 11, Margin = new Thickness(0, 1, 0, 0) };
                tag.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                stack.Children.Add(tag);
            }
            checks.Add((box, path));
            list.Children.Add(box);
        }
        var scroll = new ScrollViewer { Content = list, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        sheet.Add(scroll, 4);
        var all = new Button { Content = "모두 끄기", HorizontalAlignment = HorizontalAlignment.Left };
        all.Theme = KshUi.Theme("TextButton");
        all.Click += (_, _) =>
        {
            bool anyOn = checks.Any(c => c.Box.IsChecked == true);
            foreach (var c in checks) c.Box.IsChecked = !anyOn;
            all.Content = anyOn ? "모두 켜기" : "모두 끄기";
        };
        sheet.Add(all, 0);
        List<string> chosen = new();
        sheet.OnConfirm = () =>
        {
            chosen = checks.Where(c => c.Box.IsChecked == true).Select(c => c.Path).ToList();
            return Task.FromResult<string?>(chosen.Count == 0 ? KshVoice.Say("source.err.pickOne") : null);   // 원래: "하나 이상 골라야 함"
        };
        _lastScanSheet = sheet;
        if (!await ShowSheetAsync(sheet)) return true;
        RepoView? first = null;
        foreach (var path in chosen)
        {
            var view = await OpenRepoAsync(path, activate: false);
            first ??= view;
        }
        if (first != null) Activate(first);
        return true;
    }

    private Sheet? _lastScanSheet;
    public bool IsScanSheetOpenForTest => _lastScanSheet != null && _sheet == _lastScanSheet;

    private async Task OfferInitAsync(string path)
    {
        if (!Directory.Exists(path))
        {
            ShowError("폴더가 없음", path, say: KshVoice.SayOrNull("source.folder.missing"));
            return;
        }
        var sheet = new Sheet("Git 저장소가 아님")
        {
            Message = $"{path}\n\n{KshVoice.Say("source.msg.makeRepo")}",
            PrimaryText = "새 저장소 만들기",
        };
        sheet.OnConfirm = async () =>
        {
            var r = await GitRepo.InitAsync(App.Git!, path);
            return r.Ok ? null : Ui.Explain(r.Message);
        };
        if (await ShowSheetAsync(sheet)) await OpenRepoAsync(path);
    }

    public void Activate(RepoView view)
    {
        _active = view;
        Welcome.Visibility = Visibility.Collapsed;
        foreach (var t in _tabs) t.Visibility = t == view ? Visibility.Visible : Visibility.Collapsed;
        BuildTabs();
        Title = $"{view.Repo.Name} · {AppInfo.Name}";
        _ = view.RefreshAsync(full: true);
        AppSettings.Current.ActiveTab = _tabs.IndexOf(view);
    }

    public void ShowWelcome()
    {
        _active = null;
        foreach (var t in _tabs) t.Visibility = Visibility.Collapsed;
        Welcome.Visibility = Visibility.Visible;
        Welcome.Refresh();
        BuildTabs();
        Title = $"{AppInfo.Name} {AppInfo.Version}";
    }

    public void CloseTab(RepoView view)
    {
        int index = _tabs.IndexOf(view);
        if (index < 0) return;
        view.Dispose();
        _tabs.RemoveAt(index);
        TabHost.Children.Remove(view);
        SaveTabs();
        if (_active == view)
        {
            if (_tabs.Count > 0) Activate(_tabs[Math.Min(index, _tabs.Count - 1)]);
            else ShowWelcome();
        }
        else BuildTabs();
    }

    private void SaveTabs()
    {
        AppSettings.Current.OpenTabs = _tabs.Select(t => t.Repo.Root).ToList();
        AppSettings.Save();
    }

    // 탭 하나: [이름 ×]. 고른 탭은 본문과 같은 바탕색 카드로 떠 보임
    private void BuildTabs()
    {
        TabStrip.Children.Clear();
        foreach (var view in _tabs)
        {
            bool active = view == _active;
            var name = new TextBlock
            {
                Text = view.Repo.Name, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal, MaxWidth = 180, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            name.SetResourceReference(TextBlock.ForegroundProperty, active ? "TextBrush" : "SecondaryBrush");

            var close = new Button { Content = "", FontSize = 9, Width = 18, Height = 18, Margin = new Thickness(6, 0, -4, 0), ToolTip = "탭 닫기 (Ctrl+W)" };
            close.Theme = KshUi.Theme("IconButton");
            close.Opacity = active ? 1 : 0;
            close.Click += (_, _) => CloseTab(view);

            var dot = new Ellipse { Width = 6, Height = 6, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = view.HasChanges ? Visibility.Visible : Visibility.Collapsed };
            dot.SetResourceReference(Shape.FillProperty, "ProgressBrush");

            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(dot);
            content.Children.Add(name);
            // 원격에 받을 커밋이 있으면 ↓n (자동 페치로 알게 된 것. 다른 탭을 보고 있어도 보임)
            int behind = view.Status.Behind;
            if (behind > 0)
            {
                var down = new TextBlock { Text = $"↓{behind}", FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                down.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                content.Children.Add(down);
            }
            content.Children.Add(close);

            var tab = new Border
            {
                Child = content, Height = 28, Padding = new Thickness(12, 0, 8, 0), CornerRadius = new CornerRadius(8),
                Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand,
                ToolTip = view.Repo.Root + (behind > 0 ? $"\n{view.Status.Upstream} 에 받을 Commit {behind}개" : ""),
            };
            ToolTipService.SetInitialShowDelay(tab, 700);
            if (active)
            {
                tab.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
                tab.Effect = new DropShadowDirectionEffect { BlurRadius = 6, ShadowDepth = 1, Direction = 270, Opacity = ThemeManager.IsDark ? 0.3 : 0.1, Color = Colors.Black };
            }
            else tab.Background = Brushes.Transparent;
            tab.PointerEntered += (_, _) => { close.Opacity = 1; if (!active) tab.SetResourceReference(Border.BackgroundProperty, "HoverBrush"); };
            tab.PointerExited += (_, _) => { close.Opacity = active ? 1 : 0; if (!active) tab.Background = Brushes.Transparent; };
            tab.PointerReleased += (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Middle) { CloseTab(view); return; }
                if (e.InitialPressMouseButton == MouseButton.Left && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) == null) Activate(view);
            };
            TabStrip.Children.Add(tab);
        }
        NewTabButton.Foreground = null;
        if (_active == null && _tabs.Count > 0) NewTabButton.SetResourceReference(TemplatedControl.ForegroundProperty, "AccentBrush");
    }

    public void RefreshTabs() => BuildTabs();

    // 두 번째 실행에서 넘어온 폴더: 창을 앞으로 + 그 저장소 열기
    public void BringForward(string? path)
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) _ = OpenRepoAsync(path);
    }

    private void NewTab_Click(object? sender, RoutedEventArgs e) => ShowWelcome();

    // ===================== 창 =====================

    // 원래(WPF): Window_StateChanged 에서 최대화 단추 모양 바꿈 + Minimize/Maximize/Close_Click (직접 그린 단추). Mac 은 신호등 단추가 운영체제 것

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        var s = AppSettings.Current;
        s.Maximized = WindowState == WindowState.Maximized;
        // 원래: 최대화면 RestoreBounds (Avalonia 엔 없음 -> 최대화 전 크기는 _normalBounds 로 기억)
        if (WindowState == WindowState.Normal) _normalBounds = (Position, Width, Height);
        if (_normalBounds is var (pos, w, h) && w > 0)
        {
            s.WindowLeft = pos.X; s.WindowTop = pos.Y; s.WindowWidth = w; s.WindowHeight = h;
        }
        SaveTabs();
        foreach (var t in _tabs) t.Dispose();
    }

    private (PixelPoint Position, double Width, double Height) _normalBounds;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // 최대화 전 크기·위치 기억 (닫을 때 저장)
        if (WindowState == WindowState.Normal && IsVisible && (change.Property == WidthProperty || change.Property == HeightProperty || change.Property == WindowStateProperty || change.Property == BoundsProperty))
            _normalBounds = (Position, Width, Height);
    }

    private void Window_Activated(object? sender, EventArgs e)
    {
        if (App.SnapshotDir != null) return;
        if (App.Git == null) FindGitAgain();   // 설치를 끝내고 돌아왔을 수 있음
        _ = _active?.RefreshAsync(full: false);
        _active?.OnMinuteTick();   // 오래 다른 창에 있다가 돌아오면 바로 원격 확인 (간격이 지났을 때만)
    }

    // ===================== git 찾기 (v0.7.1) =====================
    // git 이 없으면 첫 화면에 안내 카드. 창으로 돌아올 때와 3초마다 다시 찾아봄 -> 설치하고 다시 켤 필요 없음

    private GitRunner? _loggedGit;
    private DispatcherTimer? _gitWatch;

    private void HookGitLog()
    {
        var git = App.Git;
        if (git == null || git == _loggedGit) return;
        git.Executed += log => Dispatcher.BeginInvoke(() => LogView.Add(log));
        _loggedGit = git;
    }

    private void OnGitChanged()
    {
        HookGitLog();
        if (App.Git == null) WatchForGit();
        else
        {
            _gitWatch?.Stop();
            if (App.GitState == GitHealth.Unknown) _ = App.CheckGitAsync();
        }
        Welcome.Refresh();
    }

    private void OnGitChecked()
    {
        Welcome.Refresh();
        if (App.SnapshotDir != null) return;
        if (App.GitState == GitHealth.Old)
            ShowToast($"git 이 오래됨 · {App.GitVersion}", KshVoice.Say("source.tip.gitOld", GitLocator.MinimumVersion),
                ToastKind.Error, "받기", () => Ui.OpenUrl(App.GitDownloadUrl), say: KshVoice.SayOrNull("source.git.old", App.GitVersion));
        else if (App.GitState == GitHealth.Broken)
            ShowToast("git 을 실행하지 못함", App.Git?.GitPath, ToastKind.Error, "받기", () => Ui.OpenUrl(App.GitDownloadUrl), say: KshVoice.SayOrNull("source.git.broken"));
    }

    private void WatchForGit()
    {
        if (App.Git != null || App.SnapshotDir != null) return;
        if (_gitWatch == null)
        {
            _gitWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _gitWatch.Tick += (_, _) => FindGitAgain();
        }
        _gitWatch.Start();
    }

    private void FindGitAgain()
    {
        if (App.Git != null) { _gitWatch?.Stop(); return; }
        if (App.TryFindGit()) ShowToast("git 찾음", App.Git!.GitPath, ToastKind.Success, say: KshVoice.SayOrNull("source.git.found"));
    }

    // 원래(WPF): Windows 11 둥근 모서리 (DwmSetWindowAttribute). Mac 은 운영체제 창이라 필요 없음

    private void OnThemeChanged()
    {
        try
        {
            using var icon = AssetLoader.Open(ThemeManager.IconUri(ThemeManager.Current));
            Icon = new WindowIcon(icon);
        }
        catch
        {
        }
        BuildTabs();
    }

    // 폴더를 창에 끌어다 놓으면 열기
    private void Window_DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_Drop(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetFiles() is not { } items) return;
        foreach (var item in items)
        {
            if (item.TryGetLocalPath() is not { } local) continue;
            var dir = Directory.Exists(local) ? local : Path.GetDirectoryName(local);
            if (dir != null) await OpenRepoAsync(dir);
        }
    }

    // ===================== 단축키 =====================

    private void Window_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        Keyboard.Track(e.KeyModifiers);   // Mac 은 ⌘ 를 Ctrl 로 봄 (WpfCompat Keyboard)
        // GitHub 식 글쓰기 칸: 서식 단축키(Ctrl+B, Ctrl+K…)와 목록 이어쓰기를 창 단축키보다 먼저 받음
        // (원래: 창이 먼저 받아서 댓글 칸에서 Ctrl+B 를 누르면 브랜치 바꾸기가 떴음)
        if (MarkdownEditor.FromFocus() is { } editor && editor.HandleKey(e))
        {
            e.Handled = true;
            return;
        }
        if (SheetLayer.Visibility == Visibility.Visible)
        {
            if (e.Key == Key.Escape) { _sheetCancel?.Invoke(); e.Handled = true; }
            else if (e.Key == Key.Enter && _sheet != null && (!_sheet.IsMultilineFocused || Keyboard.Modifiers == ModifierKeys.Control))
            {
                _ = _sheetConfirm?.Invoke();
                e.Handled = true;
            }
            return;
        }

        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (ctrl && e.Key == Key.T) { ShowWelcome(); e.Handled = true; }
        else if (ctrl && e.Key == Key.O) { Welcome.BrowseAndOpen(); e.Handled = true; }
        else if (ctrl && e.Key == Key.W && _active != null) { CloseTab(_active); e.Handled = true; }
        else if (_tabs.Count > 0 && ((ctrl && e.Key == Key.Tab)
                 // Mac: ⌘Tab 은 앱 바꾸기라 진짜 Control+Tab, 또는 ⌘⇧] / ⌘⇧[ (Safari 와 같음)
                 || (Platform.IsMac && e.Key == Key.Tab && e.KeyModifiers.HasFlag(KeyModifiers.Control))
                 || (Platform.IsMac && ctrl && shift && (e.Key == Key.OemCloseBrackets || e.Key == Key.OemOpenBrackets))))
        {
            if (e.Key == Key.OemCloseBrackets) shift = false;
            else if (e.Key == Key.OemOpenBrackets) shift = true;
            int i = _active == null ? -1 : _tabs.IndexOf(_active);
            i = shift ? (i <= 0 ? _tabs.Count - 1 : i - 1) : (i + 1) % _tabs.Count;
            Activate(_tabs[i]);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.OemComma) { ShowSettings(); e.Handled = true; }
        else if (ctrl && !shift && e.Key == Key.L) { ToggleLog(); e.Handled = true; }
        else if (_active != null && _active.HandleKey(e)) e.Handled = true;
    }

    // ===================== 기록 =====================

    private void Log_Click(object? sender, RoutedEventArgs e) => ToggleLog();

    public void ToggleLog()
    {
        LogView.Visibility = LogView.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (LogView.Visibility == Visibility.Visible) LogView.ScrollToEnd();
    }

    // ===================== 알림 =====================

    // say: v3.2 캐릭터 말투로 보일 제목 (없으면 title). title 은 그대로 Tag 로 남아서 같은 알림 바꾸기·닫기·점검이 말투와 상관없이 맞음
    //   오류 알림은 제목 앞에 캐릭터 감탄사 (KshVoice "oops")
    public void ShowToast(string title, string? detail = null, ToastKind kind = ToastKind.Info,
        string? actionText = null, Action? action = null, string? fullText = null, string? say = null)
    {
        var icon = new TextBlock
        {
            Text = kind switch { ToastKind.Success => "", ToastKind.Error => "", _ => "" },
            FontSize = 14, Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top,
        };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        icon.SetResourceReference(TextBlock.ForegroundProperty, kind switch { ToastKind.Success => "DoneBrush", ToastKind.Error => "DangerBrush", _ => "AccentBrush" });

        var text = new StackPanel();
        var shown = say ?? (kind == ToastKind.Error ? KshVoice.Say("oops", title) : title);   // 원래: Text = title
        _toastLog.Add((title, shown));
        if (_toastLog.Count > 20) _toastLog.RemoveAt(0);
        var t = new TextBlock { Text = shown, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        text.Children.Add(t);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            var d = new TextBlock { Text = detail, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), MaxHeight = 54, TextTrimming = TextTrimming.CharacterEllipsis };
            d.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
            text.Children.Add(d);
        }

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-8, 6, 0, -4) };
        Border? card = null;
        void AddAction(string label, Action act)
        {
            var b = new Button { Content = label };
            b.Theme = KshUi.Theme("TextButton");
            b.Click += (_, _) => { Dismiss(card!); act(); };
            actions.Children.Add(b);
        }
        if (actionText != null && action != null) AddAction(actionText, action);
        if (fullText != null) AddAction("자세히", () => ShowDetail(title, fullText));
        if (actions.Children.Count > 0) text.Children.Add(actions);

        var close = new Button { Content = "", FontSize = 9, Width = 22, Height = 22, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, -2, -6, 0) };
        close.Theme = KshUi.Theme("IconButton");

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(icon);
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);
        Grid.SetColumn(close, 2);
        grid.Children.Add(close);

        card = new Border
        {
            Child = grid, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 10, 0, 0),
            BorderThickness = new Thickness(1), Opacity = 0, RenderTransform = new TranslateTransform(0, 8),
            Effect = new DropShadowDirectionEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = ThemeManager.IsDark ? 0.4 : 0.14, Color = Colors.Black },
        };
        card.Tag = title;
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        close.Click += (_, _) => Dismiss(card);

        // 같은 제목 알림은 새것으로 바꿈 (같은 충돌 알림이 여러 장 쌓이지 않게)
        foreach (var same in ToastLayer.Children.OfType<Border>().Where(b => Equals(b.Tag, title)).ToList()) ToastLayer.Children.Remove(same);
        while (ToastLayer.Children.Count >= 4) ToastLayer.Children.RemoveAt(0);
        ToastLayer.Children.Add(card);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        ((TranslateTransform)card.RenderTransform).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });

        var life = kind == ToastKind.Error ? 12 : 4.5;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(life) };
        timer.Tick += (_, _) =>
        {
            if (card.IsMouseOver) return;   // 읽는 중이면 기다림
            timer.Stop();
            Dismiss(card);
        };
        timer.Start();
    }

    // 조건에 맞는 제목의 알림을 닫음
    public void DismissToasts(Func<string, bool> match)
    {
        foreach (var card in ToastLayer.Children.OfType<Border>().Where(b => b.Tag is string t && match(t)).ToList()) Dismiss(card);
    }

    private void Dismiss(Border card)
    {
        if (!ToastLayer.Children.Contains(card)) return;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => ToastLayer.Children.Remove(card);
        card.BeginAnimation(OpacityProperty, fade);
    }

    // say (v3.3): 캐릭터 말투 제목 (KshVoice.SayOrNull). 없으면 title 앞에 감탄사(oops). 원래: say 인자 없음
    public void ShowError(string title, string? message, string? full = null, string? say = null)
        => ShowToast(title, message, ToastKind.Error, fullText: full, say: say);

    // git 실패 결과를 알림으로: 쉬운 설명 + 원문은 "자세히"
    public void ShowGitError(string title, GitResult r, string? actionText = null, Action? action = null, string? say = null)
        => ShowToast(title, Ui.Explain(r.Message), ToastKind.Error, actionText, action, $"$ {r.CommandLine}\n\n{r.Message}", say);

    public void ShowDetail(string title, string text)
    {
        var sheet = new Sheet(title) { PrimaryText = "닫기", CancelText = null, Width = 620 };
        sheet.Mono(text, 380);
        var copy = new Button { Content = "원문 복사", HorizontalAlignment = HorizontalAlignment.Left };
        copy.Theme = KshUi.Theme("TextButton");
        copy.Click += (_, _) => { try { Compat.Clipboard.SetText(text); copy.Content = "복사함"; } catch { } };
        sheet.Add(copy, 0);
        _ = ShowSheetAsync(sheet);
    }

    // ===================== 시트 =====================

    private Sheet? _sheet;
    private Func<Task>? _sheetConfirm;
    private Action? _sheetCancel;

    public Task<bool> ShowSheetAsync(Sheet sheet)
    {
        _sheetCancel?.Invoke();   // 떠 있던 시트는 취소로 닫음
        var tcs = new TaskCompletionSource<bool>();
        _sheet = sheet;
        bool done = false;
        EventHandler<SizeChangedEventArgs>? fit = null;

        void Close(bool result)
        {
            if (done) return;
            done = true;
            if (fit != null) SizeChanged -= fit;
            if (_sheet == sheet)
            {
                _sheet = null;
                _sheetConfirm = null;
                _sheetCancel = null;
                var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(120));
                fade.Completed += (_, _) =>
                {
                    if (_sheet == null)
                    {
                        SheetLayer.Visibility = Visibility.Collapsed;
                        SheetPresenter.Content = null;
                    }
                };
                SheetLayer.BeginAnimation(OpacityProperty, fade);
                _active?.FocusMain();
            }
            tcs.TrySetResult(result);
        }

        async Task Confirm()
        {
            if (done) return;
            if (sheet.OnConfirm != null)
            {
                sheet.SetBusy(true, "진행 중…");
                string? error;
                try { error = await sheet.OnConfirm(); }
                catch (Exception ex) { error = ex is GitException ge ? Ui.Explain(ge.Result.Message) : ex.Message; }
                sheet.SetBusy(false);
                if (error != null)
                {
                    sheet.ShowError(error);
                    return;
                }
            }
            Close(true);
        }

        _sheetConfirm = Confirm;
        _sheetCancel = () => Close(false);
        var card = sheet.Build(Confirm, () => Close(false), Math.Max(240, this.ActualHeight - 300));
        if (sheet.Large && card is FrameworkElement big)
        {
            // 큰 창 (v0.7 Pull/Push): 창 크기를 따라 커지고 줄어듦. 창 가장자리와 여백을 두고 너무 넓으면 1080 에서 멈춤
            fit = (_, _) => FitLarge(big);
            FitLarge(big);
            SizeChanged += fit;
        }
        SheetPresenter.Content = card;
        SheetLayer.Visibility = Visibility.Visible;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SheetLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        if (card.RenderTransform is ScaleTransform scale)
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        }
        return tcs.Task;
    }

    private void Scrim_MouseLeftButtonDown(object? sender, PointerPressedEventArgs e) => _sheetCancel?.Invoke();

    private void FitLarge(FrameworkElement card)
    {
        card.Width = Math.Clamp(this.ActualWidth - 120, 600, 1080);
        card.Height = Math.Clamp(this.ActualHeight - 72, 420, 880);
    }

    // 점검 모드: 지금 떠 있는 시트 (큰 창의 Commit 타임라인을 다룰 때)
    public Sheet? CurrentSheetForTest => IsSheetOpen ? _sheet : null;

    // 점검 모드: ClearToastsForTest 뒤로 뜬 알림 제목들 (지금 떠 있는 것 말고 뜬 기록).
    // 느린 macOS 러너(.app 점검)에서는 확인하기 전에 알림이 4.5초 수명을 다해 닫혀서 "Merge 알림이 안 뜸" 으로 실패했음 (2026-12-18 main CI).
    // 원래: ToastTitlesForTest => ToastLayer.Children.OfType<Border>().Select(b => b.Tag as string ?? "").ToList()
    //       ToastTextsForTest => ToastLayer.Children 의 첫 TextBlock 글 (= 아래 기록의 Text 와 같음)
    private readonly List<(string Title, string Text)> _toastLog = new();   // 앱에서는 최근 20개만
    public void ClearToastsForTest() { ToastLayer.Children.Clear(); _toastLog.Clear(); }
    public IReadOnlyList<string> ToastTitlesForTest => _toastLog.Select(t => t.Title).ToList();
    // 화면에 보인 제목 (v3.2 캐릭터 말투. Title(Tag) 은 원래 제목)
    public IReadOnlyList<string> ToastTextsForTest => _toastLog.Select(t => t.Text).ToList();

    public bool IsSheetOpen => SheetLayer.Visibility == Visibility.Visible && _sheet != null;
    public void CancelSheetForTest() => _sheetCancel?.Invoke();
    public Task ConfirmSheetForTest() => _sheetConfirm?.Invoke() ?? Task.CompletedTask;

    // 점검 모드: 떠 있는 시트의 글자 전부 (TextBlock, 글 칸)
    public string SheetTextForTest
    {
        get
        {
            var sb = new System.Text.StringBuilder();
            void Walk(DependencyObject d)
            {
                if (d is TextBlock tb) sb.Append(tb.PlainText()).Append('\n');
                else if (d is TextBox box) sb.Append(box.Text).Append('\n');
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) Walk(VisualTreeHelper.GetChild(d, i));
            }
            if (IsSheetOpen) Walk(SheetPresenter);
            return sb.ToString();
        }
    }

    // 시트 본문을 맨 아래로 (점검 모드에서 아래쪽 칸까지 캡처)
    public void ScrollSheetToEndForTest()
    {
        static ScrollViewer? Find(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                if (c is ScrollViewer sv) return sv;
                if (Find(c) is { } found) return found;
            }
            return null;
        }
        Find(SheetPresenter)?.ScrollToEnd();
    }

    // ===================== 설정 =====================

    private void Settings_Click(object? sender, RoutedEventArgs e) => ShowSettings();

    // 설정: [일반] [테마] 탭. 열면 항상 일반부터 (테마는 테마 탭을 눌러서 바꿈)
    public SettingsContent ShowSettings(string? tab = null)
    {
        var sheet = new Sheet("설정") { PrimaryText = "닫기", CancelText = null, Width = 560 };
        var content = new SettingsContent(tab);
        sheet.Pinned = content.TabBar;   // 탭 줄은 스크롤 밖
        sheet.Add(content, 0);   // 창이 낮으면 시트 본문이 스크롤됨
        _ = ShowSheetAsync(sheet);
        return content;
    }
}
