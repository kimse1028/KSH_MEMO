using System.IO;
using System.Threading;
using System.Windows;
using KshClient.Services;

namespace KshClient;

public partial class App : Application
{
    // --snapshot <폴더>: 점검 모드. 가짜 설치 상태로 화면을 캡처하고 동작을 돌려본 뒤 끝냄 (CI)
    public static string? SnapshotDir { get; private set; }

    private const string InstanceName = "KSH.Client.Instance";
    private const string ShowName = "KSH.Client.Show";
    private Mutex? _instance;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var args = e.Args;

        // --selftest <설치 파일 폴더> <결과 폴더>: 진짜 설치 파일로 Note/Source/Usage/Mahjong 을 설치·테마 편지·업데이트·제거까지 해 봄 (CI, 창 없음)
        int t = Array.IndexOf(args, "--selftest");
        if (t >= 0 && t + 2 < args.Length)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            int code = await SelfTest.RunAsync(Path.GetFullPath(args[t + 1]), Path.GetFullPath(args[t + 2]));
            Shutdown(code);
            return;
        }

        int s = Array.IndexOf(args, "--snapshot");
        if (s >= 0 && s + 1 < args.Length)
        {
            SnapshotDir = Path.GetFullPath(args[s + 1]);
            Directory.CreateDirectory(SnapshotDir);
            var temp = Path.Combine(Path.GetTempPath(), "KSHClientSnapshot_" + Guid.NewGuid().ToString("N")[..8]);
            ClientSettings.FolderPath = temp;
            ThemeRequest.Folder = Path.Combine(temp, "theme-requests");
            Installer.TempFolder = Path.Combine(temp, "downloads");
            Snapshot.UseFakes();
            DispatcherUnhandledException += (_, a) =>
            {
                Snapshot.Fail(a.Exception);
                a.Handled = true;
            };
        }
        else
        {
            // 하나만 실행: 이미 떠 있으면 그 창을 앞으로 부르고 끝냄
            int u = Array.IndexOf(args, "--update");
            string? update = u >= 0 && u + 1 < args.Length && Products.All.Any(p => p.Key == args[u + 1]) ? args[u + 1] : null;
            _instance = new Mutex(true, InstanceName, out bool first);
            if (!first)
            {
                // 떠 있는 Client 에 [업데이트] 요청을 남기고 앞으로 부름
                if (update != null) { try { Directory.CreateDirectory(ClientSettings.FolderPath); File.WriteAllText(RequestPath, update); } catch { } }
                try
                {
                    if (EventWaitHandle.TryOpenExisting(ShowName, out var show)) using (show) show.Set();
                }
                catch { }
                Shutdown(0);
                return;
            }
            ListenForShow();
            KshClient.MainWindow.PendingUpdate = update;
            int p = Array.IndexOf(args, "--packages");
            if (p >= 0 && p + 1 < args.Length) KshClient.MainWindow.LocalPackages = Path.GetFullPath(args[p + 1]);
            else if (Directory.Exists(Path.Combine(AppContext.BaseDirectory, "packages")))
                KshClient.MainWindow.LocalPackages = Path.Combine(AppContext.BaseDirectory, "packages");
        }

        ClientSettings.Load();
        KshVoice.Use(null, ClientSettings.Current.Voice);   // v3.2 캐릭터 말투 켜고 끄기
        ThemeManager.Apply(ClientSettings.Current.Theme, ClientSettings.Current.DarkMode);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private void ListenForShow()
    {
        try
        {
            var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
            new Thread(() =>
            {
                while (true)
                {
                    show.WaitOne();
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (MainWindow is not KshClient.MainWindow w) return;
                        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
                        if (TakeRequest() is { } key) w.RequestUpdate(key);
                        w.Activate();
                        w.Topmost = true;
                        w.Topmost = false;
                    });
                }
            }) { IsBackground = true, Name = "KSH Client show listener" }.Start();
        }
        catch
        {
            // 신호를 못 만들면 그냥 (두 번째 실행이 아무것도 안 하고 끝날 뿐)
        }
    }

    // 두 번째로 켠 Client 가 남긴 [업데이트] 요청 ("note" / "source")
    private static string RequestPath => Path.Combine(ClientSettings.FolderPath, "update-request.txt");

    private static string? TakeRequest()
    {
        try
        {
            if (!File.Exists(RequestPath)) return null;
            var key = File.ReadAllText(RequestPath).Trim();
            File.Delete(RequestPath);
            return Products.All.Any(p => p.Key == key) ? key : null;
        }
        catch
        {
            return null;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { _instance?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
