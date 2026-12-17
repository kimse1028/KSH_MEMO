using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace KshUsage.Services;

// claude.ai 와 이야기하는 곳 (보이지 않는 WebView2 하나).
// 원본 claude-usage-widget 과 같은 방식: claude.ai 는 Cloudflare 가 일반 HTTP 요청을 막아서,
// 진짜 브라우저(여기선 Windows 에 깔린 Edge 엔진 WebView2)로 주소를 열고 받은 글자를 읽음.
//  - 로그인 쿠키(sessionKey)와 Cloudflare 통과 쿠키는 WebView2 폴더 %LocalAppData%\KSHUsage\WebView2 에 브라우저가 보관
//  - 로그인 창(LoginWindow)도 같은 폴더를 써서, 거기서 로그인하면 여기서 바로 읽힘
//  - 전부 UI 스레드에서 부름 (WebView2 규칙). 한 번에 하나씩만 엶
public static class ClaudeWeb
{
    public static string DataFolder => Path.Combine(UsageSettings.FolderPath, "WebView2");

    private static Task<CoreWebView2Environment>? _environment;
    private static HwndSource? _host;
    private static CoreWebView2Controller? _controller;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    // WebView2 런타임 버전 (없으면 null -> 설치 안내). Windows 11 과 최근 Windows 10 에는 기본으로 있음
    public static string? RuntimeVersion()
    {
        try { return CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch { return null; }
    }

    public const string RuntimeDownload = "https://developer.microsoft.com/microsoft-edge/webview2/";

    public static Task<CoreWebView2Environment> EnvironmentAsync()
    {
        if (_environment is { IsFaulted: false } env) return env;
        Directory.CreateDirectory(DataFolder);
        return _environment = CoreWebView2Environment.CreateAsync(null, DataFolder, new CoreWebView2EnvironmentOptions { Language = "ko-KR" });
    }

    // 화면에 안 보이는 창에 붙인 브라우저 (WS_POPUP, WS_VISIBLE 없음)
    private static async Task<CoreWebView2> HiddenAsync()
    {
        if (_controller != null) return _controller.CoreWebView2;
        var env = await EnvironmentAsync();
        _host ??= new HwndSource(new HwndSourceParameters("KSHUsage.Reader")
        {
            Width = 960, Height = 720,
            WindowStyle = unchecked((int)0x80000000),   // WS_POPUP
            ExtendedWindowStyle = 0x00000080,           // WS_EX_TOOLWINDOW (작업표시줄·Alt+Tab 에 안 보임)
        });
        _controller = await env.CreateCoreWebView2ControllerAsync(_host.Handle);
        _controller.IsVisible = false;
        _controller.Bounds = new System.Drawing.Rectangle(0, 0, 960, 720);
        var web = _controller.CoreWebView2;
        web.Settings.AreDevToolsEnabled = false;
        web.Settings.IsScriptEnabled = true;
        web.Settings.AreDefaultScriptDialogsEnabled = false;
        web.NewWindowRequested += (_, e) => e.Handled = true;   // 보이지 않는 창에서 새 창은 안 엶
        return web;
    }

    public static async Task<CoreWebView2CookieManager> CookiesAsync() => (await HiddenAsync()).CookieManager;

    // 로그인돼 있는지 (sessionKey 쿠키). 실제로 유효한지는 사용량을 읽어 봐야 앎
    public static async Task<bool> HasSessionAsync()
    {
        var cookies = await (await CookiesAsync()).GetCookiesAsync(UsageParser.Origin);
        return cookies.Any(c => c.Name == "sessionKey" && !string.IsNullOrEmpty(c.Value));
    }

    // 세션 키를 직접 넣기 (브라우저 개발자 도구에서 복사한 값). 원본 위젯의 "Manual entry" 와 같음
    public static async Task UseSessionKeyAsync(string key)
    {
        var manager = await CookiesAsync();
        var cookie = manager.CreateCookie("sessionKey", key.Trim(), ".claude.ai", "/");
        cookie.IsSecure = true;
        cookie.IsHttpOnly = true;
        cookie.SameSite = CoreWebView2CookieSameSiteKind.Lax;
        cookie.Expires = DateTime.Now.AddDays(30);
        manager.AddOrUpdateCookie(cookie);
    }

    // 로그아웃: 쿠키·사이트 데이터 전부 지움 (이 폴더는 claude.ai 전용)
    public static async Task SignOutAsync()
    {
        var web = await HiddenAsync();
        web.CookieManager.DeleteAllCookies();
        try { await web.Profile.ClearBrowsingDataAsync(); } catch { }
        try { web.Navigate("about:blank"); } catch { }
    }

    // 주소를 열어 받은 글자 + HTTP 상태. 인터넷 문제·시간 초과는 UsageFetchException(Network)
    public static async Task<(string Body, int? Status)> GetTextAsync(string url, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var web = await HiddenAsync();
            var target = new Uri(url);
            Task<string?>? content = null;
            int? status = null;
            var done = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);

            void OnResponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
            {
                if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var uri)
                    || !uri.Host.Equals(target.Host, StringComparison.OrdinalIgnoreCase) || uri.AbsolutePath != target.AbsolutePath) return;
                status = e.Response.StatusCode;
                content = ReadAsync(e.Response);
            }
            void OnCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult(e);

            web.WebResourceResponseReceived += OnResponse;
            web.NavigationCompleted += OnCompleted;
            try
            {
                web.Navigate(url);
                var nav = await done.Task.WaitAsync(TimeSpan.FromSeconds(30), ct);
                if (!nav.IsSuccess && nav.HttpStatusCode == 0 && status == null)
                    throw new UsageFetchException(FetchErrorKind.Network, $"claude.ai 에 연결 안 됨 ({nav.WebErrorStatus})");
                if (status == null && nav.HttpStatusCode > 0) status = nav.HttpStatusCode;
                var body = await BodyAsync(web, content, ct);

                // Cloudflare 확인 화면("Just a moment...")은 보통 몇 초 뒤 저절로 넘어감 -> 한 번 기다렸다 다시 읽음
                if (body.Contains("Just a moment", StringComparison.OrdinalIgnoreCase) || body.Contains("challenge-platform", StringComparison.OrdinalIgnoreCase))
                {
                    done = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(TaskCreationOptions.RunContinuationsAsynchronously);
                    content = null;
                    status = null;
                    try
                    {
                        var again = await done.Task.WaitAsync(TimeSpan.FromSeconds(15), ct);
                        if (status == null && again.HttpStatusCode > 0) status = again.HttpStatusCode;
                        body = await BodyAsync(web, content, ct);
                    }
                    catch (TimeoutException)
                    {
                        // 안 넘어가면 확인 화면 그대로 돌려줌 -> Blocked (로그인 창을 열어 사람이 통과)
                    }
                }
                return (body, status);
            }
            catch (TimeoutException)
            {
                throw new UsageFetchException(FetchErrorKind.Network, "claude.ai 응답 시간 초과");
            }
            finally
            {
                web.WebResourceResponseReceived -= OnResponse;
                web.NavigationCompleted -= OnCompleted;
            }
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<string> BodyAsync(CoreWebView2 web, Task<string?>? content, CancellationToken ct)
    {
        string? body = null;
        if (content != null)
        {
            try { body = await content.WaitAsync(TimeSpan.FromSeconds(5), ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        if (string.IsNullOrWhiteSpace(body)) body = await PageTextAsync(web);
        return body ?? "";
    }

    // 응답 원문 (안 되면 null -> 화면 글자로)
    private static async Task<string?> ReadAsync(CoreWebView2WebResourceResponseView response)
    {
        try
        {
            await using var stream = await response.GetContentAsync();
            if (stream == null) return null;
            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        }
        catch
        {
            return null;
        }
    }

    // 화면에 보이는 글자 (JSON 이면 <pre> 안). 원본은 document.body.innerText
    private static async Task<string> PageTextAsync(CoreWebView2 web)
    {
        try
        {
            var json = await web.ExecuteScriptAsync(
                "(function(){var p=document.querySelector('body > pre');var e=p||document.body||document.documentElement;return e?(e.innerText||e.textContent||''):'';})()");
            return JsonSerializer.Deserialize<string>(json) ?? "";
        }
        catch
        {
            return "";
        }
    }

    public static void Shutdown()
    {
        try { _controller?.Close(); } catch { }
        try { _host?.Dispose(); } catch { }
        _controller = null;
        _host = null;
    }
}
