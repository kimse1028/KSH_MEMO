using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using KshClient.Services;

namespace KshClient.Views;

// 앱 하나의 지금 상태 (카드가 그리는 값)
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

    public bool Busy => BusyLabel != null;
    public bool Waiting => BusyLabel == "대기 중";
    public Version InstalledVersion => ReleaseFeed.ParseVersion(Installed?.Version);
    public bool HasUpdate => Installed != null && Latest is { } l && l.Release.Version > InstalledVersion;
}

// 카드 한 장: [앱 아이콘] 이름/한 줄 설명 · 기능 · (설치됨이면) 테마 줄 · 상태 · [주 버튼] [더 보기]
// 뒤에 그 앱이 지금 쓰는 캐릭터 SD 를 옅게 (앱 테마를 바꾸면 카드 그림도 같이 바뀜)
public sealed class ProductCard : Border
{
    public ProductState State { get; }

    public event Action<ProductCard>? PrimaryClicked;
    public event Action<ProductCard>? ThemeClicked;
    public event Action<ProductCard, string>? MenuClicked;   // "open" / "folder" / "reinstall" / "uninstall" / "page"

    private readonly Image _watermark;
    private readonly Border _themeRow;
    private readonly Image _themeFace;
    private readonly TextBlock _themeName;
    private readonly Ellipse _statusDot;
    private readonly TextBlock _statusText;
    private readonly Border _progressTrack;
    private readonly Border _progressFill;
    private readonly Button _primary;
    private readonly Button _more;
    private readonly TranslateTransform _indeterminate = new();

    public ProductCard(ProductState state)
    {
        State = state;
        var product = state.Product;
        CornerRadius = new CornerRadius(18);
        Margin = new Thickness(10, 0, 10, 0);
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 2, Direction = 270, Opacity = 0.07, Color = Colors.Black };

        var root = new Grid { ClipToBounds = true };
        // 카드 모서리 둥근 모양대로 자름 (뒤 그림이 모서리 밖으로 안 나가게)
        root.SizeChanged += (_, e) => root.Clip = new RectangleGeometry(new Rect(e.NewSize), 18, 18);
        Child = root;

