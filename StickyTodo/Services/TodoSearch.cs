using System.Globalization;
using System.Text;
using StickyTodo.Models;

namespace StickyTodo.Services;

// 검색 결과 한 건
public sealed class SearchHit
{
    public required TodoItem Item { get; init; }
    public DateOnly Date { get; init; }                            // 저장된 날짜 (누르면 이 날짜 패널로)
    public int Order { get; init; }                                // 그 날짜 안에서의 순서
    public List<(int Start, int Length)> TitleMarks { get; } = new();
    public string? Snippet { get; set; }                           // 메모 한 줄 (찾은 줄, 없으면 첫 줄)
    public List<(int Start, int Length)> SnippetMarks { get; } = new();
}

// 할 일 검색 (v2.4). "어떻게 쳐도 걸리게"가 목표
//  - 어디서: 제목, 메모, 날짜(만든 날·시작·종료·기록), 상태(대기/작업중/종료)
//  - 여러 단어: 띄어 쓰면 모두 들어간 것만 (순서 상관없음). "-단어" 는 빼기, "따옴표" 는 한 덩어리
//  - 띄어쓰기, 대소문자, 기호(. - / + 등) 무시: "ntp시간" = "NTP 시간", "169120" = "169.120"
//  - 초성: "ㅅㄱ" -> 시간, 섞어도 됨 "ntp ㅅㄱ"
//  - 치는 중인 글자: "시가" -> 시간 (마지막 글자 받침/겹모음 덜 친 상태)
//  - 한/영 안 바꾸고 친 것: "tlrks" -> 시간, "ㅜ세" -> ntp
//  - 날짜: 12/10, 1210, 2026-12-10, 12월, 10일, 12월 10일, 2026년, 수요일, 오늘, 어제
//  - 상태: 대기, 작업중(진행중), 종료(완료, 끝), 메모(메모 있는 것)
// 결과는 최근 날짜부터. 검색어가 없으면 전체 기록
public static class TodoSearch
{
    public const int Limit = 200;   // 화면에 그리는 최대 개수

    public static List<SearchHit> Run(AppData data, string query, DateOnly today, out int total)
    {
        var terms = Parse(query);
        var hits = new List<SearchHit>();

        foreach (var (key, note) in data.Days)
        {
            if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", out var date)) continue;
            for (int i = 0; i < note.Items.Count; i++)
            {
                var item = note.Items[i];
                if (string.IsNullOrWhiteSpace(item.Title)) continue;
                if (!Accept(item, date, today, terms)) continue;
                hits.Add(MakeHit(item, date, i, terms));
            }
        }

        total = hits.Count;
        return hits.OrderByDescending(h => h.Date).ThenBy(h => h.Order).Take(Limit).ToList();
    }

    public static bool IsEmptyQuery(string query) => Parse(query).Count == 0;

    // ---------- 검색어 나누기 ----------

    private sealed record Term(string Norm, string? Alt, bool Exclude);

    private static List<Term> Parse(string query)
    {
        var terms = new List<Term>();
        int i = 0;
        while (i < query.Length)
        {
            if (char.IsWhiteSpace(query[i])) { i++; continue; }

            bool exclude = false;
            if (query[i] == '-' && i + 1 < query.Length && !char.IsWhiteSpace(query[i + 1]))
            {
                exclude = true;
                i++;
            }

            string raw;
            if (query[i] == '"')
            {
                int end = query.IndexOf('"', i + 1);
                if (end < 0) end = query.Length;
                raw = query[(i + 1)..end];
                i = end + 1;
            }
            else
            {
                int start = i;
                while (i < query.Length && !char.IsWhiteSpace(query[i])) i++;
                raw = query[start..i];
            }

            var norm = Normalize(raw);
            if (norm.Length == 0) continue;
            var alt = LayoutAlt(raw);
            terms.Add(new Term(norm, alt != null && alt != norm ? alt : null, exclude));
        }
        return terms;
    }

