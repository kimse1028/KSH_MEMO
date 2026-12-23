using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KshClient.Services;
using KshClient.Views;

namespace KshClient;

// KSH Client 창 (Mac 판): 카드 네 장(Note, Source, Usage, Mahjong) + 시트(설치 고르기, 앱 테마, 설정, 제거 확인, Client 업데이트).
// WPF 판 MainWindow.xaml.cs 와 같은 흐름·같은 글자. 다른 건 "어떻게 까는가" 뿐:
//  - 설치 확인: 응용 프로그램 폴더의 .app 버전 (WPF 판: Windows 설치 목록 레지스트리)
//  - 설치·업데이트: dmg 받아 응용 프로그램 폴더에 복사 (WPF 판: Inno 설치 파일을 조용히 실행)
//  - 제거: 휴지통으로 (WPF 판: unins000.exe)
//  - 앱 끄기: 앱 신호 "quit" (WPF 판: 이름 있는 Event / 창 닫기)
public partial class MainWindow : Window
{
    public static MainWindow Current { get; private set; } = null!;

    // ---------- 바깥 연결 (점검 모드가 가짜로 바꿔 끼움) ----------
    public static Func<Product, Installed?> FindInstalled { get; set; } = MacApps.Find;
    public static Func<CancellationToken, Task<IReadOnlyList<Release>>> FetchReleases { get; set; } = ReleaseFeed.FetchAsync;
    public static Func<Product, bool> IsRunning { get; set; } = MacApps.IsRunning;
    public static Func<Product, Task> CloseApp { get; set; } = p => MacApps.CloseAsync(p);
    public static Action<string> LaunchApp { get; set; } = MacApps.Launch;
    public static Action<string> RevealApp { get; set; } = MacApps.Reveal;
    // dmg 를 응용 프로그램 폴더에 넣음. tasks = 설치 시트에서 고른 것 (null = 업데이트, 지난번 그대로). 반환 0 = 성공
    public static Func<Product, string, IReadOnlyDictionary<string, bool>?, Task<int>> InstallPackage { get; set; } = InstallMacAsync;
    public static Func<Product, Installed, Task<int>> Uninstall { get; set; } = MacApps.UninstallAsync;
    public static Func<ReleaseAsset, IProgress<(long Done, long Total)>, CancellationToken, Task<string>> Download { get; set; } = Installer.DownloadAsync;
    // Client 자기 업데이트: 새 Client 를 넣고 이 창이 꺼진 뒤 새로 켬
    public static Func<string, CancellationToken, Task> UpdateSelf { get; set; } = MacApps.UpdateSelfAsync;
    public static Action<string> OpenUrl { get; set; } = KshUi.OpenUrl;
    // Note / Source / Usage 의 [업데이트] 를 누르면 "--update <note|source|usage>" 로 켜짐 -> 릴리스를 받는 대로 그 앱을 바로 업데이트
    public static string? PendingUpdate { get; set; }

    private static async Task<int> InstallMacAsync(Product p, string dmg, IReadOnlyDictionary<string, bool>? tasks)
    {
        var placed = await MacApps.InstallBundleAsync(dmg, MacApps.Of(p).Bundle);
        bool? login = tasks == null ? null : tasks.TryGetValue("startup", out var on) && on;
        MacApps.SetLoginItem(p, placed, login);
        return 0;
    }

    private readonly List<ProductCard> _cards = new();
    private ProductCard.FeedState _feed = ProductCard.FeedState.Loading;
    private IReadOnlyList<Release> _releases = Array.Empty<Release>();
    private DateTime? _checkedAt;
    private (Release Release, ReleaseAsset Asset)? _clientUpdate;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly DispatcherTimer _feedTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private SheetFrame? _sheet;
    private bool _opened;

