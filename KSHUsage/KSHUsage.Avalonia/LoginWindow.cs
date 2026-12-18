using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using KshUsage.Services;

namespace KshUsage;

// claude.ai 로그인 창 (Avalonia 판, 3.5). 진짜 claude.ai 로그인 화면(이메일 코드, Google 등)을 운영체제 웹 엔진으로 띄우고
// 로그인 쿠키(sessionKey)가 생기면 쿠키를 가져와 저장(키체인)하고 저절로 닫힘. 비밀번호·코드는 claude.ai 화면에만 들어감.
//  - Mac: WKWebView (Safari 와 같은 엔진), Windows: WebView2 (WPF 판과 같은 쿠키 폴더)
//  - 위에 지금 주소(호스트)를 항상 보여줌. https 가 아닌 주소로는 안 감. 새 창(Google 로그인 등)은 같은 창에서 엶
//  - 창을 열 때 남아 있던 옛 sessionKey 를 지우고 시작 (옛 쿠키로 바로 닫히는 일 방지, WPF 판과 같음)
public sealed class LoginWindow : Window
{
    // 로그아웃한 뒤 처음 여는 로그인 창은 웹 엔진의 claude.ai 쿠키를 전부 지우고 시작
    public static bool ForgetSessionOnNextOpen { get; set; }