    // 소문자 + 공백/기호 뺌. 기호만 친 경우("+")는 기호 그대로
    private static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
            if (!Ignorable(c)) sb.Append(char.ToLowerInvariant(c));
        if (sb.Length > 0) return sb.ToString();
        foreach (char c in s)
            if (!char.IsWhiteSpace(c)) sb.Append(char.ToLowerInvariant(c));
        return sb.ToString();
    }

    private static bool Ignorable(char c)
        => char.IsWhiteSpace(c) || char.IsPunctuation(c) || char.IsSymbol(c);

    // ---------- 한 건 판정 ----------

    private static bool Accept(TodoItem item, DateOnly origin, DateOnly today, List<Term> terms)
    {
        if (terms.Count == 0) return true;
        List<string>? meta = null;
        foreach (var term in terms)
        {
            bool hit = MatchesText(item, term.Norm) || (term.Alt != null && MatchesText(item, term.Alt));
            if (!hit)
            {
                meta ??= MetaWords(item, origin, today);
                hit = MatchesMeta(meta, term);
            }
            if (hit == term.Exclude) return false;
        }
        return true;
    }

    private static bool MatchesText(TodoItem item, string term)
        => Find(item.Title, term, 0).Start >= 0 || (item.Memo.Length > 0 && Find(item.Memo, term, 0).Start >= 0);

    // 날짜/상태 낱말: 숫자만 친 건 숫자 날짜와 똑같을 때만 (IP 같은 숫자가 날짜에 걸리지 않게),
    // 나머지는 낱말 앞부분부터 맞을 때 ("2월"이 "12월"에 걸리지 않게)
    private static bool MatchesMeta(List<string> meta, Term term)
    {
        foreach (var t in term.Alt == null ? new[] { term.Norm } : new[] { term.Norm, term.Alt! })
        {
            bool digits = t.All(char.IsAsciiDigit);
            foreach (var word in meta)
            {
                if (digits)
                {
                    if (word == t) return true;
                    continue;
                }
                for (int s = 0; s < word.Length; s++)
                {
                    if (s > 0 && char.IsAsciiDigit(word[s - 1]) && char.IsAsciiDigit(word[s])) continue;
                    if (MatchAt(word, s, t, skip: false, out _)) return true;
                }
            }
        }
        return false;
    }

    private static List<string> MetaWords(TodoItem item, DateOnly origin, DateOnly today)
    {
        var words = new List<string>();
        var dates = new HashSet<DateOnly> { origin, DateOnly.FromDateTime(item.CreatedAt) };
        if (item.StartedAt is { } s) dates.Add(DateOnly.FromDateTime(s));
        if (item.DoneAt is { } d) dates.Add(DateOnly.FromDateTime(d));
        foreach (var log in item.Log) dates.Add(DateOnly.FromDateTime(log.Time));

        var ko = CultureInfo.GetCultureInfo("ko-KR");
        foreach (var date in dates)
        {
            words.Add(date.ToString("MMdd", CultureInfo.InvariantCulture));             // 1210 (12/10, 12.10)
            words.Add($"{date.Month}{date.Day}");                                       // 35 (3/5)
            words.Add($"{date.Month}{date.Day:00}");                                    // 305 (3/05)
            words.Add($"{date.Month:00}{date.Day}");                                    // 035 (03/5)
            words.Add(date.ToString("yyyyMMdd", CultureInfo.InvariantCulture));         // 20261210
            words.Add(date.ToString("yyMMdd", CultureInfo.InvariantCulture));           // 261210
            words.Add(date.ToString("yyyyMM", CultureInfo.InvariantCulture));           // 202612
            words.Add(date.Year.ToString(CultureInfo.InvariantCulture));                // 2026
            words.Add($"{date.Year}년{date.Month}월{date.Day}일");                      // 2026년12월10일
            words.Add($"{date.Month}월{date.Day}일");                                   // 12월10일, 12월, 10일
            words.Add(date.ToString("dddd", ko));                                      // 수요일
            if (date == today) words.Add("오늘");
            if (date == today.AddDays(-1)) words.Add("어제");
        }

        words.AddRange(item.Status switch
        {
            TodoStatus.InProgress => new[] { "작업중", "진행중", "시작" },
            TodoStatus.Done => new[] { "종료", "완료", "끝", "끝남" },
            TodoStatus.Hold => new[] { "홀드", "보류", "hold", "멈춤", "중단" },   // v2.7
            _ => new[] { "대기", "할일" }
        });
        if (item.HasMemo) words.Add("메모");
        return words;
    }

    // ---------- 표시용 (찾은 글자 노랗게) ----------

    private static SearchHit MakeHit(TodoItem item, DateOnly date, int order, List<Term> terms)
    {
        var hit = new SearchHit { Item = item, Date = date, Order = order };
        var marking = terms.Where(t => !t.Exclude)
                           .SelectMany(t => t.Alt == null ? new[] { t.Norm } : new[] { t.Norm, t.Alt! })
                           .ToList();

        foreach (var t in marking) hit.TitleMarks.AddRange(FindAll(item.Title, t));

        var lines = item.Memo.Replace("\r", "").Split('\n')
                        .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
        if (lines.Count == 0) return hit;

        foreach (var line in lines)
        {
            var marks = marking.SelectMany(t => FindAll(line, t)).ToList();
            if (marks.Count == 0) continue;
            hit.Snippet = line;
            hit.SnippetMarks.AddRange(marks);
            return hit;
        }
        hit.Snippet = lines[0];   // 메모에서 찾은 건 아니어도 첫 줄은 보여줌 (무슨 일이었는지)
        return hit;
    }

    public static List<(int Start, int Length)> FindAll(string text, string term)
    {
        var list = new List<(int, int)>();
        int from = 0;
        while (from < text.Length)
        {
            var (start, end) = Find(text, term, from);
            if (start < 0) break;
            list.Add((start, end - start));
            from = end;
        }
        return list;
    }

    // text 의 from 부터 term 이 처음 걸리는 곳 (못 찾으면 Start = -1). 공백·기호는 건너뛰며 비교
    private static (int Start, int End) Find(string text, string term, int from)
    {
        if (term.Length == 0) return (-1, -1);
        for (int s = from; s < text.Length; s++)
        {
            if (Ignorable(text[s]) && char.ToLowerInvariant(text[s]) != term[0]) continue;
            if (MatchAt(text, s, term, skip: true, out int end)) return (s, end);
        }
        return (-1, -1);
    }

    private static bool MatchAt(string text, int start, string term, bool skip, out int end)
    {
        int ti = start;
        end = start;
        for (int qi = 0; qi < term.Length; qi++)
        {
            char q = term[qi];
            if (skip && qi > 0)
                while (ti < text.Length && Ignorable(text[ti]) && char.ToLowerInvariant(text[ti]) != q) ti++;
            if (ti >= text.Length) return false;

            char t = text[ti];
            if (CharMatches(q, t) || (qi == term.Length - 1 && Hangul.PartialMatch(q, t, ti + 1 < text.Length ? text[ti + 1] : '\0')))
            {
                ti++;
                continue;
            }
            return false;
        }
        end = ti;
        return true;
    }

    private static bool CharMatches(char q, char t)
        => char.ToLowerInvariant(t) == q || Hangul.InitialMatches(q, t);

    // 한/영 자판 바꿔 친 것으로 보고 바꾼 검색어 (해당 없으면 null)
    private static string? LayoutAlt(string raw)
    {
        if (raw.Any(Hangul.IsHangul))
        {
            var en = Hangul.ToQwerty(raw);
            return en.Any(char.IsAsciiLetter) && !en.Any(Hangul.IsHangul) ? Normalize(en) : null;
        }
        if (raw.Any(char.IsAsciiLetter) && raw.All(c => c < 128))
        {
            var ko = Hangul.FromQwerty(raw);
            return ko != null ? Normalize(ko) : null;
        }
        return null;
    }
}

