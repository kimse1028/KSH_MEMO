using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Avalonia.Controls;

namespace KshUsage.Services;

// claude.ai 와 이야기하는 곳 (Avalonia 판, 3.5)
// WPF 판은 보이지 않는 WebView2 로 주소를 열어 읽었음. Mac 엔 창 없는 브라우저를 둘 마땅한 방법이 없어서:
//  - 로그인: 운영체제 웹 엔진 창(LoginWindow, Mac = Safari 와 같은 WKWebView)에서 claude.ai 로그인
//            -> 그 창의 claude.ai 쿠키(sessionKey, Cloudflare 통과 쿠키)와 브라우저 이름(User-Agent)을 가져와 둠
//  - 읽기: 그 쿠키·이름으로 HTTP 요청 (Mac 의 claude.ai 사용량 위젯들이 쓰는 방식)
//  - 저장: 키체인 "KSHUsage:claude.ai" (Shared/Avalonia/SecretStore.cs. "키체인 접근" 앱에서 보이고 지울 수 있음)
//  - Cloudflare 확인 화면에 막히면 Blocked -> 아래 줄 [로그인 창] 을 누르면 사람이 확인을 통과하고 쿠키를 새로 가져옴
public static class ClaudeWeb
{
    public const string SecretTarget = "KSHUsage:claude.ai";

    // Safari 와 같은 이름 (로그인 창에서 실제 이름을 가져오기 전까지)
    public const string DefaultUserAgent =
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15";

    // 로그인 창 웹 엔진이 붙이는 꼬리 (Google 로그인 등이 "앱 안 브라우저" 라고 막지 않게 Safari 와 같은 모양)
    public const string SafariSuffix = "Version/18.0 Safari/605.1.15";

    public static string WebView2Folder => Path.Combine(UsageSettings.FolderPath, "WebView2");

    public sealed record SavedCookie(string Name, string Value, string Domain, string Path, DateTime? Expires);
    private sealed record Saved(List<SavedCookie> Cookies, string? UserAgent);

    private static Saved? _saved;
    private static readonly SemaphoreSlim Gate = new(1, 1);

    // 로그인 창을 띄울 수 있는지 (Mac WKWebView, Windows WebView2. Linux 는 점검용이라 없음)
    public static bool Available => OperatingSystem.IsMacOS() || OperatingSystem.IsWindows();

    private static Saved Load()
    {
        if (_saved != null) return _saved;
        try
        {
            if (SecretStore.Read(SecretTarget) is { } s && JsonSerializer.Deserialize<Saved>(s.Secret) is { } saved)
                return _saved = saved with { Cookies = saved.Cookies.Where(c => c.Expires is not { } e || e > DateTime.UtcNow).ToList() };
        }
        catch { }
        return _saved = new Saved(new List<SavedCookie>(), null);
    }

    private static void Save(Saved saved)
    {
        _saved = saved;
        SecretStore.Save(SecretTarget, "claude.ai", JsonSerializer.Serialize(saved));
    }

    public static bool HasSession => Load().Cookies.Any(c => c.Name == "sessionKey" && c.Value.Length > 0);

    public static bool IsClaude(string? domain)
    {
        var d = (domain ?? "").TrimStart('.');
        return d.Equals("claude.ai", StringComparison.OrdinalIgnoreCase) || d.EndsWith(".claude.ai", StringComparison.OrdinalIgnoreCase);
    }

    // 로그인 창에서 가져온 쿠키 (claude.ai 것만)
    public static void Store(IEnumerable<Cookie> cookies, string? userAgent)
    {
        var list = cookies.Where(c => IsClaude(c.Domain) && !string.IsNullOrEmpty(c.Value))
            .Select(c => new SavedCookie(c.Name, c.Value, c.Domain.Length > 0 ? c.Domain : ".claude.ai", string.IsNullOrEmpty(c.Path) ? "/" : c.Path,
                c.Expires == DateTime.MinValue ? null : c.Expires.ToUniversalTime()))
            .GroupBy(c => (c.Name, c.Path)).Select(g => g.Last())
            .ToList();
        Save(new Saved(list, string.IsNullOrWhiteSpace(userAgent) ? Load().UserAgent : userAgent));
    }

