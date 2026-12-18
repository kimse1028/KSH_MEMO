using System.IO;
using HinamizawaGit.Services;

namespace HinamizawaGit;

internal static class Program
{
    // 하나만 실행: 이미 떠 있으면 그쪽에 폴더를 넘기고 끝 (Finder "다음으로 열기"를 여러 번 해도 창 하나).
    // WPF 판은 Mutex "HinamizawaGit.Instance" + 파이프 "HinamizawaGit.Open". Mac 판은 공용 AppPipe 하나로
    // "open <폴더>" / "show" / "quit"(KSH Client 가 업데이트·제거 전에 보냄. KSHClient Avalonia 판 Products 의 Pipe 와 같아야 함)
    public const string PipeName = "KSHSource.Instance";

    // 실행 인자
    //  <폴더>             그 저장소 열기
    //  --snapshot <폴더>  점검 모드 (임시 저장소, 화면 없이 그려서 PNG + ok.txt / error.txt). CI 용
    //  --mac              점검 모드에서 Mac 화면으로 그림 (⌘ 단축키 글자, 신호등 자리)
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--mac")) Platform.IsMac = true;

        int i = Array.IndexOf(args, "--snapshot");
        if (i >= 0 && i + 1 < args.Length)
        {
            App.SnapshotDir = SnapshotKit.Dir = Path.GetFullPath(args[i + 1]);
            Directory.CreateDirectory(App.SnapshotDir);
            AppSettings.FolderPath = Path.Combine(Path.GetTempPath(), "HinamizawaGitSnapshot_" + Guid.NewGuid().ToString("N"));
            // v3.0: KSH Client 테마 편지함도 임시 폴더 (실제 편지를 점검 모드가 가져가 버리지 않게)
            ThemeRequest.Folder = Path.Combine(AppSettings.FolderPath, "theme-requests");
            KshUpdate.CachePath = Path.Combine(AppSettings.FolderPath, "update-check.json");
            SecretStore.FileFolder = Path.Combine(AppSettings.FolderPath, "secrets");
            return SnapshotKit.Headless<App>().StartWithClassicDesktopLifetime(args);
        }

        App.StartPath = args.FirstOrDefault(a => !a.StartsWith("-") && Directory.Exists(a));
        if (AppPipe.Send(PipeName, App.StartPath != null ? "open " + App.StartPath : "show", 1500)) return 0;
        using var pipe = AppPipe.Listen(PipeName, message => Dispatcher.UIThread.Post(() =>
        {
            if (message == "quit") App.Main?.Close();
            else if (message.StartsWith("open ")) App.Main?.BringForward(message[5..]);
            else App.Main?.BringForward(null);
        }));

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace();
}
