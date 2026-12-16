using System.Text;
using System.Text.RegularExpressions;

namespace HinamizawaGit.Core;

// GitHub 댓글처럼 쓰는 마크다운을 읽음 (PR 설명·댓글 보기, 쓰기 칸 미리보기).
// 다 지원하지는 않고 PR 에서 자주 쓰는 것만: 제목, 문단, 굵게/기울임/취소선/코드, 링크, 목록(할 일 포함), 인용, 코드 블록, 표, 가로줄.
// GitHub 댓글처럼 문단 안 줄바꿈은 그대로 줄바꿈으로 봄
public enum MdInlineKind { Text, Bold, Italic, Strike, Code, Link, Image, Break, Mention }

public sealed record MdInline(MdInlineKind Kind, string Text = "", IReadOnlyList<MdInline>? Children = null, string? Url = null)
{
    // 서식을 빼고 글자만 (테스트, 복사, 미리보기 요약)
    public string Plain => Kind switch
    {
        MdInlineKind.Break => "\n",
        MdInlineKind.Image => Text,
        _ when Children != null => string.Concat(Children.Select(c => c.Plain)),
        _ => Text,
    };
}

public enum MdAlign { None, Left, Center, Right }

public abstract record MdBlock;
public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;
public sealed record MdCode(string Language, string Text) : MdBlock;
public sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;
public sealed record MdList(bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock;
public sealed record MdListItem(bool? Checked, IReadOnlyList<MdBlock> Blocks);
public sealed record MdRule : MdBlock;
public sealed record MdTable(IReadOnlyList<MdAlign> Align, IReadOnlyList<IReadOnlyList<MdInline>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<MdInline>>> Rows) : MdBlock;

public static partial class Markdown
{
    public static IReadOnlyList<MdBlock> Parse(string? text)
    {
        var lines = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n').ToList();
        return ParseBlocks(lines);
    }

    // ===================== 블록 =====================

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})\s*([^`\s]*)")] private static partial Regex FenceRx();
    [GeneratedRegex(@"^ {0,3}(#{1,6})(?:[ ]+(.*?))?(?:[ ]+#+)?[ ]*$")] private static partial Regex HeadingRx();
    [GeneratedRegex(@"^ {0,3}([-*_])(?:[ ]*\1){2,}[ ]*$")] private static partial Regex RuleRx();
    [GeneratedRegex(@"^ {0,3}=+[ ]*$")] private static partial Regex SetextH1Rx();
    [GeneratedRegex(@"^ {0,3}-+[ ]*$")] private static partial Regex SetextH2Rx();
    [GeneratedRegex(@"^ {0,3}> ?")] private static partial Regex QuoteRx();
    [GeneratedRegex(@"^( *)([-*+]|(\d{1,9})([.)]))( +|$)")] private static partial Regex ListRx();
    [GeneratedRegex(@"^\[([ xX])\](?: +|$)")] private static partial Regex TaskRx();
    [GeneratedRegex(@"^ *\|? *:?-+:? *(\| *:?-+:? *)*\|? *$")] private static partial Regex TableDelimRx();

    private static List<MdBlock> ParseBlocks(List<string> lines)
    {
        var blocks = new List<MdBlock>();
        var para = new List<string>();
        void Flush()
        {
            if (para.Count == 0) return;
            blocks.Add(new MdParagraph(ParseInlines(string.Join("\n", para.Select(l => l.Trim())))));
            para.Clear();
        }

        int i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (line.Trim().Length == 0) { Flush(); i++; continue; }

            // ``` 코드 블록
            var fence = FenceRx().Match(line);
            if (fence.Success)
            {
                Flush();
                int indent = line.Length - line.TrimStart(' ').Length;
                string mark = fence.Groups[1].Value;
                var code = new List<string>();
                i++;
                while (i < lines.Count)
                {
                    var l = lines[i];
                    var t = l.TrimStart(' ');
                    if (l.Length - t.Length <= 3 && t.StartsWith(mark[..3], StringComparison.Ordinal) && t.TrimEnd().All(c => c == mark[0]) && t.TrimEnd().Length >= mark.Length)
                    {
                        i++;
                        break;
                    }
                    code.Add(RemoveIndent(l, indent));
                    i++;
                }
                blocks.Add(new MdCode(fence.Groups[2].Value, string.Join("\n", code)));
                continue;
            }

            // 제목 아래 === / --- (문단 바로 다음 줄)
            if (para.Count > 0 && (SetextH1Rx().IsMatch(line) || SetextH2Rx().IsMatch(line)))
            {
                int level = SetextH1Rx().IsMatch(line) ? 1 : 2;
                blocks.Add(new MdHeading(level, ParseInlines(string.Join(" ", para.Select(l => l.Trim())))));
                para.Clear();
                i++;
                continue;
            }

            var heading = HeadingRx().Match(line);
            if (heading.Success)
            {
                Flush();
                blocks.Add(new MdHeading(heading.Groups[1].Length, ParseInlines(heading.Groups[2].Value.Trim())));
                i++;
                continue;
            }

            if (RuleRx().IsMatch(line))
            {
                Flush();
                blocks.Add(new MdRule());
                i++;
                continue;
            }

            if (QuoteRx().IsMatch(line))
            {
                Flush();
                var inner = new List<string>();
                while (i < lines.Count && lines[i].Trim().Length > 0)
                {
                    var q = QuoteRx().Match(lines[i]);
                    if (q.Success) inner.Add(lines[i][q.Length..]);
                    else if (inner.Count > 0 && !StartsBlock(lines[i])) inner.Add(lines[i]);   // 게으른 이어쓰기
                    else break;
                    i++;
                }
                blocks.Add(new MdQuote(ParseBlocks(inner)));
                continue;
            }

            var list = ListRx().Match(line);
            if (list.Success && (para.Count == 0 || list.Groups[3].Value is "" or "1") && line[list.Length..].Trim().Length + (list.Groups[5].Value.Length) > 0)
            {
                Flush();
                blocks.Add(ParseList(lines, ref i));
                continue;
            }

            // 표: 머리 줄 + |---|---| 줄
            if (line.Contains('|') && i + 1 < lines.Count && TableDelimRx().IsMatch(lines[i + 1]) && lines[i + 1].Contains('-'))
            {
                var header = SplitRow(line);
                var delims = SplitRow(lines[i + 1]);
                if (header.Count == delims.Count || lines[i + 1].Contains('|'))
                {
                    Flush();
                    var align = delims.Select(d =>
                    {
                        var t = d.Trim();
                        bool l = t.StartsWith(':'), r = t.EndsWith(':');
                        return l && r ? MdAlign.Center : r ? MdAlign.Right : l ? MdAlign.Left : MdAlign.None;
                    }).ToList();
                    int cols = header.Count;
                    while (align.Count < cols) align.Add(MdAlign.None);
                    var rows = new List<IReadOnlyList<IReadOnlyList<MdInline>>>();
                    i += 2;
                    while (i < lines.Count && lines[i].Trim().Length > 0 && lines[i].Contains('|'))
                    {
                        var cells = SplitRow(lines[i]);
                        var row = new List<IReadOnlyList<MdInline>>();
                        for (int c = 0; c < cols; c++) row.Add(ParseInlines(c < cells.Count ? cells[c].Trim() : ""));
                        rows.Add(row);
                        i++;
                    }
                    blocks.Add(new MdTable(align.Take(cols).ToList(), header.Select(h => (IReadOnlyList<MdInline>)ParseInlines(h.Trim())).ToList(), rows));
                    continue;
                }
            }

            para.Add(line);
            i++;
        }
        Flush();
        return blocks;
    }

    private static bool StartsBlock(string line)
        => FenceRx().IsMatch(line) || HeadingRx().IsMatch(line) || RuleRx().IsMatch(line) || QuoteRx().IsMatch(line) || ListRx().IsMatch(line);

    private static string RemoveIndent(string line, int count)
    {
        int n = 0;
        while (n < count && n < line.Length && line[n] == ' ') n++;
        return line[n..];
    }

    private static List<string> SplitRow(string line)
    {
        var t = line.Trim();
        if (t.StartsWith('|')) t = t[1..];
        if (t.EndsWith('|') && !t.EndsWith("\\|")) t = t[..^1];
        var cells = new List<string>();
        var sb = new StringBuilder();
        bool code = false;
        for (int k = 0; k < t.Length; k++)
        {
            char ch = t[k];
            if (ch == '\\' && k + 1 < t.Length && t[k + 1] == '|') { sb.Append('|'); k++; continue; }
            if (ch == '`') code = !code;
            if (ch == '|' && !code) { cells.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(ch);
        }
        cells.Add(sb.ToString());
        return cells;
    }

    // 목록: 같은 종류(글머리/번호)의 항목이 이어지는 동안. 항목 안은 내용 칸만큼 들여 쓴 줄 (그 안의 목록·코드도 됨)
    private static MdList ParseList(List<string> lines, ref int i)
    {
        var first = ListRx().Match(lines[i]);
        bool ordered = first.Groups[3].Success && first.Groups[3].Value.Length > 0;
        int start = ordered ? int.Parse(first.Groups[3].Value) : 1;
        char bullet = ordered ? first.Groups[4].Value[0] : first.Groups[2].Value[0];
        int baseIndent = first.Groups[1].Length;
        var items = new List<MdListItem>();

        while (i < lines.Count)
        {
            var m = ListRx().Match(lines[i]);
            if (!m.Success || m.Groups[1].Length > baseIndent + 3 || m.Groups[1].Length < baseIndent) break;
            bool isOrdered = m.Groups[3].Success && m.Groups[3].Value.Length > 0;
            char mark = isOrdered ? m.Groups[4].Value[0] : m.Groups[2].Value[0];
            if (isOrdered != ordered || mark != bullet) break;

            int contentCol = m.Groups[5].Value.Length is 0 or > 4 ? m.Groups[1].Length + m.Groups[2].Length + 1 : m.Length;
            var body = new List<string> { lines[i].Length > m.Length ? lines[i][m.Length..] : "" };
            i++;
            bool blank = false;
            while (i < lines.Count)
            {
                var l = lines[i];
                if (l.Trim().Length == 0) { blank = true; body.Add(""); i++; continue; }
                int indent = l.Length - l.TrimStart(' ').Length;
                if (indent >= contentCol) { body.Add(RemoveIndent(l, contentCol)); blank = false; i++; continue; }
                if (blank) break;                                       // 빈 줄 뒤에 안 들여 쓴 줄 = 목록 끝
                if (ListRx().IsMatch(l) || StartsBlock(l)) break;        // 다음 항목 / 다른 블록
                body.Add(l.Trim());                                      // 게으른 이어쓰기
                i++;
            }
            while (body.Count > 0 && body[^1].Length == 0) body.RemoveAt(body.Count - 1);

            bool? check = null;
            var task = TaskRx().Match(body[0]);
            if (task.Success)
            {
                check = task.Groups[1].Value != " ";
                body[0] = body[0][task.Length..];
            }
            items.Add(new MdListItem(check, ParseBlocks(body)));

            // 빈 줄로 띄운 다음 항목도 같은 목록
            int j = i;
            while (j < lines.Count && lines[j].Trim().Length == 0) j++;
            if (j > i && j < lines.Count && ListRx().Match(lines[j]) is { Success: true } next && next.Groups[1].Length == m.Groups[1].Length) i = j;
        }
        return new MdList(ordered, start, items);
    }

    // ===================== 글자 서식 =====================

    [GeneratedRegex(@"^https?://[^\s<>]+", RegexOptions.IgnoreCase)] private static partial Regex UrlRx();

    public static IReadOnlyList<MdInline> ParseInlines(string text)
    {
        var result = new List<MdInline>();
        var sb = new StringBuilder();
        void FlushText()
        {
            if (sb.Length == 0) return;
            result.Add(new MdInline(MdInlineKind.Text, sb.ToString()));
            sb.Clear();
        }
        void Add(MdInline inline) { FlushText(); result.Add(inline); }

        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];

            // 줄바꿈 (GitHub 댓글처럼 그대로)
            if (c == '\n') { if (sb.Length > 0 && sb[^1] == ' ') sb.Length = sb.ToString().TrimEnd(' ').Length; Add(new MdInline(MdInlineKind.Break)); i++; continue; }

            // \* 같은 이스케이프
            if (c == '\\' && i + 1 < text.Length && char.IsPunctuation(text[i + 1]) || c == '\\' && i + 1 < text.Length && char.IsSymbol(text[i + 1]))
            {
                sb.Append(text[i + 1]);
                i += 2;
                continue;
            }

            // `코드`
            if (c == '`')
            {
                int run = Run(text, i, '`');
                int close = FindRun(text, i + run, '`', run);
                if (close >= 0)
                {
                    var code = text[(i + run)..close].Replace('\n', ' ');
                    if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0) code = code[1..^1];
                    Add(new MdInline(MdInlineKind.Code, code));
                    i = close + run;
                    continue;
                }
                sb.Append(text, i, run);
                i += run;
                continue;
            }

            // ![그림](주소), [글자](주소)
            if (c == '[' || c == '!' && i + 1 < text.Length && text[i + 1] == '[')
            {
                bool image = c == '!';
                int open = image ? i + 1 : i;
                int close = MatchBracket(text, open);
                if (close > open && close + 1 < text.Length && text[close + 1] == '(')
                {
                    int end = text.IndexOf(')', close + 2);
                    if (end > 0)
                    {
                        var inner = text[(open + 1)..close];
                        var url = text[(close + 2)..end].Trim();
                        int space = url.IndexOf(' ');
                        if (space > 0) url = url[..space];   // [a](url "제목")
                        url = url.Trim('<', '>');
                        Add(image ? new MdInline(MdInlineKind.Image, inner, Url: url) : new MdInline(MdInlineKind.Link, inner, ParseInlines(inner), url));
                        i = end + 1;
                        continue;
                    }
                }
            }

            // <https://...>
            if (c == '<')
            {
                int end = text.IndexOf('>', i + 1);
                if (end > i && UrlRx().IsMatch(text[(i + 1)..end]))
                {
                    var url = text[(i + 1)..end];
                    Add(new MdInline(MdInlineKind.Link, url, new[] { new MdInline(MdInlineKind.Text, url) }, url));
                    i = end + 1;
                    continue;
                }
            }

            // 맨 주소 https://...
            if ((c == 'h' || c == 'H') && (i == 0 || !char.IsLetterOrDigit(text[i - 1])))
            {
                var m = UrlRx().Match(text[i..]);
                if (m.Success)
                {
                    var url = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', '\'', '"');
                    if (url.EndsWith(')') && url.Count(ch => ch == '(') < url.Count(ch => ch == ')')) url = url[..^1];
                    Add(new MdInline(MdInlineKind.Link, url, new[] { new MdInline(MdInlineKind.Text, url) }, url));
                    i += url.Length;
                    continue;
                }
            }

            // **굵게**, __굵게__, *기울임*, _기울임_, ~~취소선~~
            if (c is '*' or '_' or '~')
            {
                int run = Run(text, i, c);
                bool wordUnderscore = c == '_' && i > 0 && char.IsLetterOrDigit(text[i - 1]);   // snake_case 는 그대로
                if (!wordUnderscore && !(c == '~' && run < 2) && i + run < text.Length && !char.IsWhiteSpace(text[i + run]))
                {
                    // ***굵게 기울임***
                    if (c != '~' && run >= 3)
                    {
                        var triple = new string(c, 3);
                        int close3 = FindClosing(text, i + 3, triple);
                        if (close3 > i + 3)
                        {
                            var inner3 = text[(i + 3)..close3];
                            Add(new MdInline(MdInlineKind.Bold, inner3, new[] { new MdInline(MdInlineKind.Italic, inner3, ParseInlines(inner3)) }));
                            i = close3 + 3;
                            continue;
                        }
                    }
                    int use = c == '~' ? 2 : run >= 2 ? 2 : 1;
                    var marker = new string(c, use);
                    int close = FindClosing(text, i + use, marker);
                    if (close > i + use)
                    {
                        var inner = text[(i + use)..close];
                        var kind = c == '~' ? MdInlineKind.Strike : use == 2 ? MdInlineKind.Bold : MdInlineKind.Italic;
                        Add(new MdInline(kind, inner, ParseInlines(inner)));
                        i = close + use;
                        continue;
                    }
                }
                sb.Append(text, i, run);
                i += run;
                continue;
            }

            // @이름, #123 (색만 다르게)
            if ((c == '@' || c == '#') && (i == 0 || char.IsWhiteSpace(text[i - 1]) || text[i - 1] == '('))
            {
                int j = i + 1;
                if (c == '@') while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] is '-' or '_' or '.')) j++;
                else while (j < text.Length && char.IsDigit(text[j])) j++;
                if (j < text.Length && c == '@' && text[j - 1] == '.') j--;
                if (j > i + 1 && (j == text.Length || !char.IsLetterOrDigit(text[j]) || c == '@'))
                {
                    Add(new MdInline(MdInlineKind.Mention, text[i..j]));
                    i = j;
                    continue;
                }
            }

            sb.Append(c);
            i++;
        }
        FlushText();
        return result;
    }

    private static int Run(string text, int at, char ch)
    {
        int n = 0;
        while (at + n < text.Length && text[at + n] == ch) n++;
        return n;
    }

    // 같은 길이의 ` 묶음 위치
    private static int FindRun(string text, int from, char ch, int length)
    {
        for (int k = from; k < text.Length; k++)
        {
            if (text[k] != ch) continue;
            int run = Run(text, k, ch);
            if (run == length) return k;
            k += run - 1;
        }
        return -1;
    }

    private static int MatchBracket(string text, int open)
    {
        int depth = 0;
        for (int k = open; k < text.Length; k++)
        {
            if (text[k] == '\\') { k++; continue; }
            if (text[k] == '`') { int run = Run(text, k, '`'); int close = FindRun(text, k + run, '`', run); if (close > 0) { k = close + run - 1; continue; } }
            if (text[k] == '[') depth++;
            else if (text[k] == ']' && --depth == 0) return k;
            else if (text[k] == '\n' && k + 1 < text.Length && text[k + 1] == '\n') return -1;
        }
        return -1;
    }

    // 닫는 표시: 앞이 공백이 아니고, ` 코드 안이 아닌 곳
    private static int FindClosing(string text, int from, string marker)
    {
        for (int k = from; k <= text.Length - marker.Length; k++)
        {
            char ch = text[k];
            if (ch == '\\') { k++; continue; }
            if (ch == '`')
            {
                int run = Run(text, k, '`');
                int close = FindRun(text, k + run, '`', run);
                if (close > 0) { k = close + run - 1; continue; }
            }
            if (string.CompareOrdinal(text, k, marker, 0, marker.Length) != 0) continue;
            if (char.IsWhiteSpace(text[k - 1])) continue;
            int run2 = Run(text, k, marker[0]);
            if (marker.Length == 1 && run2 >= 2) { k += run2 - 1; continue; }   // * 를 찾는데 ** 이면 건너뜀
            if (marker.Length == 2 && run2 == 3) return k + 1;                   // **a *b*** 는 뒤 두 개가 닫는 표시
            if (marker[0] == '_' && k + marker.Length < text.Length && char.IsLetterOrDigit(text[k + marker.Length])) continue;
            return k;
        }
        return -1;
    }
}

