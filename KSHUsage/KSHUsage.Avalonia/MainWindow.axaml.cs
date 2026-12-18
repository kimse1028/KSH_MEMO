using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using KshUsage.Services;
using KshUsage.Views;

namespace KshUsage;

// KSH Usage 위젯 창 (Avalonia 판, WPF 판 MainWindow.xaml.cs 와 같은 동작)
//  - 켤 때: 지난번에 읽은 사용량(last-usage.json)을 바로 보여주고, 뒤에서 claude.ai 에서 새로 읽음
//  - 설정한 간격(기본 5분)마다 + 한도가 초기화되는 시각이 지나면 + 오래 숨겨 뒀다 다시 열면 새로 읽음
//  - 로그인이 풀리면 로그인 화면, 인터넷/claude.ai 문제면 지난 값을 그대로 두고 아래 줄에 이유
//  - 닫기(⌘W, Alt+F4, 숨기기)는 숨기기. 완전히 끄려면 메뉴의 종료 / ⌘Q
public partial class MainWindow : Window
{
    public static MainWindow Current { get; private set; } = null!;

    // ---------- 바깥 연결 (점검 모드가 가짜로 바꿔 끼움) ----------
    public static IUsageSource Source { get; set; } = new ClaudeSource();
    public static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    public enum Screen { Usage, Login, Settings }
    public Screen Showing { get; private set; } = Screen.Usage;
    private Screen _beforeSettings = Screen.Usage;

    private UsageSnapshot? _snapshot;
    private DateTimeOffset? _fetchedAt;
    private DateTimeOffset? _lastAttempt;
    private FetchErrorKind? _errorKind;
    private string? _errorDetail;
    private bool _busy;
    private bool _exiting;
    private bool _started;
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private readonly Dictionary<string, UsageRow> _rows = new();
    // 남은 시간 글자 + 새로고침 때 됐는지 확인 (30초 새로고침이 제때 돌게 10초마다)
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _savePosition = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly SettingsView _settings;
    // 사용자가 둔 창 위치(위쪽, 화면 픽셀). 설정처럼 긴 화면 때문에 잠깐 올린 건 여기 안 남김 -> 짧아지면 이 자리로 돌아감
    private int _homeTop;
    private bool _autoMoving;

    public TrayHost? Tray { get; set; }

    public MainWindow()
    {
        Current = this;
        InitializeComponent();
        Title = AppInfo.Name;
        ToolTip.SetTip(Face, $"{AppInfo.Name} {AppInfo.Version}\n{AppInfo.BuildLine}");
        VersionText.Text = AppInfo.Version;
        ToolTip.SetTip(VersionText, AppInfo.BuildLine);
        ToolTip.SetTip(BackButton, "돌아가기 (Esc)");
        ToolTip.SetTip(RefreshButton, $"새로고침 ({RefreshKeyText})");
        ToolTip.SetTip(SettingsButton, $"설정 · 테마 ({Platform.Shortcut(",")})");
        ToolTip.SetTip(HideButton, Platform.Words("숨기기 (알림 영역 아이콘으로 다시 열기)"));
        ToolTip.SetTip(KeyBox, "claude.ai 쿠키 sessionKey 값 (sk-ant-sid...)");
        MenuRefresh.InputGesture = RefreshKey;
        MenuSettings.InputGesture = new KeyGesture(Key.OemComma, Platform.Command);
        MenuHide.InputGesture = new KeyGesture(Key.Escape);
        CardMenu.Opening += (_, _) =>
        {
            MenuPin.IsChecked = Topmost;
            MenuRefresh.IsEnabled = UsageSettings.Current.OrganizationId != null && !_busy;
        };

        Topmost = UsageSettings.Current.Topmost;
        _settings = new SettingsView(this);
        SettingsHost.Content = _settings;

        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();
        KshVoice.Changed += OnVoiceChanged;
        ShowLoginTexts();
        _clock.Tick += (_, _) => Tick();
        _savePosition.Tick += (_, _) =>
        {
            _savePosition.Stop();
            SavePosition();
        };

        // 카드 빈 곳을 잡고 끌면 창 이동 (버튼·입력칸은 스스로 처리해서 여기 안 옴)
        Card.PointerPressed += (_, e) =>
        {
            if (e.Handled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            BeginMoveDrag(e);
        };
        UpdatePill.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            KshUpdate.OpenUpdater("usage");
        };
        KeyBox.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            await ConnectWithKeyAsync();
        };
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        PositionChanged += (_, _) =>
        {
            if (_autoMoving || !_started) return;   // KeepOnScreen 이 잠깐 올린 건 사용자 위치가 아님
            _homeTop = Position.Y;
            _savePosition.Stop();
            _savePosition.Start();
        };
        SizeChanged += (_, _) => KeepOnScreen();
        Activated += (_, _) => Window_Activated();
        Closing += Window_Closing;
        Opened += Window_Opened;

