using System.Diagnostics;
using System.IO;
using System.Text;
using KshClient.Services;
using Microsoft.Win32;

namespace KshClient;

// --selftest <설치 파일 폴더> <결과 폴더>: 진짜 설치 파일로 Client 가 하는 일을 그대로 해 봄 (CI Windows 러너, 창 없음)
//  1) 예전 이름(Hinamizawa Note / Hinamizawa Git)으로 깔린 PC 를 만들고 (폴더 old\ 에 옛 설치 파일이 있으면)
//     -> Client 가 "설치됨"으로 찾는지, 새 설치 파일로 업데이트하면 바로가기·우클릭 메뉴·아이콘 이름이 KSH 로 바뀌고 옛것은 지워지는지
//  2) 지우고 옵션 끄고 새로 설치 -> 바로가기 안 생기는지, 업데이트해도 끈 옵션이 그대로인지, 새 폴더(Programs\KSH\...)인지
//  3) 테마 편지: 꺼진 앱에 보내고 켜면 적용되는지, 켜진 앱에 보내면 바로 적용되는지
//  4) 켜진 앱을 정상 종료(Installer.CloseAsync)하고 업데이트, 제거 -> 설치 목록·바로가기는 없어지고 데이터는 남는지
//  5) Client 설치 파일도 설치·제거
// 결과: <결과 폴더>\selftest.txt (단계마다 한 줄, 실패면 FAIL 줄). 반환 0 = 통과
public static class SelfTest
{
    private static readonly StringBuilder Report = new();
    private static string _out = "";

    private sealed record Legacy(string SetupPrefix, string Name, string Icon);

    // 예전 이름 (v2.10.1 노트, v0.7 Git). KSH Usage(v3.1)·KSH Mahjong(v3.6)은 처음부터 KSH 이름이라 없음
    private static Legacy? OldOf(Product p) => p.Key switch
    {
        "note" => new Legacy("HinamizawaNote", "Hinamizawa Note", "hinamizawa-note.ico"),
        "source" => new Legacy("HinamizawaGit", "Hinamizawa Git", "hinamizawa-git-hanyu.ico"),
        _ => null,
    };

    // 원래: p.Key == "note" ? "ksh-note.ico" : "ksh-source.ico" / "Note" : "Source"
    private static string IconOf(Product p) => $"ksh-{p.Key}.ico";
    private static string FolderOf(Product p) => Products.FolderName(p);
    private static bool HasStartup(Product p) => Products.HasTask(p, "startup");
    private static bool HasExplorer(Product p) => Products.HasTask(p, "explorer");

    private static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    private static string StartMenu => Environment.GetFolderPath(Environment.SpecialFolder.Programs);
    private static string StartupFolder => Environment.GetFolderPath(Environment.SpecialFolder.Startup);
    private const string ShellKey = @"Software\Classes\Directory\shell\";
    private const string BackgroundKey = @"Software\Classes\Directory\Background\shell\";