// ===================== 쓰기 칸 도우미 (서식 단추, Enter 로 목록 이어쓰기, Tab 들여쓰기) =====================

public readonly record struct TextEdit(string Text, int SelectionStart, int SelectionLength);

public enum LinePrefix { Heading, Quote, Bullet, Numbered, Task }

public static partial class MarkdownEdit
{
    [GeneratedRegex(@"^( *)(?:([-*+])|(\d{1,9})([.)])) (\[[ xX]\] )?")] private static partial Regex ItemRx();
    [GeneratedRegex(@"^( *)(> ?)+")] private static partial Regex QuoteLineRx();
    [GeneratedRegex(@"^#{1,6} ")] private static partial Regex HeadingLineRx();

    // **굵게** 같은 감싸기. 이미 감싸져 있으면 풂. 고른 글자가 없으면 커서가 있는 낱말을 감쌈 (낱말도 없으면 빈 표시 사이에 커서)
    public static TextEdit Wrap(string text, int start, int length, string marker)
    {
        (start, length) = Clamp(text, start, length);
        if (length == 0)
        {
            var (ws, we) = WordAt(text, start);
            if (we > ws) { start = ws; length = we - ws; }
        }
        // 고른 것의 앞뒤 공백은 표시 밖으로
        while (length > 0 && char.IsWhiteSpace(text[start])) { start++; length--; }
        while (length > 0 && char.IsWhiteSpace(text[start + length - 1])) length--;

        int m = marker.Length;
        var sel = text.Substring(start, length);
        // 고른 글자 바로 바깥에 표시가 있으면 풂
        if (start >= m && start + length + m <= text.Length && text.Substring(start - m, m) == marker && text.Substring(start + length, m) == marker
            && !(marker == "*" && IsDouble(text, start - m, start + length)))
        {
            var t = text.Remove(start + length, m).Remove(start - m, m);
            return new TextEdit(t, start - m, length);
        }
        // 고른 글자가 표시로 감싸져 있으면 풂
        if (sel.Length >= 2 * m && sel.StartsWith(marker, StringComparison.Ordinal) && sel.EndsWith(marker, StringComparison.Ordinal))
        {
            var inner = sel[m..^m];
            return new TextEdit(text.Remove(start, length).Insert(start, inner), start, inner.Length);
        }
        var wrapped = marker + sel + marker;
        return new TextEdit(text.Remove(start, length).Insert(start, wrapped), start + m, length);
    }