// 한글 자모 계산 (초성 검색, 치는 중인 글자, 한/영 자판 변환)
public static class Hangul
{
    private const int Base = 0xAC00, Last = 0xD7A3;
    private const string Cho = "ㄱㄲㄴㄷㄸㄹㅁㅂㅃㅅㅆㅇㅈㅉㅊㅋㅌㅍㅎ";
    private const string Jung = "ㅏㅐㅑㅒㅓㅔㅕㅖㅗㅘㅙㅚㅛㅜㅝㅞㅟㅠㅡㅢㅣ";
    private const string Jong = "\0ㄱㄲㄳㄴㄵㄶㄷㄹㄺㄻㄼㄽㄾㄿㅀㅁㅂㅄㅅㅆㅇㅈㅊㅋㅌㅍㅎ";

    // 겹모음/겹받침 = 앞 글자 + 뒤 글자
    private static readonly Dictionary<char, string> Compound = new()
    {
        ['ㅘ'] = "ㅗㅏ", ['ㅙ'] = "ㅗㅐ", ['ㅚ'] = "ㅗㅣ", ['ㅝ'] = "ㅜㅓ", ['ㅞ'] = "ㅜㅔ", ['ㅟ'] = "ㅜㅣ", ['ㅢ'] = "ㅡㅣ",
        ['ㄳ'] = "ㄱㅅ", ['ㄵ'] = "ㄴㅈ", ['ㄶ'] = "ㄴㅎ", ['ㄺ'] = "ㄹㄱ", ['ㄻ'] = "ㄹㅁ", ['ㄼ'] = "ㄹㅂ", ['ㄽ'] = "ㄹㅅ",
        ['ㄾ'] = "ㄹㅌ", ['ㄿ'] = "ㄹㅍ", ['ㅀ'] = "ㄹㅎ", ['ㅄ'] = "ㅂㅅ",
    };
    private static readonly Dictionary<string, char> Combine = Compound.ToDictionary(kv => kv.Value, kv => kv.Key);

