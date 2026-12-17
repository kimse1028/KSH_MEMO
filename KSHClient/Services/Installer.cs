using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;

namespace KshClient.Services;

// 설치 파일 받기 + 조용히 실행 + 제거.
// 앱별 설치 파일은 Inno Setup 이라 명령줄로 창 없이 돌릴 수 있음:
//   /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-   창·질문 없이
//   /CLOSEAPPLICATIONS                              켜져 있는 앱(알림 영역에 숨은 것 포함)을 닫고 바꿈
//   /MERGETASKS="desktopicon,!startup"              처음 설치 때 고른 것 (업데이트는 안 넘김 -> 지난번에 고른 그대로)
public static class Installer
{
    public static string TempFolder { get; set; } = Path.Combine(Path.GetTempPath(), "KSH");

    public static string SetupArgs(IReadOnlyDictionary<string, bool>? tasks, string logPath)
    {
        var args = $"/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /CLOSEAPPLICATIONS /LOG=\"{logPath}\"";
        if (tasks != null && tasks.Count > 0)
            args += " /MERGETASKS=\"" + string.Join(",", tasks.Select(t => (t.Value ? "" : "!") + t.Key)) + "\"";
        return args;
    }

    public static string LogPath(string name) => Path.Combine(TempFolder, $"{name}-{DateTime.Now:yyyyMMdd-HHmmss}.log");

    // 받기. progress = (받은 바이트, 전체 바이트). 크기와 sha256(있으면)이 다르면 지우고 예외
    public static async Task<string> DownloadAsync(ReleaseAsset asset, IProgress<(long Done, long Total)>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(TempFolder);
        var path = Path.Combine(TempFolder, asset.Name);
        var part = path + ".part";
        using (var response = await ReleaseFeed.Client.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            long total = response.Content.Headers.ContentLength ?? asset.Size;
            await using var input = await response.Content.ReadAsStreamAsync(ct);
            await using var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            var buffer = new byte[81920];
            long done = 0;
            var lastReport = Stopwatch.StartNew();
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (lastReport.ElapsedMilliseconds > 60 || done == total)
                {
                    progress?.Report((done, total));
                    lastReport.Restart();
                }
            }
        }
        var info = new FileInfo(part);
        if (asset.Size > 0 && info.Length != asset.Size)
        {
            File.Delete(part);
            throw new IOException($"받은 크기가 다름 ({info.Length:N0} / {asset.Size:N0})");
        }
        if (asset.Sha256 != null)
        {
            await using var check = File.OpenRead(part);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(check, ct));
            if (!hash.Equals(asset.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                check.Close();
                File.Delete(part);
                throw new IOException("받은 파일이 릴리스와 다름 (sha256)");
            }
        }
        File.Move(part, path, overwrite: true);
        return path;
    }

    // 설치 파일 실행 후 끝날 때까지 기다림. 반환 = 종료 코드 (0 = 성공)
    public static async Task<int> RunAsync(string exe, string args, CancellationToken ct = default)
    {
        using var process = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true })
                            ?? throw new InvalidOperationException("설치 파일을 실행하지 못함");
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            // 그만 기다리면 멈춘 설치 파일(과 그 아래 Setup.tmp 등)도 끝냄. 남겨 두면 CI 단계가 몇십 분씩 안 끝났음
            try { process.Kill(entireProcessTree: true); } catch { }
            throw;
        }
        return process.ExitCode;
    }

    // 제거: 앱 폴더의 unins000.exe 를 조용히. 제거 프로그램은 임시 폴더로 자기를 복사해 이어서 돌기도 해서
    // 끝난 뒤 설치 목록에서 사라질 때까지 잠깐 더 기다림
    public static Task<int> UninstallAsync(Product product, Installed installed) => UninstallAsync(product, installed, default);

    public static async Task<int> UninstallAsync(Product product, Installed installed, CancellationToken ct)
    {
        var uninstaller = installed.Uninstaller ?? Path.Combine(installed.Folder, "unins000.exe");
        if (!File.Exists(uninstaller)) throw new FileNotFoundException("제거 프로그램이 없음", uninstaller);
        int code = await RunAsync(uninstaller, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART", ct);
        for (int i = 0; i < 100 && InstallRegistry.Find(product.AppId, product.ExeName) != null; i++)
            await Task.Delay(200);
        return code;
    }

    // 업데이트/제거 전에 켜져 있는 앱을 정상 종료 (저장하고 꺼지게). 못 끄면 설치 파일의 /CLOSEAPPLICATIONS 가 마저 닫음
    //  - Note: 닫기(X)가 알림 영역 숨기기라 종료 신호(StickyTodo.Quit)로
    //  - Source: 창 닫기 (탭·창 위치 저장하고 꺼짐)
    public static async Task CloseAsync(Product product, int timeoutMs = 8000)
    {
        Process[] processes;
        try { processes = Process.GetProcessesByName(product.ProcessName); }
        catch { return; }
        try
        {
            if (processes.Length == 0) return;
            bool signaled = false;
            if (product.QuitSignal != null)
            {
                try
                {
                    if (EventWaitHandle.TryOpenExisting(product.QuitSignal, out var quit))
                        using (quit) signaled = quit.Set();
                }
                catch { }
            }
            if (!signaled)
                foreach (var p in processes)
                {
                    try { p.CloseMainWindow(); } catch { }
                }
            var until = Environment.TickCount64 + timeoutMs;
            foreach (var p in processes)
            {
                var left = (int)Math.Max(0, until - Environment.TickCount64);
                try { await p.WaitForExitAsync(new CancellationTokenSource(left).Token); } catch { }
            }
        }
        finally
        {
            foreach (var p in processes) p.Dispose();
        }
    }

    public static bool IsRunning(Product product)
    {
        try
        {
            var processes = Process.GetProcessesByName(product.ProcessName);
            foreach (var p in processes) p.Dispose();
            return processes.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static void Launch(string exe, string? args = null)
    {
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Arguments = args ?? "", WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
    }

    public static string Size(long bytes) => bytes >= 1024 * 1024
        ? $"{bytes / 1024d / 1024d:0.0} MB"
        : $"{Math.Max(1, bytes / 1024):0} KB";
}