    // 세션 키를 직접 넣기 (브라우저 개발자 도구에서 복사한 값). 원본 위젯의 "Manual entry" 와 같음
    public static Task UseSessionKeyAsync(string key)
    {
        var saved = Load();
        var list = saved.Cookies.Where(c => c.Name != "sessionKey").ToList();
        list.Add(new SavedCookie("sessionKey", key.Trim(), ".claude.ai", "/", DateTime.UtcNow.AddDays(30)));
        Save(saved with { Cookies = list });
        return Task.CompletedTask;
    }

    // 로그아웃: 저장한 쿠키를 지움 (로그인 창 웹 엔진의 sessionKey 는 다음에 로그인 창을 열 때 지움)
    public static Task SignOutAsync()
    {
        _saved = new Saved(new List<SavedCookie>(), null);
        SecretStore.Delete(SecretTarget);
        LoginWindow.ForgetSessionOnNextOpen = true;
        return Task.CompletedTask;
    }

    // 주소를 열어 받은 글자 + HTTP 상태. 인터넷 문제·시간 초과는 UsageFetchException(Network)
    public static async Task<(string Body, int? Status)> GetTextAsync(string url, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct);
        try
        {
            var saved = Load();
            if (!HasSession) return ("", 401);   // -> 로그인 필요

            var target = new Uri(url);
            var jar = new CookieContainer();
            foreach (var c in saved.Cookies)
            {
                try { jar.Add(new Cookie(c.Name, c.Value, c.Path, c.Domain)); }
                catch { /* 이상한 쿠키 하나는 건너뜀 */ }
            }
            using var handler = new HttpClientHandler
            {
                CookieContainer = jar,
                UseCookies = true,
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true,
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };
            using var request = new HttpRequestMessage(HttpMethod.Get, target);
            request.Headers.TryAddWithoutValidation("User-Agent", saved.UserAgent ?? DefaultUserAgent);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("*/*", 0.8));
            request.Headers.AcceptLanguage.ParseAdd("ko-KR,ko;q=0.9,en-US;q=0.8,en;q=0.7");
            request.Headers.Referrer = new Uri(UsageParser.Origin + "/settings/usage");

            HttpResponseMessage response;
            try
            {
                response = await http.SendAsync(request, ct);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new UsageFetchException(FetchErrorKind.Network, "claude.ai 응답 시간 초과");
            }
            catch (HttpRequestException ex)
            {
                throw new UsageFetchException(FetchErrorKind.Network, "claude.ai 에 연결 안 됨 (" + ex.Message + ")");
            }
            using (response)
            {
                var body = await response.Content.ReadAsStringAsync(ct);
                // 서버가 쿠키를 새로 줬으면 (Cloudflare 쿠키 갱신 등) 저장 -> 다음 요청에 씀
                var fresh = jar.GetAllCookies().Cast<Cookie>().ToList();
                if (fresh.Any(f => !saved.Cookies.Any(c => c.Name == f.Name && c.Value == f.Value)))
                    Store(fresh, saved.UserAgent);
                return (body, (int)response.StatusCode);
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}

// 진짜: claude.ai (로그인 창 + HTTP)
public sealed class ClaudeSource : IUsageSource
{
    public bool Available => ClaudeWeb.Available;

    public async Task<IReadOnlyList<Organization>> OrganizationsAsync(CancellationToken ct)
    {
        var (body, status) = await ClaudeWeb.GetTextAsync(UsageParser.OrganizationsUrl, ct);
        return UsageParser.ParseOrganizations(body, status);
    }

    public async Task<(UsageSnapshot Snapshot, string Body)> UsageAsync(string organizationId, CancellationToken ct)
    {
        var (body, status) = await ClaudeWeb.GetTextAsync(UsageParser.UsageUrl(organizationId), ct);
        return (UsageParser.ParseUsage(body, status), body);
    }

    public Task<bool> LoginAsync(Window? owner) => LoginWindow.RunAsync(owner);

    public Task UseSessionKeyAsync(string key) => ClaudeWeb.UseSessionKeyAsync(key);

    public Task SignOutAsync() => ClaudeWeb.SignOutAsync();
}
