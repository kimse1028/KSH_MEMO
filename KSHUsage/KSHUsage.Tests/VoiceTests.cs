using System.Text.RegularExpressions;
using Ksh.Themes;

namespace KshUsage.Tests;

// 캐릭터 말투 (Shared/Voice) 점검: 네 앱이 같이 쓰는 대사표라 여기(컨테이너에서도 도는 테스트)에서 한 번에 봄
//  - 캐릭터 10명이 모든 키를 다 가짐 (빠지면 그 캐릭터만 원래 글자로 튐)
//  - 숫자·시각 자리({0} {1})를 잃지 않음
//  - 화면 자리에 들어가는 길이 (위젯 요약 한 줄, 아래 오류 줄 ...)
//  - 앱 코드가 부르는 키가 다 있음 (오타면 키 이름이 그대로 화면에 뜸)
public class VoiceTests
{
    [Fact]
    public void EveryCharacterHasEveryLine()
    {
        Assert.Equal(10, KshVoice.Characters.Count);
        foreach (var character in KshVoice.Characters)
        {
            var lines = KshVoice.Lines[character];
            var missing = KshVoice.PlainLines.Keys.Except(lines.Keys).ToList();
            var extra = lines.Keys.Except(KshVoice.PlainLines.Keys).ToList();
            Assert.True(missing.Count == 0, $"{character} 에 없는 대사: {string.Join(", ", missing)}");
            Assert.True(extra.Count == 0, $"{character} 에 원래 글자가 없는 키: {string.Join(", ", extra)}");
            Assert.All(lines, kv => Assert.False(string.IsNullOrWhiteSpace(kv.Value), $"{character} {kv.Key} 비어 있음"));
        }
    }

    [Fact]
    public void LinesKeepTheFacts()
    {
        foreach (var character in KshVoice.Characters)
        foreach (var (key, line) in KshVoice.Lines[character])
        {
            var plain = KshVoice.Slots(KshVoice.PlainLines[key]);
            var voiced = KshVoice.Slots(line);
            Assert.True(voiced.IsSubsetOf(plain), $"{character} {key}: 원래 글자에 없는 자리 {{n}} 를 씀 -> {line}");
            var optional = KshVoice.Optional.TryGetValue(key, out var o) ? o.ToHashSet() : new HashSet<int>();
            var lost = plain.Except(voiced).Except(optional).ToList();
            Assert.True(lost.Count == 0, $"{character} {key}: {{{string.Join(",", lost)}}} 를 빠뜨림 -> {line}");
            // 중괄호는 자리 표시에만 (string.Format 이 깨지지 않게)
            Assert.Equal(Regex.Matches(line, @"\{\d+\}").Count * 2, line.Count(c => c is '{' or '}'));
        }
    }

    // 화면에 실제로 들어갈 예시 값 (가장 긴 쪽으로)
    private static readonly Dictionary<string, object[]> SampleArgs = new()
    {
        ["oops"] = new object[] { "Branch를 바꾸지 못함" },
        ["update.title"] = new object[] { "KSH Source 3.2.0" },
        ["usage.ok.detail"] = new object[] { "12월 24일" },
        ["usage.tight.title"] = new object[] { "이번 주" },
        ["usage.tight.detail"] = new object[] { "내일 오전 12:00" },
        ["usage.maxed.title"] = new object[] { "이번 주" },
        ["usage.maxed.detail"] = new object[] { "내일 오전 12:00", "3시간 44분" },
        ["usage.alert.warn"] = new object[] { "내일 오전 2:00 초기화 · 3시간 44분 남음" },
        ["usage.alert.danger"] = new object[] { "내일 오전 2:00 초기화 · 3시간 44분 남음" },
        ["note.allDone"] = new object[] { 12 },
        ["note.undo"] = new object[] { "회의 자료 정리하고 메일…" },
        ["note.tray.allDone"] = new object[] { 12 },
        ["note.tray.left"] = new object[] { 12 },
        ["note.hidden.title"] = new object[] { "KSH Note" },
        ["source.conflict"] = new object[] { 12 },
        ["source.branch"] = new object[] { "feature/login" },
        ["source.pr.made"] = new object[] { "Draft PR", 123 },
        ["source.pr.merged"] = new object[] { 123 },
        ["source.pr.approved"] = new object[] { 123 },
        ["source.newCommits"] = new object[] { "origin/main", 12 },
        ["source.abort"] = new object[] { "Cherry-pick" },
        ["client.remove.ask"] = new object[] { "KSH Source" },
    };

    // 자리 너비 (한글 한 글자 = 1). 키 앞부분이 맞는 가장 긴 규칙을 씀
    //  위젯 요약 큰 글자 17pt 한 줄 ~310px / 설명 12pt 한 줄 (CI 캡처: 25.5 넘으면 "요" 한 글자만 다음 줄로 넘어가서 한 줄로 맞춤)
    //  아래 오류 줄 11pt ~258px (오른쪽 [다시]) / Source 알림 제목 13pt 한 줄 ~22 (넘으면 끝 글자만 넘어감)
    private static readonly (string Prefix, double Max)[] Room =
    {
        ("usage.ok.title", 17), ("usage.tight.title", 17), ("usage.maxed.title", 17), ("usage.loading.title", 17), ("usage.failed.title", 17),
        ("usage.ok.detail", 25.3), ("usage.tight.detail", 25.3), ("usage.maxed.detail", 25.3), ("usage.loading.detail", 25.3), ("usage.failed.detail", 25.3),
        ("usage.err.", 21.5),
        ("usage.login.", 40), ("usage.alert.", 60),
        ("note.empty", 34), ("note.allDone", 30), ("note.undo", 34), ("note.tray.", 28), ("note.hidden.", 40), ("note.search.", 30),
        ("source.welcome.", 34), ("source.clean", 30), ("source.", 21.5),
        ("client.hello", 50), ("client.feed.", 60), ("client.remove.", 22), ("client.busy", 22),
        ("sample", 44), ("oops", 34), ("update.", 21.5),
    };

