using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace KshClient.Services;

// Mac 에서 앱 하나 (WPF 판 Product 에 없는 Mac 쪽 값)
//  - Bundle: 응용 프로그램 폴더에 들어가는 이름 ("KSH Note.app"). tools/ci/package-mac.sh 가 dmg 에 넣는 이름과 같아야 함
//  - Pipe: 앱이 듣고 있는 신호 이름 (Shared/Avalonia/AppPipe). 업데이트·제거 전에 "quit" 을 보내 저장하고 꺼지게 함
//    KSHNote/Services/SingleInstance.cs, KSHSource/Program.cs, KSHUsage.Avalonia/Program.cs 의 이름과 같아야 함
//  - Options: 설치 시트에서 고르는 것 (Windows 의 바탕화면 바로가기·탐색기 우클릭 메뉴는 Mac 에 없음)
public sealed record MacApp(string Bundle, string Pipe, IReadOnlyList<InstallOption> Options);

// Mac 판 KSH Client 가 앱을 까는 방법 (WPF 판 Installer.cs + InstallRegistry.cs 자리)
//  설치·업데이트: 릴리스의 dmg 받기(sha256 확인) -> 열기(hdiutil attach, Finder 에 안 띄움) -> .app 을 응용 프로그램 폴더로 복사(ditto)
//                 -> dmg 닫기. 받은 파일에 "인터넷에서 받음" 표시(격리 속성)가 안 붙어서 처음 열 때 "그래도 열기"가 필요 없음
//  설치 확인:     /Applications 또는 ~/Applications 의 .app 안 Info.plist 버전 (CFBundleShortVersionString)
//  제거:          Finder 로 휴지통에 옮김 (되돌려 놓기 됨). 데이터(~/Library/Application Support/...)는 그대로
//  로그인할 때 실행: ~/Library/LaunchAgents/io.github.kimse1028.ksh.<앱>.plist (open -a 로 켬)
public static class MacApps
{
    public const string ClientBundle = "KSH Client.app";
    public const string ClientPipe = "KSHClient.Instance";

    private static readonly InstallOption Startup = new("startup", "로그인할 때 실행", "Mac 에 로그인하면 바로 켜짐", true);

    // v3.6: KSH Mahjong 은 Windows 전용 (사용자 "맥은 안해도 될듯"). 카드는 보여 주고 "Windows 에서만 지원" 이라고 적음
    public static bool WindowsOnly(Product p) => p.Key == "mahjong";
    public static IReadOnlyList<Product> Supported { get; } = Products.All.Where(p => !WindowsOnly(p)).ToList();

    public static MacApp Of(Product p) => p.Key switch
    {
        "note" => new MacApp("KSH Note.app", "KSHNote.Instance", new[] { Startup }),
        "source" => new MacApp("KSH Source.app", "KSHSource.Instance", Array.Empty<InstallOption>()),
        "usage" => new MacApp("KSH Usage.app", "KSHUsage.Instance", new[] { Startup }),
        _ => throw new ArgumentException("모르는 앱: " + p.Key),
    };

