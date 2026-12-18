using System.IO;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using HinamizawaGit.Core;
using HinamizawaGit.Services;

namespace HinamizawaGit;

// v3.5 Mac 판: WPF 판 App.xaml.cs 를 옮긴 것. 켜는 순서(설정 -> 테마 편지 -> 말투 -> 테마 -> git 찾기 -> 창)는 같음.
// 하나만 실행·폴더 넘기기는 Program.cs (AppPipe), 예상 못 한 오류는 Dispatcher.UIThread.UnhandledException
public partial class App : Application
{
    // "--snapshot <폴더>": 점검 모드 (CI). 임시 저장소를 만들어 화면을 캡처하고 기본 동작을 돌려본 뒤 종료
    public static string? SnapshotDir { get; set; }
    // 실행할 때 넘긴 폴더 (Finder "다음으로 열기", 바로가기 인수)
    public static string? StartPath { get; set; }
    // PC 에서 찾은 git. 없으면 null -> 첫 화면에 설치 안내
    public static GitRunner? Git { get; private set; }
    // 찾은 git 이 돌아가나, 너무 오래되지 않았나 (켤 때와 새로 찾았을 때 git --version 으로 한 번)
    public static GitHealth GitState { get; private set; }
    public static Version? GitVersion { get; private set; }
    // git 이 바뀜(찾음/고름/없어짐) / 버전 확인이 끝남. UI 스레드에서 불림
    public static event Action? GitChanged;
    public static event Action? GitChecked;
    // git 받는 곳. Windows: Git for Windows. Mac: git-scm 의 macOS 안내 (Homebrew 또는 Xcode 명령줄 도구)
    public static string GitDownloadUrl => Platform.IsMac ? "https://git-scm.com/install/mac" : "https://git-scm.com/install/windows";

    // WPF 의 Application.Current.MainWindow 자리
    public static MainWindow? Main { get; private set; }
    internal static Visual? MainVisual => Main;
    internal static TopLevel? MainTopLevel => Main;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    // Mac: 말풍선·단추·메뉴·안내 글의 Ctrl, PC, 탐색기, Git for Windows 를 Mac 이름으로 (⌘, Mac, Finder, Git).
    // 화면 글자(TextBlock)는 저장소 내용(diff, 커밋 메시지)도 있어서 건드리지 않고, 사람이 읽는 꾸밈 글만
    private static void InstallMacWords()
    {
        static string? Mac(object? value) => value is string t && Platform.MacWords(t) is var m && m != t ? m : null;
        ToolTip.TipProperty.Changed.AddClassHandler<Control>((c, e) => { if (Mac(e.NewValue) is { } m) ToolTip.SetTip(c, m); });
        ContentControl.ContentProperty.Changed.AddClassHandler<Button>((b, e) => { if (Mac(e.NewValue) is { } m) b.Content = m; });
        HeaderedSelectingItemsControl.HeaderProperty.Changed.AddClassHandler<MenuItem>((mi, e) => { if (Mac(e.NewValue) is { } m) mi.Header = m; });
        TextBox.PlaceholderTextProperty.Changed.AddClassHandler<TextBox>((tb, e) => { if (Mac(e.NewValue) is { } m) tb.PlaceholderText = m; });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        KshUi.Fonts(this);
        // Mac: 안내 글의 "Git for Windows", "PC", Ctrl 을 Mac 이름으로
        KshVoice.Filter = Platform.IsMac ? Platform.MacWords : null;
        if (Platform.IsMac) InstallMacWords();

        if (SnapshotDir != null)
        {
            Wpf.InstantAnimations = true;
            Dispatcher.UIThread.UnhandledException += (_, args) =>
            {
                Snapshot.Fail(args.Exception);
                args.Handled = true;
            };
        }
        else Dispatcher.UIThread.UnhandledException += OnUnhandled;

        AppSettings.Load();
        // v3.0: 꺼져 있는 동안 KSH Client 에서 테마를 바꿨으면 그걸로 (Shared/ThemeRequest.cs)
        if (ThemeRequest.Take(ThemeRequest.Source) is { } letter) ApplyThemeLetter(letter);
        KshVoice.Use(null, AppSettings.Current.Voice);   // v3.2 캐릭터 말투 켜고 끄기
        ThemeManager.Apply(AppSettings.Current.Theme, AppSettings.Current.DarkMode);
        // 켜져 있는 동안 Client 에서 바꾸면 바로 (설정 화면에서 고른 것과 같게 저장)
        _themeWatch = ThemeRequest.Watch(ThemeRequest.Source, l => Dispatcher.UIThread.Post(() =>
            {
                ApplyThemeLetter(l);
                ThemeManager.Apply(AppSettings.Current.Theme, AppSettings.Current.DarkMode);
            }));
        var gitPath = GitLocator.Find(AppSettings.Current.GitPath);
        if (gitPath != null) Git = Configure(new GitRunner(gitPath));

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            Main = new MainWindow();
            desktop.MainWindow = Main;
            desktop.Exit += (_, _) => _themeWatch?.Dispose();
        }

