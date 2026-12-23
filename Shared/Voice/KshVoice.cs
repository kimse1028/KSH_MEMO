using System.Globalization;
using System.Text.RegularExpressions;

namespace Ksh.Themes;

// 캐릭터 말투 (v3.2, 사용자 "테마마다 말투 바꾸는 게 재밌을 듯. 나머지 프로그램도 다"):
//   알림, 빈 화면, 오류, 요약 한 줄처럼 "말을 거는" 글자만 고른 캐릭터 말투로 바꿈.
//   단추·메뉴·제목(Commit, Push, 설정 ...)과 숫자·시각·Branch 이름 같은 사실은 그대로 (읽고 누르는 데 헷갈리지 않게)
//
// 쓰는 법: KshVoice.Say("usage.ok.title") -> 켜져 있으면 지금 캐릭터 대사, 꺼져 있거나 대사가 없으면 원래 글자(Plain)
//   {0} {1} 자리는 원래 글자와 같은 뜻 (string.Format). 대사가 {0} 을 빼도 되는 것은 Optional 에 적음
// 대사는 작품마다 파일 하나 (Voice.Higurashi.cs, Voice.GirlsBandCry.cs). 캐릭터 말투 근거는 각 파일 맨 위 주석
// 앱마다 설정에 "캐릭터 말투" 스위치 (기본 켬). 끄면 v3.1 까지의 글자 그대로
public static partial class KshVoice
{
    // 테마 키 (KshThemes.cs 의 ThemePalette.All 과 같은 순서)
    public static readonly IReadOnlyList<string> Characters = new[]
    {
        "mion", "rena", "rika", "hanyu", "satoko", "nina", "momoka", "subaru", "tomo", "rupa",
    };

    public static bool Enabled { get; private set; } = true;
    public static string Character { get; private set; } = "mion";

    // 캐릭터나 켜고 끄기가 바뀜 -> 글자를 다시 그려야 함
    public static event Action? Changed;

    public static void Use(string? character, bool enabled)
    {
        var key = character != null && Lines.ContainsKey(character) ? character : Character;
        if (key == Character && enabled == Enabled) return;
        Character = key;
        Enabled = enabled;
        Changed?.Invoke();
    }

    // 지금 캐릭터 말투 (꺼져 있으면 원래 글자)
    public static string Say(string key, params object?[] args)
        => Format(Enabled && Lines.TryGetValue(Character, out var lines) && lines.TryGetValue(key, out var line) ? line : PlainText(key), args);

    // 말투를 켰을 때만 대사, 아니면 null (원래 글자를 따로 쓰는 곳: 알림 Tag 는 원래 제목 그대로 둬야 해서)
    public static string? SayOrNull(string key, params object?[] args)
        => Enabled && Lines.TryGetValue(Character, out var lines) && lines.TryGetValue(key, out var line) ? Format(line, args) : null;

    // 특정 캐릭터 대사 (설정 화면 미리보기, 테스트)
    public static string Line(string character, string key, params object?[] args)
        => Format(Lines.TryGetValue(character, out var lines) && lines.TryGetValue(key, out var line) ? line : PlainText(key), args);

    public static string Plain(string key, params object?[] args) => Format(PlainText(key), args);

    // 설정 "캐릭터 말투" 줄 아래 한 마디 (켜져 있을 때)
    public static string Sample(string character) => Line(character, "sample");

    private static string PlainText(string key)
    {
        if (PlainLines.TryGetValue(key, out var plain)) return plain;
        System.Diagnostics.Debug.Fail($"KshVoice: 없는 키 {key}");
        return key;
    }

    // v3.5 Mac 판: 글자를 운영체제에 맞게 바꾸는 곳 ("Git for Windows" -> "Git", "PC" -> "Mac", Ctrl -> ⌘). Windows 판은 null
    public static Func<string, string>? Filter { get; set; }

    private static string Format(string text, object?[] args)
    {
        if (Filter != null) text = Filter(text);
        if (args.Length == 0) return text;
        // 비어 있는 뒤쪽 자리(예: 초기화 시각 모름)는 끝에 남는 빈칸·마침표를 정리
        return string.Format(CultureInfo.InvariantCulture, text, args).Trim();
    }

