using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KshClient.Services;
using KshClient.Views;

namespace KshClient;

// 점검 모드 (KSHClient.exe --snapshot <폴더>): 가짜 설치 상태·가짜 릴리스로 화면을 하나씩 만들어 캡처하고
// 설치 → 대기 → 업데이트 → 앱 테마 → 제거 → 설정 → 오프라인 → 오류 흐름을 돌려 봄. 진짜 설치는 SelfTest.cs 가 따로 함.
// 실패하면 error.txt + 종료 코드 1, 성공하면 ok.txt + 종료 코드 0. 글자 잘림/창 밖 요소는 layout.txt
public static class Snapshot
{
    private static readonly StringBuilder Layout = new();

    // ---------- 가짜 바깥 ----------
    private static readonly Dictionary<string, Installed> FakeInstalled = new();
    private static readonly HashSet<string> FakeRunning = new();
    private static readonly List<(string Setup, string Args)> SetupRuns = new();
    private static readonly List<string> CloseCalls = new();
    private static readonly List<string> LaunchCalls = new();
    private static TaskCompletionSource? _downloadGate;
    private static int _nextSetupCode;

    public static void UseFakes()
    {
        MainWindow.FindInstalled = p => FakeInstalled.TryGetValue(p.Key, out var i) ? i : null;
        MainWindow.IsRunning = p => FakeRunning.Contains(p.Key);
        MainWindow.CloseApp = p =>
        {
            CloseCalls.Add(p.Key);
            FakeRunning.Remove(p.Key);
            return Task.CompletedTask;
        };
        MainWindow.LaunchApp = exe =>
        {
            LaunchCalls.Add(exe);
            var product = Products.All.First(p => exe.EndsWith(p.ExeName, StringComparison.OrdinalIgnoreCase));
            FakeRunning.Add(product.Key);
        };
        MainWindow.FetchReleases = _ => Task.FromResult(Releases(includeClientUpdate: false));
        MainWindow.Download = async (asset, progress, ct) =>
        {
            progress.Report((asset.Size * 35 / 100, asset.Size));
            if (_downloadGate != null) await _downloadGate.Task;
            progress.Report((asset.Size, asset.Size));
            Directory.CreateDirectory(Installer.TempFolder);
            var path = Path.Combine(Installer.TempFolder, asset.Name);
            await File.WriteAllTextAsync(path, "fake setup", ct);
            return path;
        };
        MainWindow.RunSetup = async (setup, args) =>
        {
            SetupRuns.Add((setup, args));
            await Task.Delay(250);
            int code = _nextSetupCode;
            _nextSetupCode = 0;
            if (code != 0) return code;
            var name = Path.GetFileName(setup);
            var product = Products.All.First(p => name.StartsWith(p.AssetPrefix + "-Setup-", StringComparison.OrdinalIgnoreCase));
            var version = name[(product.AssetPrefix.Length + "-Setup-".Length)..^4];
            FakeInstalled[product.Key] = Fake(product, version);
            return 0;
        };
        MainWindow.Uninstall = async (product, _) =>
        {
            await Task.Delay(250);
            FakeInstalled.Remove(product.Key);
            return 0;
        };
    }

    private static Installed Fake(Product product, string version)
    {
        var folder = Path.Combine(@"C:\Users\me\AppData\Local\Programs\KSH", Products.FolderName(product));
        return new Installed(version, folder, Path.Combine(folder, product.ExeName), Path.Combine(folder, "unins000.exe"));
    }

    // 실제 GitHub 응답 모양 (초안, 미리 보기, git-v 태그, 앱 파일이 없는 릴리스 섞음)
    private const string SampleJson = """
    [
      { "tag_name": "v3.1.0", "draft": true, "prerelease": false, "html_url": "x", "assets": [ { "name": "KSHNote-Setup-3.1.0.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "v3.0.5", "draft": false, "prerelease": true, "html_url": "x", "assets": [ { "name": "KSHNote-Setup-3.0.5.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "git-v0.7.1", "draft": false, "prerelease": false, "html_url": "x", "assets": [ { "name": "HinamizawaGit-Setup-0.7.1.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "v3.0.1", "draft": false, "prerelease": false, "html_url": "https://github.com/kimse1028/KSH_MEMO/releases/tag/v3.0.1", "assets": [
          { "name": "KSHSource-Setup-3.0.1.exe", "browser_download_url": "https://example/s", "size": 70000000, "digest": "sha256:ABCDEF" },
          { "name": "KSHClient-Setup-3.0.1.exe", "browser_download_url": "https://example/c", "size": 60000000 } ] },
      { "tag_name": "v3.0.0", "draft": false, "prerelease": false, "html_url": "x", "assets": [
          { "name": "KSHNote-Setup-3.0.0.exe", "browser_download_url": "https://example/n", "size": 64200000 },
          { "name": "KSHSource-Setup-3.0.0.exe", "browser_download_url": "https://example/s0", "size": 69800000 } ] },
      { "tag_name": "v2.10.1", "draft": false, "prerelease": false, "html_url": "x", "assets": [ { "name": "HinamizawaNote-Setup-2.10.1.exe", "browser_download_url": "x", "size": 1 } ] }
    ]
    """;

