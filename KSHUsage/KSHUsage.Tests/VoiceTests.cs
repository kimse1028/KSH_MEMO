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
        // v3.3
        ["source.git.old"] = new object[] { "2.20.1" },
        ["source.git.oldText"] = new object[] { "2.31.0" },
        ["source.saved"] = new object[] { "App.xaml.cs" },
        ["source.fileSolved"] = new object[] { "App.xaml.cs" },
        ["source.host.signedIn"] = new object[] { "Bitbucket" },
        ["source.detached"] = new object[] { "PR 을 만들" },
        ["source.failed"] = new object[] { "Cherry-pick" },
        ["source.couldnt"] = new object[] { "Branch를 바꾸지" },
        ["source.deleted"] = new object[] { "Tag v3.3.0" },
        ["source.tag.made"] = new object[] { "v3.3.0" },
        ["source.tag.pushed"] = new object[] { "v3.3.0" },
        ["source.pr.unapproved"] = new object[] { 123 },
        ["source.diverged"] = new object[] { "main" },
        ["source.hint.prNone"] = new object[] { "Pull Request" },
        ["source.hint.remain"] = new object[] { 12 },
        ["note.hidden.body"] = new object[] { "사토코" },
        ["usage.login.other"] = new object[] { "HTTP 500" },
        ["client.card.download"] = new object[] { "12.3 MB / 45.6 MB" },
        ["client.card.updating"] = new object[] { "3.3.0" },
        ["client.card.installing"] = new object[] { "3.3.0" },
        ["client.card.removing"] = new object[] { "KSH Source" },
        ["client.card.installFailed"] = new object[] { "설치 프로그램 오류 (코드 5)" },
        ["client.card.updateFailed"] = new object[] { "설치 프로그램 오류 (코드 5)" },
        ["client.card.removeFailed"] = new object[] { "설치 프로그램 오류 (코드 5)" },
        ["client.card.removeCode"] = new object[] { 1603 },
        ["client.card.openFailed"] = new object[] { "설치 프로그램 오류 (코드 5)" },
        ["client.theme.live"] = new object[] { "KSH Source" },
        ["client.theme.later"] = new object[] { "KSH Source" },
        ["client.theme.applied"] = new object[] { "KSH Source" },
        ["client.opt.desktop"] = new object[] { "KSH Source" },
        // v3.6
        ["mahjong.levelUp"] = new object[] { "밀기·접기", 4 },
        ["mahjong.levelDown"] = new object[] { "밀기·접기", 1 },
    };

    // 위에 없는 자리는 이 값으로 채움 (긴 문장이 들어가는 곳: 확인 창 본문, 알림 설명 ...)
    private static object[] Args(string key)
    {
        if (SampleArgs.TryGetValue(key, out var a)) return a;
        int n = KshVoice.Slots(KshVoice.PlainLines[key]).DefaultIfEmpty(-1).Max() + 1;
        return Enumerable.Repeat<object>("feature/login", n).ToArray();
    }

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
        // v3.3 (두 줄 글은 줄마다 잼)
        //  Source: 알림 설명 줄·확인 창 본문·git 오류 풀이는 감싸서 여러 줄, 확인 창 질문은 시트 제목 한 줄, 빈 화면은 가운데 몇 줄
        //  첫 화면 git 안내 카드: 본문 12.5pt 폭 ~465px 한 줄 ~37 (두 줄 74, 경로 줄 따로), 아래 깜빡이 줄 11.5pt 한 줄
        ("source.git.needText", 76), ("source.git.oldText", 76), ("source.git.brokenText", 37), ("source.git.watch", 40),
        //  v3.3.1 빈 화면 한 줄: 바뀐 내용 칸 ~366px 12pt (한 줄, 가운데), History 아래 칸 ~383px, 왼쪽 목록 안내는 11pt 감쌈, 충돌 칸 안내는 잘림
        ("source.hint.noChanges", 28), ("source.hint.diff", 28), ("source.hint.noCommits", 60), ("source.hint.commitPick", 30), ("source.hint.workingRow", 30),
        ("source.hint.noRemote", 37), ("source.hint.prLoginSide", 37), ("source.hint.prError", 14), ("source.hint.mergeHint", 21),
        ("source.hint.mergeOnly", 30), ("source.hint.noFiles", 30), ("source.hint.binary", 34), ("source.hint.noContent", 34),
        ("source.hint.noPreview", 30), ("source.hint.nothingToSend", 36), ("source.hint.conflict", 70),
        ("source.tip.", 70), ("source.msg.", 120), ("source.ask.", 24), ("source.hint.", 45), ("source.hint.stagedEmpty", 22), ("source.why.", 95),
        ("note.hidden.body", 120), ("note.search.placeholder", 20), ("note.set.", 40), ("note.set.sub", 20),
        //  Usage 카드 폭 372: 로그인 안내 12pt 한 줄 ~26, 아래 11pt ~28, 설정 설명 11pt 한 줄 (오른쪽 스위치) ~23, 막대 아래 11pt
        ("usage.login.intro", 25), ("usage.login.privacy", 27), ("usage.loginWindow.", 40), ("usage.row.", 24), ("usage.set.", 22), ("usage.update.", 60),
        //  Client 카드 상태 줄 12pt 한 줄 ~19.9 (CI 캡처 12-error 에서 잼. v3.6 카드 네 장부터 폭 213px 이라 넘치면 둘째 줄로 감쌈), 시트 설명은 감싸서 여러 줄
        ("client.card.", 19.9), ("client.err.", 13), ("client.install.", 60), ("client.theme.", 40), ("client.settings.", 70), ("client.dark", 40),
        ("client.remove.note", 60), ("client.data.", 60), ("client.opt.", 40), ("client.self.", 60), ("client.busy.detail", 40),
        //  v3.3.1 마지막 훑기 (캡처 10b·10f·14·09a4·12b 에서 잼). 감싸는 글은 여러 줄이라 넉넉히, 한 줄 글은 원래 자리만큼
        //   로그인 상자·설정 설명·PR Merge 고르는 법·Merge 방식 카드는 감쌈 / 창 아래 입력 확인 줄 12pt 한 줄 ~35 (긴 것만 두 줄)
        //   Pull 창 Merge·Rebase 한 줄은 잘림 (원래 글 + 2 까지) / Merge·Reset 고르기 설명 11pt 한 줄 ~36.8
        ("source.auth.", 260), ("source.auth.why", 70), ("source.auth.need", 34), ("source.auth.retry", 34),
        ("source.err.", 34), ("source.err.notMerged", 70), ("source.err.nothing", 70), ("source.err.rejected", 80), ("source.err.folderUsed", 80),
        ("source.sheet.", 130), ("source.sheet.push", 43), ("source.sheet.bodyHint", 43), ("source.sheet.squashHint", 40),
        ("source.sheet.pullMerge", 38.5), ("source.sheet.pullRebase", 31), ("source.sheet.merge", 36), ("source.sheet.reset", 36),
        ("source.check.", 90), ("source.guide.", 120), ("source.mergeKind.", 80), ("source.hint.prStale", 60), ("source.hint.prLoginTalk", 50),
        ("source.kind.", 60), ("source.hint.tooLong", 80), ("source.hint.timelineMore", 60),
        ("source.set.", 130), ("source.set.noPlink", 60), ("source.set.gitMissing", 60),
        //  v3.6 KSH Mahjong (캡처에서 잼): 인사 15pt ~640px, 정답 한마디 20pt ~420px 한 줄, 결과 16pt 400px (두 줄까지), 설정 설명 12pt
        ("mahjong.hello", 40), ("mahjong.", 20), ("mahjong.preparing", 30), ("mahjong.done.", 32), ("mahjong.level", 36), ("mahjong.set.", 40), ("mahjong.set.time", 24),
        //  v3.7 대국: 끝 화면 16pt 400px (두 줄까지), 설정 설명 12pt 한 줄 (오른쪽 단추)
        ("mahjong.match.", 32), ("mahjong.set.length", 26), ("mahjong.set.coach", 26),
    };

    [Fact]
    public void LinesFitTheirPlace()
    {
        var bad = new List<string>();
        foreach (var character in KshVoice.Characters)
        foreach (var (key, _) in KshVoice.Lines[character])
        {
            var room = Room.Where(r => key.StartsWith(r.Prefix, StringComparison.Ordinal)).OrderByDescending(r => r.Prefix.Length).First().Max;
            var args = Args(key);
            // 원래 글자가 예시 값 때문에 이미 자리를 넘으면 (긴 파일 이름 ...) 원래 글자 + 2 까지만.
            // Client 카드 줄은 한 줄이라 원래 글자보다 길면 끝(오류 코드)이 잘림 -> 원래 글자까지만
            var plain = KshVoice.Plain(key, args).Split('\n').Max(Width);
            var max = plain > room ? plain + (key.StartsWith("client.card.", StringComparison.Ordinal) ? 0 : 2) : room;
            foreach (var line in KshVoice.Line(character, key, args).Split('\n'))
                if (Width(line) > max) bad.Add($"{character} {key}: 너비 {Width(line):0.0} > {max:0.0} -> {line}");
        }
        // 하나씩 고치다 다시 돌리지 않게 넘치는 줄을 한 번에 다 보여 줌
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // 맑은 고딕 기준 대략: 한글·기호 1, 영문·숫자 0.55, 빈칸 0.3, 문장부호 0.35
    // 감싸는 글 (Source 확인 창 본문, 알림 설명): 끝 줄에 "요…" 같은 한두 글자만 넘어가면 보기 싫음 (CI 캡처 15d 에서 봄).
    // 한 줄 너비는 캡처에서 잼: 확인 창 460 (본문 412px, 13pt 한 칸 ~12.9px) ~31.6, Clone 창 520 ~36.3, 알림 380 (본문 ~310px, 12pt ~11.6px) ~27
    private static readonly (string Prefix, double Line)[] Wraps =
    {
        ("source.msg.", 31.6), ("source.msg.clone", 36.3), ("source.tip.", 27), ("source.why.", 27),
        ("source.git.needText", 37), ("source.git.oldText", 37),
        //  왼쪽 목록 안내 11pt (폭 ~204px) ~19, 충돌 카드 안내 12pt ~29
        ("source.hint.noRemote", 19), ("source.hint.prLoginSide", 19), ("source.hint.conflict", 29),
        //  v3.3.1 마지막 훑기: 로그인 창 500 토큰 상자 12pt (424px) ~36.5, 창 아래 입력 확인 줄 ~35.5, PR Merge 상태 12.5pt (528px) ~40.6,
        //  Merge 방식 카드 11.5pt ~31 (캡처 10f 줄바꿈), 충돌 카드 종류 줄 13pt (~300px) ~23, 푸는 법 창 520 12pt ~40.7, Merge·Reset 고르기 11pt ~36.8
        //  설정 설명 11pt: 스위치 줄 ~40, 자동 Fetch 줄(오른쪽 칸 버튼) ~26, 테마 아래 글 ~48, git 위치 줄 ~34 (캡처 14 줄바꿈). SSH 줄은 plink 경로가 붙어서 안 봄
        ("source.auth.", 36.5), ("source.err.", 35.5), ("source.check.", 40.6), ("source.mergeKind.", 31), ("source.kind.", 23),
        ("source.sheet.help", 40.7), ("source.sheet.merge", 36.8), ("source.sheet.reset", 36.8),
        ("source.set.", 38.5),   /* 원래 40: CI 캡처 14-settings 에서 스위치 줄은 38.5 쯤에서 넘어감 */ ("source.set.autoFetch", 26), ("source.set.ssh", 200), ("source.set.noPlink", 200), ("source.set.theme", 48), ("source.set.gitMissing", 34),
    };

    [Fact]
    public void WrappedLinesDoNotLeaveOneWordBehind()
    {
        var bad = new List<string>();
        foreach (var character in KshVoice.Characters)
        foreach (var (key, _) in KshVoice.Lines[character])
        {
            var wrap = Wraps.Where(r => key.StartsWith(r.Prefix, StringComparison.Ordinal)).OrderByDescending(r => r.Prefix.Length).FirstOrDefault();
            // {0} 이 들어가는 글은 이름 길이에 따라 감기는 곳이 달라서 못 맞춤 -> 고정 글만 봄
            if (wrap.Prefix == null || KshVoice.Line(character, key).Contains('{')) continue;
            foreach (var line in KshVoice.Line(character, key, Args(key)).Split('\n'))
            {
                // 너비 셈이 어림이라 넉넉히: 끝 줄은 4 이상, 한 줄 글은 끝에서 0.8 안쪽 (딱 차면 실제로는 넘어갈 수 있음)
                var last = LastLine(line, wrap.Line);
                if (last != null && Width(last) < 4) bad.Add($"{character} {key}: 끝 줄 \"{last}\" -> {line}");
                else if (last == null && Width(line) > wrap.Line - 0.8) bad.Add($"{character} {key}: 한 줄 꽉 참 {Width(line):0.0} -> {line}");
            }
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    // WPF 처럼 감쌈: 한글은 글자 사이에서, 영어·숫자는 낱말째, 문장 부호는 앞 글자에 붙음. 한 줄이면 null
    private static string? LastLine(string text, double room)
    {
        var parts = Regex.Matches(text, @"[A-Za-z0-9_\-]+[.,!?:)…~]*|\s+|.[.,!?:)…~]*").Select(m => m.Value).ToList();
        var lines = new List<string>();
        var current = "";
        foreach (var part in parts)
        {
            if (Width((current + part).TrimEnd()) > room && current.Trim().Length > 0)
            {
                lines.Add(current);
                current = part.TrimStart();
            }
            else current += part;
        }
        lines.Add(current);
        return lines.Count > 1 ? lines[^1].Trim() : null;
    }

    private static double Width(string text) => text.Sum(c => c switch
    {
        ' ' => 0.3,
        '.' or ',' or '\'' or '!' or '?' or ':' or '·' or '(' or ')' or '#' or '/' => 0.35,
        _ when c < 128 => 0.55,
        _ => 1.0,
    });

    // 위험한 확인 창·안심시키는 말은 말투가 바뀌어도 경고 낱말이 남아야 함 ("되돌릴 수 없", "사라" ...). | 는 그중 하나
    [Fact]
    public void WarningsSurvive()
    {
        Assert.NotEmpty(KshVoice.Must);
        // v3.3.1: & 로 묶은 낱말은 다 있어야 함 (토큰 만드는 길처럼 하나라도 빠지면 안 되는 것). 원래: must.Split('|') 하나만
        foreach (var (key, must) in KshVoice.Must)
        foreach (var group in must.Split('&'))
        {
            var words = group.Split('|');
            Assert.True(words.Any(KshVoice.PlainLines[key].Contains), $"원래 글자 {key} 에 {group} 없음");
            foreach (var character in KshVoice.Characters)
            {
                var line = KshVoice.Lines[character][key];
                Assert.True(words.Any(line.Contains), $"{character} {key}: 경고 낱말 '{group}' 가 빠짐 -> {line}");
            }
        }
    }

    // 같은 키를 두 캐릭터가 똑같이 말하면 재미가 줄어듦 -> 한 키에서 똑같은 대사는 최대 둘까지
    [Fact]
    public void CharactersSoundDifferent()
    {
        var bad = new List<string>();
        foreach (var key in KshVoice.PlainLines.Keys.Where(k => k != "sample"))
        foreach (var g in KshVoice.Characters.GroupBy(c => KshVoice.Lines[c][key]).Where(g => g.Count() > 2))
            bad.Add($"{key}: {string.Join(",", g)} = {g.Key}");
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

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
        var folders = new[] { "StickyTodo", "HinamizawaGit", "KSHUsage", "KSHClient", "KSHNote", "KSHSource", "KSHClient.Avalonia", "KSHMahjong" };   // KSHMahjong = 3.6. KSHNote = Mac 판 KSH Note (3.4), KSHSource·KSHClient.Avalonia = Mac 판 (3.5). 원래: 앞의 다섯
        var call = new Regex(@"KshVoice\.(?:Say|SayOrNull|Plain|Line)\(([^;]*)");
        var key = new Regex(@"""((?:usage|note|source|client|mahjong)\.[A-Za-z.]+|oops|update\.title)""");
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
