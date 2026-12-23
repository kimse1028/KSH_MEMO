using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Ksh.Themes;

// 새 버전 확인 (KSH Note / KSH Source / KSH Usage 가 켤 때 씀. v3.0, 사용자 "Note와 Source는 스스로 확인하면 좋겠네 켤때")
//  - GitHub 릴리스 목록에서 "<앱>-Setup-1.2.3.exe" 가 붙은 가장 새 버전을 찾아 지금 버전과 비교
//  - v3.9: 앱마다 버전·릴리스가 따로 (태그 note-v3.9.1, 표는 저장소 맨 위 versions.props) -> 자기 앱이 바뀌었을 때만 새 버전으로 보임.
//    원래(v3.8.1 까지)는 태그 v1.2.3 한 릴리스에 다섯 앱이 늘 같이 붙어서 안 바뀐 앱도 업데이트가 떴음. 그때 릴리스(v3.9.0 까지)도 계속 읽음
//  - 결과는 %LocalAppData%\KSH\update-check.json 에 같이 둠 (세 앱 공용). 한 시간 안에 본 게 있으면 그걸 씀
//    -> 앱을 자주 껐다 켜도 GitHub 에 자꾸 묻지 않음 (로그인 없이 묻는 건 한 시간에 60번까지라서)
//  - 업데이트는 앱이 직접 안 함: KSH Client 를 "--update <앱>" 으로 켜서 Client 가 받아 설치 (켜져 있던 앱은 닫았다 다시 켬).
//    Client 가 없으면 릴리스 페이지를 엶
//  - 인터넷이 없거나 GitHub 가 안 되면 조용히 null (알림 없음)
public static class KshUpdate
{
    public const string Repo = "kimse1028/KSH_MEMO";
    public const string ReleasesLatestPage = "https://github.com/" + Repo + "/releases/latest";
    private const string ClientAppId = "23ADAF13-4FF8-4AB9-927B-30025B5E44CC";   // KSHClient/installer/KSHClient.iss 의 AppId
    // v3.1: KSHUsage 추가. 원래 값: { "KSHNote", "KSHSource", "KSHClient" }
    // v3.6: KSHMahjong 추가. 원래 값: { "KSHNote", "KSHSource", "KSHClient", "KSHUsage" }
    private static readonly string[] Prefixes = { "KSHNote", "KSHSource", "KSHClient", "KSHUsage", "KSHMahjong" };
    // v3.9: 앱별 태그 note-v3.9.1 도 (예전 git-v0.7.1 은 그대로 건너뜀). 원래 값: @"^v(\d+)\.(\d+)\.(\d+)$"
    private static readonly Regex Tag = new(@"^(?:(?:note|source|usage|mahjong|client)-)?v(\d+)\.(\d+)\.(\d+)$", RegexOptions.Compiled);
    private const int PageSize = 100;   // 원래 30 (앱마다 따로 릴리스라 한동안 안 바뀐 앱이 목록 뒤로 밀림 -> 더 많이, 모자라면 다음 쪽도)
    private const int MaxPages = 5;
    private const int CurrentRule = 2;

    // 점검 모드는 임시 폴더로 바꿈
    public static string CachePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KSH", "update-check.json");

    // 릴리스 목록 한 쪽(JSON). 테스트가 가짜로 바꿔 끼움. 못 받으면 null
    public static Func<int, CancellationToken, Task<string?>> FetchPage { get; set; } = FetchPageAsync;

    private sealed class Cache
    {
        public DateTime CheckedAtUtc { get; set; }
        // 릴리스를 읽은 규칙. v3.8.1 까지의 앱은 이 칸 없이 앱별 태그를 빼고 적음 -> 새 앱은 그걸 안 믿고 다시 물음
        public int Rule { get; set; }
        public Dictionary<string, string> Latest { get; set; } = new();
        // 앱마다 "새 버전 나왔음" 알림을 이미 띄운 버전 (같은 버전으로 켤 때마다 알림이 또 뜨지 않게)
        public Dictionary<string, string> Notified { get; set; } = new();
        // 앱마다 가장 새 릴리스 페이지 (Client 가 없을 때 [업데이트] 가 여는 곳)
        public Dictionary<string, string> Pages { get; set; } = new();
    }