    private readonly NativeWebView _view = new();
    private readonly TextBlock _host = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _wait = new() { FontSize = 13, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Border _loading;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1.2) };
    private bool _checking;
    private bool _ready;

    public bool LoggedIn { get; private set; }

    public static async Task<bool> RunAsync(Window? owner)
    {
        var window = new LoginWindow();
        if (owner is { IsVisible: true }) await window.ShowDialog(owner);
        else
        {
            var closed = new TaskCompletionSource();
            window.Closed += (_, _) => closed.TrySetResult();
            window.Show();
            await closed.Task;
        }
        return window.LoggedIn;
    }

    private LoginWindow()
    {
        Title = "claude.ai 로그인 · KSH Usage";
        Width = 980;
        Height = 760;
        MinWidth = 520;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this.Res(BackgroundProperty, "BgBrush");
        this.Res(FontFamilyProperty, "UiFont");
        try { Icon = new WindowIcon(Avalonia.Platform.AssetLoader.Open(ThemePalette.IconUri(ThemeManager.Current))); } catch { }

        var root = new Grid { RowDefinitions = new RowDefinitions("40,*") };

        // ----- 위: [자물쇠] claude.ai ......... 로그인하면 이 창은 저절로 닫힘 -----
        var bar = new Grid { Margin = new Thickness(16, 0), ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var lockIcon = KshUi.Icon("\uE72E", 12, "DoneTextBrush");
        lockIcon.Margin = new Thickness(0, 0, 8, 0);
        _host.Res(TextBlock.ForegroundProperty, "TextBrush");
        _host.Text = "claude.ai";
        var hint = new TextBlock { Text = KshVoice.Say("usage.loginWindow.hint"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        hint.Res(TextBlock.ForegroundProperty, "MutedBrush");
        bar.Children.Add(lockIcon);
        Grid.SetColumn(_host, 1);
        bar.Children.Add(_host);
        Grid.SetColumn(hint, 2);
        bar.Children.Add(hint);
        var barBorder = new Border { Child = bar, BorderThickness = new Thickness(0, 0, 0, 1) };
        barBorder.Res(Border.BorderBrushProperty, "LineBrush");
        root.Children.Add(barBorder);

        // ----- 아래: claude.ai -----
        Grid.SetRow(_view, 1);
        root.Children.Add(_view);

        // 처음 뜨는 동안 빈 흰 화면 대신 캐릭터 + "claude.ai 여는 중"
        var face = new Image { Width = 96, Height = 96, Source = ThemeManager.Image(ThemeManager.Current, "profile-144.png") };
        RenderOptions.SetBitmapInterpolationMode(face, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        _wait.Text = KshVoice.Say("usage.loginWindow.opening");
        _wait.Res(TextBlock.ForegroundProperty, "SecondaryBrush");
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(face);
        stack.Children.Add(_wait);
        _loading = new Border { Child = stack };
        _loading.Res(Border.BackgroundProperty, "BgBrush");
        Grid.SetRow(_loading, 1);
        root.Children.Add(_loading);
        Content = root;

        _view.EnvironmentRequested += (_, e) =>
        {
            switch (e)
            {
                case AppleWKWebViewEnvironmentRequestedEventArgs apple:
                    // 로그인이 남도록 기본(영구) 저장소. 이름 끝은 Safari 와 같게
                    apple.ApplicationNameForUserAgent = ClaudeWeb.SafariSuffix;
                    break;
                case WindowsWebView2EnvironmentRequestedEventArgs win:
                    win.UserDataFolder = ClaudeWeb.WebView2Folder;   // WPF 판과 같은 폴더
                    win.Language = "ko-KR";
                    break;
            }
        };
        _view.AdapterCreated += (_, _) => Start();
        _view.NavigationStarted += (_, e) =>
        {
            if (!Allowed(e.Request)) e.Cancel = true;
        };
        _view.NewWindowRequested += (_, e) =>
        {
            // Google 로그인 등 새 창: 같은 창에서 엶 (https 만)
            e.Handled = true;
            if (Allowed(e.Request) && e.Request is { } uri) _view.Navigate(uri);
        };
        _view.NavigationCompleted += async (_, e) =>
        {
            _loading.IsVisible = false;
            ShowHost(e.Request ?? _view.Source);
            await CheckAsync();
        };
        _poll.Tick += async (_, _) => await CheckAsync();
        Closed += (_, _) => _poll.Stop();
    }

    private void Start()
    {
        if (_ready) return;
        _ready = true;
        try
        {
            if (_view.TryGetCookieManager() is { } cookies)
            {
                // 옛 sessionKey 를 지우고 시작 (로그아웃한 뒤면 claude.ai 쿠키 전부)
                foreach (var domain in new[] { ".claude.ai", "claude.ai" })
                    cookies.DeleteCookie("sessionKey", domain, "/");
                if (ForgetSessionOnNextOpen)
                {
                    _ = ForgetAllAsync(cookies);
                    ForgetSessionOnNextOpen = false;
                }
            }
            _view.Navigate(new Uri(UsageParser.Origin + "/login"));
            _poll.Start();
        }
        catch (Exception ex)
        {
            _wait.Text = KshVoice.Say("usage.loginWindow.failed", ex.Message);
        }
    }

    private static async Task ForgetAllAsync(NativeWebViewCookieManager cookies)
    {
        try
        {
            foreach (var c in await cookies.GetCookiesAsync())
                if (ClaudeWeb.IsClaude(c.Domain)) cookies.DeleteCookie(c);
        }
        catch { }
    }

    private static bool Allowed(Uri? uri) => uri != null && (uri.Scheme == Uri.UriSchemeHttps || uri.ToString() == "about:blank");

    private void ShowHost(Uri? source) => _host.Text = source?.Host is { Length: > 0 } h ? h : "claude.ai";

    // 로그인 쿠키가 생겼으면 쿠키를 가져오고 닫음
    private async Task CheckAsync()
    {
        if (_checking || LoggedIn || _view.TryGetCookieManager() is not { } manager) return;
        _checking = true;
        try
        {
            var cookies = await manager.GetCookiesAsync();
            if (cookies.Any(c => c.Name == "sessionKey" && ClaudeWeb.IsClaude(c.Domain) && !string.IsNullOrEmpty(c.Value)))
            {
                LoggedIn = true;
                _poll.Stop();
                await Task.Delay(400);   // claude.ai 가 로그인 뒤 다른 쿠키(Cloudflare 등)까지 쓰게 잠깐
                ClaudeWeb.Store(await manager.GetCookiesAsync(), _view.UserAgent);
                Close();
            }
        }
        catch
        {
            // 창이 닫히는 중이면 그냥
        }
        finally
        {
            _checking = false;
        }
    }
}
