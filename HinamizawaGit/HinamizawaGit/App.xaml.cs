using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit;

public partial class App : Application
{
    // "--snapshot <폴더>": 점검 모드 (CI). 임시 저장소를 만들어 화면을 캡처하고 기본 동작을 돌려본 뒤 종료
    public static string? SnapshotDir { get; private set; }
    // 실행할 때 넘긴 폴더 (탐색기 "Hinamizawa Git 으로 열기", 바로가기 인수)
    public static string? StartPath { get; private set; }
    // PC 에서 찾은 git. 없으면 null -> 첫 화면에 설치 안내
    public static GitRunner? Git { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        int i = Array.IndexOf(e.Args, "--snapshot");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            SnapshotDir = Path.GetFullPath(e.Args[i + 1]);
            Directory.CreateDirectory(SnapshotDir);
            AppSettings.FolderPath = Path.Combine(Path.GetTempPath(), "HinamizawaGitSnapshot_" + Guid.NewGuid().ToString("N"));
            DispatcherUnhandledException += (_, args) =>
            {
                Snapshot.Fail(args.Exception);
                args.Handled = true;
            };
        }
        else
        {
            StartPath = e.Args.FirstOrDefault(a => !a.StartsWith("--") && Directory.Exists(a));
            DispatcherUnhandledException += OnUnhandled;

            // 하나만 실행: 이미 떠 있으면 그쪽에 폴더를 넘기고 끝냄 (탐색기 "Hinamizawa Git 으로 열기"를 여러 번 눌러도 창 하나)
            _instance = new Mutex(true, "HinamizawaGit.Instance", out bool first);
            if (!first && HandOver(StartPath))
            {
                Shutdown(0);
                return;
            }
            if (first) StartListening();
        }

        AppSettings.Load();
        ThemeManager.Apply(AppSettings.Current.Theme, AppSettings.Current.DarkMode);
        // 원래(v0.6.0): 여기서 따로 뜨는 시작 창(Splash)을 띄웠음 -> v0.6.1 부터 큰 창 안의 시작 화면 (MainWindow.Cover)
        var gitPath = GitLocator.Find(AppSettings.Current.GitPath);
        if (gitPath != null) Git = Configure(new GitRunner(gitPath));

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static Mutex? _instance;
    private const string PipeName = "HinamizawaGit.Open";

    private static bool HandOver(string? path)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            client.Connect(1500);
            client.Write(Encoding.UTF8.GetBytes(path ?? ""));
            return true;
        }
        catch
        {
            return false;   // 앞의 것이 응답이 없으면 그냥 새로 띄움
        }
    }

    private void StartListening()
    {
        var thread = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte);
                    server.WaitForConnection();
                    using var ms = new MemoryStream();
                    server.CopyTo(ms);
                    var path = Encoding.UTF8.GetString(ms.ToArray());
                    Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringForward(path));
                }
                catch
                {
                    Thread.Sleep(500);
                }
            }
        }) { IsBackground = true, Name = "HinamizawaGit.Open" };
        thread.Start();
    }

    // SSH: 설정(자동/OpenSSH/PuTTY) + plink 위치. 자동에서 PuTTY 로 성공하면 기억함
    private static GitRunner Configure(GitRunner git)
    {
        git.PlinkPath = GitLocator.FindPlink();
        git.Ssh = AppSettings.Current.SshClient switch { "openssh" => SshClient.OpenSsh, "putty" => SshClient.Putty, _ => SshClient.Auto };
        git.SwitchedToPutty += () => Current.Dispatcher.BeginInvoke(() =>
        {
            AppSettings.Current.SshClient = "putty";
            AppSettings.Save();
            (Current.MainWindow as MainWindow)?.ShowToast("PuTTY 키로 연결함", "~/.ssh 키가 거절돼서 SourceTree 처럼 Pageant 키로 다시 함. 다음부터 바로 이렇게 씀 (설정에서 바꿀 수 있음)", ToastKind.Success);
        });
        return git;
    }

    public static void ApplySsh(SshClient client)
    {
        AppSettings.Current.SshClient = client switch { SshClient.OpenSsh => "openssh", SshClient.Putty => "putty", _ => "auto" };
        AppSettings.Save();
        if (Git != null) Git.Ssh = client;
    }

    public static void UseGit(string path)
    {
        Git = Configure(new GitRunner(path));
        AppSettings.Current.GitPath = path;
        AppSettings.Save();
    }

    // 예상 못 한 오류: 앱을 끄지 않고 알림으로 보여주고 기록 파일에 남김
    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (MainWindow is MainWindow main && main.IsStartupCoverVisible) _ = main.FinishStartupAsync();   // 시작 중 오류여도 오류가 보이게
        try
        {
            Directory.CreateDirectory(AppSettings.FolderPath);
            File.AppendAllText(Path.Combine(AppSettings.FolderPath, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {AppInfo.Version}\n{e.Exception}\n\n");
        }
        catch
        {
        }
        (MainWindow as MainWindow)?.ShowError("예상 못 한 오류", e.Exception.Message, e.Exception.ToString());
    }
}