    private static bool IsDouble(string text, int before, int after)
        => before > 0 && text[before - 1] == '*' || after + 1 < text.Length && text[after + 1] == '*';

    // 코드: 한 줄이면 `코드`, 여러 줄이면 ``` 블록
    public static TextEdit Code(string text, int start, int length)
    {
        (start, length) = Clamp(text, start, length);
        var sel = text.Substring(start, length);
        if (!sel.Contains('\n')) return Wrap(text, start, length, "`");

        string before = start == 0 || text[start - 1] == '\n' ? "" : "\n";
        string after = start + length >= text.Length || text[start + length] == '\n' ? "" : "\n";
        var block = before + "```\n" + sel.TrimEnd('\n') + "\n```" + after;
        var t = text.Remove(start, length).Insert(start, block);
        int bodyStart = start + before.Length + 4;
        return new TextEdit(t, bodyStart, sel.TrimEnd('\n').Length);
    }

    // 링크: [글자](url) 를 만들고 url 을 골라 둠 (바로 붙여넣게). 고른 게 주소면 [](주소) 로 하고 글자 칸에 커서
    public static TextEdit Link(string text, int start, int length)
    {
        (start, length) = Clamp(text, start, length);
        var sel = text.Substring(start, length).Trim();
        if (IsUrl(sel))
        {
            var t = text.Remove(start, length).Insert(start, $"[]({sel})");
            return new TextEdit(t, start + 1, 0);
        }
        if (sel.Length == 0)
        {
            var t = text.Insert(start, "[](url)");
            return new TextEdit(t, start + 1, 0);
        }
        var link = $"[{sel}](url)";
        return new TextEdit(text.Remove(start, length).Insert(start, link), start + sel.Length + 3, 3);
    }