    public static async Task<int> RunAsync(string setupDir, string outDir)
    {
        _out = outDir;
        Directory.CreateDirectory(outDir);
        Installer.TempFolder = Path.Combine(outDir, "logs");
        Directory.CreateDirectory(Installer.TempFolder);
        Line($"KSH Client {AppInfo.Version} selftest · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line($"설치 파일 폴더 {setupDir}");
        try
        {
            foreach (var product in Products.All) await TestProductAsync(product, setupDir);
            await TestClientSetupAsync(setupDir);
            Line("OK 전부 통과");
            File.WriteAllText(Path.Combine(outDir, "selftest-ok.txt"), "ok");
            return 0;
        }
        catch (Exception ex)
        {
            Line("FAIL " + ex.Message);
            Line(ex.ToString());
            return 1;
        }
        finally
        {
            foreach (var product in Products.All) Kill(product);
        }
    }

    // ===================== Note / Source / Usage / Mahjong =====================

    private static async Task TestProductAsync(Product product, string setupDir)
    {
        Line("");
        Line($"===== {product.Name} =====");
        var setup = Directory.GetFiles(setupDir, $"{product.AssetPrefix}-Setup-*.exe").SingleOrDefault()
                    ?? throw new FileNotFoundException($"{product.AssetPrefix}-Setup-*.exe 없음");
        var version = VersionOf(setup, product.AssetPrefix);
        Line($"설치 파일 {Path.GetFileName(setup)}");

        // 러너에 남은 게 있으면 지우고 시작
        if (Find(product) is { } leftover)
        {
            Line($"먼저 깔려 있던 {leftover.Version} 지움");
            await Limited($"먼저 깔려 있던 {product.Name} 제거", ct => Installer.UninstallAsync(product, leftover, ct));
        }

        // ---------- 1) 옛 이름으로 깔린 PC -> 업데이트 ----------
        var old = OldOf(product);
        var oldSetup = old != null && Directory.Exists(Path.Combine(setupDir, "old"))
            ? Directory.GetFiles(Path.Combine(setupDir, "old"), $"{old.SetupPrefix}-Setup-*.exe").OrderBy(f => f).LastOrDefault()
            : null;
        if (old != null && oldSetup != null)
        {
            var oldVersion = VersionOf(oldSetup, old.SetupPrefix);
            await RunSetupAsync(oldSetup, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG=\"{Installer.LogPath(old.SetupPrefix)}\"", $"옛 {old.Name} {oldVersion} 설치");
            var installedOld = Find(product) ?? throw new InvalidOperationException($"옛 {old.Name} 를 Client 가 못 찾음 (AppId 가 다름?)");
            Check(installedOld.Version == oldVersion, $"옛 버전을 {installedOld.Version} 로 읽음 (기대 {oldVersion})");
            Check(File.Exists(Path.Combine(Desktop, old.Name + ".lnk")), $"옛 설치가 바탕화면 바로가기를 안 만듦 (점검 준비 실패)");
            Line($"ok 옛 {old.Name} {oldVersion} 를 설치됨으로 찾음 ({installedOld.Folder})");

            // Client 의 업데이트와 같은 인수 (옵션 안 넘김 = 지난번에 고른 것 그대로)
            await RunSetupAsync(setup, Installer.SetupArgs(null, Installer.LogPath(product.AssetPrefix)), $"{version} 로 업데이트");
            var updated = Find(product) ?? throw new InvalidOperationException("업데이트 뒤 설치 목록에 없음");
            Check(updated.Version == version, $"업데이트 뒤 버전 {updated.Version} (기대 {version})");
            Check(SamePath(updated.Folder, installedOld.Folder), $"업데이트가 폴더를 옮김 ({installedOld.Folder} -> {updated.Folder})");
            Check(DisplayName(product) == product.Name, $"설치 목록 이름이 '{DisplayName(product)}' (기대 '{product.Name}')");
            CheckGone(Path.Combine(Desktop, old.Name + ".lnk"), "옛 바탕화면 바로가기");
            CheckGone(Path.Combine(StartMenu, old.Name), "옛 시작 메뉴 폴더");
            CheckExists(Path.Combine(Desktop, product.Name + ".lnk"), "새 바탕화면 바로가기 (옛 설치에서 켠 옵션이 이어져야 함)");
            CheckExists(Path.Combine(StartMenu, product.Name + ".lnk"), "새 시작 메뉴 바로가기");
            CheckExists(Path.Combine(updated.Folder, IconOf(product)), "새 아이콘 파일");
            CheckGone(Path.Combine(updated.Folder, old.Icon), "옛 아이콘 파일");
            if (HasStartup(product))
            {
                CheckGone(Path.Combine(StartupFolder, old.Name + ".lnk"), "옛 자동 실행 바로가기");
                CheckExists(Path.Combine(StartupFolder, product.Name + ".lnk"), "새 자동 실행 바로가기");
            }
            else
            {
                Check(!KeyExists(ShellKey + "HinamizawaGit") && !KeyExists(BackgroundKey + "HinamizawaGit"), "옛 우클릭 메뉴(HinamizawaGit)가 남음");
                Check(KeyExists(ShellKey + "KSHSource") && KeyExists(BackgroundKey + "KSHSource"), "새 우클릭 메뉴(KSHSource)가 없음");
                Check(ShellText() == "KSH Source 로 열기", $"우클릭 메뉴 글자가 '{ShellText()}'");
            }
            Line($"ok 업데이트로 이름·바로가기·아이콘이 KSH 로 바뀌고 옛것은 지워짐");

            await UninstallAsync(product, "옛 이름에서 올린 것 제거");
        }
        else
        {
            Line(old == null ? "옛 이름 없음 (처음부터 KSH) -> 이름 바꾸기 점검은 건너뜀" : "옛 설치 파일 없음 -> 이름 바꾸기 점검은 건너뜀");
        }

        // ---------- 2) 옵션 끄고 새로 설치 -> 업데이트해도 끈 그대로 ----------
        var allOff = product.Options.ToDictionary(o => o.Task, _ => false);
        await RunSetupAsync(setup, Installer.SetupArgs(allOff, Installer.LogPath(product.AssetPrefix)), "옵션 다 끄고 새로 설치");
        var fresh = Find(product) ?? throw new InvalidOperationException("새로 설치했는데 설치 목록에 없음");
        Check(fresh.Version == version, $"새 설치 버전 {fresh.Version}");
        var expectedFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "KSH", FolderOf(product));
        Check(SamePath(fresh.Folder, expectedFolder), $"새 설치 폴더 {fresh.Folder} (기대 {expectedFolder})");
        CheckExists(Path.Combine(StartMenu, product.Name + ".lnk"), "시작 메뉴 바로가기");
        CheckOptionsOff(product, "새로 설치");
        Line($"ok 옵션을 끄면 바로가기·우클릭 메뉴가 안 생김 ({fresh.Folder})");

        await RunSetupAsync(setup, Installer.SetupArgs(null, Installer.LogPath(product.AssetPrefix)), "다시 설치(업데이트 인수)");
        CheckOptionsOff(product, "업데이트");
        Line("ok 업데이트해도 끈 옵션은 꺼진 그대로");

        // ---------- 3) 테마 편지 ----------
        await TestThemeLettersAsync(product, fresh);

        // ---------- 4) 켜진 앱 정상 종료 -> 업데이트 -> 제거 ----------
        Check(Installer.IsRunning(product), "편지 점검 뒤 앱이 켜져 있어야 함");
        var sw = Stopwatch.StartNew();
        await Installer.CloseAsync(product);
        Check(!Installer.IsRunning(product), "정상 종료 신호로 앱이 안 꺼짐");
        Line($"ok 켜진 앱을 정상 종료 ({sw.ElapsedMilliseconds} ms)");
        await RunSetupAsync(setup, Installer.SetupArgs(null, Installer.LogPath(product.AssetPrefix)), "종료 뒤 업데이트");
        Check(Find(product)?.Version == version, "종료 뒤 업데이트 실패");

        await UninstallAsync(product, "제거");
        Check(File.Exists(product.SettingsPath), $"제거했는데 데이터({product.SettingsPath})까지 지워짐");
        Line("ok 제거해도 데이터·설정 파일은 남음");
    }