        var s = UsageSettings.Current;
        if (s.OrganizationId is { } org && UsageSettings.LoadLastUsage(org) is { } cached)
        {
            _snapshot = cached.Snapshot;
            _fetchedAt = cached.FetchedAt;
        }
        ShowScreen(s.OrganizationId == null ? Screen.Login : Screen.Usage);
    }

    // 새로고침 단축키: Windows F5, Mac ⌘R (Mac 엔 F5 가 없는 키보드가 많음)
    private static KeyGesture RefreshKey => Platform.IsMac ? new KeyGesture(Key.R, KeyModifiers.Meta) : new KeyGesture(Key.F5);
    private static string RefreshKeyText => Platform.IsMac ? "⌘R" : "F5";

    // ---------- 점검 모드용 ----------
    public UsageSnapshot? SnapshotForTest => _snapshot;
    public IReadOnlyDictionary<string, UsageRow> RowsForTest => _rows;
    public SettingsView SettingsForTest => _settings;
    public string FooterForTest => FooterRow.IsVisible ? FooterText.Text ?? "" : "";
    public string UpdatedForTest => UpdatedText.IsVisible ? UpdatedText.Text ?? "" : "";
    public string VersionForTest => VersionText.IsVisible ? VersionText.Text ?? "" : "";
    public string SummaryForTest => SummaryHeadline.Text + " / " + SummaryDetail.Text;
    public string LoginStatusForTest => LoginStatus.IsVisible ? LoginStatus.Text ?? "" : "";
    public bool UpdatePillShownForTest => UpdatePill.IsVisible;
    public void SetKeyForTest(string key) => KeyBox.Text = key;
    public Task ConnectWithKeyForTest() => ConnectWithKeyAsync();
    public Task LoginForTest() => LoginAsync();
    public void ShowKeyRowForTest() => KeyToggle_Click(this, new RoutedEventArgs());
    public string TitleForTest => TitleText.Text ?? "";
    public void GoBackForTest() => GoBack();
    public bool SpinningForTest => RefreshGlyph.Classes.Contains("spin");

    // Avalonia 는 Hide() 뒤 Show() 할 때마다 Opened 를 다시 부름. 처음 한 번만
    private void Window_Opened(object? sender, EventArgs e)
    {
        if (_started) return;
        PlaceAtStart();
        _started = true;
        if (App.SnapshotDir != null)
        {
            _ = Snapshot.RunAsync(this);
            return;
        }
        _clock.Start();
        if (!Source.Available) ShowRuntimeMissing();
        else if (UsageSettings.Current.OrganizationId != null) _ = RefreshAsync();
        _ = CheckForUpdateAsync();
    }

    private void Window_Activated()
    {
        if (App.SnapshotDir != null || !_started) return;
        // 한참 숨겨 뒀다 다시 열면 바로 새로 읽음 (정해진 간격을 기다리지 않음)
        if (Showing == Screen.Usage && _lastAttempt is { } last && Now() - last > TimeSpan.FromMinutes(1)) _ = RefreshAsync();
    }

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (App.SnapshotDir != null) return;
        bool quitting = _exiting || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (Tray != null && !quitting)
        {
            e.Cancel = true;   // ⌘W·Alt+F4 도 숨기기 (KSH Note 와 같음)
            HideToTray();
            return;
        }
        _exiting = true;
        SavePosition();
        _clock.Stop();
        Tray?.Dispose();
        Tray = null;
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        bool command = (e.KeyModifiers & Platform.Command) != 0;
        if (e.Key == Key.Escape)
        {
            if (Showing == Screen.Settings) GoBack();
            else HideToTray();
            e.Handled = true;
        }
        else if (e.Key == Key.F5 || (command && e.Key == Key.R))
        {
            _ = RefreshAsync(userAsked: true);
            e.Handled = true;
        }
        else if (command && e.Key == Key.OemComma)
        {
            ToggleSettings();
            e.Handled = true;
        }
        else if (command && e.Key == Key.W)
        {
            HideToTray();
            e.Handled = true;
        }
    }

    // ===================== 화면 =====================

    public void ShowScreen(Screen screen)
    {
        if (screen == Screen.Settings && Showing != Screen.Settings)
        {
            _beforeSettings = Showing;
            _settings.ShowPage(themes: false);   // 설정은 늘 첫 화면부터
        }
        Showing = screen;
        UsagePanel.IsVisible = screen == Screen.Usage;
        LoginPanel.IsVisible = screen == Screen.Login;
        SettingsHost.IsVisible = screen == Screen.Settings;
        BackButton.IsVisible = screen == Screen.Settings;
        Face.IsVisible = screen != Screen.Settings;
        TitleText.Text = screen == Screen.Settings ? _settings.PageTitle : AppInfo.Name;
        TitleText.Margin = new Thickness(screen == Screen.Settings ? 2 : 8, 0, 0, 0);
        ShowTitleExtras();
        RefreshButton.IsVisible = screen == Screen.Usage;
        SettingsButton.IsVisible = screen != Screen.Settings;
        // 사용량 화면에서만 뒤에 SD (로그인 화면엔 가운데 큰 SD, 설정은 얼굴이 많아서 뺌)
        Watermark.IsVisible = screen == Screen.Usage;
        if (screen == Screen.Settings) _settings.Render();
        if (screen == Screen.Usage) RenderUsage();
        if (screen == Screen.Login)
        {
            Tray?.UpdateTooltip(null);   // 사용량을 모르니 % 아이콘도 숨김
            KeyToggle.IsVisible = Source.Available;
            if (!Source.Available)
            {
                KeyRow.IsVisible = false;
                LoginStatus.Text = RuntimeMissingText;
                LoginStatus.Res(TextBlock.ForegroundProperty, "HoldTextBrush");
                LoginStatus.IsVisible = true;
            }
        }
    }

    private void ToggleSettings()
    {
        if (Showing == Screen.Settings) ShowScreen(_beforeSettings);
        else ShowScreen(Screen.Settings);
        ShowWidget();
    }

    private void Settings_Click(object? sender, RoutedEventArgs e) => ToggleSettings();
    private void Back_Click(object? sender, RoutedEventArgs e) => GoBack();

    // 뒤로: 테마 화면 -> 설정 -> 원래 화면
    private void GoBack()
    {
        if (Showing == Screen.Settings && _settings.OnThemePage) _settings.ShowPage(themes: false);
        else ShowScreen(_beforeSettings);
    }

    public void SettingsPageChanged()
    {
        if (Showing == Screen.Settings) TitleText.Text = _settings.PageTitle;
    }

    public void ShowSettings()
    {
        if (Showing != Screen.Settings) ShowScreen(Screen.Settings);
        ShowWidget();
    }

    public void RenderUsage()
    {
        var now = Now();
        var snap = _snapshot;

        // ----- 요약 -----
        if (snap != null && UsageMath.Summary(snap, now) is { } sum)
        {
            (SummaryHeadline.Text, SummaryDetail.Text) = sum.Kind switch
            {
                PaceKind.Maxed => (KshVoice.Say("usage.maxed.title", sum.Subject),
                    sum.When != null ? KshVoice.Say("usage.maxed.detail", sum.When, sum.Left) : sum.Detail),
                PaceKind.Tight => (KshVoice.Say("usage.tight.title", sum.Subject), KshVoice.Say("usage.tight.detail", sum.When)),
                _ => (KshVoice.Say("usage.ok.title"), sum.Day != null ? KshVoice.Say("usage.ok.detail", sum.Day) : KshVoice.Say("usage.ok.detail.free")),
            };
            SummaryDot.Res(Avalonia.Controls.Shapes.Shape.FillProperty, sum.Level switch
            {
                UsageLevel.Danger => "HoldBrush",
                UsageLevel.Warn => "ProgressBrush",
                _ => "DoneBrush",
            });
            SummaryBlock.IsVisible = true;
        }
        else if (snap == null)
        {
            SummaryHeadline.Text = KshVoice.Say(_errorKind == null ? "usage.loading.title" : "usage.failed.title");
            SummaryDetail.Text = KshVoice.Say(_errorKind == null ? "usage.loading.detail" : "usage.failed.detail");
            SummaryDot.Res(Avalonia.Controls.Shapes.Shape.FillProperty, "WaitingBrush");
            SummaryBlock.IsVisible = true;
        }
        else
        {
            SummaryBlock.IsVisible = false;
        }

        // ----- 줄 -----
        var used = new HashSet<string>();
        MainRows.Children.Clear();
        ModelRows.Children.Clear();
        if (snap != null)
        {
            foreach (var limit in snap.Limits)
            {
                var row = Row(limit.Key);
                row.Show(limit, now);
                (limit.Kind == LimitKind.Model ? ModelRows : MainRows).Children.Add(row);
                used.Add(limit.Key);
            }
            if (snap.Extra is { Enabled: true } extra)
            {
                var row = Row("extra_usage");
                row.ShowExtra(extra);
                ModelRows.Children.Add(row);
                used.Add("extra_usage");
            }
        }
        foreach (var key in _rows.Keys.Where(k => !used.Contains(k)).ToList()) _rows.Remove(key);
        ModelBlock.IsVisible = ModelRows.Children.Count > 0;
        ModelLine.IsVisible = MainRows.Children.Count > 0;

        // ----- 머리 오른쪽: 언제 읽었는지 -----
        UpdatedText.Text = _fetchedAt is { } fetched ? $"{KoreanFormat.Ago(now - fetched)} 업데이트" : "";
        ToolTip.SetTip(UpdatedText, _fetchedAt is { } at
            ? at.LocalDateTime.ToString("M월 d일 HH:mm:ss") + $" · {KoreanFormat.Every(UsageSettings.Current.RefreshSeconds ?? UsageSettings.DefaultRefreshSeconds)}마다"
            : null);

        // ----- 아래 줄: 못 읽었을 때만 -----
        FooterAction.IsVisible = false;
        FooterRow.IsVisible = _errorKind != null;
        if (_errorKind is { } kind)
        {
            var (text, action) = kind switch
            {
                FetchErrorKind.Network => (KshVoice.Say("usage.err.network"), "다시"),
                FetchErrorKind.RateLimited => (KshVoice.Say("usage.err.rate"), null),
                FetchErrorKind.Blocked => (KshVoice.Say("usage.err.blocked"), "로그인 창"),
                FetchErrorKind.NoOrganization => (KshVoice.Say("usage.err.noorg"), "로그인"),
                _ => (KshVoice.Say("usage.err.other"), "다시"),
            };
            FooterText.Text = text;
            FooterText.Res(TextBlock.ForegroundProperty, "HoldTextBrush");
            ToolTip.SetTip(FooterText, _errorDetail);
            if (action != null)
            {
                FooterAction.Content = action;
                FooterAction.IsVisible = true;
            }
        }
        Tray?.UpdateTooltip(snap);
    }

    private UsageRow Row(string key)
    {
        if (!_rows.TryGetValue(key, out var row))
        {
            row = new UsageRow { Margin = new Thickness(0, 0, 0, 16) };
            _rows[key] = row;
        }
        return row;
    }

    // ===================== 읽기 =====================

    private TimeSpan Interval => _errorKind switch
    {
        FetchErrorKind.Network => TimeSpan.FromMinutes(1),
        // 너무 자주 물었다(429)면 짧은 간격이어도 3분은 쉼, 막혔으면 5분 넘게
        FetchErrorKind.RateLimited => Max(TimeSpan.FromMinutes(3), UsageSettings.Current.RefreshInterval),
        FetchErrorKind.Blocked or FetchErrorKind.BadResponse => Max(TimeSpan.FromMinutes(5), UsageSettings.Current.RefreshInterval * 2),
        _ => UsageSettings.Current.RefreshInterval,
    };

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    private void Tick()
    {
        var now = Now();
        if (Showing == Screen.Usage) RenderUsage();
        if (UsageSettings.Current.OrganizationId != null && Showing != Screen.Login && !_busy)
        {
            bool due = _lastAttempt is not { } last || now - last >= Interval;
            // 초기화 시각이 지났는데 그 전에 읽은 값이면 (20초 여유 뒤) 바로 다시
            if (!due && _snapshot != null && _fetchedAt is { } f && _errorKind == null)
                due = _snapshot.Limits.Any(l => l.ResetsAt is { } r && r > f && now - r > TimeSpan.FromSeconds(20));
            if (due) _ = RefreshAsync();
        }
        if (DateTime.Now - _lastUpdateCheck > TimeSpan.FromHours(12)) _ = CheckForUpdateAsync();
    }

    public async Task RefreshAsync(bool userAsked = false)
    {
        if (_busy || UsageSettings.Current.OrganizationId is not { } org) return;
        if (!Source.Available)
        {
            ShowRuntimeMissing();
            return;
        }
        _busy = true;
        _lastAttempt = Now();
        RefreshGlyph.Classes.Add("spin");
        if (_snapshot == null) RenderUsage();
        try
        {
            var (snapshot, body) = await Source.UsageAsync(org, CancellationToken.None);
            _snapshot = snapshot;
            _fetchedAt = Now();
            _errorKind = null;
            _errorDetail = null;
            UsageSettings.SaveLastUsage(org, body, _fetchedAt.Value);
            CheckAlerts(snapshot);
        }
        catch (UsageFetchException ex) when (ex.Kind == FetchErrorKind.SignedOut)
        {
            _errorKind = null;
            ShowLoginNeeded(KshVoice.Say("usage.login.expired"));
        }
        catch (UsageFetchException ex)
        {
            _errorKind = ex.Kind;
            _errorDetail = ex.Message;
        }
        catch (Exception ex)
        {
            _errorKind = FetchErrorKind.BadResponse;
            _errorDetail = ex.Message;
        }
        finally
        {
            _busy = false;
            RefreshGlyph.Classes.Remove("spin");
            if (RefreshGlyph.RenderTransform is Avalonia.Media.RotateTransform spin) spin.Angle = 0;
            if (Showing == Screen.Usage) RenderUsage();
            // 설정 화면에 둔 채 숨겨도 메뉴 막대 글자·% 아이콘은 새 값으로
            else if (Showing == Screen.Settings) Tray?.UpdateTooltip(_snapshot);
        }
    }

    private void Refresh_Click(object? sender, RoutedEventArgs e) => _ = RefreshAsync(userAsked: true);

    private async void FooterAction_Click(object? sender, RoutedEventArgs e)
    {
        switch (_errorKind)
        {
            case FetchErrorKind.Blocked:
                // 로그인 창을 열면 사람이 Cloudflare 확인을 통과 -> 그 쿠키로 다음 읽기가 됨
                await LoginAsync();
                break;
            case FetchErrorKind.NoOrganization:
                ShowLoginNeeded(null);
                break;
            default:
                await RefreshAsync(userAsked: true);
                break;
        }
    }

    // 75% / 90% 를 넘으면 알림 (같은 창에서 같은 단계는 한 번만, 초기화되면 다시)
    private void CheckAlerts(UsageSnapshot snapshot)
    {
        var s = UsageSettings.Current;
        bool changed = false;
        foreach (var limit in snapshot.Limits)
        {
            var level = UsageMath.Level(limit.Percent);
            var stamp = limit.ResetsAt?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm") ?? "";
            var previous = UsageLevel.Normal;
            if (s.Alerted.TryGetValue(limit.Key, out var record) && record.Split('|') is [var st, var lv] && st == stamp && int.TryParse(lv, out var n))
                previous = (UsageLevel)n;
            if (level > previous && s.Alerts)
            {
                var when = limit.ResetsAt is { } r ? $"{KoreanFormat.When(r, Now())} 초기화 · {KoreanFormat.Span(r - Now())} 남음" : "";
                Tray?.ShowHint($"{limit.Label} {KoreanFormat.Percent(limit.Percent)}",
                    KshVoice.Say(level == UsageLevel.Danger ? "usage.alert.danger" : "usage.alert.warn", when));
            }
            var next = $"{stamp}|{(int)(level > previous ? level : previous)}";
            if (record != next)
            {
                s.Alerted[limit.Key] = next;
                changed = true;
            }
        }
        if (changed) UsageSettings.Save();
    }

    // ===================== 로그인 =====================

    private void ShowLoginNeeded(string? message)
    {
        LoginStatus.Text = message ?? "";
        LoginStatus.Res(TextBlock.ForegroundProperty, "HoldTextBrush");
        LoginStatus.IsVisible = !string.IsNullOrEmpty(message);
        ShowScreen(Screen.Login);
    }

    // 로그인 창(웹 엔진)을 못 쓸 때. 공용 대사표 글은 Windows WebView2 안내라 Mac·Linux 는 따로
    private static string RuntimeMissingText => OperatingSystem.IsWindows()
        ? KshVoice.Say("usage.login.runtime")
        : "이 컴퓨터에선 claude.ai 로그인 창을 못 띄움\n세션 키로 연결해 줘";

    private void ShowLoginTexts()
    {
        LoginIntro.Text = KshVoice.Say("usage.login.intro");
        // "로그인 정보는 이 PC 에만 남음" -> Mac 은 "이 Mac"
        LoginPrivacy.Text = Platform.IsMac ? KshVoice.Say("usage.login.privacy").Replace("이 PC", "이 Mac") : KshVoice.Say("usage.login.privacy");
    }

    private void ShowRuntimeMissing() => ShowLoginNeeded(RuntimeMissingText);

    private async void Login_Click(object? sender, RoutedEventArgs e) => await LoginAsync();

    private async Task LoginAsync()
    {
        if (!Source.Available)
        {
            if (OperatingSystem.IsWindows()) KshUi.OpenUrl("https://developer.microsoft.com/microsoft-edge/webview2/");
            else ShowRuntimeMissing();
            return;
        }
        LoginButton.IsEnabled = false;
        try
        {
            if (!await Source.LoginAsync(this))
            {
                if (Showing == Screen.Login) LoginStatus.IsVisible = false;
                return;
            }
            await ConnectAsync();
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private void KeyToggle_Click(object? sender, RoutedEventArgs e)
    {
        KeyRow.IsVisible = !KeyRow.IsVisible;
        if (KeyRow.IsVisible) KeyBox.Focus();
    }

    private async void KeyConnect_Click(object? sender, RoutedEventArgs e) => await ConnectWithKeyAsync();

    private async Task ConnectWithKeyAsync()
    {
        var key = (KeyBox.Text ?? "").Trim();
        if (key.Length < 20)
        {
            ShowLoginNeeded(KshVoice.Say("usage.login.key"));
            return;
        }
        await Source.UseSessionKeyAsync(key);
        KeyBox.Text = "";
        await ConnectAsync();
    }

    // 로그인 뒤: 조직 목록 -> 기본 조직 고르기 -> 사용량 읽기
    private async Task ConnectAsync()
    {
        LoginButton.IsEnabled = false;
        LoginStatus.Text = KshVoice.Say("usage.login.connecting");
        LoginStatus.Res(TextBlock.ForegroundProperty, "MutedBrush");
        LoginStatus.IsVisible = true;
        try
        {
            var orgs = await Source.OrganizationsAsync(CancellationToken.None);
            var s = UsageSettings.Current;
            var pick = UsageParser.PickDefault(orgs, s.OrganizationId)
                       ?? throw new UsageFetchException(FetchErrorKind.NoOrganization, "채팅을 쓰는 Claude 계정이 없음");
            if (pick.Id != s.OrganizationId)
            {
                _snapshot = null;
                _fetchedAt = null;
                UsageSettings.ForgetLastUsage();
            }
            s.Organizations = orgs.Select(o => new UsageSettings.SavedOrganization { Id = o.Id, Name = o.Name, IsTeam = o.IsTeam, Plan = o.Plan }).ToList();
            s.OrganizationId = pick.Id;
            UsageSettings.Save();
            LoginStatus.IsVisible = false;
            _errorKind = null;
            ShowScreen(Screen.Usage);
            await RefreshAsync(userAsked: true);
        }
        catch (UsageFetchException ex)
        {
            LoginStatus.Res(TextBlock.ForegroundProperty, "HoldTextBrush");
            LoginStatus.Text = ex.Kind switch
            {
                FetchErrorKind.SignedOut => KshVoice.Say("usage.login.signedOut"),
                FetchErrorKind.Blocked => KshVoice.Say("usage.login.blocked"),
                FetchErrorKind.Network => KshVoice.Say("usage.err.network"),
                FetchErrorKind.RateLimited => KshVoice.Say("usage.login.rate"),
                FetchErrorKind.NoOrganization => KshVoice.Say("usage.login.noorg"),
                _ => KshVoice.Say("usage.login.other", ex.Message),
            };
            ShowScreen(Screen.Login);
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    public async Task SignOutAsync()
    {
        try { await Source.SignOutAsync(); } catch { }
        var s = UsageSettings.Current;
        s.OrganizationId = null;
        s.Organizations.Clear();
        s.Alerted.Clear();
        UsageSettings.Save();
        UsageSettings.ForgetLastUsage();
        _snapshot = null;
        _fetchedAt = null;
        _errorKind = null;
        ShowLoginNeeded(null);
    }

    public void PickOrganization(string id)
    {
        var s = UsageSettings.Current;
        if (s.Organizations.All(o => o.Id != id)) return;
        s.OrganizationId = id;
        s.Alerted.Clear();
        UsageSettings.Save();
        UsageSettings.ForgetLastUsage();
        _snapshot = null;
        _fetchedAt = null;
        _errorKind = null;
        ShowScreen(Screen.Usage);
        _ = RefreshAsync(userAsked: true);
    }

    // ===================== 설정 =====================

    public void SetTheme(string key, bool dark)
    {
        ThemeManager.Apply(key, dark);
        var s = UsageSettings.Current;
        s.Theme = ThemeManager.Current.Key;
        s.DarkMode = ThemeManager.IsDark;
        UsageSettings.Save();
        if (Showing == Screen.Settings) _settings.Render();
    }

    // KSH Client 가 보낸 테마 편지 (Shared/ThemeRequest.cs)
    public void ApplyThemeLetter(ThemeRequest.Letter letter) => SetTheme(letter.Theme ?? ThemeManager.Current.Key, letter.DarkMode);

    public void SetPinned(bool pinned)
    {
        Topmost = pinned;
        UsageSettings.Current.Topmost = pinned;
        UsageSettings.Save();
        if (Showing == Screen.Settings) _settings.Render();
    }

    public void SetRefreshSeconds(int seconds)
    {
        UsageSettings.Current.RefreshSeconds = seconds;
        UsageSettings.Save();
    }

    public void SetVoice(bool on)
    {
        UsageSettings.Current.Voice = on;
        UsageSettings.Save();
        KshVoice.Use(ThemeManager.Current.Key, on);
        if (Showing == Screen.Settings) _settings.Render();
    }

    private void OnVoiceChanged()
    {
        ShowLoginTexts();
        if (!_started) return;
        RenderUsage();
    }

    // 메뉴 막대(알림 영역) % 아이콘 켜고 끄기
    public void SetTrayPercent(bool on)
    {
        UsageSettings.Current.TrayPercent = on;
        UsageSettings.Save();
        Tray?.UpdateBadges(Showing == Screen.Login ? null : _snapshot);
    }

    private void OnThemeChanged()
    {
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(ThemePalette.IconUri(ThemeManager.Current))); }
        catch { /* 아이콘을 못 읽어도 창은 그대로 */ }
        ShadowLayer.BoxShadow = Avalonia.Media.BoxShadows.Parse(ThemeManager.IsDark ? "0 3 22 0 #6B000000" : "0 3 22 0 #29000000");
        Tray?.UpdateIcon();
    }

    private void MenuPin_Click(object? sender, RoutedEventArgs e) => SetPinned(!Topmost);

    // ===================== 업데이트 =====================

    // Windows 는 설치 파일, Mac 은 dmg 가 올라온 릴리스만 새 버전으로
    private static string UpdatePrefix => OperatingSystem.IsMacOS() ? "KSHUsage-mac" : "KSHUsage";

    private async Task CheckForUpdateAsync()
    {
        _lastUpdateCheck = DateTime.Now;
        var latest = await KshUpdate.CheckAsync(UpdatePrefix, AppInfo.Version);
        ShowUpdate(latest);
        if (latest != null && KshUpdate.FirstNotice(UpdatePrefix, latest))
            Tray?.ShowHint(KshVoice.Say("update.title", $"KSH Usage {latest}"), Platform.Words(KshVoice.Say("usage.update.hint")));
    }

    public void ShowUpdate(string? version)
    {
        UpdatePill.IsVisible = version != null;
        ShowTitleExtras();
        UpdateText.Text = version != null ? $"{version} 업데이트" : "";
        ToolTip.SetTip(UpdatePill, version != null
            ? $"지금 {AppInfo.Version} · {(KshUpdate.ClientExe() != null ? "KSH Client 에서 업데이트" : "릴리스 페이지에서 받기")}"
            : null);
    }

    // 머리의 버전(설정 화면·새 버전 알약이 있으면 숨김)과 "방금 업데이트"(사용량 화면만)
    private void ShowTitleExtras()
    {
        VersionText.IsVisible = Showing != Screen.Settings && !UpdatePill.IsVisible;
        UpdatedText.IsVisible = Showing == Screen.Usage;
    }

    // ===================== 창 =====================

    public void ShowWidget()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public void HideToTray()
    {
        if (App.SnapshotDir != null) return;
        SavePosition();
        Hide();
    }

    public void ToggleWidget()
    {
        if (IsVisible && WindowState != WindowState.Minimized) HideToTray();
        else ShowWidget();
    }

    private void Hide_Click(object? sender, RoutedEventArgs e) => HideToTray();
    private void Exit_Click(object? sender, RoutedEventArgs e) => ExitApp();

    public void PrepareExit() => _exiting = true;

    public void ExitApp()
    {
        if (_exiting && !IsVisible && Tray == null) return;
        _exiting = true;
        SavePosition();
        _clock.Stop();
        Tray?.Dispose();
        Tray = null;
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }

    private double Scale => DesktopScaling > 0 ? DesktopScaling : 1;

    // 저장된 자리(논리 단위, WPF 판과 같은 값)로. 없거나 화면 밖이면 화면 오른쪽 위
    private void PlaceAtStart()
    {
        var s = UsageSettings.Current;
        double k = Scale;
        _autoMoving = true;
        try
        {
            if (s.WindowLeft is double l && s.WindowTop is double t
                && new PixelPoint((int)Math.Round(l * k), (int)Math.Round(t * k)) is var saved && KshUi.OnSomeScreen(this, saved))
            {
                Position = saved;
            }
            else
            {
                // 처음엔 화면 오른쪽 위 (카드가 가장자리에서 12 떨어지게, 16 은 그림자 자리)
                var area = KshUi.WorkArea(this);
                Position = new PixelPoint(area.Right - (int)Math.Round((Width - 16 + 12) * k), area.Y + (int)Math.Round((12 - 16) * k));
            }
            _homeTop = Position.Y;
        }
        finally
        {
            _autoMoving = false;
        }
    }

    private void SavePosition()
    {
        if (App.SnapshotDir != null || WindowState != WindowState.Normal || !_started) return;
        var s = UsageSettings.Current;
        s.WindowLeft = Math.Round(Position.X / Scale, 1);
        s.WindowTop = Math.Round(_homeTop / Scale, 1);   // 설정 때문에 잠깐 올라간 자리가 아니라 사용자가 둔 자리
        UsageSettings.Save();
    }

    // 설정을 열어 카드가 길어지면 화면 아래로 나가지 않게 위로 올림. 다시 짧아지면 사용자가 둔 자리(_homeTop)로
    private void KeepOnScreen()
    {
        if (!_started) return;
        var area = KshUi.WorkArea(this);
        double k = Scale;
        int height = (int)Math.Round(Bounds.Height * k);
        int shadow = (int)Math.Round(16 * k);
        int top = _homeTop;
        if (top + height - shadow > area.Bottom - (int)(4 * k))
            top = Math.Max(area.Y - (int)(12 * k), area.Bottom - (int)(4 * k) - height + shadow);
        if (top == Position.Y) return;
        _autoMoving = true;
        try { Position = new PixelPoint(Position.X, top); }
        finally { _autoMoving = false; }
    }

    // 점검 모드용: 사용자가 창을 이 위치에 둔 것처럼
    public void MoveForTest(int left, int top)
    {
        _autoMoving = true;
        Position = new PixelPoint(left, top);
        _autoMoving = false;
        _homeTop = top;
    }
    public int HomeTopForTest => _homeTop;
    public void KeepOnScreenForTest() => KeepOnScreen();
}
