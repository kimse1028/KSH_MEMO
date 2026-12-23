using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using KshClient.Services;

namespace KshClient.Views;

// 앱 하나의 지금 상태 (카드가 그리는 값). WPF 판 Views/ProductCard.cs 의 ProductState 와 같음
public sealed class ProductState
{
    public ProductState(Product product, AppTheme theme)
    {
        Product = product;
        Theme = theme;
    }

    public Product Product { get; }
    public Installed? Installed { get; set; }
    public (Release Release, ReleaseAsset Asset)? Latest { get; set; }
    public AppTheme Theme { get; set; }
    public bool Running { get; set; }

    // 작업 중: 버튼 글자(받는 중/설치 중/업데이트 중/제거 중/대기 중) + 상태 줄 자세한 글자. null 이면 쉬는 중
    public string? BusyLabel { get; set; }
    public string? BusyDetail { get; set; }
    public double? Progress { get; set; }   // 0~1, null = 얼마나 남았는지 모름 (설치 중)
    public string? Error { get; set; }

    public bool WindowsOnly => MacApps.WindowsOnly(Product);   // Mac 판이 없는 앱 (Mac Client 에만 있는 상태)
    public bool Busy => BusyLabel != null;
    public bool Waiting => BusyLabel == "대기 중";
    public Version InstalledVersion => ReleaseFeed.ParseVersion(Installed?.Version);
    public bool HasUpdate => Installed != null && Latest is { } l && l.Release.Version > InstalledVersion;
}

// 카드 한 장: [앱 아이콘] 이름/한 줄 설명 · 기능 · (설치됨이면) 테마 줄 · 상태 · [주 버튼] [더 보기]
// 뒤에 그 앱이 지금 쓰는 캐릭터 SD 를 옅게 (앱 테마를 바꾸면 카드 그림도 같이 바뀜). WPF 판과 같은 모양·같은 글자
public sealed class ProductCard : Panel
{
    public ProductState State { get; }

    public event Action<ProductCard>? PrimaryClicked;
    public event Action<ProductCard>? ThemeClicked;
    public event Action<ProductCard, string>? MenuClicked;   // "open" / "folder" / "reinstall" / "uninstall" / "page"

    private readonly Image _watermark;
    private readonly Border _themeRow;
    private readonly Ellipse _themeFace;
    private readonly TextBlock _themeName;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _statusText;
    private readonly Border _progressTrack;
    private readonly Border _progressFill;
    private readonly Button _primary;
    private readonly Button _more;
    private readonly TranslateTransform _indeterminate = new();
    private readonly Border _shadow;
    private DispatcherTimer? _sweep;

    public ProductCard(ProductState state)
    {
        State = state;
        var product = state.Product;
        Margin = new Thickness(10, 0, 10, 0);

        // 그림자 판 + 내용 판 (WPF 판: DropShadowEffect BlurRadius 22, Opacity 0.07)
        _shadow = new Border { CornerRadius = new CornerRadius(18) }.Res(Border.BackgroundProperty, "SurfaceBrush");
        Children.Add(_shadow);
        UpdateShadow();
        var face = new Border { CornerRadius = new CornerRadius(18), ClipToBounds = true }.Res(Border.BackgroundProperty, "SurfaceBrush");
        Children.Add(face);
        var root = new Grid();
        face.Child = root;

        _watermark = new Image
        {
            // 카드 위쪽 빈자리까지 채우게 크게, 대신 더 옅게 (WPF 판과 같은 값)
            Height = 300, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -14, -26), IsHitTestVisible = false, Opacity = 0.12,
        };
        RenderOptions.SetBitmapInterpolationMode(_watermark, BitmapInterpolationMode.HighQuality);
        root.Children.Add(_watermark);