    // v3.9 앱마다 따로 릴리스 (태그 note-v3.10.0) + 다섯 앱을 한 릴리스로 낸 마지막 v3.9.0. 옛 git-v 태그는 계속 건너뜀
    private const string PerAppJson = """
    [
      { "tag_name": "mahjong-v3.9.2", "draft": false, "prerelease": false, "html_url": "https://github.com/mahjong-v3.9.2", "assets": [ { "name": "KSHMahjong-Setup-3.9.2.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "git-v9.9.9", "draft": false, "prerelease": false, "html_url": "https://github.com/git-v9.9.9", "assets": [ { "name": "KSHSource-Setup-9.9.9.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "mahjong-v3.9.1", "draft": false, "prerelease": false, "html_url": "https://github.com/mahjong-v3.9.1", "assets": [ { "name": "KSHMahjong-Setup-3.9.1.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "note-v3.10.0", "draft": false, "prerelease": false, "html_url": "https://github.com/note-v3.10.0", "assets": [ { "name": "KSHNote-Setup-3.10.0.exe", "browser_download_url": "x", "size": 1 } ] },
      { "tag_name": "v3.9.0", "draft": false, "prerelease": false, "html_url": "https://github.com/v3.9.0", "assets": [ { "name": "KSHNote-Setup-3.9.0.exe", "browser_download_url": "x", "size": 1 }, { "name": "KSHSource-Setup-3.9.0.exe", "browser_download_url": "x", "size": 1 }, { "name": "KSHUsage-Setup-3.9.0.exe", "browser_download_url": "x", "size": 1 }, { "name": "KSHMahjong-Setup-3.9.0.exe", "browser_download_url": "x", "size": 1 }, { "name": "KSHClient-Setup-3.9.0.exe", "browser_download_url": "x", "size": 1 } ] }
    ]
    """;

    // 화면용 가짜 릴리스: 이번 버전(AppInfo.Version)에 Note, Source 설치 파일
    private static IReadOnlyList<Release> Releases(bool includeClientUpdate)
    {
        var v = ReleaseFeed.ParseVersion(AppInfo.Version);
        string Text(Version x) => $"{x.Major}.{x.Minor}.{x.Build}";
        var list = new List<Release>
        {
            new(v, "v" + Text(v), ReleaseFeed.ReleasesPage, new[]
            {
                new ReleaseAsset($"KSHNote-Setup-{Text(v)}.exe", "https://example/note", 64_200_000, null),
                new ReleaseAsset($"KSHSource-Setup-{Text(v)}.exe", "https://example/source", 69_800_000, null),
                new ReleaseAsset($"KSHClient-Setup-{Text(v)}.exe", "https://example/client", 61_500_000, null),
                new ReleaseAsset($"KSHUsage-Setup-{Text(v)}.exe", "https://example/usage", 63_900_000, null),
                new ReleaseAsset($"KSHMahjong-Setup-{Text(v)}.exe", "https://example/mahjong", 47_300_000, null),
            }),
        };
        if (includeClientUpdate)
        {
            var next = new Version(v.Major, v.Minor, v.Build + 1);
            list.Insert(0, new Release(next, "v" + Text(next), ReleaseFeed.ReleasesPage, new[]
            {
                new ReleaseAsset($"KSHClient-Setup-{Text(next)}.exe", "https://example/client2", 61_600_000, null),
            }));
        }
        return list;
    }