    private static async Task TestThemeLettersAsync(Product product, Installed installed)
    {
        // 꺼진 앱에 편지 -> 켜면 가져가서 저장
        var first = product.Key switch { "note" => "rupa", "source" => "tomo", "mahjong" => "rena", _ => "satoko" };   // 기본 캐릭터와 다른 것으로 (Mahjong 기본 = 사토코)
        AppThemes.Write(product, first, false);
        var pending = AppThemes.ReadFromDisk(product);
        Check(pending.Pending && pending.Theme.Key == first, "꺼진 앱 테마가 '켜면 적용'으로 안 읽힘");
        Installer.Launch(installed.ExePath);
        await WaitAsync(() => ThemeRequest.Peek(product.ThemeApp) == null && AppThemes.ReadFromDisk(product) is { Pending: false } t && t.Theme.Key == first && !t.Dark,
            25000, $"켤 때 편지({first})를 가져가서 저장하지 않음 (지금 {Describe(product)})");
        Line($"ok 꺼진 앱에 보낸 테마({first})가 켤 때 적용·저장됨");

        // 켜진 앱에 편지 -> 바로
        await Task.Delay(1500);   // 감시 시작 여유
        var second = product.Key switch { "note" => "momoka", "source" => "subaru", _ => "nina" };
        AppThemes.Write(product, second, true);
        await WaitAsync(() => ThemeRequest.Peek(product.ThemeApp) == null && AppThemes.ReadFromDisk(product) is { Pending: false } t && t.Theme.Key == second && t.Dark,
            15000, $"켜진 앱이 편지({second} 다크)를 바로 적용하지 않음 (지금 {Describe(product)})");
        Line($"ok 켜진 앱에 보낸 테마({second} · 다크)가 바로 적용·저장됨");
    }

