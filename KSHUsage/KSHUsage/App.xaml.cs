using System.IO;
using System.Windows;
using KshUsage.Services;

namespace KshUsage;

public partial class App : Application
{
    // "--snapshot <폴더>": 점검 모드. 가짜 사용량으로 화면을 캡처하고 동작을 돌려본 뒤 종료 (CI 용, 실제 설정·로그인은 안 건드림)
    public static string? SnapshotDir { get; private set; }

    // 하나만 실행: 이미 떠 있으면 그 위젯을 앞으로 부르고 끝남 (위젯이 두 개 뜨면 claude.ai 에 두 배로 물어봄)
    private const string InstanceName = "KSHUsage.Instance";
    private const string ShowName = "KSHUsage.Show";
    // KSH Client 가 업데이트/제거 전에 보내는 종료 신호 (KSHClient/Services/Products.cs 의 QuitSignal 과 같아야 함)
    public const string QuitName = "KSHUsage.Quit";
    private Mutex? _instance;
    private IDisposable? _letters;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        int i = Array.IndexOf(e.Args, "--snapshot");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            SnapshotDir = Path.GetFullPath(e.Args[i + 1]);
            Directory.CreateDirectory(SnapshotDir);
            var temp = Path.Combine(Path.GetTempPath(), "KSHUsageSnapshot_" + Guid.NewGuid().ToString("N")[..8]);
            UsageSettings.FolderPath = temp;
            ThemeRequest.Folder = Path.Combine(temp, "theme-requests");
            KshUpdate.CachePath = Path.Combine(temp, "update-check.json");
            Snapshot.UseFakes();
            DispatcherUnhandledException += (_, a) =>
            {
                Snapshot.Fail(a.Exception);
                a.Handled = true;
            };
        }
        else
        {
            _instance = new Mutex(true, InstanceName, out bool first);
            if (!first)
            {
                Signal(ShowName);
                Shutdown(0);
                return;
            }
            Listen(ShowName, w => w.ShowWidget());
            Listen(QuitName, w => w.ExitApp());
        }

        UsageSettings.Load();
        var s = UsageSettings.Current;
        // KSH Client 가 꺼져 있을 때 보낸 테마 편지가 있으면 먼저 적용·저장
        if (SnapshotDir == null && ThemeRequest.Take(ThemeRequest.Usage) is { } letter)
        {
            s.Theme = ThemePalette.TryFind(letter.Theme)?.Key ?? s.Theme;
            s.DarkMode = letter.DarkMode;
            UsageSettings.Save();
        }
        KshVoice.Use(null, s.Voice);
        ThemeManager.Apply(s.Theme, s.DarkMode);

        var window = new MainWindow();
        MainWindow = window;
        if (SnapshotDir == null)
        {
            window.Tray = new TrayHost(window);
            _letters = ThemeRequest.Watch(ThemeRequest.Usage, l => window.ApplyThemeLetter(l));
        }
        window.Show();
    }

    private static void Signal(string name)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(name, out var handle)) using (handle) handle.Set();
        }
        catch { }
    }

    private void Listen(string name, Action<MainWindow> action)
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.AutoReset, name);
            new Thread(() =>
            {
                while (true)
                {
                    handle.WaitOne();
                    Dispatcher.InvokeAsync(() =>
                    {
                        if (MainWindow is MainWindow w) action(w);
                    });
                }
            }) { IsBackground = true, Name = "KSH Usage " + name }.Start();
        }
        catch
        {
            // 신호를 못 만들면 그냥 (두 번째 실행이 아무것도 안 하고 끝날 뿐)
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _letters?.Dispose();
        try { _instance?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
