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
    // 실행할 때 넘긴 폴더 (탐색기 "KSH Source 로 열기", 바로가기 인수)
    public static string? StartPath { get; private set; }
    // PC 에서 찾은 git. 없으면 null -> 첫 화면에 설치 안내
    public static GitRunner? Git { get; private set; }
    // 찾은 git 이 돌아가나, 너무 오래되지 않았나 (켤 때와 새로 찾았을 때 git --version 으로 한 번)
    public static GitHealth GitState { get; private set; }
    public static Version? GitVersion { get; private set; }
    // git 이 바뀜(찾음/고름/없어짐) / 버전 확인이 끝남. UI 스레드에서 불림
    public static event Action? GitChanged;
    public static event Action? GitChecked;
    // Git for Windows 내려받는 곳 (원래: https://git-scm.com/download/win -> 지금은 이 주소로 옮겨감)
    public const string GitDownloadUrl = "https://git-scm.com/install/windows";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        int i = Array.IndexOf(e.Args, "--snapshot");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            SnapshotDir = Path.GetFullPath(e.Args[i + 1]);
            Directory.CreateDirectory(SnapshotDir);
            AppSettings.FolderPath = Path.Combine(Path.GetTempPath(), "HinamizawaGitSnapshot_" + Guid.NewGuid().ToString("N"));
            // v3.0: KSH Client 테마 편지함도 임시 폴더 (실제 편지를 점검 모드가 가져가 버리지 않게)
            ThemeRequest.Folder = Path.Combine(AppSettings.FolderPath, "theme-requests");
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

            // 하나만 실행: 이미 떠 있으면 그쪽에 폴더를 넘기고 끝냄 (탐색기 "KSH Source 로 열기"를 여러 번 눌러도 창 하나)
            // Mutex/파이프 이름은 Hinamizawa Git 때 그대로 (v3.0 이름만 KSH Source)
            _instance = new Mutex(true, "HinamizawaGit.Instance", out bool first);
            if (!first && HandOver(StartPath))
            {
                Shutdown(0);
                return;
            }
            if (first) StartListening();
        }

        AppSettings.Load();
        // v3.0: 꺼져 있는 동안 KSH Client 에서 테마를 바꿨으면 그걸로 (Shared/ThemeRequest.cs)
        if (ThemeRequest.Take(ThemeRequest.Source) is { } letter) ApplyThemeLetter(letter);
        KshVoice.Use(null, AppSettings.Current.Voice);   // v3.2 캐릭터 말투 켜고 끄기
        ThemeManager.Apply(AppSettings.Current.Theme, AppSettings.Current.DarkMode);
        // 켜져 있는 동안 Client 에서 바꾸면 바로 (설정 화면에서 고른 것과 같게 저장)
        _themeWatch = ThemeRequest.Watch(ThemeRequest.Source, l =>
        {
            ApplyThemeLetter(l);
            ThemeManager.Apply(AppSettings.Current.Theme, AppSettings.Current.DarkMode);
        });
        // 원래(v0.6.0): 여기서 따로 뜨는 시작 창(Splash)을 띄웠음 -> v0.6.1 부터 큰 창 안의 시작 화면 (MainWindow.Cover)
        var gitPath = GitLocator.Find(AppSettings.Current.GitPath);
        if (gitPath != null) Git = Configure(new GitRunner(gitPath));

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }

    private static Mutex? _instance;
    private static IDisposable? _themeWatch;

    // KSH Client 가 보낸 테마를 설정에 저장 (모르는 캐릭터 이름이면 캐릭터는 그대로 두고 다크 모드만)
    private static void ApplyThemeLetter(ThemeRequest.Letter letter)
    {
        if (ThemePalette.TryFind(letter.Theme) is { } theme) AppSettings.Current.Theme = theme.Key;
        AppSettings.Current.DarkMode = letter.DarkMode;
        AppSettings.Save();
    }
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
            // 원래 설명: "~/.ssh 키가 거절돼서 SourceTree 처럼 Pageant 키로 다시 함. 다음부터 바로 이렇게 씀 (설정에서 바꿀 수 있음)"
            (Current.MainWindow as MainWindow)?.ShowToast("PuTTY 키로 연결함", KshVoice.Say("source.tip.puttyUsed"), ToastKind.Success, say: KshVoice.SayOrNull("source.putty"));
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
        // 원래: Git = Configure(new GitRunner(path)); 만 함 -> 기록 패널이 새 git 의 실행을 못 받았고 버전 확인도 없었음
        AppSettings.Current.GitPath = path;
        AppSettings.Save();
        SetGit(new GitRunner(path));
    }

    // git.exe 를 직접 고름 (첫 화면 안내 카드, 설정). 골랐으면 true
    public static bool PickGitExe(Window? owner)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "git.exe 고르기", Filter = "git.exe|git.exe|실행 파일|*.exe" };
        if (dialog.ShowDialog(owner) != true) return false;
        UseGit(dialog.FileName);
        return true;
    }

    // git 을 다시 찾아봄 (설치가 끝나고 창으로 돌아왔을 때, 안내 카드가 떠 있는 동안 3초마다). 찾았으면 true
    public static bool TryFindGit()
    {
        if (Git != null) return true;
        var path = GitLocator.Find(AppSettings.Current.GitPath);
        if (path == null) return false;
        SetGit(new GitRunner(path));
        return true;
    }

    private static void SetGit(GitRunner? git)
    {
        Git = git == null ? null : Configure(git);
        GitState = GitHealth.Unknown;
        GitVersion = null;
        GitChanged?.Invoke();
    }

    // git --version: 실행이 안 되면 Broken, MinimumVersion 보다 낮으면 Old
    public static async Task CheckGitAsync()
    {
        var git = Git;
        if (git == null) return;
        GitResult? r = null;
        try { r = await git.RunAsync(Path.GetTempPath(), "--version"); }
        catch { }
        if (git != Git) return;   // 그 사이 다른 git 으로 바뀜
        var version = r is { Ok: true } ? GitLocator.ParseVersion(r.Output) : null;
        GitVersion = version;
        GitState = version == null ? GitHealth.Broken : version < GitLocator.MinimumVersion ? GitHealth.Old : GitHealth.Ok;
        GitChecked?.Invoke();
    }

    // 점검 모드: git 이 없는 PC / 오래된 git 화면을 만들어 봄
    internal static void SetGitForTest(GitRunner? git, GitHealth state = GitHealth.Unknown, Version? version = null)
    {
        Git = git;
        GitState = state;
        GitVersion = version;
        GitChanged?.Invoke();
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
        (MainWindow as MainWindow)?.ShowError("예상 못 한 오류", e.Exception.Message, e.Exception.ToString(), KshVoice.SayOrNull("source.unexpected"));
    }
}

// 찾은 git 의 상태 (Unknown: 아직 확인 전)
public enum GitHealth { Unknown, Ok, Old, Broken }