    public MainWindow()
    {
        Current = this;
        InitializeComponent();
        Title = $"{AppInfo.Name} {AppInfo.Version}";
        AppNameRun.Text = AppInfo.Name;
        VersionRun.Text = $"  v{AppInfo.Version}";
        ToolTip.SetTip(AppBadge, $"{AppInfo.Name} {AppInfo.Version}\n{AppInfo.BuildLine}\n{AppInfo.ExePath}");
        ToolTip.SetTip(SettingsButton, $"설정 · 테마 ({Platform.Shortcut(",")})");
        ToolTip.SetTip(RefreshButton, $"새 버전 다시 확인 ({(Platform.IsMac ? "⌘R" : "F5")})");

        foreach (var product in Products.All)
        {
            var card = new ProductCard(new ProductState(product, AppThemes.Read(product)));
            card.PrimaryClicked += OnPrimary;
            card.ThemeClicked += c => ShowAppThemeSheet(c);
            card.MenuClicked += OnMenu;
            _cards.Add(card);
            Cards.Children.Add(card);
        }

        // Mac: 운영체제 신호등 단추 (닫기·최소화) 자리를 비움. 그 밖: 테두리 없는 창 + 직접 그린 [-][x] (WPF 판과 같은 모양)
        bool mac = Platform.IsMac;
        TrafficSpace.IsVisible = mac;
        FakeTraffic.IsVisible = mac && App.SnapshotDir != null;
        if (!mac)
        {
            WindowDecorations = WindowDecorations.None;
            ExtendClientAreaToDecorationsHint = false;
            AppBadge.Margin = new Thickness(16, 0, 0, 0);
            MinimizeButton.IsVisible = CloseButton.IsVisible = true;
        }

        var saved = ClientSettings.Current;
        if (saved.WindowLeft is double l && saved.WindowTop is double t && KshUi.OnSomeScreen(this, new PixelPoint((int)l, (int)t)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint((int)l, (int)t);
        }

        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();
        KshVoice.Changed += ShowVoice;
        HelloText.Text = KshVoice.Say("client.hello");
        _feedTimer.Tick += (_, _) =>
        {
            UpdateFeedText();
            RecheckIfStale(TimeSpan.FromHours(1));   // 켜 둔 채로 있어도 한 시간마다 새 버전 확인
        };

        // WPF 는 XAML 에 적었던 창 이벤트들 (Loaded, Activated, Closing, PreviewKeyDown)
        Opened += (_, _) =>
        {
            if (_opened) return;
            _opened = true;
            Window_Loaded();
        };
        Activated += (_, _) => Window_Activated();
        Closing += Window_Closing;
        AddHandler(KeyDownEvent, Window_PreviewKeyDown, RoutingStrategies.Tunnel);
        Scrim.PointerPressed += (_, e) =>
        {
            if (_sheet?.Dismissible == true) CloseSheet();
            e.Handled = true;
        };
        ClientUpdateBanner.Clickable(() => ShowClientUpdateSheet(), hoverBrush: null);
        // 제목 줄 빈 곳을 끌면 창 이동 (Windows·Linux 의 테두리 없는 창. Mac 은 운영체제가 해 줌)
        TitleBar.PointerPressed += (_, e) =>
        {
            if (mac || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.Source is Visual v && v.FindAncestorOfType<Button>(includeSelf: true) != null) return;
            BeginMoveDrag(e);
        };
    }

    public IReadOnlyList<ProductCard> CardsForTest => _cards;
    public SheetFrame? SheetForTest => _sheet;
    public ProductCard Card(Product product) => _cards.First(c => c.State.Product == product);

    private void Window_Loaded()
    {
        RefreshLocal();
        if (App.SnapshotDir is { } dir)
        {
            _ = Snapshot.RunAsync(this, dir);
            return;
        }
        _feedTimer.Start();
        _ = CheckReleasesAsync();
    }

    private void Window_Activated()
    {
        if (App.SnapshotDir != null) return;
        RefreshLocal();
        RecheckIfStale(TimeSpan.FromMinutes(30));   // 오래 다른 창에 있다가 돌아오면 다시 확인
    }

    // Dock 아이콘 / 두 번째 실행: 창을 앞으로
    public void BringForward()
    {
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    // 마지막 확인이 오래됐으면 조용히 다시 확인. 설치/업데이트 중이거나 이미 확인 중이면 건너뜀.
    // 확인에 실패한 상태면 2분마다 다시 시도 (인터넷이 돌아오면 저절로 풀림)
    private DateTime? _lastAttempt;
    private void RecheckIfStale(TimeSpan maxAge)
    {
        if (App.SnapshotDir != null || _checking || _cards.Any(c => c.State.Busy)) return;
        var now = DateTime.Now;
        bool stale = _feed == ProductCard.FeedState.Failed
            ? _lastAttempt is not DateTime a || now - a > TimeSpan.FromMinutes(2)
            : _checkedAt is not DateTime c || now - c > maxAge;
        if (stale) _ = CheckReleasesAsync(quiet: _feed == ProductCard.FeedState.Ready);
    }

    // v3.2 캐릭터 말투: 머리 한 줄, 새 버전 확인 줄 (캐릭터나 켜고 끄기가 바뀌면 바로)
    private void ShowVoice()
    {
        HelloText.Text = KshVoice.Say("client.hello");
        UpdateFeedText();
    }

    public string HelloTextForTest => HelloText.Text ?? "";
    public string FeedTextForTest => FeedText.Text ?? "";
    public bool ClientUpdateShownForTest => ClientUpdateBanner.IsVisible;

    private void OnThemeChanged()
    {
        try
        {
            using var stream = AssetLoader.Open(ThemePalette.IconUri(ThemeManager.Current));
            Icon = new WindowIcon(stream);
        }
        catch { /* 아이콘을 못 읽어도 창은 그대로 */ }
        foreach (var card in _cards) card.UpdateShadow();
        _sheet?.UpdateShadow();
    }

    // ---------- 상태 읽기 ----------

    // 설치 상태 + 앱 테마 + 실행 중인지 (빠름: .app 안 작은 파일과 앱 설정 파일만)
    public void RefreshLocal()
    {
        foreach (var card in _cards)
        {
            var s = card.State;
            if (s.Busy || s.WindowsOnly) continue;
            s.Installed = FindInstalled(s.Product);
            s.Theme = AppThemes.Read(s.Product);
            s.Running = s.Installed != null && IsRunning(s.Product);
            card.Render(_feed);
        }
        UpdateFeedText();   // "업데이트 n개" 는 깔린 앱에 따라 달라짐
    }

    // quiet: 뒤에서 다시 확인할 때. 카드를 "확인 중"으로 바꾸지 않고 (깜빡임 없음) 받으면 그때 바꿈, 실패하면 전에 받은 것 그대로
    private bool _checking;
    public async Task CheckReleasesAsync(bool quiet = false)
    {
        if (_checking) return;
        _checking = true;
        _lastAttempt = DateTime.Now;
        if (!quiet)
        {
            _feed = ProductCard.FeedState.Loading;
            RefreshButton.IsEnabled = false;
            UpdateFeedText();
            foreach (var card in _cards) card.Render(_feed);
        }
        try
        {
            _releases = await FetchReleases(_closing.Token);
            _feed = ProductCard.FeedState.Ready;
            _checkedAt = DateTime.Now;
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            return;
        }
        catch
        {
            if (!quiet) _feed = ProductCard.FeedState.Failed;
        }
        finally
        {
            _checking = false;
        }
        RefreshButton.IsEnabled = true;
        ApplyReleases();
    }

    // 그 앱의 Mac dmg 가 붙은 가장 새 릴리스 (이 Mac 의 칩에 맞는 것)
    private (Release Release, ReleaseAsset Asset)? LatestFor(string assetPrefix) => ReleaseFeed.LatestMac(_releases, assetPrefix, MacApps.Arch);

    // 받아 둔 릴리스 목록으로 카드/Client 업데이트 알림 맞춤
    public void ApplyReleases()
    {
        foreach (var card in _cards)
        {
            card.State.Latest = card.State.WindowsOnly ? null : LatestFor(card.State.Product.AssetPrefix);
            card.Render(_feed);
        }
        _clientUpdate = LatestFor(Products.ClientAssetPrefix) is { } c && c.Release.Version > ReleaseFeed.ParseVersion(AppInfo.Version)
            ? c : null;
        ClientUpdateBanner.IsVisible = _clientUpdate != null;
        if (_clientUpdate is { } u) ClientUpdateText.Text = $"KSH Client {u.Release.VersionText} 업데이트";
        UpdateFeedText();
        StartPendingUpdate();
    }

    // 앱에서 [업데이트]를 눌러 켜졌으면 (또는 켜져 있는데 다시 눌렀으면) 그 카드를 바로 업데이트
    private void StartPendingUpdate()
    {
        if (PendingUpdate is not { } key || _feed != ProductCard.FeedState.Ready) return;
        PendingUpdate = null;
        var card = _cards.FirstOrDefault(c => c.State.Product.Key == key);
        if (card == null || card.State.Busy) return;
        if (card.State.HasUpdate) _ = InstallAsync(card, tasks: null, themeKey: null, dark: false);
    }

    // 이미 켜져 있는 Client 에 [업데이트] 요청이 옴 (Program.cs, 두 번째로 켠 쪽이 신호로 넘김)
    public void RequestUpdate(string key)
    {
        if (!MacApps.Supported.Any(p => p.Key == key)) return;
        PendingUpdate = key;
        RefreshLocal();
        if (_checking) return;   // 지금 확인 중이면 끝나는 대로 시작
        if (_feed == ProductCard.FeedState.Ready && _checkedAt is DateTime t && DateTime.Now - t < TimeSpan.FromMinutes(1)) StartPendingUpdate();
        else _ = CheckReleasesAsync(quiet: _feed == ProductCard.FeedState.Ready);
    }

    // 점검 모드: 받은 것처럼 릴리스 목록을 넣음
    public void SetReleasesForTest(IReadOnlyList<Release> releases, ProductCard.FeedState feed)
    {
        _releases = releases;
        _feed = feed;
        _checkedAt = feed == ProductCard.FeedState.Ready ? DateTime.Now : null;
        RefreshButton.IsEnabled = feed != ProductCard.FeedState.Loading;
        ApplyReleases();
    }

    private void UpdateFeedText()
    {
        FeedText.Text = _feed switch
        {
            ProductCard.FeedState.Loading => KshVoice.Say("client.feed.loading"),   // 원래: "새 버전 확인 중…"
            ProductCard.FeedState.Failed => KshVoice.Say("client.feed.failed"),   // 원래: "새 버전을 확인하지 못함 · 인터넷 연결을 확인한 뒤 새로 확인"
            _ => FeedSummary() + Ago(_checkedAt),
        };
    }

    // v3.9: 앱마다 버전이 따로라 "업데이트 2개" / "모두 최신" (원래: "최신 릴리스 v3.8.1"). 깔린 앱이 없으면 확인 시각만
    private string FeedSummary()
    {
        if (_releases.Count == 0) return "올라온 릴리스 없음 · ";
        int updates = _cards.Count(c => c.State.HasUpdate);
        if (updates > 0) return $"업데이트 {updates}개 · ";
        return _cards.Any(c => c.State.Installed != null) ? "모두 최신 · " : "";
    }

    private static string Ago(DateTime? at)
    {
        if (at is not DateTime t) return "";
        var span = DateTime.Now - t;
        return span.TotalMinutes < 1 ? "방금 확인" : span.TotalHours < 1 ? $"{(int)span.TotalMinutes}분 전 확인" : $"{t:HH:mm} 확인";
    }

    // ---------- 카드 동작 ----------

    private void OnPrimary(ProductCard card)
    {
        var s = card.State;
        if (s.Busy) return;
        if (s.Installed == null) ShowInstallSheet(card);
        else if (s.HasUpdate) _ = InstallAsync(card, tasks: null, themeKey: null, dark: false);
        else Open(card);
    }

    private void OnMenu(ProductCard card, string action)
    {
        var s = card.State;
        switch (action)
        {
            case "open": Open(card); break;
            case "folder":
                if (s.Installed != null) Try(() => RevealApp(s.Installed.Folder));
                break;
            case "reinstall": _ = InstallAsync(card, tasks: null, themeKey: null, dark: false); break;
            case "uninstall": ShowUninstallSheet(card); break;
            case "page": OpenUrl(s.Latest?.Release.PageUrl ?? ReleaseFeed.ReleasesPage); break;
        }
    }

    private void Open(ProductCard card)
    {
        var s = card.State;
        if (s.Installed == null) return;
        try
        {
            LaunchApp(s.Installed.ExePath);
            s.Running = true;
            s.Error = null;
        }
        catch (Exception ex)
        {
            s.Error = KshVoice.Say("client.card.openFailed", ex.Message);   // 원래: "열지 못함 · " + ex.Message
        }
        card.Render(_feed);
    }

    private static void Try(Action action)
    {
        try { action(); }
        catch { /* 못 열어도 그냥 둠 */ }
    }

    // 설치 / 업데이트 / 다시 설치. tasks = null 이면 지난번에 고른 옵션 그대로 (업데이트)
    public async Task InstallAsync(ProductCard card, IReadOnlyDictionary<string, bool>? tasks, string? themeKey, bool dark)
    {
        var s = card.State;
        if (s.Busy || s.Latest is not { } latest) return;
        bool update = s.Installed != null;
        s.Error = null;
        s.BusyLabel = "대기 중";
        s.BusyDetail = KshVoice.Say("client.card.wait");   // 원래: "앞의 작업이 끝나면 시작"
        card.Render(_feed);
        await _gate.WaitAsync();
        string? downloaded = null;
        try
        {
            s.BusyLabel = "받는 중";
            s.BusyDetail = KshVoice.Say("client.card.download", Installer.Size(latest.Asset.Size));   // 원래: $"받는 중 · {크기}"
            s.Progress = 0;
            card.Render(_feed);
            var progress = new Progress<(long Done, long Total)>(p =>
            {
                if (s.BusyLabel != "받는 중") return;
                s.Progress = p.Total > 0 ? (double)p.Done / p.Total : null;
                s.BusyDetail = KshVoice.Say("client.card.download", $"{Installer.Size(p.Done)} / {Installer.Size(p.Total)}");
                card.Render(_feed);
            });
            var dmg = downloaded = await Download(latest.Asset, progress, _closing.Token);

            s.BusyLabel = update ? "업데이트 중" : "설치 중";
            // 원래: update ? $"{버전} 로 바꾸는 중 · 켜져 있으면 잠깐 닫힘" : $"{버전} 설치 중"
            s.BusyDetail = update ? KshVoice.Say("client.card.updating", latest.Release.VersionText) : KshVoice.Say("client.card.installing", latest.Release.VersionText);
            s.Progress = null;
            card.Render(_feed);
            bool wasRunning = IsRunning(s.Product);
            // 테마는 설치 전에 편지로 (처음 켤 때 바로 그 테마로 뜨게)
            if (themeKey != null) AppThemes.Write(s.Product, themeKey, dark);
            if (wasRunning) await CloseApp(s.Product);   // 저장하고 꺼지게 (안 꺼지면 MacApps 가 마저 끔)
            int code = await InstallPackage(s.Product, dmg, tasks);
            if (code != 0) throw new InvalidOperationException($"설치 오류 (코드 {code})");
            s.Installed = FindInstalled(s.Product);
            if (s.Installed == null) throw new InvalidOperationException("설치는 끝났는데 응용 프로그램 폴더에 없음");
            if (wasRunning) Try(() => LaunchApp(s.Installed.ExePath));   // 다시 켜지 못해도 설치는 됨
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            s.Error = update ? KshVoice.Say("client.card.updateFailed", Short(ex)) : KshVoice.Say("client.card.installFailed", Short(ex));   // 원래: (update ? "업데이트하지 못함 · " : "설치하지 못함 · ") + Short(ex)
        }
        finally
        {
            if (downloaded != null) { try { File.Delete(downloaded); } catch { } }
            s.BusyLabel = null;
            s.BusyDetail = null;
            s.Progress = null;
            _gate.Release();
            if (!_closing.IsCancellationRequested)
            {
                s.Theme = AppThemes.Read(s.Product);
                s.Running = s.Installed != null && IsRunning(s.Product);
                card.Render(_feed);
                UpdateFeedText();
            }
        }
    }

    public async Task UninstallAsync(ProductCard card)
    {
        var s = card.State;
        if (s.Busy || s.Installed is not { } installed) return;
        s.Error = null;
        s.BusyLabel = "대기 중";
        s.BusyDetail = KshVoice.Say("client.card.wait");   // 원래: "앞의 작업이 끝나면 시작"
        card.Render(_feed);
        await _gate.WaitAsync();
        try
        {
            s.BusyLabel = "제거 중";
            s.BusyDetail = KshVoice.Say("client.card.removing", s.Product.Name);   // 원래: $"{이름} 를 닫고 지우는 중"
            card.Render(_feed);
            if (IsRunning(s.Product)) await CloseApp(s.Product);
            int code = await Uninstall(s.Product, installed);
            s.Installed = FindInstalled(s.Product);
            if (s.Installed != null) s.Error = KshVoice.Say("client.card.removeCode", code);   // 원래: $"제거하지 못함 (코드 {code})"
        }
        catch (Exception ex)
        {
            s.Error = KshVoice.Say("client.card.removeFailed", Short(ex));   // 원래: "제거하지 못함 · " + Short(ex)
        }
        finally
        {
            s.BusyLabel = null;
            s.BusyDetail = null;
            _gate.Release();
            s.Running = false;
            card.Render(_feed);
            UpdateFeedText();
        }
    }

    private static string Short(Exception ex) => ex switch
    {
        HttpRequestException => KshVoice.Say("client.err.net"),   // 원래: "인터넷 연결을 확인"
        TaskCanceledException => KshVoice.Say("client.err.slow"),   // 원래: "응답이 너무 늦음"
        _ => ex.Message,
    };

    // ---------- 시트 ----------

    public void ShowSheet(SheetFrame sheet)
    {
        _sheet = sheet;
        sheet.UpdateShadow();
        SheetPresenter.Content = sheet;
        SheetLayer.IsVisible = true;
        // 살짝 커지며 나타남 (WPF 판: 투명 140ms + 크기 0.97 -> 1 180ms)
        var scale = new ScaleTransform(0.97, 0.97);
        sheet.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        sheet.RenderTransform = scale;
        if (App.SnapshotDir != null)
        {
            SheetLayer.Opacity = 1;
            scale.ScaleX = scale.ScaleY = 1;
            return;
        }
        Tween.Run(this, SheetLayer, "fade", 140, Tween.Linear, t => SheetLayer.Opacity = t);
        Tween.Run(this, scale, "grow", 180, Tween.EaseOut, t => scale.ScaleX = scale.ScaleY = Tween.Lerp(0.97, 1, t));
    }

    public void CloseSheet()
    {
        _sheet = null;
        Tween.Stop(SheetLayer, "fade");
        SheetLayer.IsVisible = false;
        SheetLayer.Opacity = 1;
        SheetPresenter.Content = null;
    }

    // 설치 옵션 (Mac: 로그인할 때 실행. Source 는 없음)
    private static IReadOnlyList<InstallOption> OptionsOf(Product p) => MacApps.Of(p).Options;

    public SheetFrame ShowInstallSheet(ProductCard card)
    {
        var s = card.State;
        var p = s.Product;
        var (release, asset) = s.Latest!.Value;
        // 원래 부제(WPF): "… · 관리자 권한 필요 없음". Mac 은 응용 프로그램 폴더에 넣음
        var sheet = new SheetFrame($"{p.Name} 설치", $"{release.VersionText} · {Installer.Size(asset.Size)} · 응용 프로그램 폴더에 넣음", 560, ProductCard.AppIcon(p.DefaultTheme));
        var toggles = new Dictionary<string, ToggleButton>();
        var options = OptionsOf(p);
        if (options.Count > 0) sheet.Body.Children.Add(SheetFrame.Section("설치 옵션"));
        foreach (var option in options)
        {
            var toggle = SheetFrame.Switch(option.Default);
            toggles[option.Task] = toggle;
            sheet.Body.Children.Add(SheetFrame.SwitchRow(option.Title, OptionNote(p, option), toggle));
        }
        // 테마: 예전에 깔았다 지운 거면 그때 고른 테마가 남아 있어서 그걸로 시작
        var current = AppThemes.Read(p);
        sheet.Body.Children.Add(SheetFrame.Section("테마", options.Count > 0 ? 14 : 0));
        var grid = new ThemeGrid(current.Theme, compact: true);
        sheet.Body.Children.Add(grid);
        var hint = SheetFrame.Note(KshVoice.Say("client.install.note"), 8);   // 원래: "설치한 뒤에도 카드의 테마 줄이나 앱 설정에서 바꿀 수 있음"
        hint.FontSize = 11;
        hint.Res(TextBlock.ForegroundProperty, "WaitingBrush");
        sheet.Body.Children.Add(hint);
        sheet.AddButton("취소", "SecondaryButton", CloseSheet);
        sheet.AddButton("설치", "PrimaryButton", () =>
        {
            CloseSheet();
            var tasks = toggles.ToDictionary(t => t.Key, t => t.Value.IsChecked == true);
            _ = InstallAsync(card, tasks, grid.Selected != current.Theme ? grid.Selected.Key : null, current.Dark);
        }, isDefault: true);
        ShowSheet(sheet);
        return sheet;
    }

    public SheetFrame ShowAppThemeSheet(ProductCard card)
    {
        var s = card.State;
        var p = s.Product;
        var current = AppThemes.Read(p);
        string Idle() => IsRunning(p) ? KshVoice.Say("client.theme.live", p.Name) : KshVoice.Say("client.theme.later", p.Name);   // 원래: $"켜져 있는 {이름} 에 바로 적용됨" : $"{이름} 를 켜면 적용됨"
        var sheet = new SheetFrame($"{p.Name} 테마", Idle(), 600, ProductCard.AppIcon(p.DefaultTheme));
        var grid = new ThemeGrid(current.Theme, compact: false);
        var dark = SheetFrame.Switch(current.Dark);
        void Apply()
        {
            AppThemes.Write(p, grid.Selected.Key, dark.IsChecked == true);
            s.Theme = AppThemes.Read(p);
            card.Render(_feed);
            _ = ConfirmAppliedAsync(card, sheet);
        }
        grid.Chosen += _ => Apply();
        sheet.Body.Children.Add(grid);
        sheet.Body.Children.Add(SheetFrame.Section("화면", 16));
        sheet.Body.Children.Add(SheetFrame.SwitchRow("다크 모드", KshVoice.Say("client.dark"), dark, _ => Apply()));   // 원래 설명: "캐릭터 그림은 그대로, 색만 어두운 원래 모습으로"
        sheet.AddButton("완료", "PrimaryButton", CloseSheet, isDefault: true);
        ShowSheet(sheet);
        return sheet;
    }

    // 켜져 있는 앱이 편지를 가져가면 "적용됨"
    private async Task ConfirmAppliedAsync(ProductCard card, SheetFrame sheet)
    {
        var p = card.State.Product;
        for (int i = 0; i < 15; i++)
        {
            await Task.Delay(100);
            if (ThemeRequest.Peek(p.ThemeApp) == null) break;
        }
        card.State.Theme = AppThemes.Read(p);
        card.Render(_feed);
        if (_sheet == sheet) sheet.Subtitle = card.State.Theme.Pending ? KshVoice.Say("client.theme.later", p.Name) : KshVoice.Say("client.theme.applied", p.Name);   // 원래: $"{이름} 를 켜면 적용됨" : $"{이름} 에 적용됨"
    }

    public SheetFrame ShowSettingsSheet()
    {
        if (_sheet != null && _sheet.TitleText == "KSH Client 설정") return _sheet;
        // 원래 부제: "이 창의 캐릭터와 색. Note, Source 테마는 각 카드의 테마 줄에서" (v3.3 캐릭터 말투, 말투 끄면 그대로)
        var sheet = new SheetFrame("KSH Client 설정", KshVoice.Say("client.settings.sub"), 600, ProductCard.AppIcon(ThemeManager.DefaultKey));
        // v3.2: 작은 얼굴 (캐릭터 말투 줄이 늘어서 큰 얼굴이면 640 높이 창에서 [완료]가 잘림)
        var grid = new ThemeGrid(ThemeManager.Current, compact: true);
        var dark = SheetFrame.Switch(ThemeManager.IsDark);
        void Save()
        {
            ClientSettings.Current.Theme = ThemeManager.Current.Key;
            ClientSettings.Current.DarkMode = ThemeManager.IsDark;
            ClientSettings.Save();
        }
        grid.Chosen += theme =>
        {
            ThemeManager.Apply(theme.Key, ThemeManager.IsDark);
            Save();
        };
        sheet.Body.Children.Add(grid);
        sheet.Body.Children.Add(SheetFrame.Section("화면", 16));
        var darkRow = SheetFrame.SwitchRow("다크 모드", KshVoice.Say("client.dark"), dark, on =>
        {
            ThemeManager.Apply(ThemeManager.Current.Key, on);
            Save();
        });
        sheet.Body.Children.Add(darkRow);
        // v3.2 캐릭터 말투: 켜져 있으면 아래 줄이 지금 캐릭터의 한 마디
        var voice = SheetFrame.Switch(KshVoice.Enabled);
        var voiceRow = SheetFrame.SwitchRow("캐릭터 말투", VoiceDetail(), voice, SetVoice);
        void SyncVoice()
        {
            voice.IsChecked = KshVoice.Enabled;
            voiceRow.Detail.Text = VoiceDetail();
            // v3.3: 이 시트에서 캐릭터를 바꾸면 부제·다크 모드 설명도 새 캐릭터 말투로
            sheet.Subtitle = KshVoice.Say("client.settings.sub");
            darkRow.Detail.Text = KshVoice.Say("client.dark");
        }
        KshVoice.Changed += SyncVoice;
        voiceRow.DetachedFromVisualTree += (_, _) => KshVoice.Changed -= SyncVoice;
        sheet.Body.Children.Add(voiceRow);
        var version = SheetFrame.Note($"{AppInfo.Name} {AppInfo.Version} · {AppInfo.BuildLine}", 14);
        version.FontSize = 11;
        version.Res(TextBlock.ForegroundProperty, "WaitingBrush");
        sheet.Body.Children.Add(version);
        sheet.AddButton("완료", "PrimaryButton", CloseSheet, isDefault: true);
        ShowSheet(sheet);
        return sheet;
    }

    // 설치 옵션 설명 (v3.3 캐릭터 말투). Mac 은 "로그인할 때 실행" 뿐
    private static string OptionNote(Product p, InstallOption o) => (p.Key, o.Task) switch
    {
        ("note", "startup") => KshVoice.Say("client.opt.startup.note"),
        ("usage", "startup") => KshVoice.Say("client.opt.startup.usage"),
        _ => o.Description,
    };

    // 제거 시트 부제: 지우지 않는 데이터 (v3.3 캐릭터 말투). 원래: p.DataNote
    private static string DataNote(Product p) => p.Key switch
    {
        "note" => KshVoice.Say("client.data.note"),
        "source" => KshVoice.Say("client.data.source"),
        "usage" => KshVoice.Say("client.data.usage"),
        "mahjong" => KshVoice.Say("client.data.mahjong"),
        _ => p.DataNote,
    };

    private static string VoiceDetail()
        => KshVoice.Enabled ? $"“{KshVoice.Sample(ThemeManager.Current.Key)}”" : "인사, 오류, 확인 글을 캐릭터 말투로";

    public void SetVoice(bool on)
    {
        KshVoice.Use(ThemeManager.Current.Key, on);
        ClientSettings.Current.Voice = on;
        ClientSettings.Save();
    }

    public SheetFrame ShowUninstallSheet(ProductCard card)
    {
        var p = card.State.Product;
        var sheet = new SheetFrame(KshVoice.Say("client.remove.ask", p.Name), DataNote(p), 460, ProductCard.AppIcon(p.DefaultTheme));   // 원래 제목: $"{p.Name} 를 제거할까?"
        // 원래: "켜져 있으면 닫고 지움. 바로가기와 시작 메뉴도 같이 없어짐" (Mac: 로그인 항목. 로그인 항목이 없는 Source 는 앞 문장만)
        var note = KshVoice.Say("client.remove.note");
        if (Platform.IsMac && OptionsOf(p).Count == 0 && note.IndexOf("로그인 항목", StringComparison.Ordinal) is > 0 and var cut) note = note[..cut].TrimEnd();
        sheet.Body.Children.Add(SheetFrame.Note(note));
        sheet.AddButton("취소", "SecondaryButton", CloseSheet, isDefault: true);
        sheet.AddButton("제거", "DangerButton", () =>
        {
            CloseSheet();
            _ = UninstallAsync(card);
        });
        ShowSheet(sheet);
        return sheet;
    }

    public SheetFrame? ShowClientUpdateSheet()
    {
        if (_clientUpdate is not { } u) return null;
        var sheet = new SheetFrame($"KSH Client {u.Release.VersionText} 로 업데이트", $"지금 {AppInfo.Version} · {Installer.Size(u.Asset.Size)} · 받은 뒤 잠깐 닫혔다가 다시 열림", 480,
            ProductCard.AppIcon(ThemeManager.DefaultKey));
        var status = SheetFrame.Note(KshVoice.Say("client.self.note"));   // 원래: "Note, Source 는 그대로. 카드에서 따로 업데이트함"
        sheet.Body.Children.Add(status);
        sheet.AddButton("나중에", "SecondaryButton", CloseSheet);
        Button? go = null;
        go = sheet.AddButton("업데이트", "PrimaryButton", async () =>
        {
            sheet.Dismissible = false;
            go!.IsEnabled = false;
            try
            {
                var dmg = await Download(u.Asset, new Progress<(long Done, long Total)>(p =>
                    status.Text = KshVoice.Say("client.card.download", $"{Installer.Size(p.Done)} / {Installer.Size(p.Total)}")), _closing.Token);
                status.Text = KshVoice.Say("client.self.opening");   // 원래: "설치 프로그램을 여는 중" (Mac: "새 버전을 여는 중")
                // 새 Client 를 응용 프로그램 폴더에 넣고, 이 창이 꺼진 뒤 새 Client 가 켜짐
                await UpdateSelf(dmg, _closing.Token);
                try { File.Delete(dmg); } catch { }
                _quitting = true;
                Close();
            }
            catch (Exception ex)
            {
                status.Text = KshVoice.Say("client.card.updateFailed", Short(ex));   // 원래: "업데이트하지 못함 · " + Short(ex)
                status.Res(TextBlock.ForegroundProperty, "HoldTextBrush");
                sheet.Dismissible = true;
                go.IsEnabled = true;
            }
        }, isDefault: true);
        ShowSheet(sheet);
        return sheet;
    }

    // ---------- 제목 줄, 키 ----------

    private void Settings_Click(object? sender, RoutedEventArgs e) => ShowSettingsSheet();
    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Close_Click(object? sender, RoutedEventArgs e) => Close();
    private void Refresh_Click(object? sender, RoutedEventArgs e) => RefreshAll();
    private void ReleasePage_Click(object? sender, RoutedEventArgs e) => OpenUrl(ReleaseFeed.ReleasesPage);

    public void RefreshAll()
    {
        RefreshLocal();
        _ = CheckReleasesAsync();
    }

    private void Window_PreviewKeyDown(object? sender, KeyEventArgs e)
    {
        bool command = (e.KeyModifiers & ~KeyModifiers.Shift) == Platform.Command;
        if (e.Key == Key.Escape && _sheet != null)
        {
            if (_sheet.Dismissible) CloseSheet();
            e.Handled = true;
        }
        else if (e.Key == Key.OemComma && command && _sheet == null)
        {
            ShowSettingsSheet();
            e.Handled = true;
        }
        else if ((e.Key == Key.F5 || (e.Key == Key.R && command)) && _sheet == null)
        {
            RefreshAll();
            e.Handled = true;
        }
    }

    private bool _quitting;

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        // 설치 중에 닫으면 받던 것이 끊기고 상태를 못 보여줌 -> 끝날 때까지 기다리게 함
        if (!_quitting && App.SnapshotDir == null && _cards.Any(c => c.State.Busy && !c.State.Waiting))
        {
            e.Cancel = true;
            var sheet = new SheetFrame(KshVoice.Say("client.busy"), KshVoice.Say("client.busy.detail"), 420);   // 원래 제목: "작업이 끝나면 닫을 수 있음"
            sheet.AddButton("확인", "PrimaryButton", CloseSheet, isDefault: true);
            ShowSheet(sheet);
            return;
        }
        _closing.Cancel();
        _feedTimer.Stop();
        if (WindowState == WindowState.Normal && App.SnapshotDir == null)
        {
            ClientSettings.Current.WindowLeft = Position.X;
            ClientSettings.Current.WindowTop = Position.Y;
            ClientSettings.Save();
        }
    }
}