        _watermark = new Image
        {
            // 카드 위쪽 빈자리까지 채우게 크게, 대신 더 옅게 (원래 값: Height 196, Margin 0,0,-6,-18, Opacity 0.14)
            Height = 300, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -14, -26), IsHitTestVisible = false, Opacity = 0.12,
        };
        RenderOptions.SetBitmapScalingMode(_watermark, BitmapScalingMode.HighQuality);
        root.Children.Add(_watermark);

        // v3.6 카드 네 장: 폭이 좁아져서 옆 여백을 줄임 (원래 28, 26, 28, 24)
        var body = new Grid { Margin = new Thickness(22, 26, 22, 24) };
        for (int i = 0; i < 6; i++) body.RowDefinitions.Add(new RowDefinition { Height = i == 2 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
        root.Children.Add(body);

        // ----- 0: 아이콘 + 이름 -----
        var head = new Grid();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        var icon = new Image { Width = 60, Height = 60, Source = AppIcon(product.DefaultTheme), VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
        head.Children.Add(icon);
        var names = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };   // 원래 16
        Grid.SetColumn(names, 1);
        var title = new TextBlock { Text = product.Name, FontSize = 20, FontWeight = FontWeights.Bold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var tagline = new TextBlock { Text = product.Tagline, FontSize = 12, Margin = new Thickness(1, 4, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        tagline.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        names.Children.Add(title);
        names.Children.Add(tagline);
        head.Children.Add(names);
        body.Children.Add(head);

        // ----- 1: 기능 한 줄 -----
        var features = new TextBlock { Text = product.Features, FontSize = 12, Margin = new Thickness(1, 18, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        features.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        Grid.SetRow(features, 1);
        body.Children.Add(features);

        // ----- 3: 테마 줄 (설치됐을 때만) -----
        _themeFace = new Image { Width = 30, Height = 30, VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(_themeFace, BitmapScalingMode.HighQuality);
        var themeLabel = new TextBlock { Text = "테마", FontSize = 11 };
        themeLabel.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _themeName = new TextBlock { FontSize = 13, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        _themeName.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var themeText = new StackPanel { Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        themeText.Children.Add(themeLabel);
        themeText.Children.Add(_themeName);
        var chevron = new TextBlock { Text = "\uE76C", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        chevron.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");
        var themeGrid = new Grid();
        themeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        themeGrid.ColumnDefinitions.Add(new ColumnDefinition());
        themeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        themeGrid.Children.Add(_themeFace);
        Grid.SetColumn(themeText, 1);
        themeGrid.Children.Add(themeText);
        Grid.SetColumn(chevron, 2);
        themeGrid.Children.Add(chevron);
        _themeRow = new Border
        {
            Child = themeGrid, CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 10, 14, 10),
            Margin = new Thickness(0, 0, 0, 16), Cursor = Cursors.Hand, ToolTip = $"{product.Name} 테마 바꾸기",
        };
        _themeRow.SetResourceReference(BackgroundProperty, "BgBrush");
        _themeRow.MouseEnter += (_, _) => _themeRow.SetResourceReference(BackgroundProperty, "HoverBrush");
        _themeRow.MouseLeave += (_, _) => _themeRow.SetResourceReference(BackgroundProperty, "BgBrush");
        _themeRow.MouseLeftButtonUp += (_, _) => ThemeClicked?.Invoke(this);
        Grid.SetRow(_themeRow, 3);
        body.Children.Add(_themeRow);

        // ----- 4: 상태 + 진행 막대 -----
        // v3.6: 카드가 좁아져서 긴 오류는 두 줄까지 (원래: 한 줄, 넘치면 끝의 오류 코드가 잘림). 점은 첫 줄 가운데
        _statusDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(1, 5, 8, 0) };
        _statusText = new TextBlock { FontSize = 12, LineHeight = 17, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, MaxHeight = 34, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis };
        var statusLine = new DockPanel { LastChildFill = true };
        statusLine.Children.Add(_statusDot);
        statusLine.Children.Add(_statusText);
        _progressFill = new Border { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        _progressFill.SetResourceReference(BackgroundProperty, "AccentBrush");
        _progressTrack = new Border { Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 10, 0, 0), Child = _progressFill, ClipToBounds = true };
        _progressTrack.SetResourceReference(BackgroundProperty, "AccentSoftBrush");
        var status = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        status.Children.Add(statusLine);
        status.Children.Add(_progressTrack);
        Grid.SetRow(status, 4);
        body.Children.Add(status);

        // ----- 5: [주 버튼] [더 보기] -----
        _primary = new Button { Height = 38, MinWidth = 132, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(22, 0, 22, 0) };
        _primary.SetResourceReference(StyleProperty, "PrimaryButton");
        _primary.Click += (_, _) => PrimaryClicked?.Invoke(this);
        _more = new Button { Content = "\uE712", Width = 38, Height = 38, Margin = new Thickness(8, 0, 0, 0), ToolTip = "더 보기" };
        _more.SetResourceReference(StyleProperty, "IconButton");
        _more.Click += (_, _) => OpenMenu();
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        actions.Children.Add(_primary);
        actions.Children.Add(_more);
        Grid.SetRow(actions, 5);
        body.Children.Add(actions);

        Render(feedState: FeedState.Loading);
    }

    public string PrimaryTextForTest => _primary.Content as string ?? "";
    public bool PrimaryEnabledForTest => _primary.IsEnabled;
    public string StatusTextForTest => _statusText.Text;
    public bool ThemeRowShownForTest => _themeRow.Visibility == Visibility.Visible;
    public string ThemeNameForTest => _themeName.Text;
    public ImageSource? WatermarkForTest => _watermark.Source;

    // 릴리스 목록 상태 (카드 문구가 달라짐)
    public enum FeedState { Loading, Ready, Failed }

    public void Render(FeedState feedState)
    {
        var s = State;
        var product = s.Product;

        // 뒤 그림 + 테마 줄: 앱이 지금 쓰는 캐릭터 (안 깔렸으면 기본 캐릭터)
        var theme = s.Installed != null ? s.Theme.Theme : ThemePalette.TryFind(product.DefaultTheme)!;
        _watermark.Source = ThemePalette.Image(theme, "sd-384.png");
        _themeFace.Source = ThemePalette.Image(s.Theme.Theme, "profile-144.png");
        _themeName.Text = s.Theme.Theme.Name + (s.Theme.Dark ? " · 다크" : "") + (s.Theme.Pending ? " · 켜면 적용" : "");
        _themeRow.Visibility = s.Installed != null ? Visibility.Visible : Visibility.Collapsed;

        // 상태 줄 + 주 버튼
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
        if (s.Error != null && !s.Busy)
        {
            status = s.Error;   // 말투 안 붙임: 한 줄이라 감탄사가 붙으면 오류 코드가 잘림 (v3.2 CI 캡처 12-error)
            dot = "HoldBrush";
        }
        _statusText.Text = status;
        _statusText.ToolTip = s.Error != null && !s.Busy ? status : null;   // 오류 글이 길어 잘려도 마우스를 올리면 전부
        _statusText.SetResourceReference(TextBlock.ForegroundProperty, s.Error != null && !s.Busy ? "HoldTextBrush" : "SecondaryBrush");
        _statusDot.SetResourceReference(Shape.FillProperty, dot);
        _primary.Content = text;
        _primary.IsEnabled = enabled;
        _more.IsEnabled = !s.Busy && (s.Installed != null || s.Latest != null);

        // 진행 막대: 받는 중이면 비율, 설치 중이면 왔다 갔다
        _progressTrack.Visibility = s.Busy && !s.Waiting ? Visibility.Visible : Visibility.Collapsed;
        if (s.Busy && s.Progress is double p)
        {
            StopIndeterminate();
            _progressFill.HorizontalAlignment = HorizontalAlignment.Left;
            _progressFill.Width = Math.Max(4, (ActualWidth > 0 ? ActualWidth - 44 : 228) * Math.Clamp(p, 0, 1));   // 44 = 옆 여백 22 x 2 (원래 56, 360)
        }
        else if (s.Busy) StartIndeterminate();
        else StopIndeterminate();
    }

    private bool _animating;

    private void StartIndeterminate()
    {
        if (_animating) return;
        _animating = true;
        _progressFill.Width = 90;
        _progressFill.RenderTransform = _indeterminate;
        double travel = Math.Max(200, ActualWidth - 44);   // 원래 56
        var animation = new DoubleAnimation(-90, travel, TimeSpan.FromSeconds(1.3))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        _indeterminate.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private void StopIndeterminate()
    {
        if (!_animating) return;
        _animating = false;
        _indeterminate.BeginAnimation(TranslateTransform.XProperty, null);
        _indeterminate.X = 0;
        _progressFill.RenderTransform = null;
    }

    private void OpenMenu()
    {
        var s = State;
        var menu = new ContextMenu { PlacementTarget = _more, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, string action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => MenuClicked?.Invoke(this, action);
            menu.Items.Add(item);
        }
        if (s.Installed != null)
        {
            if (s.HasUpdate) Add("바뀐 점 보기", "page");   // v3.9: 필요한 업데이트인지 먼저 보게 (그 앱 릴리스 페이지)
            if (s.HasUpdate) Add("열기", "open");
            Add("설치 폴더 열기", "folder");
            if (s.Latest != null) Add("다시 설치", "reinstall");
            menu.Items.Add(new Separator());
            Add("제거…", "uninstall");
        }
        else if (s.Latest != null)
        {
            Add("릴리스 페이지에서 보기", "page");
        }
        menu.IsOpen = true;
    }

    // 앱 아이콘(icon.ico)에서 가장 큰 그림 (256 PNG)
    private static readonly Dictionary<string, BitmapSource> Icons = new();

    public static BitmapSource AppIcon(string themeKey)
    {
        if (Icons.TryGetValue(themeKey, out var cached)) return cached;
        var theme = ThemePalette.TryFind(themeKey)!;
        var decoder = BitmapDecoder.Create(ThemePalette.IconUri(theme), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
        frame.Freeze();
        Icons[themeKey] = frame;
        return frame;
    }
}