    // 주소를 붙여넣었는데 글자를 고르고 있었으면 [글자](주소) 로. 해당 없으면 null (보통 붙여넣기)
    public static TextEdit? PasteLink(string text, int start, int length, string pasted)
    {
        (start, length) = Clamp(text, start, length);
        if (length == 0 || !IsUrl(pasted.Trim())) return null;
        var sel = text.Substring(start, length);
        if (sel.Contains('\n') || IsUrl(sel.Trim())) return null;
        var link = $"[{sel}]({pasted.Trim()})";
        var t = text.Remove(start, length).Insert(start, link);
        return new TextEdit(t, start + link.Length, 0);
    }

    public static bool IsUrl(string s) => Regex.IsMatch(s, @"^https?://\S+$", RegexOptions.IgnoreCase);

    // 줄 앞 표시 (제목, 인용, 글머리, 번호, 할 일). 고른 줄이 다 이미 그 표시면 뺌
    public static TextEdit Prefix(string text, int start, int length, LinePrefix kind)
    {
        (start, length) = Clamp(text, start, length);
        int lineStart = text.LastIndexOf('\n', Math.Max(0, start - 1)) + 1;
        if (start == 0) lineStart = 0;
        int endPos = start + length;
        if (length > 0 && endPos > lineStart && text[endPos - 1] == '\n') endPos--;   // 줄 끝까지 고르면 다음 줄은 빼고
        int lineEnd = text.IndexOf('\n', endPos);
        if (lineEnd < 0) lineEnd = text.Length;

        var lines = text[lineStart..lineEnd].Split('\n');
        var nonEmpty = lines.Where(l => l.Trim().Length > 0).ToList();
        bool all = nonEmpty.Count > 0 && nonEmpty.All(l => Has(l, kind));

        int number = 1;
        var outLines = new List<string>();
        foreach (var l in lines)
        {
            if (l.Trim().Length == 0 && lines.Length > 1) { outLines.Add(l); continue; }
            if (all) { outLines.Add(Strip(l, kind)); continue; }
            var indent = l[..(l.Length - l.TrimStart(' ').Length)];
            var content = l.TrimStart(' ');
            if (kind is LinePrefix.Bullet or LinePrefix.Numbered or LinePrefix.Task) content = StripItem(content);
            if (kind is LinePrefix.Heading) content = HeadingLineRx().Replace(content, "");
            string mark = kind switch
            {
                LinePrefix.Heading => "### ",
                LinePrefix.Quote => "> ",
                LinePrefix.Bullet => "- ",
                LinePrefix.Numbered => $"{number++}. ",
                _ => "- [ ] ",
            };
            outLines.Add(indent + mark + content);
        }
        var replaced = string.Join("\n", outLines);
        var t = text[..lineStart] + replaced + text[lineEnd..];
        if (length == 0) return new TextEdit(t, lineStart + replaced.Length, 0);   // 한 줄이면 줄 끝에 커서
        return new TextEdit(t, lineStart, replaced.Length);
    }

