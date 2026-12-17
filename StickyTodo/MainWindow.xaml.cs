using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using StickyTodo.Services;

namespace StickyTodo;

// 위젯 창 하나. 왼쪽 달력, 날짜 누르면 오른쪽으로 할 일 패널이 펼쳐짐
public partial class MainWindow : Window
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");

    private bool _panelOpen;
    private double _shiftedLeft;   // 화면 오른쪽 끝이라 패널 펼칠 때 왼쪽으로 민 거리. 접을 때 되돌림

    public bool IsPanelOpen => _panelOpen;

    public MainWindow()
    {
        TodoStore.Load();   // 달력이 그려지기 전에 데이터부터
        // v3.0: 꺼져 있는 동안 KSH Client 에서 테마를 바꿨으면 그걸로 (Shared/ThemeRequest.cs). 점검 모드는 임시 폴더라 상관없음
        TakeThemeRequest(save: true);
        // v2.10: 화면을 만들기 전에 테마 색/그림부터 (저장된 캐릭터 + 다크 모드. 처음엔 미온). v3.2: 캐릭터 말투 켜고 끄기도
        KshVoice.Use(null, TodoStore.Data.Voice);
        ThemeManager.Apply(TodoStore.Data.Theme, TodoStore.Data.DarkMode);
        InitializeComponent();

        var data = TodoStore.Data;
        SetTopmost(data.Topmost);
        ApplyScale(data.UiScale is double saved ? Math.Clamp(saved, MinScale, MaxScale) : AutoScale());

        WindowStartupLocation = WindowStartupLocation.Manual;
        if (data.WidgetLeft is double l && data.WidgetTop is double t && IsOnScreen(l, t))
        {
            Left = l; Top = t;
        }
        else
        {
            // 처음 실행: 화면 가운데 (패널 펼친 크기 기준)
            // v1.5: 오른쪽 위 (WorkArea.Right - 580, Top + 24)
            var area = SystemParameters.WorkArea;
            Left = area.Left + Math.Max(0, (area.Width - BaseOpenWidth * _scale) / 2);
            Top = area.Top + Math.Max(0, (area.Height - BaseHeight * _scale) / 2);
        }

        // v2.3: 버전 표시. 작업표시줄/Alt+Tab 이름 + 상단 바 얼굴 툴팁 (v2.2까지: Title "StickyTodo" 고정, 툴팁 없음)
        // v2.8.1: 앱 이름 Mion's Note (v2.8까지: "StickyTodo 2.8.0"). v2.10.1: Hinamizawa Note, v3.0: KSH Note (AppInfo.Name)
        Title = $"{AppInfo.Name} {AppInfo.Version}";
        AppNameRun.Text = AppInfo.Name;                 // v2.9.1: 왼쪽 위에 이름 + 버전 항상 표시
        VersionRun.Text = $"  v{AppInfo.Version}";
        AppBadge.ToolTip = BuildVersionTip();          // v2.3~2.9: MascotIcon.ToolTip (얼굴에만)

        UpdateTodayText();
        _hintTimer.Tick += (_, _) => { _hintTimer.Stop(); UpdateTodayText(); };

        CalView.DateClicked += Calendar_DateClicked;
        CalView.TodayChanged += CalView_TodayChanged;
        DayView.CollapseRequested += ClosePanel;
        DayView.DayNavigateRequested += delta => ShowDay(DayView.Date.AddDays(delta));

        SearchView.Opened += OpenSearchHit;
        SearchView.Previewed += hit => { if (CalView.SelectedDate != hit.Date) { CalView.ShowMonthOf(hit.Date); CalView.SelectedDate = hit.Date; } };
        SearchView.CloseRequested += () => CloseSearch(restore: true);
        SettingsView.CloseRequested += () => CloseSettings(restore: true);

        // v2.10: 테마 바뀌면 창 아이콘, 그림자, 알림 영역 아이콘도
        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged();

        // v3.0: 켜져 있는 동안 KSH Client 에서 테마를 바꾸면 바로 바꿈 (설정 화면에서 고른 것과 같게 저장)
        _themeWatch = ThemeRequest.Watch(ThemeRequest.Note, letter =>
        {
            ApplyThemeLetter(letter);
            ThemeManager.Apply(TodoStore.Data.Theme, TodoStore.Data.DarkMode);
            TodoStore.Save();
        });
        Closed += (_, _) => _themeWatch?.Dispose();

        // v2.7: 알림 영역 아이콘 왼쪽 클릭 판단용 (아이콘을 누르는 순간 이 창은 포커스를 잃음)
        Deactivated += (_, _) => _deactivatedAt = DateTime.UtcNow;
        // Windows 끄기/로그아웃, 설치 프로그램이 닫을 때는 숨기지 말고 저장 후 종료
        Application.Current.SessionEnding += (_, _) => _exiting = true;
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        // 화면 캡처/점검 모드 (CI 전용, 실제 데이터는 건드리지 않음)
        if (App.SnapshotDir is { } dir)
        {
            _ = Snapshot.RunAsync(this, dir);
            return;
        }

        // v2.7: 작업표시줄 오른쪽 아래(알림 영역)에 마스코트 얼굴 아이콘. 닫기(X)는 여기로 숨기기
        try
        {
            _tray = new TrayHost(this);
            UpdateCloseTip();
        }
        catch
        {
            _tray = null;   // 알림 영역을 못 쓰는 환경이면 예전처럼 닫기 = 종료
        }

        // 지난번에 패널 열어둔 채 껐으면 오늘 패널 열고 시작
        if (TodoStore.Data.PanelOpen) ShowDay(CalView.Today);
        // 작업표시줄 아이콘 오른쪽 클릭 [설정]으로 켰으면 설정부터 (v2.10, App.xaml.cs)
        if (App.OpenSettingsOnStart) OpenSettings();

        // 커진 크기 때문에 화면 밖으로 나갔으면 안으로
        Dispatcher.BeginInvoke(new Action(KeepOnScreen), DispatcherPriority.Loaded);

        // v3.0: 새 버전 확인. 켜고 조금 뒤에 한 번 (시작을 늦추지 않게), 그 뒤 12시간마다 (알림 영역에 며칠씩 떠 있으니)
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(12);
            await CheckUpdateAsync();
        };
        _updateTimer.Start();
    }

    // ---------- 새 버전 (v3.0) ----------
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    public string? NewVersion { get; private set; }

    private async Task CheckUpdateAsync()
    {
        var latest = await KshUpdate.CheckAsync("KSHNote", AppInfo.Version);
        if (latest != null) ShowUpdate(latest);
    }

    // 상단 바 오른쪽에 "3.0.1 업데이트" 알약 (null 이면 숨김)
    public void ShowUpdate(string? version)
    {
        NewVersion = version;
        UpdateButton.Content = version != null ? $"{version} 업데이트" : null;
        UpdateButton.ToolTip = version != null ? $"{KshVoice.Say("update.title", $"KSH Note {version}")} · KSH Client 에서 업데이트" : null;
        UpdateButton.Visibility = version != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Update_Click(object sender, RoutedEventArgs e) => KshUpdate.OpenUpdater("note");

    // ---------- 크기 (전체를 같은 비율로) ----------
    // 기본은 100% (글자·아이콘·간격 원래 크기). 위젯 자체가 패널 펼친 폭 1280 (달력 728 + 패널 548)으로 넓어짐.
    // 화면이 작아 안 들어가면 그때만 들어가게 줄임. Ctrl+휠 / Ctrl + = - 로 10%씩, Ctrl+0 은 기본으로. 정한 값은 저장됨
    // v1.6: 기본을 148%로 확대 -> 글자까지 커져서 이상하다는 피드백 ("공간이 넓어지길 원한 것")
    private const double ShadowMargin = 32;
    private const double MinScale = 0.6, MaxScale = 2.0, ScaleStep = 0.1;   // v1.6: 최소 0.8 -> 작은 화면(1024 폭)에서 다 안 들어가 오른쪽이 잘림
    private double BaseOpenWidth => CalView.Width + DayView.Width + 3 + ShadowMargin;   // 3 = 구분선 1 + 테두리 2
    private double BaseHeight => CalView.WeeksHost.Height + 153;   // 153 = 달력 머리·요일·여백 83 + 상단 바 36 + 테두리 2 + 그림자 여백 32

    private double _scale = 1;
    private readonly DispatcherTimer _hintTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };

    private double AutoScale()
    {
        var area = SystemParameters.WorkArea;
        double fit = Math.Min(area.Width / BaseOpenWidth, area.Height / BaseHeight);
        return Math.Round(Math.Clamp(Math.Min(1.0, fit), MinScale, MaxScale), 3);
    }

    private void ApplyScale(double scale)
    {
        _scale = scale;
        RootScale.ScaleX = RootScale.ScaleY = scale;
        // 100%에선 픽셀에 맞추는 Display가 선명하고, 키우면 Ideal이 글자 간격이 고름 (VS 편집기 확대와 같은 규칙)
        TextOptions.SetTextFormattingMode(this,
            Math.Abs(scale - 1) < 0.001 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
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
        Dispatcher.BeginInvoke(new Action(() => { KeepOnScreen(); SaveWindowState(); }), DispatcherPriority.Loaded);
    }

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;   // 그냥 휠은 달력 달 넘기기
        Zoom(e.Delta > 0 ? 1 : -1);
        e.Handled = true;
    }

    private static bool IsOnScreen(double left, double top)
    {
        return left >= SystemParameters.VirtualScreenLeft - 50
            && top >= SystemParameters.VirtualScreenTop - 10
            && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80
            && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
    }

    private void UpdateTodayText()
        => TodayText.Text = DateTime.Today.ToString("M월 d일 dddd", Ko);

    // 상단 바 얼굴 툴팁: 버전 / 커밋·빌드 시각 / 실행 파일 위치
    private object BuildVersionTip()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = $"{AppInfo.Name} {AppInfo.Version}", FontWeight = FontWeights.SemiBold });
        // v2.10: 색은 이름으로 연결 (테마 바꾸면 따라감). v2.9까지: FindResource("MutedBrush")
        var build = new TextBlock { Text = AppInfo.BuildLine, Margin = new Thickness(0, 3, 0, 0) };
        build.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        panel.Children.Add(build);
        if (AppInfo.ExePath.Length > 0)
        {
            var path = new TextBlock
            {
                Text = AppInfo.ExePath, Margin = new Thickness(0, 2, 0, 0), FontSize = 11, MaxWidth = 420,
                TextWrapping = TextWrapping.Wrap
            };
            path.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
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
    //  Ctrl+N     새 할 일 입력 (어디서든)
    //  Ctrl+F     검색 (어디서든)
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        // 카드를 끄는 중에는 다른 키를 막고, Esc 는 취소 (제자리로)
        if (DayView.IsDragging)
        {
            if (key == Key.Escape) DayView.CancelDrag();
            e.Handled = true;
            return;
        }

        if (key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OpenSearch();
            e.Handled = true;
            return;
        }

        if (key == Key.N && Keyboard.Modifiers == ModifierKeys.Control)
        {
            StartNewItem();
            e.Handled = true;
            return;
        }

        // v2.10: Ctrl + , 설정 (VS Code, 브라우저 등과 같은 키)
        if (key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OpenSettings();
            e.Handled = true;
            return;
        }

        // 크기: Ctrl + = 키우기, Ctrl + - 줄이기, Ctrl + 0 기본
        if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            switch (key)
            {
                case Key.OemPlus or Key.Add: Zoom(1); e.Handled = true; return;
                case Key.OemMinus or Key.Subtract: Zoom(-1); e.Handled = true; return;
                case Key.D0 or Key.NumPad0: ResetZoom(); e.Handled = true; return;
                // 방금 지운 할 일 되돌리기 (입력칸 안에서는 글자 되돌리기가 우선)
                case Key.Z when DayView.CanUndo && Keyboard.FocusedElement is not TextBoxBase:
                    DayView.Undo(); e.Handled = true; return;
            }
        }

        // 설정이 열려 있으면 Esc(닫기)만. 방향키로 날짜가 넘어가며 설정이 닫히면 헷갈림
        if (_settings)
        {
            if (key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
            {
                CloseSettings(restore: true);
                e.Handled = true;
            }
            return;
        }

        // 글자 입력 중에는 방향키/문자를 입력칸에 양보
        if (Keyboard.FocusedElement is TextBoxBase) return;
        if (Keyboard.Modifiers != ModifierKeys.None) return;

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
        _tray?.UpdateTooltip();   // 알림 영역 아이콘의 "오늘 남은 일"도 새 날짜로
        if (!_panelOpen) return;
        if (DayView.Date == oldToday) ShowDay(newToday);
        else DayView.Reload();
    }

    private void Calendar_DateClicked(DateOnly date)
    {
        // 같은 날짜를 또 눌러도 그대로 둠 (접기는 패널의 접기 버튼이나 Esc)
        // v1.8: 열린 날짜를 또 누르면 접음 -> 날짜를 두 번 누르면(더블클릭) 열렸다 바로 닫힘
        ShowDay(date);
    }

    public void ShowDay(DateOnly date)
    {
        if (_searching) CloseSearch(restore: false);   // 검색 중 달력 날짜를 누르면 그 날짜로
        if (_settings) CloseSettings(restore: false);  // 설정 중에도 같음 (v2.10)
        int direction = _panelOpen ? date.CompareTo(DayView.Date) : 0;
        DayView.Load(date, direction);
        CalView.ShowMonthOf(date);
        CalView.SelectedDate = date;
        if (!_panelOpen) OpenPanel();
    }

    private void OpenPanel()
    {
        _panelOpen = true;
        Divider.Visibility = Visibility.Visible;
        DayView.Visibility = Visibility.Visible;

        // 살짝 밀려 나오는 애니메이션
        var slide = new TranslateTransform(-16, 0);
        DayView.RenderTransform = slide;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        slide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-16, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        DayView.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));

        // 폭이 늘어난 뒤에 화면 밖으로 나갔는지 확인
        Dispatcher.BeginInvoke(new Action(KeepOnScreen), DispatcherPriority.Loaded);
    }

    public void ClosePanel()
    {
        if (_searching)
        {
            _searching = false;
            SearchView.Visibility = Visibility.Collapsed;
        }
        if (_settings)
        {
            _settings = false;
            SettingsView.Visibility = Visibility.Collapsed;
        }
        DayView.Commit();
        _panelOpen = false;
        DayView.Visibility = Visibility.Collapsed;
        Divider.Visibility = Visibility.Collapsed;
        CalView.SelectedDate = null;

        // 펼칠 때 왼쪽으로 밀었으면 원래 자리로
        Left += _shiftedLeft;
        _shiftedLeft = 0;
    }

    // ---------- 검색 (v2.4) ----------
    // 할 일 패널 자리에 검색 패널을 띄움. 닫으면 열기 전 상태로 (패널이 열려 있었으면 그 날짜, 아니면 접힘)
    // _panelOpen 은 "할 일 패널이 보이는지"라서 검색 중엔 false

    private bool _searching;
    private bool _dayOpenBeforeSearch;

    public bool IsSearching => _searching;

    private void Search_Click(object sender, RoutedEventArgs e) => OpenSearch();

    public void OpenSearch()
    {
        if (_searching) { SearchView.FocusQuery(); return; }

        bool slotWasOpen = _panelOpen || _settings;
        _dayOpenBeforeSearch = _panelOpen || (_settings && _dayOpenBeforeSettings);
        if (_settings)
        {
            _settings = false;
            SettingsView.Visibility = Visibility.Collapsed;
        }
        if (_panelOpen)
        {
            DayView.Commit();
            DayView.Visibility = Visibility.Collapsed;
            _panelOpen = false;
        }
        _searching = true;
        Divider.Visibility = Visibility.Visible;
        SearchView.Visibility = Visibility.Visible;
        SearchView.Activate();
        AnimateSlotIn(SearchView, slotWasOpen);
    }

    // 오른쪽 자리에 패널이 들어올 때: 자리가 비어 있었으면 밀려 나오게, 이미 열려 있었으면 살짝 겹쳐 바뀌게 (검색, 설정)
    private void AnimateSlotIn(FrameworkElement view, bool slotWasOpen)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform(slotWasOpen ? 0 : -16, slotWasOpen ? 6 : 0);
        view.RenderTransform = slide;
        if (slotWasOpen)
            slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(6, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
        else
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-16, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        view.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));

        if (!slotWasOpen) Dispatcher.BeginInvoke(new Action(KeepOnScreen), DispatcherPriority.Loaded);
    }

    // ---------- 설정 (v2.10) ----------
    // 검색과 같은 방식: 할 일 패널 자리에 설정 패널. 닫으면 열기 전 상태로 (패널이 열려 있었으면 그 날짜, 아니면 접힘)

    private bool _settings;
    private bool _dayOpenBeforeSettings;

    public bool IsSettingsOpen => _settings;

    private void Settings_Click(object sender, RoutedEventArgs e)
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
            SearchView.Visibility = Visibility.Collapsed;
        }
        if (_panelOpen)
        {
            DayView.Commit();
            DayView.Visibility = Visibility.Collapsed;
            _panelOpen = false;
        }
        _settings = true;
        Divider.Visibility = Visibility.Visible;
        SettingsView.Visibility = Visibility.Visible;
        SettingsView.Activate();
        Keyboard.Focus(this);   // 입력칸에 남은 커서 치움 (Esc 가 바로 설정 닫기로)
        AnimateSlotIn(SettingsView, slotWasOpen);
    }

    // restore: 설정 전 상태로. false 면 설정만 치움 (바로 다른 날짜/검색을 열 때)
    public void CloseSettings(bool restore)
    {
        if (!_settings) return;
        _settings = false;
        SettingsView.Visibility = Visibility.Collapsed;
        if (!restore) return;

        if (_dayOpenBeforeSettings)
        {
            _panelOpen = true;
            DayView.Visibility = Visibility.Visible;
            DayView.Reload();
            CalView.ShowMonthOf(DayView.Date);
            CalView.SelectedDate = DayView.Date;
        }
        else
        {
            Divider.Visibility = Visibility.Collapsed;
            CalView.SelectedDate = null;
            Left += _shiftedLeft;
            _shiftedLeft = 0;
        }
    }

    // 알림 영역 메뉴 [설정], 작업표시줄 아이콘 오른쪽 클릭 [설정]
    public void ShowSettings()
    {
        ShowWidget();
        OpenSettings();
    }

    // 테마가 바뀐 뒤: 창 아이콘(작업표시줄, Alt+Tab), 창 그림자, 알림 영역 아이콘
    // (색과 그림은 DynamicResource 라 저절로 바뀜. 코드로 그린 달력/검색 결과는 각자 ThemeManager.Changed 에서 다시 그림)
    private void OnThemeChanged()
    {
        try
        {
            Icon = BitmapFrame.Create(ThemeManager.IconUri(ThemeManager.Current), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        }
        catch
        {
            // 아이콘을 못 읽어도 앱은 그대로 (작업표시줄엔 exe 아이콘)
        }
        WindowShadow.Opacity = ThemeManager.WindowShadowOpacity;
        _tray?.UpdateIcon();
        UpdateCloseTip();
    }

    private void UpdateCloseTip()
    {
        if (_tray != null) CloseButton.ToolTip = $"닫기 · 알림 영역 {ThemeManager.Current.Name} 아이콘에서 다시 열기";
    }

    // restore: 검색 전 상태로 돌아감. false 면 검색만 치움 (바로 다른 날짜를 열 때)
    public void CloseSearch(bool restore)
    {
        if (!_searching) return;
        _searching = false;
        SearchView.Visibility = Visibility.Collapsed;
        if (!restore) return;

        if (_dayOpenBeforeSearch)
        {
            _panelOpen = true;
            DayView.Visibility = Visibility.Visible;
            DayView.Reload();
            CalView.ShowMonthOf(DayView.Date);
            CalView.SelectedDate = DayView.Date;
        }
        else
        {
            Divider.Visibility = Visibility.Collapsed;
            CalView.SelectedDate = null;
            Left += _shiftedLeft;
            _shiftedLeft = 0;
        }
    }

    private void OpenSearchHit(SearchHit hit)
    {
        ShowDay(hit.Date);
        DayView.Reveal(hit.Item);
    }

    // 오른쪽으로 펼치다 화면 밖으로 나가면 그만큼 왼쪽으로 밀기. 아래로 나가면 위로 올림
    private void KeepOnScreen()
    {
        UpdateLayout(); // SizeToContent로 늘어난 폭을 바로 반영
        var area = SystemParameters.WorkArea;
        double overflow = Left + ActualWidth - area.Right;
        if (overflow > 0)
        {
            double move = Math.Min(overflow, Left - area.Left);   // 왼쪽 끝을 넘어가진 않게
            if (move > 0)
            {
                Left -= move;
                _shiftedLeft += move;
            }
        }
        double overflowY = Top + ActualHeight - area.Bottom;
        if (overflowY > 0) Top = Math.Max(area.Top, Top - overflowY);
    }

    // ---------- 상단 바 ----------

    private void TopBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => BeginDrag(e);

    // 창 옮기기: 상단 바, 달력 머리("12월 2026" 줄), 패널 머리(날짜 줄)의 빈 곳을 잡고 끌기
    // v1.8: 상단 바(36px)에서만 -> 창이 커져서 잡을 곳이 좁게 느껴짐
    public void BeginDrag(MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        e.Handled = true;
        DragMove();
        _shiftedLeft = 0; // 사용자가 직접 옮겼으면 자동으로 밀었던 건 잊음
        SaveWindowState();
    }

    private void Pin_Click(object sender, RoutedEventArgs e) => SetPinned(!Topmost);

    // 항상 위에 표시 켜기/끄기 + 저장 (상단 핀 버튼, 알림 영역 메뉴)
    public void SetPinned(bool value)
    {
        SetTopmost(value);
        SaveWindowState();
    }

    private void SetTopmost(bool value)
    {
        Topmost = value;
        // 고정되면 꽉 찬 핀(E840) + 강조색, 아니면 빈 핀(E718)
        // v1.3: 📌 이모지를 반투명으로 -> 켜졌는지 구분이 어려웠음
        PinButton.Content = value ? "" : "";
        // v2.10: 색 이름으로 연결 (테마 바꾸면 따라감). v2.9까지: FindResource 로 그때 색을 박음
        PinButton.SetResourceReference(ForegroundProperty, value ? "AccentBrush" : "MutedBrush");
        PinButton.ToolTip = value ? "항상 위에 표시 끄기" : "항상 위에 표시";
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();   // 알림 영역 아이콘이 있으면 Window_Closing 에서 숨기기로 바뀜

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (App.SnapshotDir != null) return;   // 점검 모드는 저장 안 함
        // v2.7: 닫기(X), Alt+F4 는 숨기기. 진짜 종료는 알림 영역 메뉴의 "종료" (또는 Windows 끄기)
        // v2.6까지: 닫기 = 종료
        if (_tray != null && !_exiting)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        DayView.Commit();
        SaveWindowState();
    }

    protected override void OnClosed(EventArgs e)
    {
        _tray?.Dispose();   // 안 지우면 끈 뒤에도 알림 영역에 아이콘이 남아 보임 (마우스 올리면 사라지는 유령 아이콘)
        _tray = null;
        base.OnClosed(e);
    }

    // ---------- 알림 영역(작업표시줄 오른쪽 아래) 미온 아이콘 (v2.7, TrayHost.cs) ----------
    private TrayHost? _tray;
    private bool _exiting;
    private DateTime _deactivatedAt;

    // 숨어 있거나 최소화됐거나 다른 창 뒤에 있으면 앞으로
    public void ShowWidget()
    {
        if (!IsVisible)
        {
            Show();
            Dispatcher.BeginInvoke(new Action(KeepOnScreen), DispatcherPriority.Loaded);   // 숨어 있는 동안 화면 구성이 바뀌었을 수도
        }
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        if (!Activate())
        {
            // Windows 가 포커스 가져오기를 막으면 잠깐 맨 위로 올렸다 원래대로
            bool pinned = Topmost;
            Topmost = true;
            Topmost = pinned;
        }
    }

    // 창만 숨김. 앱은 알림 영역에서 계속 실행 (위치, 열린 패널, 입력 중인 글자 저장)
    public void HideToTray()
    {
        if (DayView.IsDragging) DayView.CancelDrag();
        DayView.Commit();
        SaveWindowState();
        Hide();

        // 처음 한 번만: 꺼진 게 아니라 숨은 거라고 알려줌 (Windows 알림이라 안내 말투로)
        // v2.7~2.8: "StickyTodo는 계속 실행 중" / "오른쪽 아래 하루 아이콘을 누르면 다시 열림. ..."
        if (_tray != null && !TodoStore.Data.TrayNoticeShown)
        {
            TodoStore.Data.TrayNoticeShown = true;
            TodoStore.Save();
            // v3.3: 본문도 캐릭터 말투. 원래: $"작업표시줄 오른쪽 아래의 {이름} 아이콘을 클릭하면 다시 열 수 있습니다. 완전히 종료하려면 ... [종료]를 선택하세요."
            _tray.ShowHint(KshVoice.Say("note.hidden.title", AppInfo.Name), KshVoice.Say("note.hidden.body", ThemeManager.Current.Name));
        }
    }

    // 아이콘 왼쪽 클릭: 보고 있던 창이면 숨기고, 숨었거나 가려져 있으면 앞으로
    public void ToggleWidget()
    {
        bool wasActive = IsActive || (DateTime.UtcNow - _deactivatedAt).TotalMilliseconds < 700;
        bool inView = IsVisible && WindowState != WindowState.Minimized && (Topmost || wasActive);
        if (inView) HideToTray();
        else ShowWidget();
    }

    // ---------- v3.0: KSH Client 가 보낸 테마 ----------

    private IDisposable? _themeWatch;

    private static void TakeThemeRequest(bool save)
    {
        if (ThemeRequest.Take(ThemeRequest.Note) is not { } letter) return;
        ApplyThemeLetter(letter);
        if (save) TodoStore.Save();
    }

    // 모르는 캐릭터 이름이면 캐릭터는 그대로 두고 다크 모드만
    private static void ApplyThemeLetter(ThemeRequest.Letter letter)
    {
        if (ThemePalette.TryFind(letter.Theme) is { } theme) TodoStore.Data.Theme = theme.Key;
        TodoStore.Data.DarkMode = letter.DarkMode;
    }

    // 진짜 종료 (알림 영역 메뉴 "종료", 새로 켠 앱이 이전 것을 닫을 때)
    public void ExitApp()
    {
        _exiting = true;
        Close();
    }

    // 새 할 일 입력줄로 (Ctrl+N, 알림 영역 메뉴)
    public void StartNewItem()
    {
        if (_searching) CloseSearch(restore: true);
        if (_settings) CloseSettings(restore: true);
        if (!_panelOpen) ShowDay(CalView.SelectedDate ?? CalView.Today);
        DayView.FocusNewItem();
    }

    private void SaveWindowState()
    {
        var data = TodoStore.Data;
        data.WidgetLeft = Left + _shiftedLeft;   // 패널 접힌 상태 기준 위치로 저장
        data.WidgetTop = Top;
        data.Topmost = Topmost;
        data.PanelOpen = _panelOpen || (_searching && _dayOpenBeforeSearch) || (_settings && _dayOpenBeforeSettings);
        TodoStore.Save();
    }
}
