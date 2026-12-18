using Avalonia;
using Avalonia.Headless;
using Avalonia.Threading;
using KSHNote.Services;
using StickyTodo.Services;

namespace KSHNote;

internal static class Program
{
    // 실행 인자
    //  --snapshot <폴더>  점검 모드 (예시 데이터, 화면 없이 그려서 PNG + ok.txt / error.txt). CI 용
    //  --mac              점검 모드에서 Mac 화면으로 그림 (⌘ 단축키 글자, 최소화 버튼 없음). Linux 에서 Mac 모양 미리 보기용
    //  --settings         설정부터 열기
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains("--mac")) Platform.IsMac = true;

        int i = Array.IndexOf(args, "--snapshot");
        if (i >= 0 && i + 1 < args.Length)
        {
            App.SnapshotDir = Path.GetFullPath(args[i + 1]);
            Directory.CreateDirectory(App.SnapshotDir);
            // 임시 폴더에 예시 데이터. KSH Client 테마 편지함·새 버전 기록도 임시 폴더 (실제 것을 건드리지 않게)
            TodoStore.FolderPath = Path.Combine(Path.GetTempPath(), "KSHNoteSnapshot_" + Guid.NewGuid().ToString("N"));
            ThemeRequest.Folder = Path.Combine(TodoStore.FolderPath, "theme-requests");
            KshUpdate.CachePath = Path.Combine(TodoStore.FolderPath, "update-check.json");
            Snapshot.SeedData();
            return BuildHeadless().StartWithClassicDesktopLifetime(args);
        }

        // 한 번에 하나만 (나중에 켠 게 이김). --settings 로 켰는데 떠 있는 앱이 있으면 그 앱이 설정을 열고 이건 바로 끝
        App.OpenSettingsOnStart = args.Contains("--settings");
        if (App.OpenSettingsOnStart && SingleInstance.SignalSettings()) return 0;
        using var instance = new SingleInstance();
        instance.TakeOver(
            onQuit: () => Dispatcher.UIThread.Post(App.Quit),
            onSettings: () => Dispatcher.UIThread.Post(() => App.Window?.ShowSettings()));

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // 실제 실행
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace();

    // 점검 모드: 화면 없이 Skia 로 그림 (Linux·Mac CI 러너에서도 같은 그림)
    private static AppBuilder BuildHeadless()
        => AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .LogToTrace();
}
