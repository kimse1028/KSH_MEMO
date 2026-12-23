using System.Text.Json;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.VisualTree;
using KshClient.Services;
using KshClient.Views;
using static Ksh.Ui.SnapshotKit;

namespace KshClient;

// 점검 모드 (KSHClient --snapshot <폴더> [--mac]): 가짜 설치 상태·가짜 릴리스로 화면을 하나씩 만들어 캡처하고
// 설치 → 대기 → 업데이트 → 앱 테마 → 제거 → 설정 → 오프라인 → 오류 흐름을 돌려 봄 (WPF 판 Snapshot.cs 와 같은 순서·같은 점검).
// Mac 판이라 릴리스에서 dmg(KSHNote-<버전>-mac-arm64.dmg)를 고르는지, 설치 옵션이 "로그인할 때 실행" 인지도 봄.
// 진짜 dmg 설치는 SelfTest.cs 가 macOS CI 에서 따로 함
public static class Snapshot
{
    // ---------- 가짜 바깥 ----------
    private static readonly Dictionary<string, Installed> FakeInstalled = new();
    private static readonly HashSet<string> FakeRunning = new();
    private static readonly List<(string Dmg, IReadOnlyDictionary<string, bool>? Tasks)> InstallRuns = new();
    private static readonly List<string> CloseCalls = new();
    private static readonly List<string> LaunchCalls = new();
    private static readonly List<string> SelfUpdates = new();
    private static TaskCompletionSource? _downloadGate;
    private static int _nextInstallCode;

    public static void UseFakes()
    {
        MacApps.Arch = "arm64";
        MainWindow.FindInstalled = p => FakeInstalled.TryGetValue(p.Key, out var i) ? i : null;
        MainWindow.IsRunning = p => FakeRunning.Contains(p.Key);
        MainWindow.CloseApp = p =>
        {
            CloseCalls.Add(p.Key);
            FakeRunning.Remove(p.Key);
            return Task.CompletedTask;
        };
        MainWindow.LaunchApp = bundle =>
        {
            LaunchCalls.Add(bundle);
            var product = MacApps.Supported.First(p => bundle.EndsWith(MacApps.Of(p).Bundle, StringComparison.Ordinal));
            FakeRunning.Add(product.Key);
        };
        MainWindow.RevealApp = _ => { };
        MainWindow.OpenUrl = _ => { };
        MainWindow.FetchReleases = _ => Task.FromResult(Releases(includeClientUpdate: false));
        MainWindow.Download = async (asset, progress, ct) =>
        {
            progress.Report((asset.Size * 35 / 100, asset.Size));
            if (_downloadGate != null) await _downloadGate.Task;
            progress.Report((asset.Size, asset.Size));
            Directory.CreateDirectory(Installer.TempFolder);
            var path = Path.Combine(Installer.TempFolder, asset.Name);
            await File.WriteAllTextAsync(path, "fake dmg", ct);
            return path;
        };
        MainWindow.InstallPackage = async (product, dmg, tasks) =>
        {
            InstallRuns.Add((dmg, tasks));
            await Task.Delay(250);
            int code = _nextInstallCode;
            _nextInstallCode = 0;
            if (code != 0) return code;
            var name = Path.GetFileName(dmg);
            if (!name.StartsWith(product.AssetPrefix + "-", StringComparison.Ordinal) || !name.EndsWith("-mac-arm64.dmg", StringComparison.Ordinal))
                throw new InvalidOperationException("Mac dmg 가 아닌 파일로 설치하려 함: " + name);
            var version = name[(product.AssetPrefix.Length + 1)..^"-mac-arm64.dmg".Length];
            FakeInstalled[product.Key] = Fake(product, version);
            return 0;
        };
        MainWindow.Uninstall = async (product, _) =>
        {
            await Task.Delay(250);
            FakeInstalled.Remove(product.Key);
            return 0;
        };
        MainWindow.UpdateSelf = (dmg, _) =>
        {
            SelfUpdates.Add(dmg);
            return Task.CompletedTask;
        };
    }

    private static Installed Fake(Product product, string version)
    {
        var bundle = Path.Combine("/Applications", MacApps.Of(product).Bundle);
        return new Installed(version, bundle, bundle, null);
    }

