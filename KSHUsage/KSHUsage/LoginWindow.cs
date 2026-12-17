using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KshUsage.Services;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace KshUsage;

// claude.ai 로그인 창. 진짜 claude.ai 로그인 화면(이메일 코드, Google 등)을 그대로 띄우고,
// 로그인 쿠키(sessionKey)가 생기면 저절로 닫힘. 비밀번호·코드는 claude.ai 화면에만 들어가고 이 앱은 쿠키만 봄.
//  - 창 제목 줄은 일반 Windows 창 (로그인 창은 익숙한 모양이 믿을 만함) + 위에 지금 주소(호스트)를 항상 보여줌
//  - https 가 아닌 주소로는 안 감. 새 창(Google 로그인 팝업)은 https 면 허용
//  - 원본 위젯과 같이, 창을 열 때 남아 있던 옛 sessionKey 를 지우고 시작 (옛 쿠키로 바로 닫히는 일 방지)
public sealed class LoginWindow : Window
{
    private readonly CoreWebView2Environment _environment;
    private readonly WebView2 _view = new();
    private readonly TextBlock _host = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _loading;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1.2) };
    private bool _checking;

    public bool LoggedIn { get; private set; }

    public static async Task<bool> RunAsync(Window? owner)
    {
        CoreWebView2Environment env;
        try { env = await ClaudeWeb.EnvironmentAsync(); }
        catch { return false; }
        var window = new LoginWindow(env);
        if (owner is { IsVisible: true }) window.Owner = owner;
        window.ShowDialog();
        return window.LoggedIn;
    }

    private LoginWindow(CoreWebView2Environment environment)
    {
        _environment = environment;
        Title = "claude.ai 로그인 · KSH Usage";
        Width = 980;
        Height = 760;
        MinWidth = 520;
        MinHeight = 560;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        SetResourceReference(BackgroundProperty, "BgBrush");
        SetResourceReference(FontFamilyProperty, "UiFont");
        try { Icon = BitmapFrame.Create(ThemeManager.IconUri(ThemeManager.Current)); } catch { }

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        root.RowDefinitions.Add(new RowDefinition());

        // ----- 위: [자물쇠] claude.ai ......... 로그인하면 이 창은 저절로 닫힘 -----
        var bar = new Grid { Margin = new Thickness(16, 0, 16, 0) };
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition());
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var lockIcon = new TextBlock { Text = "\uE72E", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        lockIcon.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        lockIcon.SetResourceReference(TextBlock.ForegroundProperty, "DoneTextBrush");
        _host.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _host.Text = "claude.ai";
        var hint = new TextBlock { Text = KshVoice.Say("usage.loginWindow.hint"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        bar.Children.Add(lockIcon);
        Grid.SetColumn(_host, 1);
        bar.Children.Add(_host);
        Grid.SetColumn(hint, 2);
        bar.Children.Add(hint);
        var barBorder = new Border { Child = bar, BorderThickness = new Thickness(0, 0, 0, 1) };
        barBorder.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        root.Children.Add(barBorder);

        // ----- 아래: claude.ai -----
        Grid.SetRow(_view, 1);
        root.Children.Add(_view);

        // 처음 뜨는 동안 빈 흰 화면 대신 캐릭터 + "claude.ai 여는 중"
        var face = new Image { Width = 96, Height = 96, Source = ThemeManager.Image(ThemeManager.Current, "profile-144.png") };
        RenderOptions.SetBitmapScalingMode(face, BitmapScalingMode.HighQuality);
        var wait = new TextBlock { Text = KshVoice.Say("usage.loginWindow.opening"), FontSize = 13, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
        wait.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(face);
        stack.Children.Add(wait);
        _loading = new Border { Child = stack };
        _loading.SetResourceReference(Border.BackgroundProperty, "BgBrush");
        Grid.SetRow(_loading, 1);
        root.Children.Add(_loading);

        Content = root;
        Loaded += async (_, _) => await StartAsync();
        Closed += (_, _) =>
        {
            _poll.Stop();
            try { _view.Dispose(); } catch { }
        };
        _poll.Tick += async (_, _) => await CheckAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            await _view.EnsureCoreWebView2Async(_environment);
            var web = _view.CoreWebView2;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.IsStatusBarEnabled = false;
            web.CookieManager.DeleteCookies("sessionKey", UsageParser.Origin);

            web.NavigationStarting += (_, e) =>
            {
                if (!Allowed(e.Uri)) e.Cancel = true;
            };
            web.NewWindowRequested += (_, e) =>
            {
                // Google 로그인 등 팝업: https 면 WebView2 가 직접 띄움 (같은 쿠키 폴더). 아니면 막음
                if (!Allowed(e.Uri)) e.Handled = true;
            };
            web.SourceChanged += (_, _) => ShowHost(web.Source);
            web.NavigationCompleted += async (_, _) =>
            {
                _loading.Visibility = Visibility.Collapsed;
                ShowHost(web.Source);
                await CheckAsync();
            };
            web.Navigate(UsageParser.Origin + "/login");
            _poll.Start();
        }
        catch (Exception ex)
        {
            if (_loading.Child is StackPanel s && s.Children[^1] is TextBlock t)
                t.Text = KshVoice.Say("usage.loginWindow.failed", ex.Message);   // 원래: "claude.ai 를 열지 못함: " + ex.Message
        }
    }

    private static bool Allowed(string uri)
        => uri == "about:blank" || (Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps);

    private void ShowHost(string? source)
    {
        _host.Text = Uri.TryCreate(source, UriKind.Absolute, out var u) ? u.Host : "claude.ai";
    }

    // 로그인 쿠키가 생겼으면 닫음
    private async Task CheckAsync()
    {
        if (_checking || LoggedIn || _view.CoreWebView2 == null) return;
        _checking = true;
        try
        {
            var cookies = await _view.CoreWebView2.CookieManager.GetCookiesAsync(UsageParser.Origin);
            if (cookies.Any(c => c.Name == "sessionKey" && !string.IsNullOrEmpty(c.Value)))
            {
                LoggedIn = true;
                _poll.Stop();
                await Task.Delay(400);   // claude.ai 가 로그인 뒤 다른 쿠키(Cloudflare 등)까지 쓰게 잠깐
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