    // 두벌식 자판
    private const string KeysLower = "qwertyuiopasdfghjklzxcvbnm";
    private const string JamoLower = "ㅂㅈㄷㄱㅅㅛㅕㅑㅐㅔㅁㄴㅇㄹㅎㅗㅓㅏㅣㅋㅌㅊㅍㅠㅜㅡ";
    private static readonly Dictionary<char, char> ShiftJamo = new()
    {
        ['Q'] = 'ㅃ', ['W'] = 'ㅉ', ['E'] = 'ㄸ', ['R'] = 'ㄲ', ['T'] = 'ㅆ', ['O'] = 'ㅒ', ['P'] = 'ㅖ'
    };

    public static bool IsSyllable(char c) => c >= Base && c <= Last;
    public static bool IsJamo(char c) => c >= 'ㄱ' && c <= 'ㅣ';
    public static bool IsHangul(char c) => IsSyllable(c) || IsJamo(c);
    private static bool IsVowel(char c) => c >= 'ㅏ' && c <= 'ㅣ';

    private static (int Cho, int Jung, int Jong) Split(char c)
    {
        int n = c - Base;
        return (n / (21 * 28), n % (21 * 28) / 28, n % 28);
    }

    private static char Join(int cho, int jung, int jong) => (char)(Base + (cho * 21 + jung) * 28 + jong);

    // 초성만 친 글자: "ㅅ" 는 "시", "사", "속" ... 모두와 맞음
    public static bool InitialMatches(char q, char t)
        => IsJamo(q) && !IsVowel(q) && IsSyllable(t) && Cho[Split(t).Cho] == q;

    // 마지막 글자를 치는 중일 때: "가" -> "간", "고" -> "과", "갑" -> "가볍"(받침이 다음 글자 첫소리), "갈" -> "갉"
    public static bool PartialMatch(char q, char t, char next)
    {
        if (!IsSyllable(q) || !IsSyllable(t)) return false;
        var (qc, qv, qf) = Split(q);
        var (tc, tv, tf) = Split(t);
        if (qc != tc) return false;
        if (qf == 0)
            return qv == tv || (Compound.TryGetValue(Jung[tv], out var v) && v[0] == Jung[qv]);
        if (qv != tv) return false;
        if (tf != 0)
            return Compound.TryGetValue(Jong[tf], out var f) && f[0] == Jong[qf];
        return IsSyllable(next) && Cho[Split(next).Cho] == Jong[qf];
    }

