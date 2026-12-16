using System.IO;
using System.Text.Json;

namespace HinamizawaGit.Services;

public sealed class RecentRepo
{
    public string Path { get; set; } = "";
    public DateTime LastOpened { get; set; }
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));
}

// 앱 설정: %LocalAppData%\HinamizawaGit\settings.json
public sealed class AppSettings
{
    public string? Theme { get; set; }
    public bool DarkMode { get; set; }
    public List<RecentRepo> Recent { get; set; } = new();
    public List<string> OpenTabs { get; set; } = new();
    public int ActiveTab { get; set; }

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool Maximized { get; set; }

    public bool PullRebase { get; set; }        // 풀 방식: false = 병합, true = 리베이스
    public bool PushAfterCommit { get; set; }   // 커밋 후 바로 푸시 (체크 상태 기억)
    public string? GitPath { get; set; }        // 직접 고른 git.exe (없으면 자동으로 찾음)
    public string? CloneFolder { get; set; }    // 클론할 때 기본 상위 폴더
    public bool PushPreview { get; set; } = true;   // 푸시 버튼: 올라갈 커밋 목록을 먼저 보여줌 (IntelliJ 식)
    public string SshClient { get; set; } = "auto"; // auto / openssh / putty
    public bool PrCloseSourceBranch { get; set; }   // Bitbucket PR: 병합하면 보낸 브랜치 지우기 (마지막 선택 기억)

    // ---------- 읽기/쓰기 ----------

    public static string FolderPath { get; set; } =
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HinamizawaGit");

    private static string FilePath => System.IO.Path.Combine(FolderPath, "settings.json");

    public static AppSettings Current { get; private set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json) ?? new AppSettings();
        }
        catch
        {
            Current = new AppSettings();   // 깨진 설정 파일이면 기본값 (저장소 목록만 비어 보임)
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // 저장 실패해도 앱은 계속 (다음 저장 때 다시)
        }
    }

    public void Touch(string path)
    {
        Recent.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, new RecentRepo { Path = path, LastOpened = DateTime.Now });
        if (Recent.Count > 30) Recent.RemoveRange(30, Recent.Count - 30);
    }
}