        // v3.6 카드 네 장: 폭이 좁아져서 옆 여백을 줄임 (원래 28, 26, 28, 24)
        var body = new Grid { Margin = new Thickness(22, 26, 22, 24), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto,Auto") };
        root.Children.Add(body);

        // ----- 0: 아이콘 + 이름 -----
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        var icon = new Image { Width = 60, Height = 60, Source = AppIcon(product.DefaultTheme), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapInterpolationMode(icon, BitmapInterpolationMode.HighQuality);
        head.Children.Add(icon);
        var names = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };   // 원래 16
        Grid.SetColumn(names, 1);
        names.Children.Add(new TextBlock { Text = product.Name, FontSize = 20, FontWeight = FontWeight.Bold }.Res(TextBlock.ForegroundProperty, "TextBrush"));
        names.Children.Add(new TextBlock { Text = product.Tagline, FontSize = 12, Margin = new Thickness(1, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }
            .Res(TextBlock.ForegroundProperty, "SecondaryBrush"));
        head.Children.Add(names);
        body.Children.Add(head);

        // ----- 1: 기능 한 줄 -----
        // Mac: "알림 영역" -> "메뉴 막대"
        var features = new TextBlock { Text = Platform.MacWords(product.Features), FontSize = 12, Margin = new Thickness(1, 18, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }
            .Res(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetRow(features, 1);
        body.Children.Add(features);

        // ----- 3: 테마 줄 (설치됐을 때만) -----
        _themeFace = new Ellipse { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
        var themeLabel = new TextBlock { Text = "테마", FontSize = 11 }.Res(TextBlock.ForegroundProperty, "MutedBrush");
        _themeName = new TextBlock { FontSize = 13, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }
            .Res(TextBlock.ForegroundProperty, "TextBrush");
        var themeText = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        themeText.Children.Add(themeLabel);
        themeText.Children.Add(_themeName);
        var chevron = KshUi.Icon("\uE76C", 11, "WaitingBrush");
        var themeGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        themeGrid.Children.Add(_themeFace);
        Grid.SetColumn(themeText, 1);
        themeGrid.Children.Add(themeText);
        Grid.SetColumn(chevron, 2);
        themeGrid.Children.Add(chevron);
        _themeRow = new Border
        {
            Child = themeGrid, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 16),
        }.Res(Border.BackgroundProperty, "BgBrush");
        ToolTip.SetTip(_themeRow, $"{product.Name} 테마 바꾸기");
        _themeRow.Clickable(() => ThemeClicked?.Invoke(this));
        _themeRow.PointerExited += (_, _) => _themeRow.Res(Border.BackgroundProperty, "BgBrush");
        Grid.SetRow(_themeRow, 3);
        body.Children.Add(_themeRow);

        // ----- 4: 상태 + 진행 막대 -----
        // v3.6: 카드가 좁아져서 긴 오류는 두 줄까지 (원래: 한 줄, 넘치면 끝의 오류 코드가 잘림). 점은 첫 줄 가운데
        _statusDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(1, 5, 8, 0) };
        _statusText = new TextBlock { FontSize = 12, LineHeight = 17, MaxLines = 2, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var statusLine = new DockPanel { LastChildFill = true };
        statusLine.Children.Add(_statusDot);
        statusLine.Children.Add(_statusText);
        _progressFill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 }
            .Res(Border.BackgroundProperty, "AccentBrush");
        _progressTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 10, 0, 0), Child = _progressFill, ClipToBounds = true }
            .Res(Border.BackgroundProperty, "AccentSoftBrush");
        var status = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        status.Children.Add(statusLine);
        status.Children.Add(_progressTrack);
        Grid.SetRow(status, 4);
        body.Children.Add(status);

        // ----- 5: [주 버튼] [더 보기] -----
        _primary = new Button { Height = 38, MinWidth = 132, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(22, 0, 22, 0) }.Themed("PrimaryButton");
        _primary.Click += (_, _) => PrimaryClicked?.Invoke(this);
        _more = new Button { Content = "\uE712", Width = 38, Height = 38, Margin = new Thickness(8, 0, 0, 0) }.Themed("IconButton");
        ToolTip.SetTip(_more, "더 보기");
        _more.Click += (_, _) => OpenMenu();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(_primary);
        actions.Children.Add(_more);
        Grid.SetRow(actions, 5);
        body.Children.Add(actions);

        Render(FeedState.Loading);
    }

    public void UpdateShadow()
        => _shadow.BoxShadow = BoxShadows.Parse(ThemeManager.IsDark ? "0 2 22 0 #33000000" : "0 2 22 0 #12000000");

