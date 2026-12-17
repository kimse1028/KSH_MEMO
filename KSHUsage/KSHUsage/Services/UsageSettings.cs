using System.IO;
using System.Text.Json;

namespace KshUsage.Services;

// KSH Usage 설정: %LocalAppData%\KSHUsage\settings.json
//  - Theme, DarkMode: KSH Client 가 이 두 값을 읽어 카드에 보여줌 (이름 바꾸지 말 것, KSHClient/Services/AppThemes.cs)
//  - 로그인 정보(쿠키)는 여기 없음: WebView2 폴더(%LocalAppData%\KSHUsage\WebView2)에 브라우저가 암호화해서 둠
//  - 마지막으로 읽은 사용량은 last-usage.json (켜자마자 지난 값을 보여주려고)
public sealed class UsageSettings
{
    public string? Theme { get; set; }
    public bool DarkMode { get; set; }
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public bool Topmost { get; set; }
    // 새로고침 간격 (초). 3.1.1 부터 30초 선택지 때문에 초 단위 (원래: public int RefreshMinutes { get; set; } = 5; 1/5/10분)
    public int? RefreshSeconds { get; set; }
    // 3.1.0 설정 파일의 옛 값. 처음 읽을 때 RefreshSeconds 로 옮기는 데만 씀
    public int RefreshMinutes { get; set; } = 5;
    public bool Alerts { get; set; } = true;
    // 알림 영역에 주간 % · 세션 % 숫자 아이콘 두 개 (3.1.1, 기본 켬)
    public bool TrayPercent { get; set; } = true;
    // 요약 한 줄·오류·알림을 고른 캐릭터 말투로 (3.2, 기본 켬. 끄면 3.1 글자 그대로. Shared/Voice)
    public bool Voice { get; set; } = true;

    // 설정 화면에 보이는 새로고침 간격 (원본은 15초/30초/1분/2분/5분, 기본 5분. 15초는 claude.ai 에 너무 자주 물어서 뺌)
    public static readonly int[] RefreshChoices = { 30, 60, 300, 600 };
    public const int DefaultRefreshSeconds = 300;
    public TimeSpan RefreshInterval => TimeSpan.FromSeconds(RefreshSeconds ?? DefaultRefreshSeconds);

    // 연결된 claude.ai 조직 (개인 요금제도 조직 하나). 없으면 로그인 화면
    public string? OrganizationId { get; set; }
    public List<SavedOrganization> Organizations { get; set; } = new();

    // 이미 알린 것: 한도 키 -> "초기화시각|단계" (같은 창에서 같은 단계를 두 번 알리지 않게)
    public Dictionary<string, string> Alerted { get; set; } = new();

    public sealed class SavedOrganization
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsTeam { get; set; }
        public string? Plan { get; set; }
    }

    public static string FolderPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KSHUsage");

    public static string FilePath => Path.Combine(FolderPath, "settings.json");
    private static string CachePath => Path.Combine(FolderPath, "last-usage.json");

    public static UsageSettings Current { get; private set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public SavedOrganization? Organization => Organizations.FirstOrDefault(o => o.Id == OrganizationId);

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<UsageSettings>(File.ReadAllText(FilePath), Json) ?? new UsageSettings();
        }
        catch
        {
            Current = new UsageSettings();
        }
        // 원래: if (Current.RefreshMinutes is not (1 or 5 or 10)) Current.RefreshMinutes = 5;
        Normalize(Current);
    }

    // 3.1.0 파일(RefreshMinutes 1/5/10)은 초로 옮기고, 모르는 값은 기본 5분
    public static void Normalize(UsageSettings settings)
    {
        if (settings.RefreshSeconds is not { } seconds || !RefreshChoices.Contains(seconds))
            settings.RefreshSeconds = settings.RefreshMinutes is 1 or 5 or 10 ? settings.RefreshMinutes * 60 : DefaultRefreshSeconds;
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
            // 저장 못 해도 계속 (다음에 다시)
        }
    }

    // ---------- 마지막 사용량 (claude.ai 가 준 글자 그대로 + 읽은 시각) ----------

    private sealed record Cache(string OrganizationId, string Body, DateTimeOffset FetchedAt);

    public static void SaveLastUsage(string organizationId, string body, DateTimeOffset fetchedAt)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            var tmp = CachePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Cache(organizationId, body, fetchedAt)));
            File.Move(tmp, CachePath, overwrite: true);
        }
        catch { }
    }

    public static (UsageSnapshot Snapshot, DateTimeOffset FetchedAt)? LoadLastUsage(string organizationId)
    {
        try
        {
            if (!File.Exists(CachePath)) return null;
            var cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(CachePath));
            if (cache == null || cache.OrganizationId != organizationId) return null;
            return (UsageParser.ParseUsage(cache.Body), cache.FetchedAt);
        }
        catch
        {
            return null;
        }
    }

    public static void ForgetLastUsage()
    {
        try { File.Delete(CachePath); } catch { }
    }
}