    // 실제 GitHub 응답 모양 (초안, 미리 보기, git-v 태그, Windows 설치 파일만 있는 릴리스 섞음)
    private const string SampleJson = """
    [
      { "tag_name": "v3.6.0", "draft": true, "prerelease": false, "html_url": "x", "assets": [ { "name": "KSHNote-3.6.0-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "v3.5.9", "draft": false, "prerelease": true, "html_url": "x", "assets": [ { "name": "KSHNote-3.5.9-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "git-v0.7.1", "draft": false, "prerelease": false, "html_url": "x", "assets": [ { "name": "HinamizawaGit-Setup-0.7.1.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "v3.5.1", "draft": false, "prerelease": false, "html_url": "https://github.com/kimse1028/KSH_MEMO/releases/tag/v3.5.1", "assets": [
          { "name": "KSHSource-Setup-3.5.1.exe", "browser_download_url": "https://example/sw", "size": 70000000 },
          { "name": "KSHSource-3.5.1-mac-x64.dmg", "browser_download_url": "https://example/sx", "size": 58000000 },
          { "name": "KSHSource-3.5.1-mac-arm64.dmg", "browser_download_url": "https://example/s", "size": 57000000, "digest": "sha256:ABCDEF" } ] },
      { "tag_name": "v3.5.0", "draft": false, "prerelease": false, "html_url": "x", "assets": [
          { "name": "KSHNote-3.5.0-mac-arm64.dmg", "browser_download_url": "https://example/n", "size": 56000000 },
          { "name": "KSHClient-3.5.0-mac-arm64.dmg", "browser_download_url": "https://example/c", "size": 55000000 },
          { "name": "KSHSource-3.5.0-mac-arm64.dmg", "browser_download_url": "https://example/s0", "size": 56900000 } ] },
      { "tag_name": "v3.3.1", "draft": false, "prerelease": false, "html_url": "x", "assets": [ { "name": "KSHUsage-Setup-3.3.1.exe", "browser_download_url": "x", "size": 1 } ] }
    ]
    """;

    // v3.9 앱마다 따로 릴리스 (태그 note-v3.10.0) + 다섯 앱을 한 릴리스로 낸 마지막 v3.9.0. 옛 git-v 태그는 계속 건너뜀
    private const string PerAppJson = """
    [
      { "tag_name": "usage-v3.9.2", "draft": false, "prerelease": false, "html_url": "https://github.com/usage-v3.9.2", "assets": [ { "name": "KSHUsage-3.9.2-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "git-v9.9.9", "draft": false, "prerelease": false, "html_url": "https://github.com/git-v9.9.9", "assets": [ { "name": "KSHSource-9.9.9-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "usage-v3.9.1", "draft": false, "prerelease": false, "html_url": "https://github.com/usage-v3.9.1", "assets": [ { "name": "KSHUsage-3.9.1-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "note-v3.10.0", "draft": false, "prerelease": false, "html_url": "https://github.com/note-v3.10.0", "assets": [ { "name": "KSHNote-3.10.0-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "v3.9.0", "draft": false, "prerelease": false, "html_url": "https://github.com/v3.9.0", "assets": [ { "name": "KSHNote-3.9.0-mac-arm64.dmg", "browser_download_url": "x", "size": 1 }, { "name": "KSHSource-3.9.0-mac-arm64.dmg", "browser_download_url": "x", "size": 1 }, { "name": "KSHUsage-3.9.0-mac-arm64.dmg", "browser_download_url": "x", "size": 1 }, { "name": "KSHClient-3.9.0-mac-arm64.dmg", "browser_download_url": "x", "size": 1 } ] }
    ]
    """;

    // 화면용 가짜 릴리스: 이번 버전(AppInfo.Version)에 Windows 설치 파일 + Mac dmg (두 칩)
    private static IReadOnlyList<Release> Releases(bool includeClientUpdate)
    {
        var v = ReleaseFeed.ParseVersion(AppInfo.Version);
        string t = Text(v);
        var assets = new List<ReleaseAsset>();
        foreach (var (prefix, size) in new[] { ("KSHNote", 56_400_000L), ("KSHSource", 57_800_000L), ("KSHUsage", 58_900_000L), ("KSHMahjong", 45_200_000L), ("KSHClient", 55_100_000L) })
        {
            assets.Add(new ReleaseAsset($"{prefix}-Setup-{t}.exe", "https://example/win", size + 8_000_000, null));
            if (prefix == "KSHMahjong") continue;   // Windows 전용: Mac dmg 없음
            assets.Add(new ReleaseAsset(ReleaseFeed.MacAssetName(prefix, t, "x64"), "https://example/x64", size + 1_000_000, null));
            assets.Add(new ReleaseAsset(ReleaseFeed.MacAssetName(prefix, t, "arm64"), "https://example/arm64", size, null));
        }
        var list = new List<Release> { new(v, "v" + t, ReleaseFeed.ReleasesPage, assets) };
        if (includeClientUpdate)
        {
            var next = new Version(v.Major, v.Minor, v.Build + 1);
            list.Insert(0, new Release(next, "v" + Text(next), ReleaseFeed.ReleasesPage, new[]
            {
                new ReleaseAsset(ReleaseFeed.MacAssetName("KSHClient", Text(next), "arm64"), "https://example/client2", 55_200_000, null),
            }));
        }
        return list;
    }

