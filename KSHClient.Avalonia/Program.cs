using Avalonia;
using Avalonia.Threading;
using KshClient.Services;

namespace KshClient;

internal static class Program
{
    // 실행 인자
    //  --update <note|source|usage|mahjong>  Note·Source·Usage·Mahjong 의 [업데이트] 알약이 켤 때 (Shared/KshUpdate.OpenUpdater: open -n -a "KSH Client.app" --args --update note)
    //                                이미 떠 있는 Client 가 있으면 그쪽에 넘기고 바로 끝남
    //  --snapshot <폴더>             점검 모드 (가짜 설치 상태, 화면 없이 그려서 PNG + ok.txt / error.txt). CI 용
    //  --mac                         점검 모드에서 Mac 화면으로 그림 (신호등 자리, ⌘ 단축키 글자, Finder)
    //  --selftest <dmg 폴더> <결과 폴더>  진짜 dmg 로 임시 응용 프로그램 폴더에 설치·버전 읽기·업데이트·제거까지 (macOS CI, 창 없음)
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--mac")) Platform.IsMac = true;

        int t = Array.IndexOf(args, "--selftest");
        if (t >= 0 && t + 2 < args.Length)
            return SelfTest.RunAsync(Path.GetFullPath(args[t + 1]), Path.GetFullPath(args[t + 2])).GetAwaiter().GetResult();

        int s = Array.IndexOf(args, "--snapshot");
        if (s >= 0 && s + 1 < args.Length)
        {
            App.SnapshotDir = SnapshotKit.Dir = Path.GetFullPath(args[s + 1]);
            Directory.CreateDirectory(App.SnapshotDir);
            var temp = Path.Combine(Path.GetTempPath(), "KSHClientSnapshot_" + Guid.NewGuid().ToString("N")[..8]);
            ClientSettings.FolderPath = temp;
            ThemeRequest.Folder = Path.Combine(temp, "theme-requests");
            Installer.TempFolder = Path.Combine(temp, "downloads");
            MacApps.SystemApps = Path.Combine(temp, "Applications");
            MacApps.UserApps = Path.Combine(temp, "UserApplications");
            MacApps.LaunchAgents = Path.Combine(temp, "LaunchAgents");
            Snapshot.UseFakes();
            return SnapshotKit.Headless<App>().StartWithClassicDesktopLifetime(args);
        }

        int u = Array.IndexOf(args, "--update");
        string? update = u >= 0 && u + 1 < args.Length && Products.All.Any(p => p.Key == args[u + 1]) ? args[u + 1] : null;
        // 하나만 실행: 이미 떠 있으면 그 창을 앞으로 부르고 ([업데이트] 요청이 있으면 같이 넘기고) 끝냄
        if (AppPipe.Send(MacApps.ClientPipe, update != null ? "update " + update : "show", 1500)) return 0;
        MainWindow.PendingUpdate = update;
        using var pipe = AppPipe.Listen(MacApps.ClientPipe, message => Dispatcher.UIThread.Post(() =>
        {
            var w = App.Window;
            if (w == null) return;
            w.BringForward();
            if (message.StartsWith("update ")) w.RequestUpdate(message[7..].Trim());
        }));

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace();
}