    private static void CheckOptionsOff(Product product, string when)
    {
        CheckGone(Path.Combine(Desktop, product.Name + ".lnk"), $"{when}: 끈 바탕화면 바로가기");
        if (HasStartup(product)) CheckGone(Path.Combine(StartupFolder, product.Name + ".lnk"), $"{when}: 끈 자동 실행");
        if (HasExplorer(product)) Check(!KeyExists(ShellKey + "KSHSource"), $"{when}: 끈 우클릭 메뉴가 생김");
    }

    private static async Task UninstallAsync(Product product, string what)
    {
        var installed = Find(product) ?? throw new InvalidOperationException($"{what}: 설치돼 있지 않음");
        if (Installer.IsRunning(product)) await Installer.CloseAsync(product);
        var sw = Stopwatch.StartNew();
        int code = await Limited(what, ct => Installer.UninstallAsync(product, installed, ct));
        Check(code == 0, $"{what}: 제거 프로그램 코드 {code}");
        Check(Find(product) == null, $"{what}: 제거했는데 설치 목록에 남음");
        await WaitAsync(() => !File.Exists(installed.ExePath), 10000, $"{what}: 실행 파일이 남음");
        CheckGone(Path.Combine(Desktop, product.Name + ".lnk"), $"{what}: 바탕화면 바로가기");
        CheckGone(Path.Combine(StartMenu, product.Name + ".lnk"), $"{what}: 시작 메뉴 바로가기");
        if (HasStartup(product)) CheckGone(Path.Combine(StartupFolder, product.Name + ".lnk"), $"{what}: 자동 실행");
        if (HasExplorer(product)) Check(!KeyExists(ShellKey + "KSHSource") && !KeyExists(BackgroundKey + "KSHSource"), $"{what}: 우클릭 메뉴가 남음");
        Line($"ok {what} ({sw.ElapsedMilliseconds} ms)");
    }

    // ===================== Client 설치 파일 =====================

    private static async Task TestClientSetupAsync(string setupDir)
    {
        Line("");
        Line("===== KSH Client 설치 파일 =====");
        var setup = Directory.GetFiles(setupDir, $"{Products.ClientAssetPrefix}-Setup-*.exe").SingleOrDefault();
        if (setup == null)
        {
            Line("KSHClient-Setup-*.exe 없음 -> 건너뜀");
            return;
        }
        var version = VersionOf(setup, Products.ClientAssetPrefix);
        // /NOLAUNCH: 끝나고 Client 를 켜지 않음 (평소엔 설치가 끝나면 바로 켜짐)
        await RunSetupAsync(setup, $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOLAUNCH /LOG=\"{Installer.LogPath("KSHClient")}\"", "Client 설치");
        var installed = InstallRegistry.Find(Products.ClientAppId, "KSHClient.exe") ?? throw new InvalidOperationException("Client 가 설치 목록에 없음");
        Check(installed.Version == version, $"Client 버전 {installed.Version} (기대 {version})");
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "KSH", "Client");
        Check(SamePath(installed.Folder, expected), $"Client 폴더 {installed.Folder} (기대 {expected})");
        CheckExists(Path.Combine(StartMenu, "KSH Client.lnk"), "Client 시작 메뉴 바로가기");
        Check(Process.GetProcessesByName("KSHClient").Length <= 1, "/NOLAUNCH 인데 Client 가 켜짐");
        Line($"ok Client {version} 설치 ({installed.Folder})");