    private static bool Has(string line, LinePrefix kind)
    {
        var t = line.TrimStart(' ');
        var item = ItemRx().Match(line);
        return kind switch
        {
            LinePrefix.Heading => t.StartsWith("### ", StringComparison.Ordinal),   // 다른 크기 제목이면 ### 로 바꿈
            LinePrefix.Quote => t.StartsWith('>'),
            LinePrefix.Bullet => item.Success && item.Groups[2].Success && item.Groups[2].Length > 0 && !item.Groups[5].Success,
            LinePrefix.Numbered => item.Success && item.Groups[3].Success && item.Groups[3].Length > 0,
            _ => item.Success && item.Groups[5].Success && item.Groups[5].Length > 0,
        };
    }

    private static string Strip(string line, LinePrefix kind)
    {
        var indent = line[..(line.Length - line.TrimStart(' ').Length)];
        var t = line.TrimStart(' ');
        return kind switch
        {
            LinePrefix.Heading => indent + HeadingLineRx().Replace(t, ""),
            LinePrefix.Quote => indent + (t.StartsWith("> ") ? t[2..] : t[1..]),
            _ => indent + StripItem(t),
        };
    }

    private static string StripItem(string content)
    {
        var m = ItemRx().Match(content);
        return m.Success ? content[m.Length..] : content;
    }

