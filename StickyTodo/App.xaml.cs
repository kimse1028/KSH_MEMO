using System.IO;
using System.Windows;
using StickyTodo.Services;

namespace StickyTodo;

public partial class App : Application
{
    // "--snapshot <폴더>" 로 실행하면 점검 모드: 예시 데이터로 화면을 캡처하고 기본 동작을 돌려본 뒤 종료.
    // CI(GitHub Actions)에서 화면/동작이 깨지지 않았는지 확인하는 용도. 실제 데이터 폴더는 건드리지 않음
    public static string? SnapshotDir { get; private set; }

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
        base.OnStartup(e);
    }
}