    public static async Task RunAsync(MainWindow w, string dir)
    {
        try
        {
            CheckRules();
            CheckThemes();
            var note = w.Card(Products.Note);
            var source = w.Card(Products.Source);
            var usage = w.Card(Products.Usage);
            var mahjong = w.Card(Products.Mahjong);
            string current = Text(ReleaseFeed.ParseVersion(AppInfo.Version));

            // ---------- 처음: 아무것도 안 깔림, 릴리스 확인 중 -> 받음 ----------
            if (ThemeManager.Current.Key != "nina") throw new InvalidOperationException($"기본 캐릭터가 니나가 아님: {ThemeManager.Current.Key}");
            if (w.Title != $"{AppInfo.Name} {AppInfo.Version}") throw new InvalidOperationException($"창 제목이 다름: {w.Title}");
            // v3.2 캐릭터 말투: 머리 한 줄이 니나 말투
            if (w.HelloTextForTest != KshVoice.Line("nina", "client.hello")) throw new InvalidOperationException("머리 한 줄이 니나 말투가 아님: " + w.HelloTextForTest);
            w.SetReleasesForTest(Array.Empty<Release>(), ProductCard.FeedState.Loading);
            w.RefreshLocal();
            await Settle();
            if (note.PrimaryEnabledForTest || !note.StatusTextForTest.Contains("확인 중")) throw new InvalidOperationException("릴리스 확인 중인데 설치 버튼이 눌리거나 상태가 다름");
            Save(w, dir, "01a-checking.png");
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            await Settle();
            foreach (var card in w.CardsForTest)
            {
                if (card.PrimaryTextForTest != "설치" || !card.PrimaryEnabledForTest) throw new InvalidOperationException($"{card.State.Product.Name}: 안 깔렸는데 [설치]가 아님 ({card.PrimaryTextForTest})");
                if (card.ThemeRowShownForTest) throw new InvalidOperationException($"{card.State.Product.Name}: 안 깔렸는데 테마 줄이 보임");
                if (!card.StatusTextForTest.StartsWith($"설치 안 됨 · {current}")) throw new InvalidOperationException($"{card.State.Product.Name}: 상태 글자가 다름 ({card.StatusTextForTest})");
            }
            if (!Shows(note.WatermarkForTest, "mion") || !Shows(source.WatermarkForTest, "hanyu") || !Shows(usage.WatermarkForTest, "rena") || !Shows(mahjong.WatermarkForTest, "satoko"))
                throw new InvalidOperationException("안 깔린 카드 뒤 그림이 기본 캐릭터(미온/하뉴/레나/사토코)가 아님");
            Save(w, dir, "01-fresh.png");

            // ---------- 설치 시트: 옵션 2개 + 테마 고르기 ----------
            var sheet = w.ShowInstallSheet(note);
            await Settle();
            var installGrid = sheet.Body.Children.OfType<ThemeGrid>().Single();
            if (!installGrid.IsCheckShownForTest("mion")) throw new InvalidOperationException("Note 설치 시트의 테마가 미온으로 시작하지 않음");
            installGrid.ChooseForTest("nina");
            await Settle();
            Save(w, dir, "02-install-sheet.png");
            w.CloseSheet();

            // ---------- 설치: Note 받는 중(35%), Source 는 대기 ----------
            _downloadGate = new TaskCompletionSource();
            var noteTask = w.InstallAsync(note, new Dictionary<string, bool> { ["desktopicon"] = true, ["startup"] = false }, "nina", false);
            var sourceTask = w.InstallAsync(source, new Dictionary<string, bool> { ["desktopicon"] = true, ["explorer"] = true }, null, false);
            await Settle();
            if (note.PrimaryTextForTest != "받는 중" || source.PrimaryTextForTest != "대기 중")
                throw new InvalidOperationException($"설치 중 버튼 글자가 다름: {note.PrimaryTextForTest} / {source.PrimaryTextForTest}");
            Save(w, dir, "03-installing.png");
            _downloadGate.SetResult();
            _downloadGate = null;
            await Task.WhenAll(noteTask, sourceTask);
            await Settle();
            if (note.PrimaryTextForTest != "열기" || source.PrimaryTextForTest != "열기") throw new InvalidOperationException("설치가 끝났는데 [열기]가 아님");
            if (!SetupRuns.Any(r => r.Setup.EndsWith($"KSHNote-Setup-{current}.exe") && r.Args.Contains("/MERGETASKS=\"desktopicon,!startup\"") && r.Args.Contains("/VERYSILENT")))
                throw new InvalidOperationException("Note 설치 파일을 고른 옵션으로 조용히 실행하지 않음: " + string.Join(" | ", SetupRuns.Select(r => r.Args)));
            if (ThemeRequest.Peek(ThemeRequest.Note) is not { Theme: "nina" }) throw new InvalidOperationException("설치 시트에서 고른 테마(니나) 편지가 없음");
            if (!note.ThemeRowShownForTest || !note.ThemeNameForTest.StartsWith("니나") || !note.ThemeNameForTest.Contains("켜면 적용"))
                throw new InvalidOperationException($"Note 테마 줄이 다름: {note.ThemeNameForTest}");
            if (!Shows(note.WatermarkForTest, "nina")) throw new InvalidOperationException("Note 카드 뒤 그림이 고른 테마(니나)로 안 바뀜");

            // ---------- 깔린 상태: Note 최신 + 실행 중, Source 는 예전 Hinamizawa Git 0.7.1 -> 업데이트 ----------
            FakeInstalled["source"] = Fake(Products.Source, "0.7.1");
            FakeInstalled["usage"] = Fake(Products.Usage, current);   // v3.1: 세 번째 카드도 깔린 모양
            FakeInstalled["mahjong"] = Fake(Products.Mahjong, current);   // v3.6: 네 번째 카드
            FakeRunning.Add("note");
            w.RefreshLocal();
            await Settle();
            if (source.PrimaryTextForTest != "업데이트" || !source.StatusTextForTest.Contains($"새 버전 {current} · 지금 0.7.1"))
                throw new InvalidOperationException($"옛 버전인데 [업데이트]가 아님: {source.PrimaryTextForTest} / {source.StatusTextForTest}");
            if (!note.StatusTextForTest.Contains("실행 중")) throw new InvalidOperationException($"실행 중 표시가 없음: {note.StatusTextForTest}");
            if (usage.PrimaryTextForTest != "열기" || !usage.ThemeNameForTest.StartsWith("레나")) throw new InvalidOperationException($"Usage 카드가 다름: {usage.PrimaryTextForTest} / {usage.ThemeNameForTest}");
            if (mahjong.PrimaryTextForTest != "열기" || !mahjong.ThemeNameForTest.StartsWith("사토코")) throw new InvalidOperationException($"Mahjong 카드가 다름: {mahjong.PrimaryTextForTest} / {mahjong.ThemeNameForTest}");
            if (!w.FeedTextForTest.StartsWith("업데이트 1개 · ")) throw new InvalidOperationException("업데이트 하나인데 아래 줄이 다름: " + w.FeedTextForTest);
            Save(w, dir, "04-installed.png");

            // ---------- v3.9 앱마다 따로 릴리스: 새 버전이 나온 Note 카드만 [업데이트], 나머지는 [열기] 그대로 ----------
            var now = ReleaseFeed.ParseVersion(AppInfo.Version);
            var noteNext = new Version(now.Major, now.Minor, now.Build + 1);
            FakeInstalled["source"] = Fake(Products.Source, current);
            w.SetReleasesForTest(Releases(false).Prepend(new Release(noteNext, "note-v" + Text(noteNext), ReleaseFeed.ReleasesPage, new[]
            {
                new ReleaseAsset($"KSHNote-Setup-{Text(noteNext)}.exe", "https://example/note2", 64_300_000, null),
            })).ToList(), ProductCard.FeedState.Ready);
            w.RefreshLocal();
            await Settle();
            if (note.PrimaryTextForTest != "업데이트" || !note.StatusTextForTest.Contains($"새 버전 {Text(noteNext)} · 지금 {current}")
                || new[] { source, usage, mahjong }.Any(c => c.PrimaryTextForTest != "열기" || !c.StatusTextForTest.StartsWith($"최신 · {current}")))
                throw new InvalidOperationException("Note 만 새 버전인데 카드가 다름: " + string.Join(" / ", w.CardsForTest.Select(c => c.PrimaryTextForTest + " " + c.StatusTextForTest)));
            Save(w, dir, "04b-only-note.png");
            SetupRuns.Clear();
            await w.InstallAsync(note, null, null, false);
            await Settle();
            if (SetupRuns.Count != 1 || !SetupRuns[0].Setup.EndsWith($"KSHNote-Setup-{Text(noteNext)}.exe") || !w.FeedTextForTest.StartsWith("모두 최신 · "))
                throw new InvalidOperationException($"Note 하나만 업데이트되지 않음 ({SetupRuns.Count}, {w.FeedTextForTest})");
            FakeInstalled["note"] = Fake(Products.Note, current);
            FakeInstalled["source"] = Fake(Products.Source, "0.7.1");
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            w.RefreshLocal();
            FakeInstalled.Remove("usage");
            FakeInstalled.Remove("mahjong");

            // ---------- 앱 테마 시트: Note 를 모모카 + 다크로 ----------
            FakeRunning.Remove("note");
            var themeSheet = w.ShowAppThemeSheet(note);
            await Settle();
            themeSheet.Body.Children.OfType<ThemeGrid>().Single().ChooseForTest("momoka");
            await Task.Delay(1800);   // 앱이 꺼져 있으니 편지가 그대로 남아야 함
            if (ThemeRequest.Peek(ThemeRequest.Note) is not { Theme: "momoka", DarkMode: false }) throw new InvalidOperationException("앱 테마 시트에서 고른 모모카 편지가 없음");
            if (themeSheet.Subtitle != KshVoice.Say("client.theme.later", "KSH Note")) throw new InvalidOperationException($"꺼진 앱인데 시트 설명이 다름: {themeSheet.Subtitle}");
            Save(w, dir, "05-app-theme-sheet.png");
            w.CloseSheet();
            if (!note.ThemeNameForTest.StartsWith("모모카") || !Shows(note.WatermarkForTest, "momoka")) throw new InvalidOperationException("앱 테마를 바꿨는데 카드가 안 바뀜");

            // ---------- 업데이트 (옵션은 안 넘김 = 지난번 그대로). 켜져 있으면 닫고 바꾼 뒤 다시 켬 ----------
            SetupRuns.Clear();
            FakeRunning.Add("source");
            await w.InstallAsync(source, null, null, false);
            await Settle();
            if (source.PrimaryTextForTest != "열기" || SetupRuns.Count != 1 || SetupRuns[0].Args.Contains("MERGETASKS"))
                throw new InvalidOperationException("업데이트가 안 되거나 옵션을 다시 넘김");
            if (!CloseCalls.Contains("source") || !LaunchCalls.Any(e => e.EndsWith(Products.Source.ExeName)) || !FakeRunning.Contains("source"))
                throw new InvalidOperationException("켜져 있던 Source 를 닫고 업데이트한 뒤 다시 켜지 않음");
            FakeRunning.Remove("source");
            w.RefreshLocal();
            await Settle();
            Save(w, dir, "06-updated.png");

            // ---------- 제거 ----------
            Save(w, dir, "07-uninstall-sheet.png", () => w.ShowUninstallSheet(source));
            if (w.SheetForTest?.TitleText != KshVoice.Line("nina", "client.remove.ask", "KSH Source"))
                throw new InvalidOperationException("제거 시트 제목이 니나 말투가 아님: " + w.SheetForTest?.TitleText);
            w.CloseSheet();
            await w.UninstallAsync(source);
            await Settle();
            if (source.PrimaryTextForTest != "설치" || source.ThemeRowShownForTest) throw new InvalidOperationException("제거했는데 [설치]로 안 돌아옴");

            // ---------- 설정: Client 테마 스바루 -> 다크 ----------
            var settings = w.ShowSettingsSheet();
            await Settle();
            var grid = settings.Body.Children.OfType<ThemeGrid>().Single();
            grid.ChooseForTest("subaru");
            await Settle();
            if (ThemeManager.Current.Key != "subaru" || ClientSettings.Current.Theme != "subaru") throw new InvalidOperationException("설정에서 Client 테마를 골라도 안 바뀌거나 저장 안 됨");
            if (ThemeRequest.Peek(ThemeRequest.Note) is not { Theme: "momoka" }) throw new InvalidOperationException("Client 테마를 바꿨는데 Note 테마 편지가 바뀜 (앱별로 따로여야 함)");
            if (!settings.Body.Children.OfType<Border>().Any(b => Texts(b).Contains($"“{KshVoice.Sample("subaru")}”")))
                throw new InvalidOperationException("설정 캐릭터 말투 줄이 스바루 한 마디가 아님");
            Save(w, dir, "08-settings.png");
            // v3.2: 캐릭터 말투 끄기 -> v3.1 글자 그대로, 다시 켜기
            w.SetVoice(false);
            await Settle();
            if (KshVoice.Enabled || ClientSettings.Current.Voice || w.HelloTextForTest != "업데이트, 실행, 제거, 앱별 테마까지 여기서 한 번에")
                throw new InvalidOperationException("캐릭터 말투를 꺼도 머리 한 줄이 원래 글자가 아님: " + w.HelloTextForTest);
            if (!settings.Body.Children.OfType<Border>().Any(b => Texts(b).Contains("인사, 오류, 확인 글을 캐릭터 말투로")))
                throw new InvalidOperationException("말투를 꺼도 설정 줄 설명이 그대로");
            Save(w, dir, "08c-voice-off.png");
            w.SetVoice(true);
            await Settle();
            if (w.HelloTextForTest != KshVoice.Line("subaru", "client.hello")) throw new InvalidOperationException("캐릭터 말투를 다시 켜도 그대로");
            ThemeManager.Apply("subaru", true);
            await Settle();
            Save(w, dir, "08b-settings-dark.png");
            w.CloseSheet();
            await Settle();
            Save(w, dir, "09-dark.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, false);

            // ---------- Client 새 버전 알림 ----------
            w.SetReleasesForTest(Releases(includeClientUpdate: true), ProductCard.FeedState.Ready);
            await Settle();
            if (w.ShowClientUpdateSheet() == null) throw new InvalidOperationException("Client 새 버전이 있는데 업데이트 시트가 안 뜸");
            await Settle();
            Save(w, dir, "10-client-update.png");
            w.CloseSheet();

            // ---------- 인터넷 없음 ----------
            FakeInstalled.Clear();
            w.SetReleasesForTest(Array.Empty<Release>(), ProductCard.FeedState.Failed);
            w.RefreshLocal();
            await Settle();
            if (note.PrimaryEnabledForTest || note.StatusTextForTest != KshVoice.Say("client.card.noRelease")) throw new InvalidOperationException("인터넷이 없는데 설치 버튼이 눌리거나 상태가 다름");
            if (w.FeedTextForTest != KshVoice.Line("nina", "client.feed.failed")) throw new InvalidOperationException("새 버전 확인 실패 글이 니나 말투가 아님: " + w.FeedTextForTest);
            Save(w, dir, "11-offline.png");

            // ---------- 설치 실패 ----------
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            _nextSetupCode = 5;
            await w.InstallAsync(source, null, null, false);
            await Settle();
            if (!source.StatusTextForTest.Contains("코드 5") || source.PrimaryTextForTest != "설치") throw new InvalidOperationException($"설치 실패가 안 보임: {source.StatusTextForTest}");
            Save(w, dir, "12-error.png");

            // ---------- Note/Source 의 [업데이트] 알약으로 켜짐 (--update source) -> 릴리스를 받자마자 그 앱만 업데이트 ----------
            FakeInstalled["source"] = Fake(Products.Source, "0.7.1");
            w.RefreshLocal();
            SetupRuns.Clear();
            MainWindow.PendingUpdate = "source";
            w.SetReleasesForTest(Releases(false), ProductCard.FeedState.Ready);
            for (int i = 0; i < 40 && (SetupRuns.Count == 0 || source.State.Busy); i++) await Task.Delay(100);
            await Settle();
            if (SetupRuns.Count != 1 || !SetupRuns[0].Setup.Contains("KSHSource-Setup-") || SetupRuns[0].Args.Contains("MERGETASKS")
                || MainWindow.PendingUpdate != null || source.PrimaryTextForTest != "열기")
                throw new InvalidOperationException($"--update source 로 켰는데 Source 만 바로 업데이트하지 않음 ({SetupRuns.Count}, {source.PrimaryTextForTest})");

            // ---------- 캐릭터 테마 10개 전부 (색, 제목 줄 얼굴) ----------
            foreach (var theme in ThemePalette.All)
            {
                ThemeManager.Apply(theme.Key, false);
                await Task.Delay(60);
                var bg = ((SolidColorBrush)Application.Current.Resources["BgBrush"]).Color;
                if (bg != ThemePalette.ColorOf(theme, false, "Bg")) throw new InvalidOperationException($"테마 {theme.Key}: 바탕색이 안 바뀜");
                if (!Shows(Application.Current.Resources["MascotHeadImage"] as ImageSource, theme.Key)) throw new InvalidOperationException($"테마 {theme.Key}: 제목 줄 얼굴이 안 바뀜");
            }
            ThemeManager.Apply("tomo", false);
            FakeInstalled["note"] = Fake(Products.Note, current);
            w.RefreshLocal();
            await Settle();
            Save(w, dir, "13-theme-tomo.png");
            ThemeManager.Apply(ThemeManager.DefaultKey, false);

            File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
            File.WriteAllText(Path.Combine(dir, "version.txt"), AppInfo.OneLine);
            File.WriteAllText(Path.Combine(dir, "ok.txt"), "ok");
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    private static string Text(Version v) => $"{v.Major}.{v.Minor}.{v.Build}";

    private static bool Shows(ImageSource? image, string key)
        => image is BitmapImage b && b.UriSource?.ToString().Contains($"/Assets/Themes/{key}/") == true;

    // 화면과 상관없는 규칙: 릴리스 고르기, 제거 명령 읽기, 설치 명령줄, 버전 비교
    private static void CheckRules()
    {
        using var doc = JsonDocument.Parse(SampleJson);
        var releases = ReleaseFeed.Parse(doc.RootElement);
        if (releases.Count != 3 || releases[0].VersionText != "3.0.1") throw new InvalidOperationException("릴리스 목록에서 초안/미리 보기/git-v 를 못 거름: " + string.Join(",", releases.Select(r => r.Tag)));
        if (ReleaseFeed.Latest(releases, "KSHNote") is not { } n || n.Release.VersionText != "3.0.0") throw new InvalidOperationException("Note 는 설치 파일이 붙은 3.0.0 이어야 함");
        if (ReleaseFeed.Latest(releases, "KSHSource") is not { } s || s.Release.VersionText != "3.0.1" || s.Asset.Sha256 != "ABCDEF" || s.Asset.Size != 70000000)
            throw new InvalidOperationException("Source 는 3.0.1 (sha256, 크기 포함)이어야 함");
        if (ReleaseFeed.Latest(releases, "KSHClient")?.Release.VersionText != "3.0.1") throw new InvalidOperationException("Client 는 3.0.1 이어야 함");
        // v3.9: 앱마다 태그가 따로. 번호는 숫자로 비교 (3.10.0 > 3.9.2), 따로 낸 적 없는 앱은 다섯을 같이 낸 v3.9.0
        using var perApp = JsonDocument.Parse(PerAppJson);
        var separate = ReleaseFeed.Parse(perApp.RootElement);
        string Of(string prefix) => ReleaseFeed.Latest(separate, prefix) is { } x ? $"{x.Release.Tag}" : "없음";
        if (Of("KSHMahjong") != "mahjong-v3.9.2" || Of("KSHNote") != "note-v3.10.0" || Of("KSHSource") != "v3.9.0" || Of("KSHUsage") != "v3.9.0" || Of("KSHClient") != "v3.9.0")
            throw new InvalidOperationException($"앱별 릴리스를 잘못 고름: {Of("KSHNote")}, {Of("KSHSource")}, {Of("KSHUsage")}, {Of("KSHMahjong")}, {Of("KSHClient")}");
        if (InstallRegistry.UninstallerPath("\"C:\\Apps\\KSH Note\\unins000.exe\"") != @"C:\Apps\KSH Note\unins000.exe"
            || InstallRegistry.UninstallerPath(@"C:\Apps\unins000.exe /SILENT") != @"C:\Apps\unins000.exe")
            throw new InvalidOperationException("제거 명령에서 실행 파일 경로를 못 읽음");
        var args = Installer.SetupArgs(new Dictionary<string, bool> { ["desktopicon"] = true, ["startup"] = false }, @"C:\t\a.log");
        if (!args.Contains("/VERYSILENT") || !args.Contains("/CLOSEAPPLICATIONS") || !args.Contains("/MERGETASKS=\"desktopicon,!startup\"") || !args.Contains("/LOG=\"C:\\t\\a.log\""))
            throw new InvalidOperationException("설치 명령줄이 다름: " + args);
        if (Installer.SetupArgs(null, "x").Contains("MERGETASKS")) throw new InvalidOperationException("업데이트인데 옵션을 넘김");
        if (!(ReleaseFeed.ParseVersion("2.10.1") < ReleaseFeed.ParseVersion("3.0.0")) || ReleaseFeed.ParseVersion("0.7.1+abc") != new Version(0, 7, 1))
            throw new InvalidOperationException("버전 비교가 틀림");
        // 원래: Distinct().Count() != 2 (v3.1 KSH Usage 추가로 셋)
        if (Products.All.Select(p => p.AppId).Distinct().Count() != Products.All.Count || Products.All.Any(p => p.AppId == Products.ClientAppId)
            || Products.All.Select(p => p.QuitSignal).Where(q => q != null).Distinct().Count() != Products.All.Count(p => p.QuitSignal != null)
            || Products.FolderName(Products.Usage) != "Usage" || Products.FolderName(Products.Mahjong) != "Mahjong")
            throw new InvalidOperationException("앱 AppId 가 겹침");
    }

    private static void CheckThemes()
    {
        if (ThemePalette.All.Count != 10) throw new InvalidOperationException("캐릭터 테마가 10개가 아님");
        foreach (var theme in ThemePalette.All)
            foreach (var res in new[] { "icon.ico", "head-48.png", "profile-144.png", "sd-384.png", "full-760.png" })
                if (Application.GetResourceStream(ThemePalette.PackUri(theme, res)) == null)
                    throw new InvalidOperationException($"테마 {theme.Key}: {res} 그림 없음");
    }

    public static void Fail(Exception ex)
    {
        try
        {
            if (App.SnapshotDir is { } dir)
            {
                File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString());
                File.WriteAllText(Path.Combine(dir, "layout.txt"), Layout.ToString());
                if (Application.Current?.MainWindow is MainWindow w) SaveElement(w, dir, "zz-failed.png");
            }
        }
        catch { }
        Application.Current?.Shutdown(1);
    }

    private static Task Settle() => Task.Delay(500);

    // 요소 안 TextBlock 글자 전부
    private static List<string> Texts(DependencyObject root)
    {
        var list = new List<string>();
        if (root is TextBlock tb) list.Add(tb.Text);
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>()) list.AddRange(Texts(child));
        return list;
    }

    private static void Save(MainWindow w, string dir, string name, Func<SheetFrame>? open = null)
    {
        open?.Invoke();
        w.UpdateLayout();
        // 시트가 막 뜬 애니메이션 중이면 끝난 모양으로
        w.SheetLayer.BeginAnimation(UIElement.OpacityProperty, null);
        w.SheetLayer.Opacity = 1;
        if (w.SheetForTest?.RenderTransform is ScaleTransform st)
        {
            st.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            st.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            st.ScaleX = st.ScaleY = 1;
        }
        w.UpdateLayout();
        CheckLayout(w, Path.GetFileNameWithoutExtension(name));
        SaveElement(w, dir, name);
    }

    private static void CheckLayout(MainWindow w, string screen)
    {
        if (w.Content is not FrameworkElement root) return;
        root.UpdateLayout();
        var seen = new HashSet<string>();
        void Issue(string text) { if (seen.Add(text)) Layout.AppendLine($"[{screen}] {text}"); }

        Layout.AppendLine($"[{screen}] size window {w.ActualWidth:0}x{w.ActualHeight:0}");
        foreach (var el in Descendants(root))
        {
            if (!el.IsVisible || el.ActualWidth <= 0 || el.Opacity == 0) continue;
            if (el is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap)
            {
                double need = TextWidth(tb);
                double have = tb.ActualWidth - tb.Padding.Left - tb.Padding.Right;
                if (need > have + 1) Issue($"text {(tb.TextTrimming == TextTrimming.None ? "cut" : "trimmed")}: \"{Short(tb.Text)}\" needs {need:0.0}px, has {have:0.0}px");
            }
            if (el is Image && el.Opacity < 0.5) continue;   // 카드 뒤 옅은 그림은 카드 밖으로 잘려도 됨
            var r = el.TransformToAncestor(root).TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            if (r.Left < -1 || r.Top < -1 || r.Right > root.ActualWidth + 1 || r.Bottom > root.ActualHeight + 1)
                Issue($"outside window: {el.GetType().Name} {el.Name} {r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");
        }
    }

    private static IEnumerable<FrameworkElement> Descendants(DependencyObject parent)
    {
        int n = VisualTreeHelper.GetChildrenCount(parent);
        for (int i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement fe)
            {
                if (fe.Visibility != Visibility.Visible) continue;
                yield return fe;
            }
            foreach (var d in Descendants(child)) yield return d;
        }
    }