        var uninstaller = installed.Uninstaller ?? Path.Combine(installed.Folder, "unins000.exe");
        int code = await Limited("Client 제거", ct => Installer.RunAsync(uninstaller, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART", ct));
        Check(code == 0, $"Client 제거 코드 {code}");
        await WaitAsync(() => InstallRegistry.Find(Products.ClientAppId, "KSHClient.exe") == null, 20000, "Client 가 설치 목록에 남음");
        CheckGone(Path.Combine(StartMenu, "KSH Client.lnk"), "Client 시작 메뉴 바로가기");
        Line("ok Client 제거");
    }

    // ===================== 도움 =====================

    private static Installed? Find(Product p) => InstallRegistry.Find(p.AppId, p.ExeName);

    private static async Task RunSetupAsync(string exe, string args, string what)
    {
        var sw = Stopwatch.StartNew();
        int code = await Limited(what, ct => Installer.RunAsync(exe, args, ct));
        Check(code == 0, $"{what}: 설치 프로그램 코드 {code} (로그 {Installer.TempFolder})");
        Line($"   {what} ({sw.ElapsedMilliseconds} ms)");
    }

    // 설치·제거 프로그램 하나에 3분까지. 넘으면 멈춘 걸로 보고 그 프로그램을 끝낸 뒤 어느 단계인지 FAIL 로 남김
    // (전에는 제한이 없어서 멈추면 CI integration 이 30~45분 돌다 취소됐고 로그도 안 남았음)
    private static readonly TimeSpan StepLimit = TimeSpan.FromMinutes(3);

    private static async Task<int> Limited(string what, Func<CancellationToken, Task<int>> run)
    {
        Now(what);
        using var cts = new CancellationTokenSource(StepLimit);
        try
        {
            return await run(cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new InvalidOperationException($"{what}: 설치/제거 프로그램이 {StepLimit.TotalMinutes:0}분 넘게 안 끝남 (멈춤, 로그 {Installer.TempFolder})");
        }
    }

    // 지금 하는 단계 (CI 가 시간 초과로 끊을 때 어디서 멈췄는지 보여 줌)
    private static void Now(string what)
    {
        try { File.WriteAllText(Path.Combine(_out, "selftest-now.txt"), $"{DateTime.Now:HH:mm:ss} {what}"); } catch { }
    }

    private static string VersionOf(string setup, string prefix) => Path.GetFileNameWithoutExtension(setup)[(prefix.Length + "-Setup-".Length)..];

    private static string? DisplayName(Product p)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + InstallRegistry.KeyName(p.AppId));
        return key?.GetValue("DisplayName") as string;
    }

    private static string? ShellText()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ShellKey + "KSHSource");
        return key?.GetValue("") as string;
    }

    private static bool KeyExists(string subKey) => InstallRegistry.KeyExists(RegistryHive.CurrentUser, subKey);

    private static bool SamePath(string a, string b)
        => string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    private static string Describe(Product p)
    {
        var t = AppThemes.ReadFromDisk(p);
        return $"{t.Theme.Key}{(t.Dark ? " 다크" : "")}{(t.Pending ? " 편지 남음" : "")}, 실행 {(Installer.IsRunning(p) ? "중" : "안 함")}{Responding(p)}";
    }

    // 켜져 있는데 창이 응답 없음이면 그것도 적음 (편지를 못 받은 게 감시 문제인지, 앱이 멈춘 건지 구분)
    private static string Responding(Product p)
    {
        try
        {
            var processes = Process.GetProcessesByName(p.ProcessName);
            try { return processes.Any(x => x.MainWindowHandle != IntPtr.Zero && !x.Responding) ? ", 창 응답 없음" : ""; }
            finally { foreach (var x in processes) x.Dispose(); }
        }
        catch { return ""; }
    }

    private static async Task WaitAsync(Func<bool> done, int timeoutMs, string failure)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            if (done()) return;
            await Task.Delay(250);
        }
        if (!done()) throw new InvalidOperationException(failure);
    }

    private static void Check(bool ok, string failure)
    {
        if (!ok) throw new InvalidOperationException(failure);
    }

    private static void CheckExists(string path, string what) => Check(File.Exists(path) || Directory.Exists(path), $"{what} 없음: {path}");

    private static void CheckGone(string path, string what) => Check(!File.Exists(path) && !Directory.Exists(path), $"{what} 이 남음: {path}");

    private static void Kill(Product product)
    {
        try
        {
            foreach (var p in Process.GetProcessesByName(product.ProcessName))
                using (p) { try { p.Kill(); } catch { } }
        }
        catch { }
    }

    private static void Line(string text)
    {
        Report.AppendLine(text);
        try { File.WriteAllText(Path.Combine(_out, "selftest.txt"), Report.ToString()); } catch { }
    }
}