    // Enter: 목록·인용 줄이면 다음 줄에 같은 표시를 붙임. 내용 없는 항목에서 누르면 표시를 지우고 목록을 끝냄.
    // 해당 없으면 null (보통 Enter)
    public static TextEdit? Enter(string text, int caret)
    {
        caret = Math.Clamp(caret, 0, text.Length);
        int lineStart = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        int lineEnd = text.IndexOf('\n', caret);
        if (lineEnd < 0) lineEnd = text.Length;
        var line = text[lineStart..lineEnd];

        string? next = null;
        int markLength;
        bool emptyItem;
        var item = ItemRx().Match(line);
        if (item.Success)
        {
            markLength = item.Length;
            var indent = item.Groups[1].Value;
            if (item.Groups[3].Success && item.Groups[3].Length > 0)
                next = $"{indent}{int.Parse(item.Groups[3].Value) + 1}{item.Groups[4].Value} ";
            else next = $"{indent}{item.Groups[2].Value} ";
            if (item.Groups[5].Success && item.Groups[5].Length > 0) next += "[ ] ";
            emptyItem = line[markLength..].Trim().Length == 0;
        }
        else
        {
            var quote = QuoteLineRx().Match(line);
            if (!quote.Success) return null;
            markLength = quote.Length;
            next = quote.Value.EndsWith(' ') ? quote.Value : quote.Value + " ";
            emptyItem = line[markLength..].Trim().Length == 0;
        }
        if (caret - lineStart < markLength) return null;   // 표시 앞에서 누르면 보통 Enter

        if (emptyItem)
        {
            // 빈 항목: 표시를 지우고 그 줄을 비움 (목록 끝)
            var t = text[..lineStart] + text[lineEnd..];
            return new TextEdit(t, lineStart, 0);
        }
        var inserted = "\n" + next;
        return new TextEdit(text.Insert(caret, inserted), caret + inserted.Length, 0);
    }

