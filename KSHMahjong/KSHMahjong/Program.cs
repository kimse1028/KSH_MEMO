using Avalonia;
using Avalonia.Threading;
using KshMahjong.Services;

namespace KshMahjong;

internal static class Program
{
    // 하나만 실행: 이미 떠 있으면 그 창을 앞으로 부르고 끝.
    // KSH Client 가 업데이트·제거 전에 "quit" 을 보냄 (KSHClient 의 Products.cs / MacApps.cs 에 적힌 이름과 같아야 함)
    public const string PipeName = "KSHMahjong.Instance";

    // 실행 인자
    //  --snapshot <폴더>  점검 모드 (화면 없이 그려서 PNG + ok.txt / error.txt). CI 용
    //  --mac              점검 모드에서 Mac 화면으로 그림
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--mac")) Platform.IsMac = true;

        int i = Array.IndexOf(args, "--snapshot");
        if (i >= 0 && i + 1 < args.Length)
        {
            App.SnapshotDir = SnapshotKit.Dir = Path.GetFullPath(args[i + 1]);
            Directory.CreateDirectory(App.SnapshotDir);
            var temp = Path.Combine(Path.GetTempPath(), "KSHMahjongSnapshot_" + Guid.NewGuid().ToString("N")[..8]);
            Settings.FolderPath = temp;
            ThemeRequest.Folder = Path.Combine(temp, "theme-requests");
            KshUpdate.CachePath = Path.Combine(temp, "update-check.json");
            return SnapshotKit.Headless<App>().StartWithClassicDesktopLifetime(args);
        }

        if (AppPipe.Send(PipeName, "show")) return 0;
        using var pipe = AppPipe.Listen(PipeName, message => Dispatcher.UIThread.Post(() =>
        {
            if (message == "show") App.Window?.BringForward();
            else if (message == "quit") App.Window?.Close();
        }));
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace();
}
