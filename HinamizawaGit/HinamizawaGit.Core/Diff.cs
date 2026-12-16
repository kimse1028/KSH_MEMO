using System.Text;
using System.Text.RegularExpressions;

namespace HinamizawaGit.Core;

public enum DiffLineKind : byte
{
    Context,
    Added,
    Removed,
    NoNewline,   // "\ No newline at end of file"
}

public sealed class DiffLine
{
    public required DiffLineKind Kind { get; init; }
    public required string Text { get; init; }      // 앞 기호(+ - 공백) 뺀 글자, 화면용 (줄 끝 \r 없음)
    public required byte[] Raw { get; init; }       // 앞 기호 뺀 원래 바이트 (\r 포함). 패치 만들 때 그대로 씀
    public int? OldNo { get; init; }
    public int? NewNo { get; init; }
    public bool IsChange => Kind is DiffLineKind.Added or DiffLineKind.Removed;
}

public sealed class DiffHunk
{
    public int OldStart { get; init; }
    public int OldCount { get; init; }
    public int NewStart { get; init; }
    public int NewCount { get; init; }
    public string Section { get; init; } = "";   // @@ 뒤에 붙는 함수 이름 같은 것
    public List<DiffLine> Lines { get; } = new();
    public string Header => $"@@ -{OldStart},{OldCount} +{NewStart},{NewCount} @@{Section}";
}

public sealed class FileDiff
{
    public string Path { get; set; } = "";
    public string? OldPath { get; set; }
    public List<byte[]> HeaderLines { get; } = new();   // diff --git ... 부터 +++ 까지 (패치 만들 때 그대로)
    public List<DiffHunk> Hunks { get; } = new();
    public bool IsBinary { get; set; }
    public bool IsNewFile { get; set; }
    public bool IsDeleted { get; set; }
    public bool IsRename => OldPath != null && OldPath != Path;
    public bool Truncated { get; set; }               // 너무 길어서 앞부분만
    public bool IsUntracked { get; set; }             // 추적 안 하는 새 파일 (git 출력이 아니라 파일을 직접 읽어 만든 것)
    public string EncodingName { get; set; } = "UTF-8";
    public string? ModeChange { get; set; }           // "100644 → 100755"

    public int Added => Hunks.Sum(h => h.Lines.Count(l => l.Kind == DiffLineKind.Added));
    public int Removed => Hunks.Sum(h => h.Lines.Count(l => l.Kind == DiffLineKind.Removed));

    // 덩어리/줄 단위로 올리고 내리기가 되는지 (새 파일, 삭제, 이름 바뀜, 바이너리, 잘린 diff 는 파일 통째로만)
    public bool CanPartial => !IsBinary && !IsNewFile && !IsDeleted && !IsRename && !Truncated && !IsUntracked && Hunks.Count > 0;
}

// git diff 출력(바이트) 읽기. 파일 여러 개가 이어져 있어도 됨
public static partial class DiffParser
{
    public const int MaxLines = 20000;

    [GeneratedRegex(@"^@@ -(\d+)(?:,(\d+))? \+(\d+)(?:,(\d+))? @@(.*)$")]
    private static partial Regex HunkHeader();