    [Fact]
    public void LinesFitTheirPlace()
    {
        foreach (var character in KshVoice.Characters)
        foreach (var (key, _) in KshVoice.Lines[character])
        {
            var max = Room.Where(r => key.StartsWith(r.Prefix, StringComparison.Ordinal)).OrderByDescending(r => r.Prefix.Length).First().Max;
            var args = SampleArgs.TryGetValue(key, out var a) ? a : Array.Empty<object>();
            var text = KshVoice.Line(character, key, args);
            Assert.True(Width(text) <= max, $"{character} {key}: 너비 {Width(text):0.0} > {max} -> {text}");
        }
    }

    // 맑은 고딕 기준 대략: 한글·기호 1, 영문·숫자 0.55, 빈칸 0.3, 문장부호 0.35
    private static double Width(string text) => text.Sum(c => c switch
    {
        ' ' => 0.3,
        '.' or ',' or '\'' or '!' or '?' or ':' or '·' or '(' or ')' or '#' or '/' => 0.35,
        _ when c < 128 => 0.55,
        _ => 1.0,
    });

    [Fact]
    public void SayFollowsSwitchAndCharacter()
    {
        try
        {
            KshVoice.Use("rena", enabled: true);
            Assert.Equal("순조로워~", KshVoice.Say("usage.ok.title"));
            Assert.Equal("하우… Push 실패", KshVoice.Say("oops", "Push 실패"));
            Assert.Equal("이번 주 한도 끝? 거짓말이야!", KshVoice.Say("usage.maxed.title", "이번 주"));

            KshVoice.Use("tomo", enabled: true);
            Assert.Equal("오늘 남은 일 3개. 빨리 해", KshVoice.Say("note.tray.left", 3));

            KshVoice.Use("tomo", enabled: false);
            Assert.Equal("순조로움", KshVoice.Say("usage.ok.title"));
            Assert.Null(KshVoice.SayOrNull("source.push"));
            Assert.Equal("Push 실패", KshVoice.Say("oops", "Push 실패"));

            // 모르는 캐릭터면 지금 캐릭터 그대로
            KshVoice.Use("nobody", enabled: true);
            Assert.Equal("tomo", KshVoice.Character);

            // 뒤쪽 자리가 비면 끝 빈칸은 정리
            KshVoice.Use("mion", enabled: true);
            Assert.Equal("75% 넘었어! 슬슬 조절하자고.", KshVoice.Say("usage.alert.warn", ""));
        }
        finally
        {
            KshVoice.Use("mion", enabled: true);
        }
    }

    [Fact]
    public void ChangedFiresOnlyOnChange()
    {
        int fired = 0;
        void Count() => fired++;
        KshVoice.Changed += Count;
        try
        {
            KshVoice.Use("mion", true);
            KshVoice.Use("nina", true);
            KshVoice.Use("nina", true);
            KshVoice.Use("nina", false);
            Assert.Equal(2, fired);
        }
        finally
        {
            KshVoice.Changed -= Count;
            KshVoice.Use("mion", true);
        }
    }

    // 앱 코드가 부르는 키가 대사표에 다 있는지 (Say("...") / SayOrNull("...") / Line(x, "...") / Sample)
    // 키를 조건으로 고르는 곳(Say(danger ? "a" : "b"))도 있어서: 부르는 줄 안의 "앱.무엇" 글자를 전부 키로 봄
    [Fact]
    public void AppsAskOnlyForKnownLines()
    {
        var root = RepoRoot();
        var folders = new[] { "StickyTodo", "HinamizawaGit", "KSHUsage", "KSHClient" };
        var call = new Regex(@"KshVoice\.(?:Say|SayOrNull|Plain|Line)\(([^;]*)");
        var key = new Regex(@"""((?:usage|note|source|client)\.[A-Za-z.]+|oops|update\.title)""");
        var used = new HashSet<string>();
        foreach (var folder in folders)
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.cs", SearchOption.AllDirectories))
        {
            var sep = Path.DirectorySeparatorChar;
            if (file.Contains($"{sep}obj{sep}") || file.Contains($"{sep}bin{sep}") || file.Contains($".Tests{sep}")) continue;
            foreach (Match m in call.Matches(File.ReadAllText(file)))
            foreach (Match k in key.Matches(m.Groups[1].Value))
                used.Add(k.Groups[1].Value);
        }
        Assert.NotEmpty(used);
        var unknown = used.Where(k => !KshVoice.PlainLines.ContainsKey(k)).ToList();
        Assert.True(unknown.Count == 0, "대사표에 없는 키: " + string.Join(", ", unknown));
        // 대사표에만 있고 아무도 안 부르는 키도 알려 줌 (sample 은 KshVoice.Sample 로 부름)
        var unused = KshVoice.PlainLines.Keys.Where(k => k != "sample" && !used.Contains(k)).ToList();
        Assert.True(unused.Count == 0, "아무 앱도 안 쓰는 키: " + string.Join(", ", unused));
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "KSH.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("KSH.slnx 를 못 찾음");
    }
}