    public static async Task RunAsync(MainWindow w, string dir)
    {
        try
        {
            CheckIconFont();
            CheckRules();
            CheckThemes();
            var note = w.Card(Products.Note);
            var source = w.Card(Products.Source);
            var usage = w.Card(Products.Usage);
            var mahjong = w.Card(Products.Mahjong);
            string current = Text(ReleaseFeed.ParseVersion(AppInfo.Version));

            // ---------- 처음: 아무것도 안 깔림, 릴리스 확인 중 -> 받음 ----------
            Check(ThemeManager.Current.Key == "nina", $"기본 캐릭터가 니나가 아님: {ThemeManager.Current.Key}");
            Check(w.Title == $"{AppInfo.Name} {AppInfo.Version}", $"창 제목이 다름: {w.Title}");
            Check(w.HelloTextForTest == KshVoice.Line("nina", "client.hello"), "머리 한 줄이 니나 말투가 아님: " + w.HelloTextForTest);
            w.SetReleasesForTest(Array.Empty<Release>(), ProductCard.FeedState.Loading);
            w.RefreshLocal();
            await Settle();
            Check(!note.PrimaryEnabledForTest && note.StatusTextForTest.Contains("확인 중"), "릴리스 확인 중인데 설치 버튼이 눌리거나 상태가 다름");
            Save(w, "01a-checking.png");
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            await Settle();
            // v3.6: Mahjong 은 Windows 전용 -> 안내 한 줄만, 누를 단추 없음 (릴리스를 받기 전에도 같음)
            Check(mahjong.StatusTextForTest == "Windows 에서만 지원" && !mahjong.ButtonsShownForTest && !mahjong.ThemeRowShownForTest && mahjong.State.Latest == null,
                $"Mahjong 카드가 Windows 전용 안내가 아님: {mahjong.StatusTextForTest} / 단추 {mahjong.ButtonsShownForTest}");
            foreach (var card in w.CardsForTest.Where(c => c != mahjong))
            {
                Check(card.ButtonsShownForTest, $"{card.State.Product.Name}: 단추가 안 보임");
                Check(card.PrimaryTextForTest == "설치" && card.PrimaryEnabledForTest, $"{card.State.Product.Name}: 안 깔렸는데 [설치]가 아님 ({card.PrimaryTextForTest})");
                Check(!card.ThemeRowShownForTest, $"{card.State.Product.Name}: 안 깔렸는데 테마 줄이 보임");
                Check(card.StatusTextForTest.StartsWith($"설치 안 됨 · {current}"), $"{card.State.Product.Name}: 상태 글자가 다름 ({card.StatusTextForTest})");
                Check(card.State.Latest?.Asset.Name == ReleaseFeed.MacAssetName(card.State.Product.AssetPrefix, current, "arm64"),
                    $"{card.State.Product.Name}: Mac(Apple 칩) dmg 를 안 고름 ({card.State.Latest?.Asset.Name})");
            }
            Check(Shows(note.WatermarkForTest, "mion") && Shows(source.WatermarkForTest, "hanyu") && Shows(usage.WatermarkForTest, "rena") && Shows(mahjong.WatermarkForTest, "satoko"),
                "안 깔린 카드 뒤 그림이 기본 캐릭터(미온/하뉴/레나/사토코)가 아님");
            Save(w, "01-fresh.png");

            // ---------- 설치 시트: Note = 로그인할 때 실행 + 테마 고르기, Source = 옵션 없이 테마만 ----------
            var sheet = w.ShowInstallSheet(note);
            await Settle();
            var installGrid = sheet.Body.Children.OfType<ThemeGrid>().Single();
            Check(installGrid.IsCheckShownForTest("mion"), "Note 설치 시트의 테마가 미온으로 시작하지 않음");
            var noteOptions = sheet.Body.Children.OfType<SheetFrame.Row>().ToList();
            Check(noteOptions.Count == 1 && Texts(noteOptions[0]).Contains("로그인할 때 실행"), "Note 설치 옵션이 '로그인할 때 실행' 하나가 아님");
            if (Platform.IsMac)
                Check(noteOptions[0].Detail.Text == KshVoice.Say("client.opt.startup.note") && noteOptions[0].Detail.Text!.Contains("메뉴 막대"),
                    "Mac 인데 옵션 설명이 '메뉴 막대' 가 아님: " + noteOptions[0].Detail.Text);
            installGrid.ChooseForTest("nina");
            await Settle();
            Save(w, "02-install-sheet.png");
            w.CloseSheet();
            var sourceSheet = w.ShowInstallSheet(source);
            await Settle();
            Check(!sourceSheet.Body.Children.OfType<SheetFrame.Row>().Any(), "Source 설치 시트에 Mac 에 없는 옵션이 보임");
            Save(w, "02b-install-sheet-source.png");
            w.CloseSheet();

            // ---------- 설치: Note 받는 중(35%), Source 는 대기 ----------
            _downloadGate = new TaskCompletionSource();
            var noteTask = w.InstallAsync(note, new Dictionary<string, bool> { ["startup"] = false }, "nina", false);
            var sourceTask = w.InstallAsync(source, new Dictionary<string, bool>(), null, false);
            await Settle();
            Check(note.PrimaryTextForTest == "받는 중" && source.PrimaryTextForTest == "대기 중",
                $"설치 중 버튼 글자가 다름: {note.PrimaryTextForTest} / {source.PrimaryTextForTest}");
            Check(note.ProgressShownForTest && !source.ProgressShownForTest, "받는 중 진행 막대가 이상함");
            Save(w, "03-installing.png");
            _downloadGate.SetResult();
            _downloadGate = null;
            await Task.WhenAll(noteTask, sourceTask);
            await Settle();
            Check(note.PrimaryTextForTest == "열기" && source.PrimaryTextForTest == "열기", "설치가 끝났는데 [열기]가 아님");
            Check(InstallRuns.Any(r => r.Dmg.EndsWith($"KSHNote-{current}-mac-arm64.dmg") && r.Tasks is { } t && t.TryGetValue("startup", out var on) && !on),
                "Note dmg 를 고른 옵션으로 설치하지 않음: " + string.Join(" | ", InstallRuns.Select(r => Path.GetFileName(r.Dmg))));
            Check(ThemeRequest.Peek(ThemeRequest.Note) is { Theme: "nina" }, "설치 시트에서 고른 테마(니나) 편지가 없음");
            Check(note.ThemeRowShownForTest && note.ThemeNameForTest.StartsWith("니나") && note.ThemeNameForTest.Contains("켜면 적용"), $"Note 테마 줄이 다름: {note.ThemeNameForTest}");
            Check(Shows(note.WatermarkForTest, "nina"), "Note 카드 뒤 그림이 고른 테마(니나)로 안 바뀜");

            // ---------- 깔린 상태: Note 최신 + 실행 중, Source 는 예전 3.4.0 -> 업데이트 ----------
            FakeInstalled["source"] = Fake(Products.Source, "3.4.0");
            FakeInstalled["usage"] = Fake(Products.Usage, current);
            FakeRunning.Add("note");
            w.RefreshLocal();
            await Settle();
            Check(source.PrimaryTextForTest == "업데이트" && source.StatusTextForTest.Contains($"새 버전 {current} · 지금 3.4.0"),
                $"옛 버전인데 [업데이트]가 아님: {source.PrimaryTextForTest} / {source.StatusTextForTest}");
            Check(note.StatusTextForTest.Contains("실행 중"), $"실행 중 표시가 없음: {note.StatusTextForTest}");
            Check(usage.PrimaryTextForTest == "열기" && usage.ThemeNameForTest.StartsWith("레나"), $"Usage 카드가 다름: {usage.PrimaryTextForTest} / {usage.ThemeNameForTest}");
            var menu = ProductCard.MenuItemsFor(note.State).Select(m => m.Header).ToList();
            Check(menu.Contains(Platform.IsMac ? "Finder 에서 보기" : "설치 폴더 열기") && menu.Contains("제거…"), "더 보기 메뉴가 다름: " + string.Join(",", menu));
            Check(mahjong.StatusTextForTest == "Windows 에서만 지원" && !mahjong.ButtonsShownForTest, $"다른 앱을 깐 뒤 Mahjong 카드가 바뀜: {mahjong.StatusTextForTest}");
            Check(w.FeedTextForTest.StartsWith("업데이트 1개 · "), "업데이트 하나인데 아래 줄이 다름: " + w.FeedTextForTest);
            var sourceMenu = ProductCard.MenuItemsFor(source.State).Select(m => m.Header).ToList();
            Check(sourceMenu.Contains("바뀐 점 보기") && !menu.Contains("바뀐 점 보기"), "바뀐 점 보기는 업데이트가 있는 앱에만 있어야 함: " + string.Join(",", sourceMenu));
            Save(w, "04-installed.png");

            // ---------- v3.9 앱마다 따로 릴리스: 새 버전이 나온 Note 카드만 [업데이트], 나머지는 [열기] 그대로 ----------
            var now = ReleaseFeed.ParseVersion(AppInfo.Version);
            var noteNext = new Version(now.Major, now.Minor, now.Build + 1);
            FakeInstalled["source"] = Fake(Products.Source, current);
            w.SetReleasesForTest(Releases(false).Prepend(new Release(noteNext, "note-v" + Text(noteNext), ReleaseFeed.ReleasesPage, new[]
            {
                new ReleaseAsset(ReleaseFeed.MacAssetName("KSHNote", Text(noteNext), "arm64"), "https://example/note2", 56_500_000, null),
            })).ToList(), ProductCard.FeedState.Ready);
            w.RefreshLocal();
            await Settle();
            Check(note.PrimaryTextForTest == "업데이트" && note.StatusTextForTest.Contains($"새 버전 {Text(noteNext)} · 지금 {current}")
                  && new[] { source, usage }.All(c => c.PrimaryTextForTest == "열기" && c.StatusTextForTest.StartsWith($"최신 · {current}")),
                "Note 만 새 버전인데 카드가 다름: " + string.Join(" / ", w.CardsForTest.Select(c => c.PrimaryTextForTest + " " + c.StatusTextForTest)));
            Save(w, "04b-only-note.png");
            InstallRuns.Clear();
            await w.InstallAsync(note, null, null, false);
            await Settle();
            Check(InstallRuns.Count == 1 && InstallRuns[0].Dmg.EndsWith($"KSHNote-{Text(noteNext)}-mac-arm64.dmg") && w.FeedTextForTest.StartsWith("모두 최신 · "),
                $"Note 하나만 업데이트되지 않음 ({InstallRuns.Count}, {w.FeedTextForTest})");
            FakeInstalled["note"] = Fake(Products.Note, current);
            FakeInstalled["source"] = Fake(Products.Source, "3.4.0");
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            w.RefreshLocal();
            FakeInstalled.Remove("usage");

            // ---------- 앱 테마 시트: Note 를 모모카로 ----------
            FakeRunning.Remove("note");
            var themeSheet = w.ShowAppThemeSheet(note);
            await Settle();
            themeSheet.Body.Children.OfType<ThemeGrid>().Single().ChooseForTest("momoka");
            await Task.Delay(1800);   // 앱이 꺼져 있으니 편지가 그대로 남아야 함
            Check(ThemeRequest.Peek(ThemeRequest.Note) is { Theme: "momoka", DarkMode: false }, "앱 테마 시트에서 고른 모모카 편지가 없음");
            Check(themeSheet.Subtitle == KshVoice.Say("client.theme.later", "KSH Note"), $"꺼진 앱인데 시트 설명이 다름: {themeSheet.Subtitle}");
            await Settle();
            Save(w, "05-app-theme-sheet.png");
            w.CloseSheet();
            Check(note.ThemeNameForTest.StartsWith("모모카") && Shows(note.WatermarkForTest, "momoka"), "앱 테마를 바꿨는데 카드가 안 바뀜");

            // ---------- 업데이트 (옵션은 안 넘김 = 지난번 그대로). 켜져 있으면 닫고 바꾼 뒤 다시 켬 ----------
            InstallRuns.Clear();
            FakeRunning.Add("source");
            await w.InstallAsync(source, null, null, false);
            await Settle();
            Check(source.PrimaryTextForTest == "열기" && InstallRuns.Count == 1 && InstallRuns[0].Tasks == null, "업데이트가 안 되거나 옵션을 다시 넘김");
            Check(CloseCalls.Contains("source") && LaunchCalls.Any(e => e.EndsWith("KSH Source.app")) && FakeRunning.Contains("source"),
                "켜져 있던 Source 를 닫고 업데이트한 뒤 다시 켜지 않음");
            FakeRunning.Remove("source");
            w.RefreshLocal();
            await Settle();
            Save(w, "06-updated.png");

            // ---------- 제거 ----------
            w.ShowUninstallSheet(source);
            await Settle();
            Save(w, "07-uninstall-sheet.png");
            Check(w.SheetForTest?.TitleText == KshVoice.Line("nina", "client.remove.ask", "KSH Source"), "제거 시트 제목이 니나 말투가 아님: " + w.SheetForTest?.TitleText);
            if (Platform.IsMac)
                Check(!Texts(w.SheetForTest!).Any(t => t.Contains("시작 메뉴") || t.Contains("로그인 항목")),
                    "Mac Source 제거 안내에 Windows 글(시작 메뉴)이나 없는 로그인 항목 이야기가 있음");
            w.CloseSheet();
            await w.UninstallAsync(source);
            await Settle();
            Check(source.PrimaryTextForTest == "설치" && !source.ThemeRowShownForTest, "제거했는데 [설치]로 안 돌아옴");

            // ---------- 설정: Client 테마 스바루 -> 다크 ----------
            var settings = w.ShowSettingsSheet();
            await Settle();
            settings.Body.Children.OfType<ThemeGrid>().Single().ChooseForTest("subaru");
            await Settle();
            Check(ThemeManager.Current.Key == "subaru" && ClientSettings.Current.Theme == "subaru", "설정에서 Client 테마를 골라도 안 바뀌거나 저장 안 됨");
            Check(ThemeRequest.Peek(ThemeRequest.Note) is { Theme: "momoka" }, "Client 테마를 바꿨는데 Note 테마 편지가 바뀜 (앱별로 따로여야 함)");
            Check(settings.Body.Children.OfType<SheetFrame.Row>().Any(r => r.Detail.Text == $"“{KshVoice.Sample("subaru")}”"), "설정 캐릭터 말투 줄이 스바루 한 마디가 아님");
            Save(w, "08-settings.png");
            // v3.2: 캐릭터 말투 끄기 -> v3.1 글자 그대로, 다시 켜기
            w.SetVoice(false);
            await Settle();
            Check(!KshVoice.Enabled && !ClientSettings.Current.Voice && w.HelloTextForTest == "업데이트, 실행, 제거, 앱별 테마까지 여기서 한 번에",
                "캐릭터 말투를 꺼도 머리 한 줄이 원래 글자가 아님: " + w.HelloTextForTest);
            Check(settings.Body.Children.OfType<SheetFrame.Row>().Any(r => r.Detail.Text == "인사, 오류, 확인 글을 캐릭터 말투로"), "말투를 꺼도 설정 줄 설명이 그대로");
            Save(w, "08c-voice-off.png");
            w.SetVoice(true);
            await Settle();
            Check(w.HelloTextForTest == KshVoice.Line("subaru", "client.hello"), "캐릭터 말투를 다시 켜도 그대로");
            ThemeManager.Apply("subaru", true);
            await Settle();
            Save(w, "08b-settings-dark.png");
            w.CloseSheet();
            await Settle();
            Save(w, "09-dark.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, false);

            // ---------- Client 새 버전 알림 -> 업데이트 (새 Client 를 넣고 이 창은 닫힘) ----------
            w.SetReleasesForTest(Releases(includeClientUpdate: true), ProductCard.FeedState.Ready);
            await Settle();
            Check(w.ClientUpdateShownForTest, "Client 새 버전이 있는데 알림이 안 보임");
            Check(w.ShowClientUpdateSheet() != null, "Client 새 버전이 있는데 업데이트 시트가 안 뜸");
            await Settle();
            Save(w, "10-client-update.png");
            w.CloseSheet();

            // ---------- 인터넷 없음 ----------
            FakeInstalled.Clear();
            w.SetReleasesForTest(Array.Empty<Release>(), ProductCard.FeedState.Failed);
            w.RefreshLocal();
            await Settle();
            Check(!note.PrimaryEnabledForTest && note.StatusTextForTest == KshVoice.Say("client.card.noRelease"), "인터넷이 없는데 설치 버튼이 눌리거나 상태가 다름");
            Check(w.FeedTextForTest == KshVoice.Line("nina", "client.feed.failed"), "새 버전 확인 실패 글이 니나 말투가 아님: " + w.FeedTextForTest);
            Save(w, "11-offline.png");

            // ---------- 설치 실패 ----------
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            _nextInstallCode = 5;
            await w.InstallAsync(source, null, null, false);
            await Settle();
            Check(source.StatusTextForTest.Contains("코드 5") && source.PrimaryTextForTest == "설치", $"설치 실패가 안 보임: {source.StatusTextForTest}");
            Save(w, "12-error.png");
            // 상태 줄 색은 그릴 때마다 자원 이름을 다시 묶음 -> 테마를 바꿔도 마지막 것(오류 빨강)만 남아야 함
            ThemeManager.Apply("tomo", false);
            await Settle();
            Check(ReferenceEquals(source.StatusBrushForTest, KshUi.Brush("HoldTextBrush")), "테마를 바꾸니 오류 글 색이 옛 색으로 돌아감");
            ThemeManager.Apply(ThemeManager.DefaultKey, false);

            // ---------- Note/Source 의 [업데이트] 알약으로 켜짐 (--update source) -> 릴리스를 받자마자 그 앱만 업데이트 ----------
            FakeInstalled["source"] = Fake(Products.Source, "3.4.0");
            w.RefreshLocal();
            InstallRuns.Clear();
            MainWindow.PendingUpdate = "source";
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            for (int i = 0; i < 40 && (InstallRuns.Count == 0 || source.State.Busy); i++) await Task.Delay(100);
            await Settle();
            Check(InstallRuns.Count == 1 && InstallRuns[0].Dmg.Contains("KSHSource-") && InstallRuns[0].Tasks == null
                  && MainWindow.PendingUpdate == null && source.PrimaryTextForTest == "열기",
                $"--update source 로 켰는데 Source 만 바로 업데이트하지 않음 ({InstallRuns.Count}, {source.PrimaryTextForTest})");
            // 이미 떠 있는 Client 에 두 번째 실행이 "update usage" 를 넘김 (Usage 는 안 깔려서 아무것도 안 함), 모르는 이름은 무시
            w.RequestUpdate("nope");
            Check(MainWindow.PendingUpdate == null, "모르는 앱 이름으로 업데이트 요청을 받음");

            // ---------- 캐릭터 테마 10개 전부 (색, 제목 줄 얼굴) ----------
            foreach (var theme in ThemePalette.All)
            {
                ThemeManager.Apply(theme.Key, false);
                await Task.Delay(30);
                var bg = (Application.Current!.Resources["BgBrush"] as ISolidColorBrush)?.Color;
                Check(bg == ThemePalette.ColorOf(theme, false, "Bg"), $"테마 {theme.Key}: 바탕색이 안 바뀜");
                Check(ReferenceEquals(Application.Current.Resources["MascotHeadImage"], ThemePalette.Image(theme, "head-48.png")), $"테마 {theme.Key}: 제목 줄 얼굴이 안 바뀜");
            }
            ThemeManager.Apply("tomo", false);
            FakeInstalled["note"] = Fake(Products.Note, current);
            w.RefreshLocal();
            await Settle();
            Save(w, "13-theme-tomo.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, false);

            File.WriteAllText(Path.Combine(dir, "version.txt"), AppInfo.OneLine);
            Done(Platform.IsMac ? "mac" : "default");
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    // 실패: 그때 화면도 남김
    public static void Fail(Exception ex)
    {
        try
        {
            if (App.Window is { } w) SnapshotKit.Save(w, "zz-failed.png");
        }
        catch { }
        SnapshotKit.Fail(ex);
    }

    private static string Text(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";

    private static Task Settle() => SnapshotKit.Settle(20);

    private static void Save(MainWindow w, string name) => SnapshotKit.Save(w, name);

    private static bool Shows(IImage? image, string key)
        => image != null && ReferenceEquals(image, ThemePalette.Image(ThemePalette.TryFind(key)!, "sd-384.png"));

    private static List<string> Texts(Visual root) => SnapshotKit.Texts(root).ToList();

    // 화면과 상관없는 규칙: 릴리스에서 Mac dmg 고르기, Info.plist 버전 읽기, 응용 프로그램 폴더 찾기, 로그인 항목, Mac 낱말
    private static void CheckRules()
    {
        using var doc = JsonDocument.Parse(SampleJson);
        var releases = ReleaseFeed.Parse(doc.RootElement);
        Check(releases.Count == 3 && releases[0].VersionText == "3.5.1", "릴리스 목록에서 초안/미리 보기/git-v 를 못 거름: " + string.Join(",", releases.Select(r => r.Tag)));
        Check(ReleaseFeed.LatestMac(releases, "KSHNote", "arm64") is { } n && n.Release.VersionText == "3.5.0", "Note 는 dmg 가 붙은 3.5.0 이어야 함");
        Check(ReleaseFeed.LatestMac(releases, "KSHSource", "arm64") is { } s && s.Release.VersionText == "3.5.1" && s.Asset.Sha256 == "ABCDEF" && s.Asset.Size == 57000000,
            "Source(Apple 칩)는 3.5.1 arm64 dmg (sha256, 크기 포함)이어야 함");
        Check(ReleaseFeed.LatestMac(releases, "KSHSource", "x64")?.Asset.Name == "KSHSource-3.5.1-mac-x64.dmg", "Intel Mac 은 x64 dmg 를 골라야 함");
        Check(ReleaseFeed.LatestMac(releases, "KSHUsage", "arm64") == null, "Windows 설치 파일만 있는 릴리스를 Mac 에서 받으려 함");
        Check(ReleaseFeed.LatestMac(releases, "KSHClient", "arm64")?.Release.VersionText == "3.5.0", "Client 는 3.5.0 이어야 함");
        // v3.9: 앱마다 태그가 따로. 번호는 숫자로 비교 (3.10.0 > 3.9.2), 따로 낸 적 없는 앱은 다 같이 낸 v3.9.0
        using var perApp = JsonDocument.Parse(PerAppJson);
        var separate = ReleaseFeed.Parse(perApp.RootElement);
        string Of(string prefix) => ReleaseFeed.LatestMac(separate, prefix, "arm64")?.Release.Tag ?? "없음";
        Check(Of("KSHUsage") == "usage-v3.9.2" && Of("KSHNote") == "note-v3.10.0" && Of("KSHSource") == "v3.9.0" && Of("KSHClient") == "v3.9.0",
            $"앱별 릴리스를 잘못 고름: {Of("KSHNote")}, {Of("KSHSource")}, {Of("KSHUsage")}, {Of("KSHClient")}");
        Check(ReleaseFeed.ParseVersion("2.10.1") < ReleaseFeed.ParseVersion("3.0.0") && ReleaseFeed.ParseVersion("0.7.1+abc") == new Version(0, 7, 1), "버전 비교가 틀림");

        // 앱마다 .app 이름·신호 이름이 다르고, 신호 이름은 각 앱이 듣는 이름과 같음
        Check(MacApps.Supported.Select(p => MacApps.Of(p).Bundle).Distinct().Count() == MacApps.Supported.Count, ".app 이름이 겹침");
        Check(MacApps.Of(Products.Note).Pipe == "KSHNote.Instance" && MacApps.Of(Products.Source).Pipe == "KSHSource.Instance"
              && MacApps.Of(Products.Usage).Pipe == "KSHUsage.Instance", "앱 신호 이름이 앱 쪽과 다름");

        // Info.plist 버전 읽기 (tools/ci/package-mac.sh 가 넣는 모양 그대로) + 응용 프로그램 폴더에서 찾기
        var plist = """
            <?xml version="1.0" encoding="UTF-8"?>
            <plist version="1.0"><dict>
              <key>CFBundleName</key><string>KSH Note</string>
              <key>CFBundleVersion</key><string>9.9.9</string>
              <key>CFBundleShortVersionString</key><string>3.5.0</string>
            </dict></plist>
            """;
        Check(MacApps.PlistString(XDocument.Parse(plist), "CFBundleShortVersionString") == "3.5.0", "Info.plist 에서 버전을 못 읽음");
        Check(MacApps.Find(Products.Note) == null, "빈 응용 프로그램 폴더인데 Note 가 깔렸다고 함");
        var bundle = Path.Combine(MacApps.UserApps, "KSH Note.app");
        Directory.CreateDirectory(Path.Combine(bundle, "Contents"));
        Check(MacApps.Find(Products.Note) == null, "Info.plist 없는 껍데기를 깔렸다고 함");
        File.WriteAllText(Path.Combine(bundle, "Contents", "Info.plist"), plist);
        Check(MacApps.Find(Products.Note) is { Version: "3.5.0" } found && found.Folder == bundle, "~/Applications 의 KSH Note 를 못 찾음");
        Check(MacApps.WritableApps() == MacApps.SystemApps, "쓸 수 있는 응용 프로그램 폴더를 못 고름");
        Directory.Delete(bundle, recursive: true);

        // 로그인할 때 실행: 켜기 -> 업데이트(경로만 고침) -> 끄기
        MacApps.SetLoginItem(Products.Usage, "/Applications/KSH Usage.app", null);
        Check(!MacApps.HasLoginItem(Products.Usage), "고르지 않았는데 로그인 항목이 생김");
        MacApps.SetLoginItem(Products.Usage, "/Applications/KSH Usage.app", true);
        var agent = XDocument.Load(MacApps.LoginItemPath(Products.Usage));
        Check(MacApps.PlistString(agent, "Label") == "io.github.kimse1028.ksh.usage"
              && agent.Descendants("array").Single().Elements("string").Select(e => e.Value).SequenceEqual(new[] { "/usr/bin/open", "/Applications/KSH Usage.app" }),
            "로그인 항목 plist 모양이 다름");
        MacApps.SetLoginItem(Products.Usage, "/Users/me/Applications/KSH Usage.app", null);
        Check(File.ReadAllText(MacApps.LoginItemPath(Products.Usage)).Contains("/Users/me/Applications/KSH Usage.app"), "업데이트 때 로그인 항목 경로를 안 고침");
        MacApps.SetLoginItem(Products.Usage, "/Applications/KSH Usage.app", false);
        Check(!MacApps.HasLoginItem(Products.Usage), "끄기로 했는데 로그인 항목이 남음");

        // Mac 낱말 (대사표는 Windows 글 그대로 두고 화면에 낼 때만 바꿈)
        bool mac = Platform.IsMac;
        Platform.IsMac = true;
        try
        {
            Check(App.MacClientWords("켜져 있으면 닫고 지움. 바로가기와 시작 메뉴도 같이 없어짐") == "켜져 있으면 닫고 지움. 로그인 항목도 같이 없어짐", "제거 안내 Mac 낱말이 다름");
            Check(App.MacClientWords("설치 프로그램을 여는 중") == "새 버전을 여는 중" && App.MacClientWords("켜 두면 알림 영역에서 바로 열 수 있음").Contains("메뉴 막대"), "Mac 낱말이 다름");
        }
        finally
        {
            Platform.IsMac = mac;
        }
    }

    private static void CheckThemes()
    {
        Check(ThemePalette.All.Count == 10, "캐릭터 테마가 10개가 아님");
        foreach (var theme in ThemePalette.All)
            foreach (var res in new[] { "icon.ico", "head-48.png", "profile-144.png", "sd-384.png" })
                Check(AssetLoader.Exists(ThemePalette.PackUri(theme, res)), $"테마 {theme.Key}: {res} 그림 없음");
        foreach (var key in new[] { "mion", "hanyu", "rena", "nina" })
            Check(ProductCard.AppIcon(key).PixelSize.Width >= 128, $"{key} 앱 아이콘(ico 가장 큰 칸)을 못 읽음");
    }
}