    public static List<FileDiff> Parse(byte[] output)
    {
        var files = new List<FileDiff>();
        var lines = SplitLines(output);
        FileDiff? file = null;
        DiffHunk? hunk = null;
        int oldNo = 0, newNo = 0, total = 0;
        var pending = new List<(FileDiff File, DiffHunk Hunk, DiffLineKind Kind, byte[] Raw, int? Old, int? New)>();

        foreach (var raw in lines)
        {
            if (StartsWith(raw, "diff --git ") || StartsWith(raw, "diff --cc ") || StartsWith(raw, "diff --combined "))
            {
                file = new FileDiff();
                file.HeaderLines.Add(raw);
                files.Add(file);
                hunk = null;
                total = 0;
                continue;
            }
            if (file == null) continue;

            if (hunk == null || raw.Length == 0 || (raw[0] != (byte)' ' && raw[0] != (byte)'+' && raw[0] != (byte)'-' && raw[0] != (byte)'\\'))
            {
                var text = GitText.Utf8.GetString(raw).TrimEnd('\r');
                var m = HunkHeader().Match(text);
                if (m.Success)
                {
                    if (file.Truncated) continue;
                    hunk = new DiffHunk
                    {
                        OldStart = int.Parse(m.Groups[1].Value),
                        OldCount = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 1,
                        NewStart = int.Parse(m.Groups[3].Value),
                        NewCount = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 1,
                        Section = m.Groups[5].Value,
                    };
                    file.Hunks.Add(hunk);
                    oldNo = hunk.OldStart;
                    newNo = hunk.NewStart;
                    continue;
                }
                if (hunk == null)
                {
                    ParseHeaderLine(file, raw, text);
                    continue;
                }
                if (raw.Length == 0)
                {
                    // 빈 줄은 보통 안 나오지만 (문맥 빈 줄도 " " 로 시작), 혹시 오면 문맥으로
                    if (!file.Truncated) pending.Add((file, hunk, DiffLineKind.Context, Array.Empty<byte>(), oldNo++, newNo++));
                    continue;
                }
                continue;
            }

            if (file.Truncated) continue;
            if (++total > MaxLines)
            {
                file.Truncated = true;
                continue;
            }

            var body = raw.AsSpan(1).ToArray();
            switch ((char)raw[0])
            {
                case ' ':
                    pending.Add((file, hunk, DiffLineKind.Context, body, oldNo++, newNo++));
                    break;
                case '-':
                    pending.Add((file, hunk, DiffLineKind.Removed, body, oldNo++, null));
                    break;
                case '+':
                    pending.Add((file, hunk, DiffLineKind.Added, body, null, newNo++));
                    break;
                case '\\':
                    pending.Add((file, hunk, DiffLineKind.NoNewline, body, null, null));
                    break;
            }
        }

        // 글자 바꾸기: 파일마다 UTF-8 이 아닌 줄이 하나라도 있으면 그 파일은 CP949 로 읽음
        foreach (var group in pending.GroupBy(p => p.File))
        {
            bool utf8 = group.All(p => p.Kind == DiffLineKind.NoNewline || GitText.IsValidUtf8(p.Raw));
            var enc = utf8 ? (Encoding)GitText.Utf8 : GitText.Korean;
            group.Key.EncodingName = utf8 ? "UTF-8" : "EUC-KR";
            foreach (var p in group)
            {
                string text = p.Kind == DiffLineKind.NoNewline ? "파일 끝에 줄바꿈 없음" : enc.GetString(p.Raw).TrimEnd('\r');
                p.Hunk.Lines.Add(new DiffLine { Kind = p.Kind, Text = text, Raw = p.Raw, OldNo = p.Old, NewNo = p.New });
            }
        }
        return files;
    }

    private static void ParseHeaderLine(FileDiff file, byte[] raw, string text)
    {
        file.HeaderLines.Add(raw);
        if (text.StartsWith("--- "))
        {
            var p = text[4..];
            if (p == "/dev/null") file.IsNewFile = true;
            else file.OldPath ??= StripPrefix(p);
        }
        else if (text.StartsWith("+++ "))
        {
            var p = text[4..];
            if (p == "/dev/null") file.IsDeleted = true;
            else file.Path = StripPrefix(p);
        }
        else if (text.StartsWith("new file mode")) file.IsNewFile = true;
        else if (text.StartsWith("deleted file mode")) file.IsDeleted = true;
        else if (text.StartsWith("rename from ")) file.OldPath = text[12..];
        else if (text.StartsWith("rename to ")) file.Path = text[10..];
        else if (text.StartsWith("Binary files ") || text.StartsWith("GIT binary patch")) file.IsBinary = true;
        else if (text.StartsWith("old mode ")) file.ModeChange = text[9..];
        else if (text.StartsWith("new mode ")) file.ModeChange = (file.ModeChange ?? "") + " → " + text[9..];
    }

    private static string StripPrefix(string p)
    {
        p = p.TrimEnd('\t');
        if (p.Length > 1 && p[0] == '"' && p[^1] == '"') p = Unquote(p[1..^1]);
        return p.Length > 2 && (p.StartsWith("a/") || p.StartsWith("b/")) ? p[2..] : p;
    }