    private static double TextWidth(TextBlock tb)
    {
        double dip = VisualTreeHelper.GetDpi(tb).PixelsPerDip;
        double Measure(string text, double size, FontWeight weight, FontFamily family, FontStyle style)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, tb.FlowDirection,
                new Typeface(family, style, weight, tb.FontStretch), size, Brushes.Black, null,
                TextOptions.GetTextFormattingMode(tb), dip);
            return ft.WidthIncludingTrailingWhitespace;
        }
        if (tb.Inlines.Count > 0 && tb.Inlines.All(i => i is Run))
            return tb.Inlines.Cast<Run>().Sum(r => Measure(r.Text, r.FontSize, r.FontWeight, r.FontFamily, r.FontStyle));
        return Measure(tb.Text, tb.FontSize, tb.FontWeight, tb.FontFamily, tb.FontStyle);
    }

    private static string Short(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length > 30 ? text[..30] + "…" : text;
    }

    private static void SaveElement(FrameworkElement w, string dir, string name)
    {
        double width = w.ActualWidth, height = w.ActualHeight;
        int pw = (int)Math.Ceiling(width * 2), ph = (int)Math.Ceiling(height * 2);
        var shot = new RenderTargetBitmap(pw, ph, 192, 192, PixelFormats.Pbgra32);
        shot.Render(w);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var fs = File.Create(Path.Combine(dir, name));
        encoder.Save(fs);
    }
}
