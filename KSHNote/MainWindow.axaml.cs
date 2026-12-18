using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using KSHNote.Services;
using KSHNote.Views;
using StickyTodo.Services;

namespace KSHNote;

// 위젯 창 하나. 왼쪽 달력, 날짜 누르면 오른쪽으로 할 일 패널이 펼쳐짐 (WPF 판 StickyTodo/MainWindow.xaml.cs 를 옮김)
// 창 위치는 WPF 판과 같은 단위(DIP)로 저장: 화면 좌표(픽셀) = DIP x DesktopScaling (Windows 는 화면 배율, Mac 은 1)
public partial class MainWindow : Window
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    private bool _panelOpen;
    private int _shiftedLeft;   // 화면 오른쪽 끝이라 패널 펼칠 때 왼쪽으로 민 거리(픽셀). 접을 때 되돌림

    public bool IsPanelOpen => _panelOpen;

    public static MainWindow? Of(Visual visual) => TopLevel.GetTopLevel(visual) as MainWindow;

    public MainWindow()
    {
        InitializeComponent();

        var data = TodoStore.Data;
        SetTopmost(data.Topmost);
        _scale = data.UiScale is double saved ? Math.Clamp(saved, MinScale, MaxScale) : 1;
        ApplyScale(_scale);

        Title = $"{AppInfo.Name} {AppInfo.Version}";
        AppNameRun.Text = AppInfo.Name;
        VersionRun.Text = $"  v{AppInfo.Version}";
        ToolTip.SetTip(AppBadge, BuildVersionTip());

        ToolTip.SetTip(SearchButton, $"검색 ({Platform.Shortcut("F")})");
        ToolTip.SetTip(SettingsButton, $"설정 · 테마 ({Platform.Shortcut(",")})");
        MinimizeButton.IsVisible = !Platform.IsMac;

        UpdateTodayText();
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); UpdateTodayText(); };

        CalView.DateClicked += ShowDay;
        CalView.TodayChanged += CalView_TodayChanged;
        // 패널 높이 = 달력 높이
        CalView.SizeChanged += (_, e) => DayView.Height = SearchView.Height = SettingsView.Height = e.NewSize.Height;
        DayView.CollapseRequested += ClosePanel;
        DayView.DayNavigateRequested += delta => ShowDay(DayView.Date.AddDays(delta));

        SearchView.Opened += OpenSearchHit;
        SearchView.Previewed += hit => { if (CalView.SelectedDate != hit.Date) { CalView.ShowMonthOf(hit.Date); CalView.SelectedDate = hit.Date; } };
        SearchView.CloseRequested += () => CloseSearch(restore: true);
        SettingsView.CloseRequested += () => CloseSettings(restore: true);

        // 테마 바뀌면 창 아이콘, 그림자, 알림 영역(메뉴 막대) 아이콘도
        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();

        // 켜져 있는 동안 KSH Client 에서 테마를 바꾸면 바로 바꿈 (Windows. Mac 엔 Client 가 없음)
        _themeWatch = ThemeRequest.Watch(ThemeRequest.Note, letter =>
        {
            App.ApplyThemeLetter(letter);
            ThemeManager.Apply(TodoStore.Data.Theme, TodoStore.Data.DarkMode);
            TodoStore.Save();
        });
        Closed += (_, _) => _themeWatch?.Dispose();

        TopBar.PointerPressed += (_, e) => BeginDrag(e);
        AddHandler(KeyDownEvent, Window_KeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, Window_Wheel, RoutingStrategies.Tunnel);

        // 알림 영역 아이콘 왼쪽 클릭 판단용 (아이콘을 누르는 순간 이 창은 포커스를 잃음)
        Deactivated += (_, _) => _deactivatedAt = DateTime.UtcNow;
        // 창을 옮기면 (끌기가 끝난 뒤 조금 있다가) 위치 저장
        _moveSave.Tick += (_, _) => { _moveSave.Stop(); SaveWindowState(); };
        PositionChanged += (_, _) =>
        {
            if (!_placing && App.SnapshotDir == null) { _moveSave.Stop(); _moveSave.Start(); }
        };
        Opened += Window_Opened;
        Closing += Window_Closing;
    }

    private bool _placing;   // 코드로 옮기는 중 (저장 타이머를 안 건드림)
    private readonly DispatcherTimer _moveSave = new() { Interval = TimeSpan.FromMilliseconds(500) };

    private bool _started;

    // Avalonia 는 Hide() 뒤 Show() 할 때마다 Opened 를 다시 부름 (WPF Loaded 는 한 번). 처음 한 번만 시작 준비
    private void Window_Opened(object? sender, EventArgs e)
    {
        if (_started) return;
        _started = true;
        PlaceAtStart();

        // 화면 캡처/점검 모드 (CI 전용, 실제 데이터는 건드리지 않음)
        if (App.SnapshotDir is { } dir)
        {
            _ = Snapshot.RunAsync(this, dir);
            return;
        }

        // 알림 영역(Windows) / 메뉴 막대(Mac)에 캐릭터 얼굴 아이콘. 닫기(X)는 여기로 숨기기
        try
        {
            _tray = new TrayHost(this);
        }
        catch
        {
            _tray = null;   // 아이콘을 못 쓰는 환경이면 예전처럼 닫기 = 종료
        }
        UpdateCloseTip();

        // 지난번에 패널 열어둔 채 껐으면 오늘 패널 열고 시작
        if (TodoStore.Data.PanelOpen) ShowDay(CalView.Today);
        if (App.OpenSettingsOnStart) OpenSettings();

        Dispatcher.UIThread.Post(KeepOnScreen, DispatcherPriority.Loaded);

        // 새 버전 확인. 켜고 조금 뒤에 한 번 (시작을 늦추지 않게), 그 뒤 12시간마다
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(12);
            await CheckUpdateAsync();
        };
        _updateTimer.Start();
    }

    // 저장된 자리 (DIP) 로. 없거나 화면 밖이면 화면 가운데 (패널 펼친 크기 기준)
    private void PlaceAtStart()
    {
        var data = TodoStore.Data;
        if (data.UiScale is null) ApplyScale(AutoScale());   // 화면이 작아 안 들어가면 그때만 줄임

        double s = Scaling();
        _placing = true;
        if (data.WidgetLeft is double l && data.WidgetTop is double t
            && new PixelPoint((int)Math.Round(l * s), (int)Math.Round(t * s)) is var saved && IsOnScreen(saved))
        {
            Position = saved;
        }
        else if ((Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } screen)
        {
            var area = screen.WorkingArea;
            Position = new PixelPoint(
                area.X + (int)Math.Max(0, (area.Width - BaseOpenWidth * _scale * s) / 2),
                area.Y + (int)Math.Max(0, (area.Height - BaseHeight * _scale * s) / 2));
        }
        _placing = false;
    }

    private double Scaling() => DesktopScaling > 0 ? DesktopScaling : 1;

    // ---------- 새 버전 ----------
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    public string? NewVersion { get; private set; }

    // Windows 는 설치 파일(KSHNote-Setup-x.exe), Mac 은 dmg(KSHNote-x-mac-*.dmg) 가 올라온 릴리스만 새 버전으로
    private static string UpdatePrefix => OperatingSystem.IsMacOS() ? "KSHNote-mac" : "KSHNote";

    private async Task CheckUpdateAsync()
    {
        var latest = await KshUpdate.CheckAsync(UpdatePrefix, AppInfo.Version);
        if (latest != null) ShowUpdate(latest);
    }

    // 상단 바 오른쪽에 "3.4.1 업데이트" 알약 (null 이면 숨김)
    public void ShowUpdate(string? version)
    {
        NewVersion = version;
        UpdateButton.Content = version != null ? $"{version} 업데이트" : null;
        string where = KshUpdate.ClientExe() != null ? "KSH Client 에서 업데이트" : "릴리스 페이지에서 받기";
        ToolTip.SetTip(UpdateButton, version != null ? $"{KshVoice.Say("update.title", $"KSH Note {version}")} · {where}" : null);
        UpdateButton.IsVisible = version != null;
    }

    private void Update_Click(object? sender, RoutedEventArgs e) => KshUpdate.OpenUpdater("note");

    // ---------- 크기 (전체를 같은 비율로) ----------
    // 기본은 100%. 화면이 작아 안 들어가면 그때만 줄임. Ctrl(⌘)+휠 / Ctrl(⌘) + = - 로 10%씩, 0 은 기본으로. 정한 값은 저장
    private const double ShadowMargin = 32;
    private const double MinScale = 0.6, MaxScale = 2.0, ScaleStep = 0.1;
    private double BaseOpenWidth => CalView.Width + DayView.Width + 3 + ShadowMargin;   // 3 = 구분선 1 + 테두리 2
    private double BaseHeight => CalView.WeeksHost.Height + 153;   // 153 = 달력 머리·요일·여백 83 + 상단 바 36 + 테두리 2 + 그림자 여백 32

    private double _scale = 1;
    public double UiScale => _scale;
    private readonly DispatcherTimer _hintTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    private double AutoScale()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return 1;
        double s = Scaling();   // 화면 좌표 -> DIP
        var area = screen.WorkingArea;
        double fit = Math.Min(area.Width / s / BaseOpenWidth, area.Height / s / BaseHeight);
        return Math.Round(Math.Clamp(Math.Min(1.0, fit), MinScale, MaxScale), 3);
    }

    private void ApplyScale(double scale)
    {
        _scale = scale;
        RootScale.LayoutTransform = new ScaleTransform(scale, scale);
    }

    private void Zoom(int direction)
    {
        double scale = Math.Round(Math.Clamp(_scale + direction * ScaleStep, MinScale, MaxScale), 2);
        TodoStore.Data.UiScale = scale;
        ApplyScale(scale);
        AfterResize($"크기 {scale * 100:0}%");
    }

    private void ResetZoom()
    {
        TodoStore.Data.UiScale = null;
        ApplyScale(AutoScale());
        AfterResize($"크기 기본 ({_scale * 100:0}%)");
    }

    private void AfterResize(string hint)
    {
        // 상단 바 날짜 자리에 잠깐 배율 표시
        TodayText.Text = hint;
        _hintTimer.Stop();
        _hintTimer.Start();
        Dispatcher.UIThread.Post(() => { KeepOnScreen(); SaveWindowState(); }, DispatcherPriority.Loaded);
    }

    private void Window_Wheel(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers != Platform.Command) return;   // 그냥 휠은 달력 달 넘기기
        Zoom(e.Delta.Y > 0 ? 1 : -1);
        e.Handled = true;
    }

    private bool IsOnScreen(PixelPoint p)
    {
        foreach (var screen in Screens.All)
        {
            var b = screen.Bounds;
            if (p.X >= b.X - 50 && p.Y >= b.Y - 10 && p.X < b.Right - 80 && p.Y < b.Bottom - 80) return true;
        }
        return false;
    }

    private void UpdateTodayText()
        => TodayText.Text = DateTime.Today.ToString("M월 d일 dddd", Ko);

    // 상단 바 얼굴 툴팁: 버전 / 커밋·빌드 시각 / 실행 파일 위치
    private static Control BuildVersionTip()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = $"{AppInfo.Name} {AppInfo.Version}", FontWeight = FontWeight.SemiBold });
        var build = new TextBlock { Text = AppInfo.BuildLine, Margin = new Thickness(0, 3, 0, 0) };
        build.Bind(TextBlock.ForegroundProperty, build.GetResourceObservable("MutedBrush"));
        panel.Children.Add(build);
        if (AppInfo.ExePath.Length > 0)
        {
            var path = new TextBlock
            {
                Text = AppInfo.ExePath, Margin = new Thickness(0, 2, 0, 0), FontSize = 11, MaxWidth = 420,
                TextWrapping = TextWrapping.Wrap
            };
            path.Bind(TextBlock.ForegroundProperty, path.GetResourceObservable("MutedBrush"));
            panel.Children.Add(path);
        }
        return panel;
    }

    // ---------- 키보드 ----------
    //  ← →        전날 / 다음날 (패널 닫혀 있으면 오늘부터 열기)
    //  ↑ ↓        한 주 앞 / 뒤
    //  PgUp PgDn  이전 달 / 다음 달
    //  T          오늘
    //  Enter      선택한 날짜 패널 열기
    //  Esc        패널 닫기
    //  Ctrl(⌘)+N 새 할 일, +F 검색, +, 설정, += +- +0 크기, +Z 지운 할 일 되돌리기, Mac ⌘W 창 숨기기
    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        var key = e.Key;
        var mods = e.KeyModifiers;
        var cmd = Platform.Command;

        // 카드를 끄는 중에는 다른 키를 막고, Esc 는 취소 (제자리로)
        if (DayView.IsDragging)
        {
            if (key == Key.Escape) DayView.CancelDrag();
            e.Handled = true;
            return;
        }

        bool typing = FocusManager?.GetFocusedElement() is TextBox;

        if (mods == cmd)
        {
            switch (key)
            {
                case Key.F: OpenSearch(); e.Handled = true; return;
                case Key.N: StartNewItem(); e.Handled = true; return;
                case Key.OemComma: OpenSettings(); e.Handled = true; return;
                case Key.OemPlus or Key.Add: Zoom(1); e.Handled = true; return;
                case Key.OemMinus or Key.Subtract: Zoom(-1); e.Handled = true; return;
                case Key.D0 or Key.NumPad0: ResetZoom(); e.Handled = true; return;
                // 방금 지운 할 일 되돌리기 (입력칸 안에서는 글자 되돌리기가 우선)
                case Key.Z when DayView.CanUndo && !typing: DayView.Undo(); e.Handled = true; return;
                // Mac: ⌘W = 창 닫기 (숨기기). 다시 열기는 Dock 아이콘이나 메뉴 막대 아이콘
                case Key.W when Platform.IsMac: Close(); e.Handled = true; return;
            }
        }

        // 설정이 열려 있으면 Esc(닫기)만. 방향키로 날짜가 넘어가며 설정이 닫히면 헷갈림
        if (_settings)
        {
            if (key == Key.Escape && mods == KeyModifiers.None)
            {
                CloseSettings(restore: true);
                e.Handled = true;
            }
            return;
        }

        // 글자 입력 중에는 방향키/문자를 입력칸에 양보
        if (typing) return;
        if (mods != KeyModifiers.None) return;

        var current = _panelOpen ? DayView.Date : (CalView.SelectedDate ?? CalView.Today);
        switch (key)
        {
            case Key.Left: ShowDay(current.AddDays(-1)); break;
            case Key.Right: ShowDay(current.AddDays(1)); break;
            case Key.Up: ShowDay(current.AddDays(-7)); break;
            case Key.Down: ShowDay(current.AddDays(7)); break;
            case Key.PageUp: CalView.MoveMonth(-1); break;
            case Key.PageDown: CalView.MoveMonth(1); break;
            case Key.T: ShowDay(CalView.Today); break;
            case Key.Enter: ShowDay(current); break;
            case Key.Escape when _searching: CloseSearch(restore: true); break;
            case Key.Escape when _panelOpen: ClosePanel(); break;
            default: return;
        }
        e.Handled = true;
    }

    // ---------- 패널 열고 닫기 ----------

    // 자정 지나면: 어제(=그때 오늘) 패널을 보고 있었으면 새 오늘로 넘어감. 이어지는 일이 따라옴
    private void CalView_TodayChanged(DateOnly oldToday, DateOnly newToday)
    {
        UpdateTodayText();
        _tray?.UpdateTooltip();
        if (!_panelOpen) return;
        if (DayView.Date == oldToday) ShowDay(newToday);
        else DayView.Reload();
    }

    public void ShowDay(DateOnly date)
    {
        if (_searching) CloseSearch(restore: false);   // 검색 중 달력 날짜를 누르면 그 날짜로
        if (_settings) CloseSettings(restore: false);
        int direction = _panelOpen ? date.CompareTo(DayView.Date) : 0;
        DayView.Load(date, direction);
        CalView.ShowMonthOf(date);
        CalView.SelectedDate = date;
        if (!_panelOpen) OpenPanel();
    }

    private void OpenPanel()
    {
        _panelOpen = true;
        Divider.IsVisible = true;
        DayView.IsVisible = true;
        AnimateSlotIn(DayView, slotWasOpen: false);
    }

    public void ClosePanel()
    {
        if (_searching)
        {
            _searching = false;
            SearchView.IsVisible = false;
        }
        if (_settings)
        {
            _settings = false;
            SettingsView.IsVisible = false;
        }
        DayView.Commit();
        _panelOpen = false;
        DayView.IsVisible = false;
        Divider.IsVisible = false;
        CalView.SelectedDate = null;
        RestoreShift();
    }

    // 펼칠 때 왼쪽으로 밀었으면 원래 자리로
    private void RestoreShift()
    {
        if (_shiftedLeft == 0) return;
        _placing = true;
        Position = new PixelPoint(Position.X + _shiftedLeft, Position.Y);
        _placing = false;
        _shiftedLeft = 0;
    }

    // 오른쪽 자리에 패널이 들어올 때: 자리가 비어 있었으면 밀려 나오게, 이미 열려 있었으면 살짝 겹쳐 바뀌게
    private void AnimateSlotIn(Control view, bool slotWasOpen)
    {
        var slide = new TranslateTransform(slotWasOpen ? 0 : -16, slotWasOpen ? 6 : 0);
        view.RenderTransform = slide;
        Tween.Run(view, slide, "slot", slotWasOpen ? 180 : 220, Tween.EaseOut, t =>
        {
            if (slotWasOpen) slide.Y = Tween.Lerp(6, 0, t);
            else slide.X = Tween.Lerp(-16, 0, t);
        });
        Tween.Run(view, view, "fade", slotWasOpen ? 160 : 180, Tween.Linear, t => view.Opacity = t);

        if (!slotWasOpen) Dispatcher.UIThread.Post(KeepOnScreen, DispatcherPriority.Loaded);
    }

    // ---------- 검색 ----------
    // 할 일 패널 자리에 검색 패널을 띄움. 닫으면 열기 전 상태로 (패널이 열려 있었으면 그 날짜, 아니면 접힘)

    private bool _searching;
    private bool _dayOpenBeforeSearch;

    public bool IsSearching => _searching;

    private void Search_Click(object? sender, RoutedEventArgs e) => OpenSearch();

    public void OpenSearch()
    {
        if (_searching) { SearchView.FocusQuery(); return; }

        bool slotWasOpen = _panelOpen || _settings;
        _dayOpenBeforeSearch = _panelOpen || (_settings && _dayOpenBeforeSettings);
        if (_settings)
        {
            _settings = false;
            SettingsView.IsVisible = false;
        }
        if (_panelOpen)
        {
            DayView.Commit();
            DayView.IsVisible = false;
            _panelOpen = false;
        }
        _searching = true;
        Divider.IsVisible = true;
        SearchView.IsVisible = true;
        SearchView.Activate();
        AnimateSlotIn(SearchView, slotWasOpen);
    }

    // restore: 검색 전 상태로 돌아감. false 면 검색만 치움 (바로 다른 날짜를 열 때)
    public void CloseSearch(bool restore)
    {
        if (!_searching) return;
        _searching = false;
        SearchView.IsVisible = false;
        if (!restore) return;
        RestoreDayOrCollapse(_dayOpenBeforeSearch);
    }

    private void RestoreDayOrCollapse(bool dayWasOpen)
    {
        if (dayWasOpen)
        {
            _panelOpen = true;
            DayView.IsVisible = true;
            DayView.Reload();
            CalView.ShowMonthOf(DayView.Date);
            CalView.SelectedDate = DayView.Date;
        }
        else
        {
            Divider.IsVisible = false;
            CalView.SelectedDate = null;
            RestoreShift();
        }
    }

    private void OpenSearchHit(SearchHit hit)
    {
        ShowDay(hit.Date);
        DayView.Reveal(hit.Item);
    }

    // ---------- 설정 ----------

    private bool _settings;
    private bool _dayOpenBeforeSettings;

    public bool IsSettingsOpen => _settings;

    private void Settings_Click(object? sender, RoutedEventArgs e)
    {
        if (_settings) CloseSettings(restore: true);   // 한 번 더 누르면 닫힘
        else OpenSettings();
    }

    public void OpenSettings()
    {
        if (_settings) return;
        bool slotWasOpen = _panelOpen || _searching;
        _dayOpenBeforeSettings = _panelOpen || (_searching && _dayOpenBeforeSearch);
        if (_searching)
        {
            _searching = false;
            SearchView.IsVisible = false;
        }
        if (_panelOpen)
        {
            DayView.Commit();
            DayView.IsVisible = false;
            _panelOpen = false;
        }
        _settings = true;
        Divider.IsVisible = true;
        SettingsView.IsVisible = true;
        SettingsView.Activate();
        FocusManager?.Focus(null);   // 입력칸에 남은 커서 치움 (Esc 가 바로 설정 닫기로)
        AnimateSlotIn(SettingsView, slotWasOpen);
    }

    public void CloseSettings(bool restore)
    {
        if (!_settings) return;
        _settings = false;
        SettingsView.IsVisible = false;
        if (!restore) return;
        RestoreDayOrCollapse(_dayOpenBeforeSettings);
    }

    // 알림 영역/메뉴 막대 메뉴 [설정], Mac 앱 메뉴 [설정…], 작업표시줄 [설정]
    public void ShowSettings()
    {
        ShowWidget();
        OpenSettings();
    }

    // 테마가 바뀐 뒤: 창 아이콘(작업표시줄·Dock), 창 그림자, 알림 영역 아이콘
    private void OnThemeChanged()
    {
        try
        {
            using var stream = AssetLoader.Open(ThemePalette.IconUri(ThemeManager.Current));
            Icon = new WindowIcon(stream);
        }
        catch
        {
            // 아이콘을 못 읽어도 앱은 그대로
        }
        byte alpha = (byte)Math.Round(ThemeManager.WindowShadowOpacity * 255);
        ShadowLayer.BoxShadow = new BoxShadows(new BoxShadow { OffsetX = 0, OffsetY = 6, Blur = 24, Color = Color.FromArgb(alpha, 0, 0, 0) });
        _tray?.UpdateIcon();
        UpdateCloseTip();
    }

    private void UpdateCloseTip()
    {
        ToolTip.SetTip(CloseButton, _tray == null ? "닫기"
            : Platform.IsMac ? $"닫기 · Dock 이나 메뉴 막대 {ThemeManager.Current.Name} 아이콘에서 다시 열기"
            : $"닫기 · 알림 영역 {ThemeManager.Current.Name} 아이콘에서 다시 열기");
    }

    // 오른쪽으로 펼치다 화면 밖으로 나가면 그만큼 왼쪽으로 밀기. 아래로 나가면 위로 올림
    private void KeepOnScreen()
    {
        var screen = Screens.ScreenFromWindow(this);
        if (screen == null) return;
        var area = screen.WorkingArea;
        double s = Scaling();
        int width = (int)Math.Ceiling(Bounds.Width * s), height = (int)Math.Ceiling(Bounds.Height * s);
        var pos = Position;
        int overflow = pos.X + width - area.Right;
        int x = pos.X, y = pos.Y;
        if (overflow > 0)
        {
            int move = Math.Min(overflow, pos.X - area.X);   // 왼쪽 끝을 넘어가진 않게
            if (move > 0)
            {
                x -= move;
                _shiftedLeft += move;
            }
        }
        int overflowY = y + height - area.Bottom;
        if (overflowY > 0) y = Math.Max(area.Y, y - overflowY);
        if (x == pos.X && y == pos.Y) return;
        _placing = true;
        Position = new PixelPoint(x, y);
        _placing = false;
    }

    // ---------- 창 옮기기 ----------

    // 상단 바, 달력 머리("12월 2026" 줄), 패널 머리(날짜 줄)의 빈 곳을 잡고 끌기
    public void BeginDrag(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Handled) return;
        e.Handled = true;
        _shiftedLeft = 0; // 사용자가 직접 옮겼으면 자동으로 밀었던 건 잊음
        BeginMoveDrag(e);   // 끝나면 PositionChanged -> 0.5초 뒤 저장
    }

    private void Pin_Click(object? sender, RoutedEventArgs e) => SetPinned(!Topmost);

    // 항상 위에 표시 켜기/끄기 + 저장 (상단 핀 버튼, 알림 영역 메뉴)
    public void SetPinned(bool value)
    {
        SetTopmost(value);
        SaveWindowState();
        _tray?.UpdateMenu();
    }

    private void SetTopmost(bool value)
    {
        Topmost = value;
        // 고정되면 꽉 찬 핀 + 강조색, 아니면 빈 핀
        PinIcon.Data = (Geometry?)this.FindResource(value ? "Icon.Pinned" : "Icon.Pin");
        PinButton.Bind(ForegroundProperty, PinButton.GetResourceObservable(value ? "AccentBrush" : "MutedBrush"));
        ToolTip.SetTip(PinButton, value ? "항상 위에 표시 끄기" : "항상 위에 표시");
    }

    private void Minimize_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();   // 아이콘이 있으면 Window_Closing 에서 숨기기로 바뀜

    private void Window_Closing(object? sender, WindowClosingEventArgs e)
    {
        if (App.SnapshotDir != null) return;   // 점검 모드는 저장 안 함
        // 닫기(X), Alt+F4, ⌘W 는 숨기기. 진짜 종료는 메뉴의 "종료" / ⌘Q / 컴퓨터 끄기
        bool quitting = _exiting || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (_tray != null && !quitting)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        _exiting = true;
        DayView.Commit();
        SaveWindowState();
        _tray?.Dispose();   // 안 지우면 끈 뒤에도 알림 영역에 아이콘이 남아 보임
        _tray = null;
    }

    // ---------- 알림 영역 / 메뉴 막대 아이콘 (TrayHost.cs) ----------
    private TrayHost? _tray;
    private bool _exiting;
    private DateTime _deactivatedAt;

    // 숨어 있거나 최소화됐거나 다른 창 뒤에 있으면 앞으로
    public void ShowWidget()
    {
        if (!IsVisible)
        {
            Show();
            Dispatcher.UIThread.Post(KeepOnScreen, DispatcherPriority.Loaded);   // 숨어 있는 동안 화면 구성이 바뀌었을 수도
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        _tray?.UpdateMenu();
    }

    // 창만 숨김. 앱은 알림 영역(메뉴 막대)에서 계속 실행 (위치, 열린 패널, 입력 중인 글자 저장)
    // (WPF 판은 처음 숨길 때 Windows 알림으로 "계속 실행 중" 을 알렸음. 이 판은 Mac 관례대로 알림 없음:
    //  Mac 앱은 창을 닫아도 Dock 에 남아 있는 게 보통이고, Dock 아이콘을 누르면 다시 열림)
    public void HideToTray()
    {
        if (DayView.IsDragging) DayView.CancelDrag();
        DayView.Commit();
        SaveWindowState();
        Hide();
        _tray?.UpdateMenu();
    }

    // 아이콘 왼쪽 클릭 (Windows): 보고 있던 창이면 숨기고, 숨었거나 가려져 있으면 앞으로
    public void ToggleWidget()
    {
        bool wasActive = IsActive || (DateTime.UtcNow - _deactivatedAt).TotalMilliseconds < 700;
        bool inView = IsVisible && WindowState != WindowState.Minimized && (Topmost || wasActive);
        if (inView) HideToTray();
        else ShowWidget();
    }

    // 진짜 종료 (메뉴 "종료", 새로 켠 앱이 이전 것을 닫을 때)
    public void ExitApp()
    {
        _exiting = true;
        Close();
    }

    public void PrepareExit() => _exiting = true;

    // 새 할 일 입력줄로 (Ctrl(⌘)+N, 메뉴)
    public void StartNewItem()
    {
        if (_searching) CloseSearch(restore: true);
        if (_settings) CloseSettings(restore: true);
        if (!_panelOpen) ShowDay(CalView.SelectedDate ?? CalView.Today);
        DayView.FocusNewItem();
    }

    private void SaveWindowState()
    {
        if (App.SnapshotDir != null) return;
        var data = TodoStore.Data;
        double s = Scaling();
        data.WidgetLeft = Math.Round((Position.X + _shiftedLeft) / s, 1);   // 패널 접힌 상태 기준 위치로 저장
        data.WidgetTop = Math.Round(Position.Y / s, 1);
        data.Topmost = Topmost;
        data.PanelOpen = _panelOpen || (_searching && _dayOpenBeforeSearch) || (_settings && _dayOpenBeforeSettings);
        TodoStore.Save();
    }

    private readonly IDisposable? _themeWatch;
}
