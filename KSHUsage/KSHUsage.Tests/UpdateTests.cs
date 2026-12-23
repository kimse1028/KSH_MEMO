using System.Text.Json;
using Ksh.Themes;

namespace KshUsage.Tests;

// 앱이 켤 때 새 버전 찾기 (Shared/KshUpdate.cs, 다섯 앱 공용). v3.9 부터 앱마다 버전·릴리스가 따로
public sealed class UpdateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ksh-update-" + Guid.NewGuid().ToString("N"));
    private readonly string _oldPath = KshUpdate.CachePath;
    private readonly Func<int, CancellationToken, Task<string?>> _oldFetch = KshUpdate.FetchPage;
    private readonly List<int> _asked = new();

    public UpdateTests() => KshUpdate.CachePath = Path.Combine(_folder, "update-check.json");

    public void Dispose()
    {
        KshUpdate.CachePath = _oldPath;
        KshUpdate.FetchPage = _oldFetch;
        try { Directory.Delete(_folder, recursive: true); } catch { }
    }

    private static object Release(string tag, params string[] files) => new
    {
        tag_name = tag, draft = false, prerelease = false, html_url = "https://github.com/x/releases/tag/" + tag,
        assets = files.Select(f => new { name = f }).ToArray(),
    };

    private void Serve(params object[][] pages) => KshUpdate.FetchPage = (page, _) =>
    {
        _asked.Add(page);
        return Task.FromResult<string?>(JsonSerializer.Serialize(page <= pages.Length ? pages[page - 1] : Array.Empty<object>()));
    };

    private static readonly object Bundle = Release("v3.9.0", "KSHNote-Setup-3.9.0.exe", "KSHNote-3.9.0-mac-arm64.dmg", "KSHSource-Setup-3.9.0.exe", "KSHMahjong-Setup-3.9.0.exe");

    [Fact]
    public async Task Only_the_app_that_changed_sees_an_update()
    {
        Serve([Release("mahjong-v3.9.1", "KSHMahjong-Setup-3.9.1.exe"), Bundle]);
        Assert.Equal("3.9.1", await KshUpdate.CheckAsync("KSHMahjong", "3.9.0"));
        Assert.Null(await KshUpdate.CheckAsync("KSHNote", "3.9.0"));
        Assert.Null(await KshUpdate.CheckAsync("KSHSource", "3.9.0"));
        Assert.Equal([1], _asked);   // 한 번 물은 걸 다섯 앱이 같이 씀
    }

    [Fact]
    public async Task Versions_are_compared_as_numbers_and_other_tags_are_skipped()
    {
        Serve([Release("note-v3.9.2", "KSHNote-Setup-3.9.2.exe"), Release("note-v3.10.0", "KSHNote-Setup-3.10.0.exe"),
               Release("git-v9.9.9", "KSHNote-Setup-9.9.9.exe"), Release("ci-snapshots-note", "KSHNote-Setup-9.9.9.exe"), Bundle]);
        Assert.Equal("3.10.0", await KshUpdate.CheckAsync("KSHNote", "3.9.2"));
    }

    [Fact]
    public async Task Mac_only_counts_releases_that_have_a_dmg()
    {
        Serve([Release("note-v3.9.1", "KSHNote-Setup-3.9.1.exe"), Bundle]);
        Assert.Equal("3.9.1", await KshUpdate.CheckAsync("KSHNote", "3.8.1"));
        Assert.Equal("3.9.0", await KshUpdate.CheckAsync("KSHNote-mac", "3.8.1"));
    }

    // 마작만 100번 넘게 올라가서 노트 릴리스가 다음 쪽으로 밀려도 찾아야 함
    [Fact]
    public async Task An_app_pushed_to_the_next_page_is_still_found()
    {
        var first = Enumerable.Range(1, 100).Select(i => Release($"mahjong-v4.0.{101 - i}", $"KSHMahjong-Setup-4.0.{101 - i}.exe")).ToArray();
        Serve(first, [Bundle]);
        Assert.Equal("3.9.0", await KshUpdate.CheckAsync("KSHNote", "3.8.1"));
        Assert.Equal("4.0.100", await KshUpdate.CheckAsync("KSHMahjong", "3.9.0"));
        Assert.Equal([1, 2], _asked);
    }

    // v3.8.1 까지의 앱이 적어 둔 확인 결과에는 앱별 릴리스가 없음 -> 방금 적은 것이어도 다시 물음. 알림 띄운 기록은 이어 씀
    [Fact]
    public async Task A_result_saved_by_an_older_app_is_not_trusted()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(KshUpdate.CachePath, JsonSerializer.Serialize(new
        {
            CheckedAtUtc = DateTime.UtcNow, Latest = new Dictionary<string, string> { ["KSHNote"] = "3.9.0" }, Notified = new Dictionary<string, string> { ["KSHNote"] = "3.9.1" },
        }));
        Serve([Release("note-v3.9.1", "KSHNote-Setup-3.9.1.exe"), Bundle]);
        Assert.Equal("3.9.1", await KshUpdate.CheckAsync("KSHNote", "3.9.0"));
        Assert.False(KshUpdate.FirstNotice("KSHNote", "3.9.1"));
        Assert.True(KshUpdate.FirstNotice("KSHNote", "3.9.2"));
    }

    [Fact]
    public async Task When_github_does_not_answer_the_last_result_is_used()
    {
        Serve([Release("note-v3.9.1", "KSHNote-Setup-3.9.1.exe"), Bundle]);
        Assert.Equal("3.9.1", await KshUpdate.CheckAsync("KSHNote", "3.9.0"));
        KshUpdate.FetchPage = (_, _) => Task.FromResult<string?>(null);
        Assert.Equal("3.9.1", await KshUpdate.CheckAsync("KSHNote", "3.9.0", TimeSpan.Zero));
    }

    // KSH Client 가 없을 때 [업데이트] 가 여는 곳: 그 앱 릴리스. 확인한 적이 없으면 Latest (= KSH Client)
    [Fact]
    public async Task Without_the_client_the_update_button_opens_that_apps_release()
    {
        Assert.Equal(KshUpdate.ReleasesLatestPage, KshUpdate.PageOf("note"));
        Serve([Release("note-v3.9.1", "KSHNote-Setup-3.9.1.exe", "KSHNote-3.9.1-mac-arm64.dmg"), Bundle]);
        await KshUpdate.CheckAsync("KSHNote", "3.9.0");
        Assert.Equal("https://github.com/x/releases/tag/note-v3.9.1", KshUpdate.PageOf("note"));
    }
}
