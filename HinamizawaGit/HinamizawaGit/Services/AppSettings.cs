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
    // v3.2: 알림·빈 화면 글을 캐릭터 말투로 (끄면 v3.1 글 그대로)
    public bool Voice { get; set; } = true;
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
    public bool PullPreview { get; set; } = true;   // 풀 버튼: 먼저 페치해서 받을 커밋 목록을 보여줌 (v0.6)
    public double? CommitBodyHeight { get; set; }   // 커밋 '자세한 설명' 칸 높이 (손잡이로 바꾼 값, v0.6)
    public double? PrBodyHeight { get; set; }       // PR 만들기 '설명' 칸 높이
    public double? CommentBoxHeight { get; set; }   // PR 댓글 칸 높이
    public string SshClient { get; set; } = "auto"; // auto / openssh / putty
    public bool PrCloseSourceBranch { get; set; }   // Bitbucket PR: 병합하면 보낸 브랜치 지우기 (마지막 선택 기억)
    public int AutoFetchMinutes { get; set; } = 10; // 자동 페치 간격 (0 = 끔). v0.3
    public int DefaultsVersion { get; set; }        // 기본값이 바뀐 버전 (아래 Migrate)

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
        if (Current.Migrate()) Save();
    }

    // 기본값이 바뀐 것 맞추기 (한 번만)
    //  - v0.3: 기본 캐릭터 리카 -> 하뉴 (노트 앱은 미온, Git 앱은 하뉴). v0.2 까지는 다크 모드만 바꿔도 "rika" 가 저장됐어서
    //    리카로 저장돼 있으면 기본값(하뉴)으로 돌림. 이후에 리카를 고르면 그대로 리카
    private bool Migrate()
    {
        if (DefaultsVersion >= 3) return false;
        if (string.Equals(Theme, "rika", StringComparison.OrdinalIgnoreCase)) Theme = null;
        DefaultsVersion = 3;
        return true;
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
