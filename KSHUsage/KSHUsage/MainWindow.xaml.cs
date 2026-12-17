using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KshUsage.Services;
using KshUsage.Views;

namespace KshUsage;

// KSH Usage 위젯 창.
//  - 켤 때: 지난번에 읽은 사용량(last-usage.json)을 바로 보여주고, 뒤에서 claude.ai 에서 새로 읽음
//  - 설정한 간격(기본 5분)마다 + 한도가 초기화되는 시각이 지나면 + 오래 숨겨 뒀다 다시 열면 새로 읽음
//  - 로그인이 풀리면 로그인 화면, 인터넷/claude.ai 문제면 지난 값을 그대로 두고 아래 줄에 이유
//  - 닫기(Alt+F4, 숨기기)는 알림 영역으로 숨기기. 완전히 끄려면 알림 영역 메뉴나 오른쪽 클릭 메뉴의 종료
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
    private DateTime _lastUpdateCheck = DateTime.MinValue;
    private readonly Dictionary<string, UsageRow> _rows = new();
    // 남은 시간 글자 + 새로고침 때 됐는지 확인. 30초 새로고침이 제때 돌게 10초마다 (원래: TimeSpan.FromSeconds(30))
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _savePosition = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly DoubleAnimation _spin = new(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
    private readonly SettingsView _settings;
    // 사용자가 둔 창 위치(위쪽). 설정처럼 긴 화면 때문에 화면 아래로 넘쳐 잠깐 올린 건 여기 안 남김 -> 짧아지면 이 자리로 돌아감
    private double _homeTop;
    private bool _autoMoving;

    public TrayHost? Tray { get; set; }

    public MainWindow()
    {
        Current = this;
        InitializeComponent();
        Title = AppInfo.Name;
        Face.ToolTip = $"{AppInfo.Name} {AppInfo.Version}\n{AppInfo.BuildLine}";
        VersionText.Text = AppInfo.Version;
        VersionText.ToolTip = AppInfo.BuildLine;

        var s = UsageSettings.Current;
        Topmost = s.Topmost;
        if (s.WindowLeft is double l && s.WindowTop is double t && IsOnScreen(l, t))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = l;
            Top = t;
        }
        else
        {
            // 처음엔 화면 오른쪽 위 (카드가 가장자리에서 12 떨어지게, 16 은 그림자 자리)
            var area = SystemParameters.WorkArea;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.Right - Width + 16 - 12;
            Top = area.Top - 16 + 12;
        }
        _homeTop = Top;

        _settings = new SettingsView(this);
        SettingsHost.Content = _settings;
        CardRoot.SizeChanged += (_, e) => CardRoot.Clip = new RectangleGeometry(new Rect(e.NewSize), 15, 15);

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

        if (s.OrganizationId is { } org && UsageSettings.LoadLastUsage(org) is { } cached)
        {
            _snapshot = cached.Snapshot;
            _fetchedAt = cached.FetchedAt;
        }
        ShowScreen(s.OrganizationId == null ? Screen.Login : Screen.Usage);
    }

    // ---------- 점검 모드용 ----------
    public UsageSnapshot? SnapshotForTest => _snapshot;
    public IReadOnlyDictionary<string, UsageRow> RowsForTest => _rows;
    public SettingsView SettingsForTest => _settings;
    public string FooterForTest => FooterRow.Visibility == Visibility.Visible ? FooterText.Text : "";
    public string UpdatedForTest => UpdatedText.Visibility == Visibility.Visible ? UpdatedText.Text : "";
    public string VersionForTest => VersionText.Visibility == Visibility.Visible ? VersionText.Text : "";
    public string SummaryForTest => SummaryHeadline.Text + " / " + SummaryDetail.Text;
    public string LoginStatusForTest => LoginStatus.Visibility == Visibility.Visible ? LoginStatus.Text : "";
    public bool UpdatePillShownForTest => UpdatePill.Visibility == Visibility.Visible;
    public void SetKeyForTest(string key) => KeyBox.Password = key;
    public Task ConnectWithKeyForTest() => ConnectWithKeyAsync();
    public Task LoginForTest() => LoginAsync();
    public void ShowKeyRowForTest() => KeyToggle_Click(this, new RoutedEventArgs());
    public string TitleForTest => TitleText.Text;
    public void GoBackForTest() => GoBack();

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        if (App.SnapshotDir is { } dir)
        {
            _ = Snapshot.RunAsync(this, dir);
            return;
        }
        _clock.Start();
        if (!Source.Available) ShowRuntimeMissing();
        else if (UsageSettings.Current.OrganizationId != null) _ = RefreshAsync();
        _ = CheckForUpdateAsync();
    }

    private void Window_Activated(object? sender, EventArgs e)
    {
        if (App.SnapshotDir != null) return;
        // 한참 숨겨 뒀다 다시 열면 바로 새로 읽음 (정해진 간격을 기다리지 않음)
        if (Showing == Screen.Usage && _lastAttempt is { } last && Now() - last > TimeSpan.FromMinutes(1)) _ = RefreshAsync();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (_exiting || App.SnapshotDir != null) return;
        e.Cancel = true;   // Alt+F4 도 숨기기 (KSH Note 와 같음)
        HideToTray();
    }

    private void Window_LocationChanged(object? sender, EventArgs e)
    {
        if (_autoMoving) return;   // KeepOnScreen 이 잠깐 올린 건 사용자 위치가 아님
        _homeTop = Top;
        _savePosition.Stop();
        _savePosition.Start();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => KeepOnScreen();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.Escape)
        {
            if (Showing == Screen.Settings) GoBack();
            else HideToTray();
            e.Handled = true;
        }
        else if (e.Key == Key.F5)
        {
            _ = RefreshAsync(userAsked: true);
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.OemComma)
        {
            ToggleSettings();
            e.Handled = true;
        }
    }

    // 카드 빈 곳을 잡고 끌면 창 이동. 누르는 것(손 모양 커서)은 빼고
    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d != null && d != Card; d = VisualTreeHelper.GetParent(d) ?? LogicalTreeHelper.GetParent(d))
            if (d is FrameworkElement fe && (fe.Cursor == Cursors.Hand || fe is TextBoxBase or PasswordBox)) return;
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    // ===================== 화면 =====================

    public void ShowScreen(Screen screen)
    {
        if (screen == Screen.Settings && Showing != Screen.Settings)
        {
            _beforeSettings = Showing;
            _settings.ShowPage(themes: false);   // 설정은 늘 첫 화면부터 (테마 안쪽 화면은 "테마" 줄을 눌러야)
        }
        Showing = screen;
        UsagePanel.Visibility = screen == Screen.Usage ? Visibility.Visible : Visibility.Collapsed;
        LoginPanel.Visibility = screen == Screen.Login ? Visibility.Visible : Visibility.Collapsed;
        SettingsHost.Visibility = screen == Screen.Settings ? Visibility.Visible : Visibility.Collapsed;
        BackButton.Visibility = screen == Screen.Settings ? Visibility.Visible : Visibility.Collapsed;
        Face.Visibility = screen == Screen.Settings ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Text = screen == Screen.Settings ? _settings.PageTitle : AppInfo.Name;
        TitleText.Margin = new Thickness(screen == Screen.Settings ? 2 : 8, 0, 0, 0);
        ShowTitleExtras();
        RefreshButton.Visibility = screen == Screen.Usage ? Visibility.Visible : Visibility.Collapsed;
        SettingsButton.Visibility = screen == Screen.Settings ? Visibility.Collapsed : Visibility.Visible;
        // 사용량 화면에서만 뒤에 SD (로그인 화면엔 가운데 큰 SD, 설정은 얼굴이 많아서 뺌)
        Watermark.Visibility = screen == Screen.Usage ? Visibility.Visible : Visibility.Collapsed;
        if (screen == Screen.Settings) _settings.Render();
        if (screen == Screen.Usage) RenderUsage();
        if (screen == Screen.Login)
        {
            Tray?.UpdateTooltip(null);   // 사용량을 모르니 알림 영역 % 아이콘도 숨김
            LoginButton.Content = Source.Available ? "claude.ai 로그인" : "WebView2 설치";
            // 세션 키 연결도 WebView2 로 읽으니 런타임이 없으면 숨기고 설치 안내만
            KeyToggle.Visibility = Source.Available ? Visibility.Visible : Visibility.Collapsed;
            if (!Source.Available)
            {
                KeyRow.Visibility = Visibility.Collapsed;
                LoginStatus.Text = RuntimeMissingText;
                LoginStatus.SetResourceReference(TextBlock.ForegroundProperty, "HoldTextBrush");
                LoginStatus.Visibility = Visibility.Visible;
            }
        }
    }

    private void ToggleSettings()
    {
        if (Showing == Screen.Settings) ShowScreen(_beforeSettings);
        else ShowScreen(Screen.Settings);
        ShowWidget();
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => ToggleSettings();
    private void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    // 뒤로: 테마 화면 -> 설정 -> 원래 화면
    private void GoBack()
    {
        if (Showing == Screen.Settings && _settings.OnThemePage) _settings.ShowPage(themes: false);
        else ShowScreen(_beforeSettings);
    }

    // 설정 안에서 테마 화면을 열고 닫을 때 (SettingsView 가 부름)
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
            // 3.2: 캐릭터 말투 (끄면 sum.Headline / sum.Detail 과 같은 글자)
            (SummaryHeadline.Text, SummaryDetail.Text) = sum.Kind switch
            {
                PaceKind.Maxed => (KshVoice.Say("usage.maxed.title", sum.Subject),
                    sum.When != null ? KshVoice.Say("usage.maxed.detail", sum.When, sum.Left) : sum.Detail),
                PaceKind.Tight => (KshVoice.Say("usage.tight.title", sum.Subject), KshVoice.Say("usage.tight.detail", sum.When)),
                _ => (KshVoice.Say("usage.ok.title"), sum.Day != null ? KshVoice.Say("usage.ok.detail", sum.Day) : KshVoice.Say("usage.ok.detail.free")),
            };
            SummaryDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, sum.Level switch
            {
                UsageLevel.Danger => "HoldBrush",
                UsageLevel.Warn => "ProgressBrush",
                _ => "DoneBrush",
            });
            SummaryBlock.Visibility = Visibility.Visible;
        }
        else if (snap == null)
        {
            SummaryHeadline.Text = KshVoice.Say(_errorKind == null ? "usage.loading.title" : "usage.failed.title");
            SummaryDetail.Text = KshVoice.Say(_errorKind == null ? "usage.loading.detail" : "usage.failed.detail");
            SummaryDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "WaitingBrush");
            SummaryBlock.Visibility = Visibility.Visible;
        }
        else
        {
            SummaryBlock.Visibility = Visibility.Collapsed;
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
        ModelBlock.Visibility = ModelRows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ModelLine.Visibility = MainRows.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        // ----- 머리 오른쪽: 언제 읽었는지 (3.1.2, 원래 아래 줄) -----
        UpdatedText.Text = _fetchedAt is { } fetched ? $"{KoreanFormat.Ago(now - fetched)} 업데이트" : "";
        UpdatedText.ToolTip = _fetchedAt is { } at ? at.LocalDateTime.ToString("M월 d일 HH:mm:ss") + $" · {KoreanFormat.Every(UsageSettings.Current.RefreshSeconds ?? UsageSettings.DefaultRefreshSeconds)}마다" : null;

        // ----- 아래 줄: 못 읽었을 때만 -----
        FooterAction.Visibility = Visibility.Collapsed;
        FooterRow.Visibility = _errorKind != null ? Visibility.Visible : Visibility.Collapsed;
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
            // 원래: 뒤에 " · 5분 전 값" 을 붙였음. 3.1.2 부터 머리 오른쪽에 "5분 전 업데이트" 가 있어서 뺌
            FooterText.Text = text;
            FooterText.SetResourceReference(TextBlock.ForegroundProperty, "HoldTextBrush");
            FooterText.ToolTip = _errorDetail;
            if (action != null)
            {
                FooterAction.Content = action;
                FooterAction.Visibility = Visibility.Visible;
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
        // 너무 자주 물었다(429)면 짧은 간격(30초·1분)이어도 3분은 쉼, 막혔으면 5분 넘게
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
        StartSpin();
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
            StopSpin();
            if (Showing == Screen.Usage) RenderUsage();
            // 설정 화면에 둔 채 숨겨도 알림 영역 글자·% 아이콘은 새 값으로 (원래: 사용량 화면일 때만 RenderUsage 가 바꿈)
            else if (Showing == Screen.Settings) Tray?.UpdateTooltip(_snapshot);
        }
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync(userAsked: true);

    private async void FooterAction_Click(object sender, RoutedEventArgs e)
    {
        switch (_errorKind)
        {
            case FetchErrorKind.Blocked:
                // 로그인 창을 열면 사람이 Cloudflare 확인을 통과 -> 같은 쿠키 폴더라 다음 읽기가 됨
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

    private void StartSpin() => RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, _spin);

    private void StopSpin()
    {
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        RefreshSpin.Angle = 0;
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
        // 연결 중 글자(흐린 색)를 쓴 뒤에도 안내는 빨간 글자로 (CI 캡처 10-signed-out 에서 흐린 색이었음)
        LoginStatus.SetResourceReference(TextBlock.ForegroundProperty, "HoldTextBrush");
        LoginStatus.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        ShowScreen(Screen.Login);
    }

    // 원래: "이 PC 에 Microsoft Edge WebView2 런타임이 없음. 아래 버튼으로 설치한 뒤 다시 켜 줘" (한 줄이 길어 끝 낱말이 혼자 내려감)
    // v3.2: const "이 PC 에 WebView2 런타임이 없음\n위 버튼으로 설치한 뒤 다시 켜 줘" -> v3.3 캐릭터 말투 (말투 끄면 같은 글)
    private static string RuntimeMissingText => KshVoice.Say("usage.login.runtime");

    // 로그인 화면 안내 두 덩어리 (v3.3 캐릭터 말투). 원래: XAML 의 <Run/><LineBreak/><Run/>
    private void ShowLoginTexts()
    {
        LoginIntro.Text = KshVoice.Say("usage.login.intro");
        LoginPrivacy.Text = KshVoice.Say("usage.login.privacy");
    }

    private void ShowRuntimeMissing()
    {
        ShowLoginNeeded(RuntimeMissingText);
    }

    private async void Login_Click(object sender, RoutedEventArgs e) => await LoginAsync();

    private async Task LoginAsync()
    {
        if (!Source.Available)
        {
            Open(ClaudeWeb.RuntimeDownload);
            return;
        }
        LoginButton.IsEnabled = false;
        try
        {
            if (!await Source.LoginAsync(this))
            {
                if (Showing == Screen.Login) LoginStatus.Visibility = Visibility.Collapsed;
                return;
            }
            await ConnectAsync();
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private void KeyToggle_Click(object sender, RoutedEventArgs e)
    {
        KeyRow.Visibility = KeyRow.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (KeyRow.Visibility == Visibility.Visible) KeyBox.Focus();
    }

    private async void KeyConnect_Click(object sender, RoutedEventArgs e) => await ConnectWithKeyAsync();

    private async void KeyBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await ConnectWithKeyAsync();
    }

    private async Task ConnectWithKeyAsync()
    {
        var key = KeyBox.Password.Trim();
        if (key.Length < 20)
        {
            // 원래: "세션 키를 붙여 넣어 줘 (claude.ai 쿠키 sessionKey 값, sk-ant-sid 로 시작)" (sk- 에서 줄이 끊겼음)
            ShowLoginNeeded(KshVoice.Say("usage.login.key"));   // 원래: "세션 키를 붙여 넣어 줘\n(claude.ai 쿠키의 sessionKey 값)"
            return;
        }
        if (!Source.Available)
        {
            ShowRuntimeMissing();
            return;
        }
        await Source.UseSessionKeyAsync(key);
        KeyBox.Clear();
        await ConnectAsync();
    }

    // 로그인 뒤: 조직 목록 -> 기본 조직 고르기 -> 사용량 읽기
    private async Task ConnectAsync()
    {
        LoginButton.IsEnabled = false;
        LoginStatus.Text = KshVoice.Say("usage.login.connecting");   // 원래: "연결하는 중"
        LoginStatus.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        LoginStatus.Visibility = Visibility.Visible;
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
            LoginStatus.Visibility = Visibility.Collapsed;
            _errorKind = null;
            ShowScreen(Screen.Usage);
            await RefreshAsync(userAsked: true);
        }
        catch (UsageFetchException ex)
        {
            LoginStatus.SetResourceReference(TextBlock.ForegroundProperty, "HoldTextBrush");
            LoginStatus.Text = ex.Kind switch
            {
                // v3.3 캐릭터 말투 (원래 글은 Shared/Voice/Voice.Apps.cs 두 번째 인자. NoOrganization 은 원래 ex.Message = 같은 글)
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

    // 캐릭터 말투 켜고 끄기 (3.2). 글자는 KshVoice.Changed -> OnVoiceChanged 가 다시 그림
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
        if (!IsLoaded) return;
        RenderUsage();
    }

    // 알림 영역 % 아이콘 켜고 끄기 (사용량 화면이 아니면 지금 값만 숨김 상태 그대로)
    public void SetTrayPercent(bool on)
    {
        UsageSettings.Current.TrayPercent = on;
        UsageSettings.Save();
        Tray?.UpdateBadges(Showing == Screen.Login ? null : _snapshot);
    }

    private void OnThemeChanged()
    {
        try { Icon = BitmapFrame.Create(ThemeManager.IconUri(ThemeManager.Current)); }
        catch { /* 아이콘을 못 읽어도 창은 그대로 */ }
        CardShadow.Opacity = ThemeManager.IsDark ? 0.42 : 0.16;
        Tray?.UpdateIcon();
    }

    private void CardMenu_Opened(object sender, RoutedEventArgs e)
    {
        MenuPin.IsChecked = Topmost;
        MenuRefresh.IsEnabled = UsageSettings.Current.OrganizationId != null && !_busy;
    }

    private void MenuPin_Click(object sender, RoutedEventArgs e) => SetPinned(!Topmost);

    // ===================== 업데이트 =====================

    private async Task CheckForUpdateAsync()
    {
        _lastUpdateCheck = DateTime.Now;
        var latest = await KshUpdate.CheckAsync("KSHUsage", AppInfo.Version);
        ShowUpdate(latest);
        if (latest != null && KshUpdate.FirstNotice("KSHUsage", latest))
            Tray?.ShowHint(KshVoice.Say("update.title", $"KSH Usage {latest}"), KshVoice.Say("usage.update.hint"));   // 원래: 제목 "KSH Usage x.y.z", 본문 "새 버전이 있음. 위젯 위쪽 ..."
    }

    public void ShowUpdate(string? version)
    {
        UpdatePill.Visibility = version != null ? Visibility.Visible : Visibility.Collapsed;
        ShowTitleExtras();
        UpdateText.Text = version != null ? $"{version} 업데이트" : "";
        UpdatePill.ToolTip = version != null ? $"지금 {AppInfo.Version} · KSH Client 에서 업데이트" : null;
    }

    // 머리의 버전(설정 화면·새 버전 알약이 있으면 숨김)과 "방금 업데이트"(사용량 화면만)
    private void ShowTitleExtras()
    {
        VersionText.Visibility = Showing != Screen.Settings && UpdatePill.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        UpdatedText.Visibility = Showing == Screen.Usage ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePill_Click(object sender, MouseButtonEventArgs e) => KshUpdate.OpenUpdater("usage");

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

    private void Hide_Click(object sender, RoutedEventArgs e) => HideToTray();
    private void Exit_Click(object sender, RoutedEventArgs e) => ExitApp();

    public void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        SavePosition();
        _clock.Stop();
        Tray?.Dispose();
        Tray = null;
        ClaudeWeb.Shutdown();
        Application.Current.Shutdown();
    }

    private void SavePosition()
    {
        if (App.SnapshotDir != null || WindowState != WindowState.Normal) return;
        var s = UsageSettings.Current;
        s.WindowLeft = Left;
        s.WindowTop = _homeTop;   // 원래: Top (설정 때문에 올라간 자리가 저장돼 다음에 켜도 위에 있었음)
        UsageSettings.Save();
    }

    private static bool IsOnScreen(double left, double top)
        => left > SystemParameters.VirtualScreenLeft - 100 && top > SystemParameters.VirtualScreenTop - 20
           && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 120
           && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;

    // 설정을 열어 카드가 길어지면 화면 아래로 나가지 않게 위로 올림 (창이 있는 모니터 기준)
    // 다시 짧아지면 사용자가 둔 자리(_homeTop)로 돌아감 (사용자 "설정 갔다 오면 창이 위로 확 올라가는데 불편")
    // 원래: if (cardBottom > area.Bottom - 4) Top = Math.Max(area.Top - 12, area.Bottom - 4 - ActualHeight + 16);  (올리기만 하고 안 내림)
    private void KeepOnScreen()
    {
        if (!IsLoaded) return;
        var area = WorkArea();
        double top = _homeTop;
        if (top + ActualHeight - 16 > area.Bottom - 4) top = Math.Max(area.Top - 12, area.Bottom - 4 - ActualHeight + 16);
        if (Math.Abs(top - Top) < 0.5) return;
        _autoMoving = true;
        try { Top = top; }
        finally { _autoMoving = false; }
    }

    // 점검 모드용: 사용자가 창을 이 위치에 둔 것처럼
    public void MoveForTest(double left, double top)
    {
        Left = left;
        Top = top;
        _homeTop = top;
    }
    public double HomeTopForTest => _homeTop;

    private Rect WorkArea()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var monitor = MonitorFromWindow(hwnd, 2 /* MONITOR_DEFAULTTONEAREST */);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info) && PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
            {
                var m = target.TransformFromDevice;
                var tl = m.Transform(new Point(info.Work.Left, info.Work.Top));
                var br = m.Transform(new Point(info.Work.Right, info.Work.Bottom));
                return new Rect(tl, br);
            }
        }
        catch { }
        return SystemParameters.WorkArea;
    }

    private static void Open(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor; public NativeRect Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