        // Mac: Dock 아이콘 누르기 = 창 앞으로, Finder 에서 폴더를 "다음으로 열기" = 그 저장소 열기
        if (TryGetFeature(typeof(IActivatableLifetime)) is IActivatableLifetime activatable)
            activatable.Activated += (_, e) =>
            {
                if (e is FileActivatedEventArgs files)
                    foreach (var item in files.Files)
                        if (item.TryGetLocalPath() is { } local) Main?.BringForward(Directory.Exists(local) ? local : Path.GetDirectoryName(local));
                if (e.Kind == ActivationKind.Reopen) Main?.BringForward(null);
            };

        base.OnFrameworkInitializationCompleted();
    }

    private void SettingsMenu_Click(object? sender, EventArgs e) => Main?.ShowSettings();
    private void OpenMenu_Click(object? sender, EventArgs e) => Main?.OpenFolderFromMenu();
    private void LogMenu_Click(object? sender, EventArgs e) => Main?.ToggleLog();

    private static IDisposable? _themeWatch;

    // KSH Client 가 보낸 테마를 설정에 저장 (모르는 캐릭터 이름이면 캐릭터는 그대로 두고 다크 모드만)
    private static void ApplyThemeLetter(ThemeRequest.Letter letter)
    {
        if (ThemePalette.TryFind(letter.Theme) is { } theme) AppSettings.Current.Theme = theme.Key;
        AppSettings.Current.DarkMode = letter.DarkMode;
        AppSettings.Save();
    }
    // SSH: 설정(자동/OpenSSH/PuTTY) + plink 위치. 자동에서 PuTTY 로 성공하면 기억함
    private static GitRunner Configure(GitRunner git)
    {
        // Mac 판: PuTTY(Pageant) 는 Windows 것이라 OpenSSH(~/.ssh, 키체인 ssh-agent) 만 씀
        if (Platform.IsMac)
        {
            git.PlinkPath = null;
            git.Ssh = SshClient.OpenSsh;
            return git;
        }
        git.PlinkPath = GitLocator.FindPlink();
        git.Ssh = AppSettings.Current.SshClient switch { "openssh" => SshClient.OpenSsh, "putty" => SshClient.Putty, _ => SshClient.Auto };
        git.SwitchedToPutty += () => Dispatcher.UIThread.Post(() =>
        {
            AppSettings.Current.SshClient = "putty";
            AppSettings.Save();
            // 원래 설명: "~/.ssh 키가 거절돼서 SourceTree 처럼 Pageant 키로 다시 함. 다음부터 바로 이렇게 씀 (설정에서 바꿀 수 있음)"
            Main?.ShowToast("PuTTY 키로 연결함", KshVoice.Say("source.tip.puttyUsed"), ToastKind.Success, say: KshVoice.SayOrNull("source.putty"));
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

    // git 실행 파일을 직접 고름 (첫 화면 안내 카드, 설정). 골랐으면 true. 원래: OpenFileDialog "git.exe 고르기"
    public static async Task<bool> PickGitExe(TopLevel? owner)
    {
        owner ??= Main;
        if (owner == null) return false;
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Platform.IsMac ? "git 고르기 (예: /opt/homebrew/bin/git)" : "git.exe 고르기",
            AllowMultiple = false,
            SuggestedStartLocation = Platform.IsMac ? await owner.StorageProvider.TryGetFolderFromPathAsync("/usr/local/bin") : null,
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path == null) return false;
        UseGit(path);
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
    private void OnUnhandled(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        if (Main is { } main && main.IsStartupCoverVisible) _ = main.FinishStartupAsync();   // 시작 중 오류여도 오류가 보이게
        try
        {
            Directory.CreateDirectory(AppSettings.FolderPath);
            File.AppendAllText(Path.Combine(AppSettings.FolderPath, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {AppInfo.Version}\n{e.Exception}\n\n");
        }
        catch
        {
        }
        Main?.ShowError("예상 못 한 오류", e.Exception.Message, e.Exception.ToString(), KshVoice.SayOrNull("source.unexpected"));
    }
}

// 찾은 git 의 상태 (Unknown: 아직 확인 전)
public enum GitHealth { Unknown, Ok, Old, Broken }
