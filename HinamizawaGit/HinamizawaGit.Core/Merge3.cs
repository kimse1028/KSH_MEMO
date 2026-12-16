using System.Text;

namespace HinamizawaGit.Core;

// ===================== 줄 단위 비교 (Myers) =====================

// 두 줄 목록에서 같은 줄이 이어진 구간들. 마지막에 (a 길이, b 길이, 0) 을 붙여 끝을 알림
public static class LineDiff
{
    public readonly record struct Block(int A, int B, int Length);

    // 너무 다른 두 파일은 비교를 그만두고 "가운데 통째로 다름"으로 봄 (멈춘 것처럼 보이지 않게)
    private const int MaxEditDistance = 6000;

    public static List<Block> MatchingBlocks(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        // 줄을 숫자로 바꿔서 비교 (문자열 비교를 줄임)
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string s)
        {
            if (!ids.TryGetValue(s, out var id)) ids[s] = id = ids.Count;
            return id;
        }
        var A = new int[a.Count];
        var B = new int[b.Count];
        for (int i = 0; i < A.Length; i++) A[i] = Id(a[i]);
        for (int i = 0; i < B.Length; i++) B[i] = Id(b[i]);

        int n = A.Length, m = B.Length;
        int pre = 0;
        while (pre < n && pre < m && A[pre] == B[pre]) pre++;
        int suf = 0;
        while (suf < n - pre && suf < m - pre && A[n - 1 - suf] == B[m - 1 - suf]) suf++;

        var pairs = Myers(A, pre, n - suf, B, pre, m - suf);

        var blocks = new List<Block>();
        if (pre > 0) blocks.Add(new Block(0, 0, pre));
        int k = 0;
        while (k < pairs.Count)
        {
            var (x, y) = pairs[k];
            int len = 1;
            while (k + len < pairs.Count && pairs[k + len].A == x + len && pairs[k + len].B == y + len) len++;
            blocks.Add(new Block(x, y, len));
            k += len;
        }
        if (suf > 0) blocks.Add(new Block(n - suf, m - suf, suf));
        blocks.Add(new Block(n, m, 0));
        return blocks;
    }

    // A[a0..a1) 와 B[b0..b1) 의 가장 짧은 편집에서 같은 줄 쌍 (앞에서부터 순서대로)
    private static List<(int A, int B)> Myers(int[] A, int a0, int a1, int[] B, int b0, int b1)
    {
        int N = a1 - a0, M = b1 - b0;
        var result = new List<(int A, int B)>();
        if (N == 0 || M == 0) return result;
        int max = N + M;
        int limit = Math.Min(max, MaxEditDistance);
        var V = new int[2 * max + 2];
        int off = max + 1;
        var trace = new List<int[]>();
        bool found = false;
        for (int d = 0; d <= limit && !found; d++)
        {
            var snap = new int[2 * d + 1];
            for (int k = -d; k <= d; k += 2)
            {
                int x = k == -d || (k != d && V[off + k - 1] < V[off + k + 1]) ? V[off + k + 1] : V[off + k - 1] + 1;
                int y = x - k;
                while (x < N && y < M && A[a0 + x] == B[b0 + y]) { x++; y++; }
                V[off + k] = x;
                snap[k + d] = x;
                if (x >= N && y >= M) { found = true; break; }
            }
            trace.Add(snap);
        }
        if (!found) return result;   // 너무 다름: 같은 줄 없음으로 봄

        int cx = N, cy = M;
        for (int d = trace.Count - 1; d > 0; d--)
        {
            var prev = trace[d - 1];
            int k = cx - cy;
            int pk = k == -d || (k != d && prev[k - 1 + d - 1] < prev[k + 1 + d - 1]) ? k + 1 : k - 1;
            int px = prev[pk + d - 1], py = px - pk;
            while (cx > px && cy > py)
            {
                cx--; cy--;
                result.Add((a0 + cx, b0 + cy));
            }
            cx = px; cy = py;
        }
        while (cx > 0 && cy > 0)
        {
            cx--; cy--;
            result.Add((a0 + cx, b0 + cy));
        }
        result.Reverse();
        return result;
    }
}

// ===================== 3방향 병합 =====================