    // ---------- 원래 글자 (= 말투 끔) ----------
    // 키 이름: 앱.무엇. 앱 = usage / note / source / client, 앱 없이 쓰는 것 = 모든 앱
    internal static readonly Dictionary<string, string> PlainLines = new()
    {
        // 모든 앱
        ["sample"] = "",                                    // 설정 미리보기 한 마디 (말투 끔이면 안 보임)
        ["oops"] = "{0}",                                   // 오류 알림 제목 앞 감탄사 (Source 알림)
        ["update.title"] = "{0} 이 나왔음",                  // {0} = "KSH Source 3.2.0"

        // KSH Usage: 요약 한 줄 (큰 글자 + 작은 설명)
        ["usage.ok.title"] = "순조로움",
        ["usage.ok.detail"] = "{0} 초기화까지 여유 있게 쓸 수 있을 것 같음",   // {0} = 오늘 / 내일 / 금요일 / 12월 24일
        ["usage.ok.detail.free"] = "여유 있게 쓸 수 있을 것 같음",
        ["usage.tight.title"] = "{0} 한도가 빠듯함",                          // {0} = 세션 / 이번 주 / Fable
        ["usage.tight.detail"] = "지금 속도면 {0}쯤 다 씀",                    // {0} = 오후 3:16 / 내일 오전 2:00
        ["usage.maxed.title"] = "{0} 한도를 다 씀",
        ["usage.maxed.detail"] = "{0} 초기화 · {1} 남음",                     // {0} = 시각, {1} = 3시간 44분
        ["usage.loading.title"] = "불러오는 중",
        ["usage.loading.detail"] = "claude.ai 에서 사용량을 읽는 중",
        ["usage.failed.title"] = "아직 못 읽음",
        ["usage.failed.detail"] = "아래 이유를 확인해 줘",
        // KSH Usage: 아래 줄 (못 읽은 이유, 오른쪽에 [다시] 단추가 있어 짧게)
        ["usage.err.network"] = "인터넷 연결을 확인해 줘",
        ["usage.err.rate"] = "잠깐 쉬었다가 다시 읽음",
        ["usage.err.blocked"] = "claude.ai 보안 확인에 막힘",
        ["usage.err.noorg"] = "채팅을 쓰는 계정이 없음",
        ["usage.err.other"] = "claude.ai 응답을 못 읽음",
        ["usage.login.expired"] = "로그인이 만료됨. 다시 로그인해 줘",
        // KSH Usage: 알림 영역 알림 (75% / 90% 넘을 때). {0} = "내일 오전 2:00 초기화 · 3시간 남음" (모르면 빈칸)
        ["usage.alert.warn"] = "75% 를 넘음. {0}",
        ["usage.alert.danger"] = "거의 다 씀. {0}",

        // KSH Note
        ["note.empty.today"] = "할 일이 없음",              // 오늘 패널이 비었을 때
        ["note.empty"] = "할 일이 없음",                    // 다른 날
        ["note.allDone"] = "{0}개 모두 완료",               // 패널 위 진행 줄 (다 끝냈을 때만 말투)
        ["note.undo"] = "'{0}' 삭제함",                     // 삭제 되돌리기 알림
        ["note.tray.none"] = "오늘 할 일 없음",             // 알림 영역 아이콘 툴팁
        ["note.tray.allDone"] = "오늘 {0}개 모두 완료",
        ["note.tray.left"] = "오늘 남은 일 {0}개",
        ["note.hidden.title"] = "{0}가 계속 실행 중입니다",  // 처음 닫을 때 알림 제목. {0} = KSH Note
        ["note.search.none"] = "찾는 게 없음",

        // KSH Source: 첫 화면 / 빈 화면
        ["source.welcome.first"] = "저장소를 열어서 시작",
        ["source.welcome.recent"] = "최근 저장소를 고르거나 새로 열기",
        ["source.clean"] = "작업 폴더가 마지막 Commit과 같음",
        // KSH Source: 알림 제목 (git 용어는 영어 그대로)
        ["source.commit"] = "Commit 완료",
        ["source.amend"] = "Commit 고침",
        ["source.push"] = "Push 완료",
        ["source.push.none"] = "올릴 Commit이 없음",
        ["source.pull"] = "Pull 완료",
        ["source.latest"] = "이미 최신",
        ["source.fetch"] = "Fetch 완료",
        ["source.merge"] = "Merge 완료",
        ["source.rebase"] = "Rebase 완료",
        ["source.conflict"] = "충돌 {0}개",
        ["source.solved"] = "충돌을 다 풀었음",
        ["source.stash"] = "Stash에 넣음",
        ["source.branch"] = "{0} Branch를 만듦",
        ["source.pr.made"] = "{0} #{1} 만듦",               // {0} = PR / Draft PR
        ["source.pr.merged"] = "#{0} Merge 완료",
        ["source.pr.approved"] = "#{0} 승인함",
        ["source.newCommits"] = "{0} 에 새 Commit {1}개",   // {0} = origin/main
        ["source.git.found"] = "git 찾음",
        ["source.repo.made"] = "새 저장소 만듦",
        ["source.abort"] = "{0} 그만둠",                    // {0} = Merge / Rebase / Cherry-pick

        // KSH Client
        ["client.hello"] = "업데이트, 실행, 제거, 앱별 테마까지 여기서 한 번에",
        ["client.feed.failed"] = "새 버전을 확인하지 못함 · 인터넷 연결을 확인한 뒤 새로 확인",
        ["client.remove.ask"] = "{0} 를 제거할까?",          // {0} = KSH Note
        ["client.busy"] = "작업이 끝나면 닫을 수 있음",
    };