    public string PrimaryTextForTest => _primary.Content as string ?? "";
    public bool PrimaryEnabledForTest => _primary.IsEnabled;
    public bool ButtonsShownForTest => _primary.IsVisible || _more.IsVisible;
    public string StatusTextForTest => _statusText.Text ?? "";
    public bool ThemeRowShownForTest => _themeRow.IsVisible;
    public string ThemeNameForTest => _themeName.Text ?? "";
    public IImage? WatermarkForTest => _watermark.Source;
    public bool ProgressShownForTest => _progressTrack.IsVisible;
    public IBrush? StatusBrushForTest => _statusText.Foreground;

    // 릴리스 목록 상태 (카드 문구가 달라짐)
    public enum FeedState { Loading, Ready, Failed }

    public void Render(FeedState feedState)
    {
        var s = State;
        var product = s.Product;

        // 뒤 그림 + 테마 줄: 앱이 지금 쓰는 캐릭터 (안 깔렸으면 기본 캐릭터)
        var theme = s.Installed != null ? s.Theme.Theme : ThemePalette.TryFind(product.DefaultTheme)!;
        _watermark.Source = ThemePalette.Image(theme, "sd-384.png");
        _themeFace.Fill = new ImageBrush(ThemePalette.Image(s.Theme.Theme, "profile-144.png")) { Stretch = Stretch.UniformToFill };
        _themeName.Text = s.Theme.Theme.Name + (s.Theme.Dark ? " · 다크" : "") + (s.Theme.Pending ? " · 켜면 적용" : "");
        _themeRow.IsVisible = s.Installed != null;

        // 상태 줄 + 주 버튼 (WPF 판과 같은 글자)
        string status;
        string dot;
        string text;
        bool enabled = true;
        if (s.Busy)
        {
            status = s.BusyDetail ?? s.BusyLabel!;
            dot = "ProgressBrush";
            text = s.BusyLabel!;
            enabled = false;
        }
        else if (s.WindowsOnly)
        {
            text = "";
            dot = "WaitingBrush";
            status = "Windows 에서만 지원";
        }
        else if (s.Installed == null)
        {
            text = "설치";
            dot = "WaitingBrush";
            if (s.Latest is { } l) status = $"설치 안 됨 · {l.Release.VersionText} · {Installer.Size(l.Asset.Size)}";
            else if (feedState == FeedState.Loading) { status = "설치 안 됨 · 새 버전 확인 중"; enabled = false; }
            else { status = KshVoice.Say("client.card.noRelease"); enabled = false; }   // 원래: "설치 안 됨 · 받을 수 있는 릴리스를 못 찾음"
        }
        else if (s.HasUpdate)
        {
            text = "업데이트";
            dot = "ProgressBrush";
            status = $"새 버전 {s.Latest!.Value.Release.VersionText} · 지금 {s.Installed.Version}";
        }
        else
        {
            text = "열기";
            dot = "DoneBrush";
            status = (feedState == FeedState.Ready && s.Latest != null ? "최신 · " : "설치됨 · ") + s.Installed.Version + (s.Running ? " · 실행 중" : "");
        }
        bool error = s.Error != null && !s.Busy;
        if (error)
        {
            status = s.Error!;   // 말투 안 붙임: 한 줄이라 감탄사가 붙으면 오류 코드가 잘림 (v3.2 CI 캡처 12-error)
            dot = "HoldBrush";
        }
        _statusText.Text = status;
        ToolTip.SetTip(_statusText, error ? status : null);   // 오류 글이 길어 잘려도 마우스를 올리면 전부
        _statusText.Res(TextBlock.ForegroundProperty, error ? "HoldTextBrush" : "SecondaryBrush");
        _statusDot.Res(Shape.FillProperty, dot);
        _primary.Content = text;
        _primary.IsEnabled = enabled;
        _primary.IsVisible = _more.IsVisible = !s.WindowsOnly;   // 누를 것이 없음
        _more.IsEnabled = !s.Busy && (s.Installed != null || s.Latest != null);

        // 진행 막대: 받는 중이면 비율, 설치 중이면 왔다 갔다
        _progressTrack.IsVisible = s.Busy && !s.Waiting;
        if (s.Busy && s.Progress is double p)
        {
            StopIndeterminate();
            _progressFill.Width = Math.Max(4, (Bounds.Width > 0 ? Bounds.Width - 44 : 228) * Math.Clamp(p, 0, 1));   // 44 = 옆 여백 22 x 2 (원래 56, 360)
        }
        else if (s.Busy) StartIndeterminate();
        else StopIndeterminate();
    }