    // 한글로 친 것을 영문 자판 글자로: "ㅜ세" -> "ntp"
    public static string ToQwerty(string s)
    {
        var sb = new StringBuilder();
        void Key(char jamo)
        {
            if (Compound.TryGetValue(jamo, out var parts)) { foreach (var p in parts) Key(p); return; }
            int i = JamoLower.IndexOf(jamo);
            if (i >= 0) { sb.Append(KeysLower[i]); return; }
            foreach (var (k, v) in ShiftJamo) if (v == jamo) { sb.Append(char.ToLowerInvariant(k)); return; }
            sb.Append(jamo);
        }
        foreach (char c in s)
        {
            if (IsSyllable(c))
            {
                var (cho, jung, jong) = Split(c);
                Key(Cho[cho]);
                Key(Jung[jung]);
                if (jong != 0) Key(Jong[jong]);
            }
            else if (IsJamo(c)) Key(c);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    // 영문으로 친 것을 한글 자판으로 조합: "tlrks" -> "시간". 말이 안 되는 조합(모음만 남는 등)은 null
    public static string? FromQwerty(string s)
    {
        var sb = new StringBuilder();
        int cho = -1, jung = -1, jong = -1;   // 조합 중인 글자 (Cho/Jung/Jong 의 위치)
        bool bad = false;

        void Flush()
        {
            if (cho >= 0 && jung >= 0) sb.Append(Join(cho, jung, Math.Max(jong, 0)));
            else if (cho >= 0) sb.Append(Cho[cho]);
            else if (jung >= 0) { sb.Append(Jung[jung]); bad = true; }   // 첫소리 없는 모음
            cho = jung = jong = -1;
        }

        foreach (char c in s)
        {
            char jamo;
            if (ShiftJamo.TryGetValue(c, out var shifted)) jamo = shifted;
            else
            {
                int k = KeysLower.IndexOf(char.ToLowerInvariant(c));
                if (k < 0) { Flush(); sb.Append(c); continue; }
                jamo = JamoLower[k];
            }

            if (IsVowel(jamo))
            {
                int v = Jung.IndexOf(jamo);
                if (cho >= 0 && jung < 0) jung = v;
                else if (cho >= 0 && jong < 0 && Combine.TryGetValue($"{Jung[jung]}{jamo}", out var cv)) jung = Jung.IndexOf(cv);
                else if (jong > 0)
                {
                    // 받침이 다음 글자 첫소리로: "갑" + "ㅕ" -> "가벼"
                    char moving = Jong[jong];
                    int keep = 0;
                    if (Compound.TryGetValue(moving, out var parts)) { keep = Jong.IndexOf(parts[0]); moving = parts[1]; }
                    jong = keep;
                    Flush();
                    cho = Cho.IndexOf(moving);
                    jung = v;
                }
                else { Flush(); jung = v; }
            }
            else
            {
                if (cho >= 0 && jung >= 0 && jong < 0 && Jong.IndexOf(jamo) > 0) jong = Jong.IndexOf(jamo);
                else if (jong > 0 && Combine.TryGetValue($"{Jong[jong]}{jamo}", out var cf)) jong = Jong.IndexOf(cf);
                else { Flush(); cho = Cho.IndexOf(jamo); }
            }
        }
        Flush();

        var result = sb.ToString();
        if (bad || !result.Any(IsSyllable)) return null;
        // 낱자 자음은 맨 끝(치는 중)만 허용: "ftp" -> "ㄹ세" 같은 우연한 조합 막기
        for (int i = 0; i < result.Length - 1; i++)
            if (IsJamo(result[i])) return null;
        return result;
    }
}