    // git 이 따옴표로 감싼 경로의 \t \" \\ 같은 것 풀기
    private static string Unquote(string s)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                char c = s[++i];
                sb.Append(c switch { 't' => '\t', 'n' => '\n', '"' => '"', '\\' => '\\', _ => c });
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }

    private static bool StartsWith(byte[] line, string prefix)
    {
        if (line.Length < prefix.Length) return false;
        for (int i = 0; i < prefix.Length; i++)
            if (line[i] != (byte)prefix[i]) return false;
        return true;
    }

    // \n 으로 나눔 (\r 은 줄 안에 남김: CRLF 파일의 패치를 그대로 다시 만들기 위해)
    public static List<byte[]> SplitLines(byte[] bytes)
    {
        var list = new List<byte[]>();
        int start = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            if (bytes[i] == (byte)'\n')
            {
                list.Add(bytes.AsSpan(start, i - start).ToArray());
                start = i + 1;
            }
        }
        if (start < bytes.Length) list.Add(bytes.AsSpan(start).ToArray());
        return list;
    }

    // 추적 안 하는 새 파일: git 이 diff 를 안 만들어 주니 파일을 직접 읽어 "전부 추가" 로 보여줌
    public static FileDiff ForUntrackedFile(string path, byte[] content)
    {
        var file = new FileDiff { Path = path, IsNewFile = true, IsUntracked = true };
        int probe = Math.Min(content.Length, 8000);
        for (int i = 0; i < probe; i++)
        {
            if (content[i] == 0)
            {
                file.IsBinary = true;
                return file;
            }
        }
        if (content.Length == 0) return file;

        var lines = SplitLines(content);
        bool endsWithNewline = content[^1] == (byte)'\n';
        bool utf8 = GitText.IsValidUtf8(content);
        var enc = utf8 ? (Encoding)GitText.Utf8 : GitText.Korean;
        file.EncodingName = utf8 ? "UTF-8" : "EUC-KR";
        // UTF-8 BOM 은 화면에서 빼고 보여줌
        if (lines.Count > 0 && lines[0].Length >= 3 && lines[0][0] == 0xEF && lines[0][1] == 0xBB && lines[0][2] == 0xBF)
            lines[0] = lines[0][3..];

        var hunk = new DiffHunk { OldStart = 0, OldCount = 0, NewStart = 1, NewCount = lines.Count };
        int n = 1;
        foreach (var raw in lines)
        {
            if (n > MaxLines)
            {
                file.Truncated = true;
                break;
            }
            hunk.Lines.Add(new DiffLine { Kind = DiffLineKind.Added, Text = enc.GetString(raw).TrimEnd('\r'), Raw = raw, NewNo = n++ });
        }
        if (!endsWithNewline && !file.Truncated)
            hunk.Lines.Add(new DiffLine { Kind = DiffLineKind.NoNewline, Text = "파일 끝에 줄바꿈 없음", Raw = Array.Empty<byte>() });
        file.Hunks.Add(hunk);
        return file;
    }
}

// 덩어리(hunk) 하나, 또는 그 안의 고른 줄만으로 패치 만들기 (git apply 로 넣음)
//  - 올리기(스테이지): 정방향. 고른 + 는 그대로, 안 고른 + 는 뺌. 고른 - 는 그대로, 안 고른 - 는 문맥(공백)으로
//  - 내리기/버리기: 역방향(git apply -R). 고른 + 는 그대로, 안 고른 + 는 문맥으로. 고른 - 는 그대로, 안 고른 - 는 뺌
//    (역방향은 "새 쪽" 내용에 대고 되돌리는 거라 남길 줄의 역할이 반대)
public static class PatchBuilder
{
    public static byte[]? Build(FileDiff file, DiffHunk hunk, ISet<DiffLine>? selected, bool reverse)
    {
        var body = new List<(char Prefix, byte[] Raw)>();
        bool lastKept = false;
        int oldCount = 0, newCount = 0;
        bool anyChange = false;

        foreach (var line in hunk.Lines)
        {
            bool pick = selected == null || selected.Contains(line);
            switch (line.Kind)
            {
                case DiffLineKind.Context:
                    body.Add((' ', line.Raw));
                    oldCount++; newCount++;
                    lastKept = true;
                    break;
                case DiffLineKind.Added:
                    if (pick)
                    {
                        body.Add(('+', line.Raw));
                        newCount++;
                        anyChange = true;
                        lastKept = true;
                    }
                    else if (reverse)
                    {
                        body.Add((' ', line.Raw));
                        oldCount++; newCount++;
                        lastKept = true;
                    }
                    else lastKept = false;
                    break;
                case DiffLineKind.Removed:
                    if (pick)
                    {
                        body.Add(('-', line.Raw));
                        oldCount++;
                        anyChange = true;
                        lastKept = true;
                    }
                    else if (!reverse)
                    {
                        body.Add((' ', line.Raw));
                        oldCount++; newCount++;
                        lastKept = true;
                    }
                    else lastKept = false;
                    break;
                case DiffLineKind.NoNewline:
                    if (lastKept) body.Add(('\\', GitText.Utf8.GetBytes(" No newline at end of file")));
                    break;
            }
        }
        if (!anyChange) return null;

        int start = reverse ? hunk.NewStart : hunk.OldStart;
        using var ms = new MemoryStream();
        foreach (var h in file.HeaderLines)
        {
            ms.Write(h);
            ms.WriteByte((byte)'\n');
        }
        var header = GitText.Utf8.GetBytes($"@@ -{start},{oldCount} +{start},{newCount} @@\n");
        ms.Write(header);
        foreach (var (prefix, raw) in body)
        {
            ms.WriteByte((byte)prefix);
            ms.Write(raw);
            ms.WriteByte((byte)'\n');
        }
        return ms.ToArray();
    }
}