    private void StartIndeterminate()
    {
        if (_sweep != null) return;
        _progressFill.Width = 90;
        _progressFill.RenderTransform = _indeterminate;
        var started = DateTime.UtcNow;
        _sweep = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) =>
        {
            // 1.3초에 한 번 왼쪽 밖 -> 오른쪽 끝, 천천히 시작해서 천천히 멈춤 (WPF 판 SineEase EaseInOut)
            double travel = Math.Max(200, Bounds.Width - 44);   // 원래 56
            double t = (DateTime.UtcNow - started).TotalSeconds % 1.3 / 1.3;
            double eased = -(Math.Cos(Math.PI * t) - 1) / 2;
            _indeterminate.X = -90 + (travel + 90) * eased;
        });
        _sweep.Start();
    }

    private void StopIndeterminate()
    {
        if (_sweep == null) return;
        _sweep.Stop();
        _sweep = null;
        _indeterminate.X = 0;
        _progressFill.RenderTransform = null;
    }

    private void OpenMenu()
    {
        var s = State;
        var menu = new ContextMenu { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Add(string header, string action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => MenuClicked?.Invoke(this, action);
            menu.Items.Add(item);
        }
        foreach (var (header, action) in MenuItemsFor(s))
        {
            if (action == "-") menu.Items.Add(new Separator());
            else Add(header, action);
        }
        menu.Open(_more);
    }

    // 더 보기 메뉴 (Mac: "설치 폴더 열기" 대신 "Finder 에서 보기")
    public static IEnumerable<(string Header, string Action)> MenuItemsFor(ProductState s)
    {
        if (s.Installed != null)
        {
            if (s.HasUpdate) yield return ("바뀐 점 보기", "page");   // v3.9: 필요한 업데이트인지 먼저 보게 (그 앱 릴리스 페이지)
            if (s.HasUpdate) yield return ("열기", "open");
            yield return (Platform.IsMac ? "Finder 에서 보기" : "설치 폴더 열기", "folder");
            if (s.Latest != null) yield return ("다시 설치", "reinstall");
            yield return ("", "-");
            yield return ("제거…", "uninstall");
        }
        else if (s.Latest != null)
        {
            yield return ("릴리스 페이지에서 보기", "page");
        }
    }

    // 앱 아이콘(icon.ico)에서 가장 큰 그림 (256 PNG). ico 머리를 읽어 가장 큰 칸만 꺼냄
    private static readonly Dictionary<string, Bitmap> Icons = new();

    public static Bitmap AppIcon(string themeKey)
    {
        if (Icons.TryGetValue(themeKey, out var cached)) return cached;
        var theme = ThemePalette.TryFind(themeKey)!;
        using var stream = AssetLoader.Open(ThemePalette.IconUri(theme));
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var bytes = memory.ToArray();
        Bitmap bitmap;
        try
        {
            int count = BitConverter.ToUInt16(bytes, 4), best = -1;
            long bestSize = -1;
            for (int i = 0; i < count; i++)
            {
                int entry = 6 + i * 16;
                int w = bytes[entry] == 0 ? 256 : bytes[entry];
                if (w > bestSize) { bestSize = w; best = entry; }
            }
            int length = BitConverter.ToInt32(bytes, best + 8), offset = BitConverter.ToInt32(bytes, best + 12);
            bitmap = new Bitmap(new MemoryStream(bytes, offset, length));
        }
        catch
        {
            bitmap = ThemePalette.Image(theme, "profile-144.png");   // ico 를 못 읽으면 얼굴 그림
        }
        Icons[themeKey] = bitmap;
        return bitmap;
    }
}