public enum MergeChunkKind
{
    Unchanged,   // 셋 다 같음
    Ours,        // 내 쪽만 바꿈 -> 자동으로 내 쪽
    Theirs,      // 받는 쪽만 바꿈 -> 자동으로 받는 쪽
    Same,        // 양쪽이 똑같이 바꿈 -> 자동
    Conflict,    // 양쪽이 다르게 바꿈 -> 사람이 골라야 함
}

// 기준(공통 조상) / 내 쪽 / 받는 쪽 에서 같은 자리의 줄 범위
public sealed record MergeChunk(MergeChunkKind Kind, int BaseStart, int BaseCount, int OursStart, int OursCount, int TheirsStart, int TheirsCount)
{
    public bool IsChange => Kind != MergeChunkKind.Unchanged;
}

public static class Merge3
{
    public static List<MergeChunk> Compute(IReadOnlyList<string> baseLines, IReadOnlyList<string> ours, IReadOnlyList<string> theirs)
    {
        var raw = new List<MergeChunk>();
        int iz = 0, ia = 0, ib = 0;
        foreach (var (zmatch, zend, amatch, aend, bmatch, bend) in SyncRegions(baseLines, ours, theirs))
        {
            int lenA = amatch - ia, lenB = bmatch - ib, lenZ = zmatch - iz;
            if (lenA > 0 || lenB > 0 || lenZ > 0)
            {
                bool aSameB = Equal(ours, ia, amatch, theirs, ib, bmatch);
                bool aSameZ = Equal(ours, ia, amatch, baseLines, iz, zmatch);
                bool bSameZ = Equal(theirs, ib, bmatch, baseLines, iz, zmatch);
                MergeChunkKind kind;
                if (aSameZ && bSameZ) kind = MergeChunkKind.Unchanged;
                else if (aSameB) kind = MergeChunkKind.Same;
                else if (aSameZ) kind = MergeChunkKind.Theirs;
                else if (bSameZ) kind = MergeChunkKind.Ours;
                else kind = MergeChunkKind.Conflict;
                raw.Add(new MergeChunk(kind, iz, lenZ, ia, lenA, ib, lenB));
            }
            if (zend > zmatch)
                raw.Add(new MergeChunk(MergeChunkKind.Unchanged, zmatch, zend - zmatch, amatch, aend - amatch, bmatch, bend - bmatch));
            iz = zend; ia = aend; ib = bend;
        }

        // 충돌 덩어리에서 양쪽이 똑같은 앞뒤 줄은 충돌 밖으로 뺌 (git 과 같은 방식)
        var chunks = new List<MergeChunk>();
        foreach (var c in raw)
        {
            if (c.Kind != MergeChunkKind.Conflict) { Add(chunks, c); continue; }
            int pre = 0;
            while (pre < c.OursCount && pre < c.TheirsCount && ours[c.OursStart + pre] == theirs[c.TheirsStart + pre]) pre++;
            int suf = 0;
            while (suf < c.OursCount - pre && suf < c.TheirsCount - pre
                   && ours[c.OursStart + c.OursCount - 1 - suf] == theirs[c.TheirsStart + c.TheirsCount - 1 - suf]) suf++;
            if (pre == 0 && suf == 0) { Add(chunks, c); continue; }
            if (pre > 0) Add(chunks, new MergeChunk(MergeChunkKind.Same, c.BaseStart, 0, c.OursStart, pre, c.TheirsStart, pre));
            int oc = c.OursCount - pre - suf, tc = c.TheirsCount - pre - suf;
            if (oc > 0 || tc > 0)
                Add(chunks, new MergeChunk(MergeChunkKind.Conflict, c.BaseStart, c.BaseCount, c.OursStart + pre, oc, c.TheirsStart + pre, tc));
            else if (c.BaseCount > 0)   // 앞뒤가 다 같으면 = 양쪽이 같게 바꿈 (기준 줄은 지움)
                Add(chunks, new MergeChunk(MergeChunkKind.Same, c.BaseStart, c.BaseCount, c.OursStart + pre, 0, c.TheirsStart + pre, 0));
            if (suf > 0)
                Add(chunks, new MergeChunk(MergeChunkKind.Same, c.BaseStart + c.BaseCount, 0, c.OursStart + c.OursCount - suf, suf, c.TheirsStart + c.TheirsCount - suf, suf));
        }
        return chunks;
    }