    // 새 버전이 있으면 그 번호("3.0.1"), 없거나 모르면 null
    public static async Task<string?> CheckAsync(string assetPrefix, string currentVersion, TimeSpan? maxAge = null, CancellationToken ct = default)
    {
        try
        {
            var latest = await LatestAsync(maxAge ?? TimeSpan.FromHours(1), ct);
            if (latest == null || !latest.TryGetValue(assetPrefix, out var text)) return null;
            return IsNewer(text, currentVersion) ? text : null;
        }
        catch
        {
            return null;
        }
    }

    public static bool IsNewer(string candidate, string current)
        => Parse(candidate) is { } c && Parse(current) is { } now && c > now;

    // "3.0.0", "3.0.0+abc", "3.0.0-beta" -> 3.0.0
    public static Version? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var core = text.Trim().TrimStart('v').Split('+', '-')[0];
        return Version.TryParse(core, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
    }

    private static async Task<Dictionary<string, string>?> LatestAsync(TimeSpan maxAge, CancellationToken ct)
    {
        var cache = ReadCache();
        if (cache is { Rule: >= CurrentRule } && DateTime.UtcNow - cache.CheckedAtUtc < maxAge) return cache.Latest;

        var best = new Dictionary<string, Version>();
        var pages = new Dictionary<string, string>();
        for (int page = 1; page <= MaxPages; page++)
        {
            var json = await FetchPage(page, ct);
            if (json == null) return cache?.Latest;   // 한도 초과 등: 전에 본 것
            using var doc = JsonDocument.Parse(json);
            Collect(doc.RootElement, best, pages);
            if (doc.RootElement.GetArrayLength() < PageSize) break;
        }
        var fresh = new Cache
        {
            CheckedAtUtc = DateTime.UtcNow,
            Rule = CurrentRule,
            Latest = best.ToDictionary(kv => kv.Key, kv => $"{kv.Value.Major}.{kv.Value.Minor}.{kv.Value.Build}"),
            Notified = cache?.Notified ?? new(),
            Pages = pages,
        };
        WriteCache(fresh);
        return fresh.Latest;
    }

    private static async Task<string?> FetchPageAsync(int page, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("KSH-App/3");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        using var response = await http.GetAsync($"https://api.github.com/repos/{Repo}/releases?per_page={PageSize}&page={page}", ct);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync(ct) : null;
    }