    // Tab / Shift+Tab: 목록 줄이면 한 단계 들여 쓰거나 내어 씀 (윗 항목의 내용 칸에 맞춤). 목록이 아니면 null
    public static TextEdit? Indent(string text, int start, int length, bool outdent)
    {
        (start, length) = Clamp(text, start, length);
        int lineStart = start == 0 ? 0 : text.LastIndexOf('\n', start - 1) + 1;
        int endPos = start + length;
        if (length > 0 && text[endPos - 1] == '\n') endPos--;
        int lineEnd = text.IndexOf('\n', Math.Max(endPos, lineStart));
        if (lineEnd < 0) lineEnd = text.Length;
        var lines = text[lineStart..lineEnd].Split('\n');
        if (!lines.All(l => l.Trim().Length == 0 || ItemRx().IsMatch(l))) return null;
        if (!lines.Any(l => ItemRx().IsMatch(l))) return null;

        // 위쪽 줄들 (부모·형제를 찾으려고)
        var above = text[..lineStart].Split('\n').Reverse().Skip(lineStart > 0 ? 1 : 0).ToList();
        if (lineStart == 0) above.Clear();
        var outLines = new List<string>();
        int caretShift = 0, total = 0;
        foreach (var l in lines)
        {
            var m = ItemRx().Match(l);
            if (!m.Success) { outLines.Add(l); continue; }
            int indent = m.Groups[1].Length;
            int target = indent;
            if (!outdent)
            {
                // 바로 위 형제(들여쓰기가 같은 항목)의 내용 칸으로. 형제가 없으면(첫 항목) 그대로
                var sibling = Previous(outLines, above, indent, allowEqual: true);
                var sm = sibling == null ? null : ItemRx().Match(sibling);
                if (sm == null || sm.Groups[1].Length != indent) { outLines.Add(l); continue; }
                target = sm.Groups[1].Length + (sm.Groups[2].Success && sm.Groups[2].Length > 0 ? 2 : sm.Groups[3].Length + 2);
                if (target <= indent) { outLines.Add(l); continue; }
            }
            else
            {
                if (indent == 0) { outLines.Add(l); continue; }
                var parent = Previous(outLines, above, indent, allowEqual: false);
                target = parent == null ? 0 : ItemRx().Match(parent).Groups[1].Length;
            }
            var changed = new string(' ', target) + l.TrimStart(' ');
            if (outLines.Count == 0) caretShift = changed.Length - l.Length;
            total += changed.Length - l.Length;
            outLines.Add(changed);
        }
        var replaced = string.Join("\n", outLines);
        var t = text[..lineStart] + replaced + text[lineEnd..];
        if (length == 0) return new TextEdit(t, Math.Max(lineStart, start + caretShift), 0);
        return new TextEdit(t, lineStart, replaced.Length);
    }