    // 붙어 있는 같은 종류(충돌 빼고)는 하나로
    private static void Add(List<MergeChunk> list, MergeChunk c)
    {
        if (list.Count > 0 && c.Kind != MergeChunkKind.Conflict && list[^1].Kind == c.Kind
            && list[^1].BaseStart + list[^1].BaseCount == c.BaseStart
            && list[^1].OursStart + list[^1].OursCount == c.OursStart
            && list[^1].TheirsStart + list[^1].TheirsCount == c.TheirsStart)
        {
            var p = list[^1];
            list[^1] = p with { BaseCount = p.BaseCount + c.BaseCount, OursCount = p.OursCount + c.OursCount, TheirsCount = p.TheirsCount + c.TheirsCount };
            return;
        }
        list.Add(c);
    }

    // 기준 줄이 양쪽 모두에서 같은 줄과 짝지어진 구간 (bzr merge3 의 sync region)
    private static List<(int, int, int, int, int, int)> SyncRegions(IReadOnlyList<string> z, IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        var am = LineDiff.MatchingBlocks(z, a);
        var bm = LineDiff.MatchingBlocks(z, b);
        var list = new List<(int, int, int, int, int, int)>();
        int ia = 0, ib = 0;
        while (ia < am.Count && ib < bm.Count)
        {
            var (abase, amatch, alen) = am[ia];
            var (bbase, bmatch, blen) = bm[ib];
            int s = Math.Max(abase, bbase), e = Math.Min(abase + alen, bbase + blen);
            if (s < e)
            {
                int asub = amatch + (s - abase), bsub = bmatch + (s - bbase), len = e - s;
                list.Add((s, e, asub, asub + len, bsub, bsub + len));
            }
            if (abase + alen < bbase + blen) ia++;
            else ib++;
        }
        list.Add((z.Count, z.Count, a.Count, a.Count, b.Count, b.Count));
        return list;
    }

    private static bool Equal(IReadOnlyList<string> x, int x0, int x1, IReadOnlyList<string> y, int y0, int y1)
    {
        if (x1 - x0 != y1 - y0) return false;
        for (int i = 0; i < x1 - x0; i++)
            if (x[x0 + i] != y[y0 + i]) return false;
        return true;
    }
}

// ===================== 글자 파일 읽기/쓰기 (줄바꿈, BOM, 인코딩 유지) =====================

public sealed class TextContent
{
    public static readonly TextContent Empty = new() { Lines = Array.Empty<string>() };

    public required string[] Lines { get; init; }
    public string Eol { get; init; } = "\n";             // 줄바꿈이 더 많이 쓰인 쪽 (\r\n / \n)
    public bool HasBom { get; init; }
    public bool FinalNewline { get; init; } = true;
    public bool IsKorean { get; init; }                  // UTF-8 이 아니면 CP949 로 읽음
    public string EncodingName => IsKorean ? "EUC-KR" : "UTF-8";

    public static bool LooksBinary(byte[] bytes)
    {
        int probe = Math.Min(bytes.Length, 8000);
        for (int i = 0; i < probe; i++)
            if (bytes[i] == 0) return true;
        return false;
    }

    public static TextContent Decode(byte[] bytes)
    {
        if (bytes.Length == 0) return new TextContent { Lines = Array.Empty<string>(), FinalNewline = false };
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var body = bom ? bytes.AsSpan(3) : bytes.AsSpan();
        bool utf8 = GitText.IsValidUtf8(body);
        var text = (utf8 ? (Encoding)GitText.Utf8 : GitText.Korean).GetString(body);
        int crlf = 0, lf = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '\n') continue;
            if (i > 0 && text[i - 1] == '\r') crlf++; else lf++;
        }
        bool final = text.EndsWith('\n');
        var lines = text.Split('\n');
        if (final) lines = lines[..^1];
        for (int i = 0; i < lines.Length; i++)
            if (lines[i].EndsWith('\r')) lines[i] = lines[i][..^1];
        return new TextContent
        {
            Lines = lines, Eol = crlf > lf ? "\r\n" : "\n", HasBom = bom, FinalNewline = final, IsKorean = !utf8,
        };
    }

    // 이 파일과 같은 형식(줄바꿈, BOM, 인코딩, 끝 줄바꿈)으로 줄들을 바이트로
    public byte[] Encode(IEnumerable<string> lines, string? eol = null)
    {
        var list = lines.ToList();
        var sb = new StringBuilder();
        var e = eol ?? Eol;
        for (int i = 0; i < list.Count; i++)
        {
            sb.Append(list[i]);
            if (i < list.Count - 1 || FinalNewline) sb.Append(e);
        }
        var enc = IsKorean ? GitText.Korean : GitText.Utf8;
        var body = enc.GetBytes(sb.ToString());
        if (!HasBom) return body;
        var all = new byte[body.Length + 3];
        all[0] = 0xEF; all[1] = 0xBB; all[2] = 0xBF;
        body.CopyTo(all, 3);
        return all;
    }

    // <<<<<<< ======= >>>>>>> 표시 줄 수 (해결됨 표시 전에 남았는지 확인)
    public static int CountMarkers(IEnumerable<string> lines)
        => lines.Count(l => l.StartsWith("<<<<<<< ") || l == "<<<<<<<" || l.StartsWith(">>>>>>> ") || l == ">>>>>>>");
}