    // 대사가 빼도 되는 자리 (나머지는 원래 글자의 {n} 을 모두 담아야 함: 숫자·시각을 잃지 않게. 테스트가 확인)
    internal static readonly Dictionary<string, int[]> Optional = new()
    {
        ["note.hidden.title"] = new[] { 0 },   // 앱 이름 대신 캐릭터 이름으로 말해도 됨
    };

    // ---------- 캐릭터 대사 ----------
    internal static readonly Dictionary<string, Dictionary<string, string>> Lines = new()
    {
        ["mion"] = Mion(),
        ["rena"] = Rena(),
        ["rika"] = Rika(),
        ["hanyu"] = Hanyu(),
        ["satoko"] = Satoko(),
        ["nina"] = Nina(),
        ["momoka"] = Momoka(),
        ["subaru"] = Subaru(),
        ["tomo"] = Tomo(),
        ["rupa"] = Rupa(),
    };

    public static IEnumerable<string> Keys => PlainLines.Keys;

    // ---------- v3.3: 키 하나에 원래 글 + 열 명 대사를 같이 적는 표 (Voice.Source.cs, Voice.Apps.cs) ----------
    // 이름 붙인 인자라서 한 명이라도 빠뜨리면 컴파일이 안 됨. 위 v3.2 표(캐릭터마다 한 덩어리)는 그대로 둠
    // must: 대사에 꼭 남아야 하는 경고 낱말 ("되돌릴 수 없" 처럼, | 로 여럿 중 하나, & 로 묶으면 묶음마다 다 있어야 함). 테스트가 확인
    internal readonly record struct Entry(string Key, string Plain, string[] Voices, string? Must);

    private static Entry E(string key, string plain,
        string mion, string rena, string rika, string hanyu, string satoko,
        string nina, string momoka, string subaru, string tomo, string rupa, string? must = null)
        => new(key, plain, new[] { mion, rena, rika, hanyu, satoko, nina, momoka, subaru, tomo, rupa }, must);

    internal static readonly Dictionary<string, string> Must = new();

    // 필드 초기화(위 v3.2 표)가 다 끝난 뒤에 v3.3 표를 합침. 같은 키가 두 번 있으면 Add 가 바로 터짐 (테스트에서 걸림)
    static KshVoice()
    {
        foreach (var e in SourceEntries().Concat(AppEntries()).Concat(MahjongEntries()))   // v3.6: MahjongEntries 추가 (원래: Source + App)
        {
            PlainLines.Add(e.Key, e.Plain);
            for (int i = 0; i < Characters.Count; i++) Lines[Characters[i]].Add(e.Key, e.Voices[i]);
            if (e.Must != null) Must[e.Key] = e.Must;
        }
    }

    // {0} {1} ... 자리 번호 (테스트용)
    internal static IReadOnlySet<int> Slots(string text)
        => Regex.Matches(text, @"\{(\d+)\}").Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).ToHashSet();
}
