using System.IO;
using System.Threading;
using System.Windows;
using StickyTodo.Services;

namespace StickyTodo;

public partial class App : Application
{
    // "--snapshot <폴더>" 로 실행하면 점검 모드: 예시 데이터로 화면을 캡처하고 기본 동작을 돌려본 뒤 종료.
    // CI(GitHub Actions)에서 화면/동작이 깨지지 않았는지 확인하는 용도. 실제 데이터 폴더는 건드리지 않음
    public static string? SnapshotDir { get; private set; }

    // v2.3: 한 번에 하나만 실행. 새로 켠 쪽이 이전 것을 닫고 뜸 (나중에 켠 게 이김)
    // 이유: 설치본(시작할 때 자동 실행)과 VS 빌드가 같이 떠 있으면 같은 자리에 겹쳐서 예전 화면만 보이고,
    //       둘이 같은 data.json 에 번갈아 저장해서 한쪽 수정이 사라질 수 있음
    // v2.2까지: 제한 없음 (여러 개 동시 실행 가능)
    private const string InstanceName = "StickyTodo.Instance";
    private const string QuitName = "StickyTodo.Quit";
    private Mutex? _instance;
    private bool _ownsInstance;

    protected override void OnStartup(StartupEventArgs e)
    {
        int i = Array.IndexOf(e.Args, "--snapshot");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            SnapshotDir = Path.GetFullPath(e.Args[i + 1]);
            Directory.CreateDirectory(SnapshotDir);

            // 임시 폴더에 예시 데이터
            TodoStore.FolderPath = Path.Combine(Path.GetTempPath(), "StickyTodoSnapshot_" + Guid.NewGuid().ToString("N"));
            Snapshot.SeedData();

            DispatcherUnhandledException += (_, args) =>
            {
                Snapshot.Fail(args.Exception);
                args.Handled = true;
            };
        }
        else
        {
            TakeOverInstance();   // 점검 모드는 실제 앱과 상관없이 따로 돔
        }
        base.OnStartup(e);
    }

    // 이미 떠 있는 StickyTodo 가 있으면 닫아 달라고 신호 -> 저장하고 꺼질 때까지 기다림 (최대 5초) -> 그다음 데이터 읽고 뜸
    private void TakeOverInstance()
    {
        try
        {
            var quit = new EventWaitHandle(false, EventResetMode.AutoReset, QuitName);
            _instance = new Mutex(false, InstanceName);
            _ownsInstance = TryTake(0);
            if (!_ownsInstance)
            {
                quit.Set();
                _ownsInstance = TryTake(5000);
            }
            quit.Reset();   // 받을 사람이 없던 신호가 남아 있으면 내가 받고 꺼지는 일 방지

            // 나중에 다른 StickyTodo 가 켜지면 내가 닫힘 (창 닫기와 같은 경로라 위치/할 일 저장됨)
            var listener = new Thread(() =>
            {
                quit.WaitOne();
                Dispatcher.InvokeAsync(() =>
                {
                    // v2.7: 닫기(X)는 숨기기라서 진짜 종료 경로로 (v2.6까지: MainWindow?.Close())
                    if (MainWindow is global::StickyTodo.MainWindow w) w.ExitApp();
                    else MainWindow?.Close();
                    Shutdown();
                });
            }) { IsBackground = true, Name = "StickyTodo quit listener" };
            listener.Start();
        }
        catch
        {
            // 신호 객체를 못 만들면 예전처럼 그냥 실행
        }
    }

    private bool TryTake(int timeoutMs)
    {
        try { return _instance!.WaitOne(timeoutMs); }
        catch (AbandonedMutexException) { return true; }   // 이전 것이 비정상 종료: 그대로 이어받음
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_ownsInstance)
        {
            try { _instance?.ReleaseMutex(); } catch { }
        }
        base.OnExit(e);
    }
}