// 충돌 파일 하나를 3단 화면에 보여줄 재료
public sealed class ConflictFile
{
    public required string Path { get; init; }
    public required ConflictKind Kind { get; init; }
    public TextContent? Base { get; init; }       // 없으면 양쪽에서 새로 만든 파일
    public TextContent? Ours { get; init; }       // 없으면 그쪽에서 지움
    public TextContent? Theirs { get; init; }
    public bool IsBinary { get; init; }
    public bool TooLarge { get; init; }
    public string WorkingEol { get; init; } = "\n";   // 지금 작업 폴더 파일의 줄바꿈 (Windows 에서 autocrlf 면 \r\n)
    public List<MergeChunk> Chunks { get; init; } = new();

    // 3단 화면으로 풀 수 있음 (양쪽에 글자 파일이 있음)
    public bool CanMerge => !IsBinary && !TooLarge && Ours != null && Theirs != null;
    public int ConflictCount => Chunks.Count(c => c.Kind == MergeChunkKind.Conflict);
    public int AutoCount => Chunks.Count(c => c.Kind is MergeChunkKind.Ours or MergeChunkKind.Theirs or MergeChunkKind.Same);

    // 저장할 때 형식: 내 쪽 파일 형식 + 작업 폴더 줄바꿈
    public byte[] Encode(IEnumerable<string> lines) => (Ours ?? Theirs ?? TextContent.Empty).Encode(lines, WorkingEol);

    // 각 쪽에서 바뀐 줄 수 (기준과 비교)
    public int ChangedLines(bool ours)
        => Chunks.Where(c => c.Kind is MergeChunkKind.Conflict or MergeChunkKind.Same || c.Kind == (ours ? MergeChunkKind.Ours : MergeChunkKind.Theirs))
                 .Sum(c => Math.Max(c.BaseCount, ours ? c.OursCount : c.TheirsCount));

    public static ConflictFile Build(string path, ConflictKind kind, byte[]? baseBytes, byte[]? oursBytes, byte[]? theirsBytes, string workingEol)
    {
        const int maxBytes = 3 * 1024 * 1024;
        bool binary = new[] { baseBytes, oursBytes, theirsBytes }.Any(b => b != null && TextContent.LooksBinary(b));
        bool large = new[] { baseBytes, oursBytes, theirsBytes }.Any(b => b != null && b.Length > maxBytes);
        if (binary || large)
            return new ConflictFile { Path = path, Kind = kind, IsBinary = binary, TooLarge = large, WorkingEol = workingEol };
        var z = baseBytes != null ? TextContent.Decode(baseBytes) : null;
        var a = oursBytes != null ? TextContent.Decode(oursBytes) : null;
        var b = theirsBytes != null ? TextContent.Decode(theirsBytes) : null;
        var chunks = a != null && b != null ? Merge3.Compute((z ?? TextContent.Empty).Lines, a.Lines, b.Lines) : new List<MergeChunk>();
        return new ConflictFile { Path = path, Kind = kind, Base = z, Ours = a, Theirs = b, WorkingEol = workingEol, Chunks = chunks };
    }
}

// 충돌 양쪽이 무엇인지 (화면 이름). 병합/리베이스/체리픽마다 ours/theirs 뜻이 다름
public sealed record ConflictSides(string Ours, string OursRole, string Theirs, string TheirsRole);