    // 이 Mac 의 칩 (릴리스 파일 이름 끝): Apple 칩 arm64, Intel x64
    public static string Arch { get; set; } = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    // 앱을 넣는 곳. 관리자 계정이면 /Applications, 아니면(못 쓰면) 내 홈의 ~/Applications. 점검 모드는 임시 폴더로 바꿈
    public static string SystemApps { get; set; } = "/Applications";
    public static string UserApps { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Applications");
    public static string LaunchAgents { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents");

    // ---------- 설치 확인 ----------

    public static Installed? Find(Product p) => FindBundle(Of(p).Bundle);

    public static Installed? FindBundle(string bundle)
    {
        foreach (var folder in new[] { SystemApps, UserApps })
        {
            var path = Path.Combine(folder, bundle);
            if (!Directory.Exists(path)) continue;
            var version = BundleVersion(path);
            if (version == null) continue;   // 껍데기만 남은 것 = 안 깔린 것으로 봄
            return new Installed(version, path, path, null);
        }
        return null;
    }

    // .app/Contents/Info.plist 의 CFBundleShortVersionString (우리 dmg 는 글자 plist. 혹시 이진 plist 면 plutil 로)
    public static string? BundleVersion(string bundle)
    {
        var plist = Path.Combine(bundle, "Contents", "Info.plist");
        if (!File.Exists(plist)) return null;
        try
        {
            return PlistString(XDocument.Load(plist), "CFBundleShortVersionString");
        }
        catch
        {
            var output = Run("/usr/bin/plutil", 5000, "-extract", "CFBundleShortVersionString", "raw", "-o", "-", plist);
            return output.Code == 0 && output.Out.Trim().Length > 0 ? output.Out.Trim() : null;
        }
    }

    // <key>이름</key><string>값</string> 에서 값
    public static string? PlistString(XDocument doc, string key)
    {
        var dict = doc.Root?.Element("dict");
        if (dict == null) return null;
        foreach (var k in dict.Elements("key"))
            if (k.Value == key && k.ElementsAfterSelf().FirstOrDefault() is { Name.LocalName: "string" } value)
                return value.Value.Trim();
        return null;
    }

    // 실행 중인지: 실행 파일 이름(StickyTodo, HinamizawaGit, KSHUsage)으로
    public static bool IsRunning(Product p)
    {
        try
        {
            var processes = Process.GetProcessesByName(p.ProcessName);
            foreach (var x in processes) x.Dispose();
            return processes.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    // ---------- 켜기 · 끄기 ----------

    public static void Launch(string bundle) => Start("/usr/bin/open", bundle);

    public static void Reveal(string bundle) => Start("/usr/bin/open", "-R", bundle);

    // 저장하고 꺼지게 "quit" 신호 -> 안 꺼지면 운영체제에 끄라고 함 -> 그래도 남으면 강제로
    public static async Task CloseAsync(Product p, int timeoutMs = 8000)
    {
        var pipe = Of(p).Pipe;
        await Task.Run(() => AppPipe.Quit(pipe, timeoutMs));
        var until = Environment.TickCount64 + 3000;
        while (IsRunning(p) && Environment.TickCount64 < until) await Task.Delay(150);
        if (!IsRunning(p)) return;
        try
        {
            foreach (var x in Process.GetProcessesByName(p.ProcessName))
                using (x)
                {
                    try { x.Kill(); } catch { }
                }
        }
        catch { }
    }

    // ---------- 설치 · 업데이트 ----------

    // dmg 안의 bundle 을 응용 프로그램 폴더에 넣음. 이미 깔려 있으면 그 자리에서 바꿈. 반환 = 넣은 경로
    public static async Task<string> InstallBundleAsync(string dmg, string bundle, string? target = null, CancellationToken ct = default)
    {
        target ??= FindBundle(bundle)?.Folder ?? Path.Combine(WritableApps(), bundle);
        var mount = Path.Combine(Path.GetTempPath(), "KSH-mount-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(mount);
        try
        {
            // -nobrowse: Finder 바탕화면에 디스크가 안 뜸, -noverify: 받을 때 sha256 으로 이미 확인함
            var attach = await RunAsync("/usr/bin/hdiutil", 120_000, ct, "attach", "-nobrowse", "-noautoopen", "-readonly", "-noverify", "-mountpoint", mount, dmg);
            if (attach.Code != 0) throw new InvalidOperationException("dmg 를 열지 못함 (" + FirstLine(attach.Err, attach.Code) + ")");
            try
            {
                var source = Path.Combine(mount, bundle);
                if (!Directory.Exists(source))
                    source = Directory.GetDirectories(mount, "*.app").FirstOrDefault()
                             ?? throw new InvalidOperationException("dmg 안에 " + bundle + " 이 없음");
                await ReplaceAsync(source, target, ct);
            }
            finally
            {
                var detach = await RunAsync("/usr/bin/hdiutil", 60_000, default, "detach", mount, "-quiet");
                if (detach.Code != 0) await RunAsync("/usr/bin/hdiutil", 60_000, default, "detach", mount, "-force", "-quiet");
            }
        }
        finally
        {
            try { Directory.Delete(mount); } catch { }
        }
        return target;
    }

    // 새 .app 을 옆에 다 복사한 뒤 이름만 바꿔 끼움 (복사 중에 끊겨도 원래 앱은 그대로)
    private static async Task ReplaceAsync(string source, string target, CancellationToken ct)
    {
        var folder = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(folder);
        var name = Path.GetFileName(target);
        var incoming = Path.Combine(folder, "." + name + ".installing");
        var old = Path.Combine(folder, "." + name + ".old-" + Guid.NewGuid().ToString("N")[..6]);
        DeleteTree(incoming);
        // ditto: 서명·심볼릭 링크·확장 속성까지 그대로 복사하는 Mac 도구
        var copy = await RunAsync("/usr/bin/ditto", 300_000, ct, source, incoming);
        if (copy.Code != 0)
        {
            DeleteTree(incoming);
            throw new InvalidOperationException("응용 프로그램 폴더에 복사하지 못함 (" + FirstLine(copy.Err, copy.Code) + ")");
        }
        // 혹시 붙어 있을 "인터넷에서 받음" 표시를 뗌 (없으면 아무 일 없음)
        await RunAsync("/usr/bin/xattr", 30_000, default, "-dr", "com.apple.quarantine", incoming);
        if (Directory.Exists(target)) Directory.Move(target, old);
        try
        {
            Directory.Move(incoming, target);
        }
        catch
        {
            if (Directory.Exists(old) && !Directory.Exists(target)) Directory.Move(old, target);   // 되돌림
            throw;
        }
        DeleteTree(old);   // 켜져 있던 옛 앱이 아직 파일을 쥐고 있어도 지워짐 (Mac 은 쓰는 중인 파일도 지울 수 있음)
    }

    // /Applications 에 쓸 수 있나 (관리자 계정이면 됨). 안 되면 ~/Applications
    public static string WritableApps()
    {
        try
        {
            var probe = Path.Combine(SystemApps, ".ksh-write-test-" + Guid.NewGuid().ToString("N")[..6]);
            Directory.CreateDirectory(probe);
            Directory.Delete(probe);
            return SystemApps;
        }
        catch
        {
            Directory.CreateDirectory(UserApps);
            return UserApps;
        }
    }

    // ---------- 로그인할 때 실행 ----------

    public static string LoginItemPath(Product p) => Path.Combine(LaunchAgents, $"io.github.kimse1028.ksh.{p.Key}.plist");

    public static bool HasLoginItem(Product p) => File.Exists(LoginItemPath(p));

    // on = null: 고른 적 없음 (업데이트) -> 이미 있으면 새 경로로 고쳐 씀, 없으면 그대로
    public static void SetLoginItem(Product p, string bundlePath, bool? on)
    {
        var path = LoginItemPath(p);
        if (on == false || (on == null && !File.Exists(path)))
        {
            if (on == false) try { File.Delete(path); } catch { }
            return;
        }
        Directory.CreateDirectory(LaunchAgents);
        var label = Path.GetFileNameWithoutExtension(path);
        var doc = new XDocument(
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"),
                new XElement("dict",
                    new XElement("key", "Label"), new XElement("string", label),
                    new XElement("key", "ProgramArguments"),
                    new XElement("array", new XElement("string", "/usr/bin/open"), new XElement("string", bundlePath)),
                    new XElement("key", "RunAtLoad"), new XElement("true"),
                    new XElement("key", "LimitLoadToSessionType"), new XElement("string", "Aqua"))));
        var tmp = path + ".tmp";
        doc.Save(tmp);
        File.Move(tmp, path, overwrite: true);
    }

    // ---------- 제거 ----------

    // Finder 로 휴지통에 (되돌려 놓기 됨. 처음 한 번 "Finder 를 제어하려고 함" 허락 창). 안 되면 그냥 지움
    // UseTrash = false: 바로 지움 (CI 자체 점검. 러너에선 Finder 허락 창에 막혀 기다리기만 함)
    public static bool UseTrash { get; set; } = true;

    public static async Task<int> TrashAsync(string bundle)
    {
        if (!Directory.Exists(bundle)) return 0;
        if (!UseTrash)
        {
            DeleteTree(bundle);
            return Directory.Exists(bundle) ? 1 : 0;
        }
        var full = Path.GetFullPath(bundle).Replace("\\", "\\\\").Replace("\"", "\\\"");
        var r = await RunAsync("/usr/bin/osascript", 30_000, default, "-e", $"tell application \"Finder\" to delete POSIX file \"{full}\"");
        if (!Directory.Exists(bundle)) return 0;
        DeleteTree(bundle);
        return Directory.Exists(bundle) ? (r.Code != 0 ? r.Code : 1) : 0;
    }

    public static async Task<int> UninstallAsync(Product p, Installed installed)
    {
        int code = await TrashAsync(installed.Folder);
        SetLoginItem(p, installed.Folder, false);
        return code;
    }

    // ---------- Client 자기 업데이트 ----------

    // 지금 켜진 KSH Client.app (dmg 에서 바로 켰으면 null -> 응용 프로그램 폴더에 새로 넣음)
    public static string? CurrentBundle()
    {
        var exe = Environment.ProcessPath ?? "";
        var marker = ".app/Contents/MacOS/";
        int i = exe.IndexOf(marker, StringComparison.Ordinal);
        if (i < 0) return null;
        var bundle = exe[..(i + 4)];
        return bundle.StartsWith("/Volumes/", StringComparison.Ordinal) ? null : bundle;
    }

    // 새 Client 를 넣고, 이 Client 가 꺼진 뒤 새로 켬 (2초 뒤. 그 사이 이 앱이 신호를 놓아서 새 앱이 첫 실행이 됨)
    public static async Task UpdateSelfAsync(string dmg, CancellationToken ct)
    {
        var target = CurrentBundle() ?? FindBundle(ClientBundle)?.Folder;
        var placed = await InstallBundleAsync(dmg, ClientBundle, target, ct);
        var quoted = "'" + placed.Replace("'", "'\\''") + "'";
        var psi = new ProcessStartInfo("/bin/sh") { UseShellExecute = false };
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add($"sleep 2; /usr/bin/open -n {quoted}");
        Process.Start(psi)?.Dispose();
    }

    // ---------- 도우미 ----------

    private static void DeleteTree(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch
        {
            // 남아도 다음 설치 때 다시 지움
        }
    }

    private static void Start(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process.Start(psi)?.Dispose();
    }

    public sealed record Result(int Code, string Out, string Err);

    private static string FirstLine(string err, int code)
    {
        var line = err.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrEmpty(line) ? "코드 " + code : line.Length > 60 ? line[..60] + "…" : line;
    }

    public static Result Run(string file, int timeoutMs, params string[] args)
        => RunAsync(file, timeoutMs, default, args).GetAwaiter().GetResult();

    public static async Task<Result> RunAsync(string file, int timeoutMs, CancellationToken ct, params string[] args)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        try
        {
            using var process = Process.Start(psi) ?? throw new InvalidOperationException(file + " 을 실행하지 못함");
            var output = process.StandardOutput.ReadToEndAsync(ct);
            var error = process.StandardError.ReadToEndAsync(ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(timeoutMs);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                ct.ThrowIfCancellationRequested();
                return new Result(-1, "", "시간 초과");
            }
            return new Result(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new Result(-1, "", ex.Message);
        }
    }
}