    // 릴리스 목록에서 앱마다 가장 새 버전과 그 릴리스 페이지
    private static void Collect(JsonElement releases, Dictionary<string, Version> best, Dictionary<string, string> pages)
    {
        foreach (var release in releases.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) continue;
            if (release.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) continue;
            var tag = release.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            var m = Tag.Match(tag);
            if (!m.Success) continue;
            var version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            var text = $"{version.Major}.{version.Minor}.{version.Build}";
            if (!release.TryGetProperty("assets", out var assets)) continue;
            var url = release.TryGetProperty("html_url", out var u) ? u.GetString() ?? "" : "";
            void Keep(string key)
            {
                if (best.TryGetValue(key, out var old) && version <= old) return;
                best[key] = version;
                pages[key] = url;
            }
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                foreach (var prefix in Prefixes)
                {
                    if (name.Equals($"{prefix}-Setup-{text}.exe", StringComparison.OrdinalIgnoreCase)) Keep(prefix);
                    // v3.4: Mac 판 (KSHNote-3.4.0-mac-arm64.dmg / -mac-x64.dmg) 은 "<앱>-mac" 으로 따로 셈
                    // (Windows 설치 파일만 먼저 올라간 릴리스를 Mac 에서 새 버전으로 알리지 않게)
                    if (name.StartsWith($"{prefix}-{text}-mac-", StringComparison.OrdinalIgnoreCase)
                        && name.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase)) Keep(prefix + "-mac");
                }
            }
        }
    }

    // 이 버전 알림을 처음 띄우는 거면 true (기록함). 알약 같은 조용한 표시는 매번, 튀어나오는 알림은 버전마다 한 번만
    public static bool FirstNotice(string assetPrefix, string version)
    {
        var cache = ReadCache() ?? new Cache();
        if (cache.Notified.TryGetValue(assetPrefix, out var done) && done == version) return false;
        cache.Notified[assetPrefix] = version;
        WriteCache(cache);
        return true;
    }

    private static Cache? ReadCache()
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            return JsonSerializer.Deserialize<Cache>(File.ReadAllText(CachePath));
        }
        catch
        {
            return null;
        }
    }

    private static void WriteCache(Cache cache)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            var tmp = CachePath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(cache));
            File.Move(tmp, CachePath, overwrite: true);
        }
        catch
        {
            // 못 써도 다음에 다시 물으면 됨
        }
    }

    // 설치된 KSH Client 실행 파일 (없으면 null). Mac 은 "KSH Client.app" 폴더 (3.5 부터 Mac 판 Client 가 있음)
    public static string? ClientExe()
    {
        if (OperatingSystem.IsMacOS())
        {
            // 원래(3.4): Mac 은 늘 null (Client 가 Windows 만이었음)
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var app in new[] { "/Applications/KSH Client.app", Path.Combine(home, "Applications", "KSH Client.app") })
                if (Directory.Exists(app)) return app;
            return null;
        }
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\{" + ClientAppId + "}_is1");
            var folder = ((key?.GetValue("InstallLocation") as string) ?? (key?.GetValue("Inno Setup: App Path") as string))?.Trim().Trim('"');
            if (string.IsNullOrEmpty(folder)) return null;
            var exe = Path.Combine(folder, "KSHClient.exe");
            return File.Exists(exe) ? exe : null;
        }
        catch
        {
            return null;
        }
    }

    // 그 앱의 가장 새 릴리스 페이지 (app = "note" -> KSHNote). 모르면 GitHub 의 Latest = KSH Client 받는 곳
    public static string PageOf(string app)
    {
        var key = Prefixes.FirstOrDefault(p => p.Equals("KSH" + app, StringComparison.OrdinalIgnoreCase)) + (OperatingSystem.IsMacOS() ? "-mac" : "");
        return ReadCache() is { } cache && cache.Pages.TryGetValue(key, out var url)
               && url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase) ? url : ReleasesLatestPage;
    }

    // [업데이트] 누름: KSH Client 를 켜서 그 앱을 바로 업데이트하게 함 (app = "note" / "source" / "usage"). Client 가 없으면 릴리스 페이지
    // (Linux 는 Client 가 없어서 늘 릴리스 페이지. Registry 를 못 읽으면 ClientExe 가 null)
    // Mac (3.5): open -n 으로 새로 켬 -> 이미 떠 있는 Client 가 있으면 새로 켠 쪽이 "update <앱>" 을 넘기고 바로 끝남
    public static void OpenUpdater(string app)
    {
        try
        {
            if (ClientExe() is { } exe && OperatingSystem.IsMacOS())
                Process.Start("open", new[] { "-n", "-a", exe, "--args", "--update", app });
            else if (ClientExe() is { } win)
                Process.Start(new ProcessStartInfo(win, $"--update {app}") { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(win)! });
            else
                // 원래: ReleasesLatestPage (앱마다 릴리스가 따로라 이제 Latest 에는 KSH Client 만 있음)
                Process.Start(OperatingSystem.IsMacOS() ? new ProcessStartInfo("open", PageOf(app)) : new ProcessStartInfo(PageOf(app)) { UseShellExecute = true });
        }
        catch
        {
            // 못 열어도 그냥 둠
        }
    }
}
