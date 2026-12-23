using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KshClient.Services;

public sealed record ReleaseAsset(string Name, string Url, long Size, string? Sha256);

public sealed record Release(Version Version, string Tag, string PageUrl, IReadOnlyList<ReleaseAsset> Assets)
{
    public string VersionText => $"{Version.Major}.{Version.Minor}.{Version.Build}";
    public ReleaseAsset? Asset(string name) => Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
}

// GitHub 릴리스 목록 (공개 저장소라 로그인 없이 읽음. 한 시간에 60번까지라 켤 때 + 새로 확인 누를 때만)
// 정식 릴리스 중 그 앱 설치 파일이 붙은 것 가운데 번호가 가장 큰 것을 고름
// v3.9: 앱마다 버전·릴리스가 따로 (태그 note-v3.9.1 처럼) -> 새 버전이 나온 앱 카드에만 [업데이트]. v3.9.0 까지의 태그 v3.0.0 (다섯 앱 한 릴리스) 도 읽음
// (예전 git-v* 릴리스, ci-snapshots 초안, 설치 파일이 아직 안 붙은 릴리스는 건너뜀)
public static partial class ReleaseFeed
{
    public const string Repo = "kimse1028/KSH_MEMO";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";

    // 원래(v3.8.1 까지): @"^v(\d+)\.(\d+)\.(\d+)$"
    [GeneratedRegex(@"^(?:(?:note|source|usage|mahjong|client)-)?v(\d+)\.(\d+)\.(\d+)$")]
    private static partial Regex TagPattern();

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("KSH-Client", AppInfo.Version));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return http;
    }

    // 앱마다 따로 릴리스라 한동안 안 바뀐 앱은 목록 뒤로 밀림 -> 100개씩, 꽉 찼으면 다음 쪽도 (원래: 앞의 30개만)
    private const int PageSize = 100;
    private const int MaxPages = 5;

    public static async Task<IReadOnlyList<Release>> FetchAsync(CancellationToken ct)
    {
        var all = new List<Release>();
        for (int page = 1; page <= MaxPages; page++)
        {
            using var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases?per_page={PageSize}&page={page}", ct);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            all.AddRange(Parse(doc.RootElement));
            if (doc.RootElement.GetArrayLength() < PageSize) break;
        }
        return all.OrderByDescending(r => r.Version).ToList();
    }

    public static IReadOnlyList<Release> Parse(JsonElement root)
    {
        var list = new List<Release>();
        foreach (var r in root.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            if (r.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            var m = TagPattern().Match(tag);
            if (!m.Success) continue;
            var version = new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value));
            var assets = new List<ReleaseAsset>();
            if (r.TryGetProperty("assets", out var arr))
                foreach (var a in arr.EnumerateArray())
                {
                    string? sha = null;
                    // GitHub 이 올린 파일마다 붙이는 sha256 (있으면 받은 파일과 맞춰 봄)
                    if (a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String
                        && d.GetString() is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                        sha = digest[7..];
                    assets.Add(new ReleaseAsset(a.GetProperty("name").GetString() ?? "",
                        a.GetProperty("browser_download_url").GetString() ?? "", a.GetProperty("size").GetInt64(), sha));
                }
            list.Add(new Release(version, tag, r.TryGetProperty("html_url", out var url) ? url.GetString() ?? ReleasesPage : ReleasesPage, assets));
        }
        return list.OrderByDescending(r => r.Version).ToList();
    }

    // 그 앱 설치 파일이 붙은 가장 새 릴리스
    public static (Release Release, ReleaseAsset Asset)? Latest(IEnumerable<Release> releases, string assetPrefix)
    {
        foreach (var r in releases.OrderByDescending(r => r.Version))
            if (r.Asset($"{assetPrefix}-Setup-{r.VersionText}.exe") is { } asset)
                return (r, asset);
        return null;
    }

    // "3.0.0" 비교 (앞의 숫자 세 개만. 못 읽으면 0.0.0)
    public static Version ParseVersion(string? text)
    {
        var parts = (text ?? "").Split('.', '-', '+');
        int Part(int i) => i < parts.Length && int.TryParse(parts[i], out var n) ? n : 0;
        return new Version(Part(0), Part(1), Part(2));
    }

    public static HttpClient Client => Http;
}