    // 위로 올라가며 들여쓰기가 indent 보다 작은(또는 같은) 첫 목록 줄. 들여쓰기가 더 작은 일반 글줄을 만나면 멈춤
    private static string? Previous(List<string> done, List<string> above, int indent, bool allowEqual)
    {
        IEnumerable<string> lines = Enumerable.Reverse(done).Concat(above);
        foreach (var l in lines)
        {
            if (l.Trim().Length == 0) continue;
            var m = ItemRx().Match(l);
            if (!m.Success)
            {
                int ind = l.Length - l.TrimStart(' ').Length;
                if (ind < indent || ind == 0) return null;
                continue;
            }
            int i = m.Groups[1].Length;
            if (i < indent || allowEqual && i == indent) return l;
        }
        return null;
    }

    private static (int, int) Clamp(string text, int start, int length)
    {
        start = Math.Clamp(start, 0, text.Length);
        length = Math.Clamp(length, 0, text.Length - start);
        return (start, length);
    }

    private static (int, int) WordAt(string text, int caret)
    {
        static bool W(char c) => char.IsLetterOrDigit(c) || c == '_';
        int s = caret, e = caret;
        while (s > 0 && W(text[s - 1])) s--;
        while (e < text.Length && W(text[e])) e++;
        return (s, e);
    }
}
