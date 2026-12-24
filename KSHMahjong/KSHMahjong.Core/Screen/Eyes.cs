using System.Collections.Concurrent;

namespace KshMahjong.Core.Screen;

// 칸 하나를 본 결과. Tile = 패 id (0~36), 패가 없으면 -1. Sure = 얼마나 확실한지 0~1
public readonly record struct Look(int Tile, double Sure)
{
    public bool Face => Tile >= 0;
}

// 칸을 잘라서 무슨 패인지, 무슨 글자인지 알아봄
//  - 바탕은 무료 패 그림으로 학습한 신경망 (tiles.bin). 작혼 그림은 하나도 안 들어 있음
//  - 잘못 읽은 패를 사람이 고쳐 주면 그 칸 모양을 기억해 두고, 다음에 거의 같은 모양이 나오면 그걸로 답함 (이 PC 에만 저장)
//  - 화면이 안 바뀐 칸은 다시 안 봄
public sealed class Eyes
{
    public const int W = 36, H = 48;
    private const double Margin = 0.08;         // 칸 둘레를 조금 같이 봄 (패 모서리가 보여야 어긋난 칸을 가려냄)
    public const int None = 37;                 // Odds 에서 "여기엔 패가 없음" 자리

    private static readonly Lazy<Net> TileNet = new(() => Net.Load("tiles.bin"));
    private static readonly Lazy<Net> GlyphNet = new(() => Net.Load("glyphs.bin"));

    // 칸마다 마지막으로 본 그림과 답. 원래: 답을 Look(제일 그럴듯한 패 하나)으로 남겼음
    private readonly ConcurrentDictionary<Quad, (float[] Patch, float[] Odds)> _seen = new();
    private readonly List<Taught> _taught = new();
    private readonly object _lock = new();

    // 사람이 고쳐 준 모양 하나 (Tile -1 = 패가 아님). Patch = 36x48x3 (0~255)
    public sealed record Taught(int Tile, byte[] Patch)
    {
        internal float[] Shape { get; } = Normal(Patch.Select(b => (float)b).ToArray());
        internal double Spread { get; } = SpreadOf(Patch.Select(b => (float)b).ToArray());
        // 무늬가 없는 칸(빈 책상보, 흐린 얼룩)을 어느 패라고 알려 준 것은 모양으로 안 씀: 다른 빈칸까지 다 그 패가 됨. 그 칸만 고침 (Steady.Fix)
        internal bool Useful => Tile < 0 || Spread >= 12;
    }

    public IReadOnlyList<Taught> Lessons { get { lock (_lock) return _taught.ToArray(); } }

    public void Teach(Taught t)
    {
        lock (_lock)
        {
            // 같은 모양을 다르게 가르쳤으면 새 것이 이김
            _taught.RemoveAll(o => Same(o.Shape, t.Shape) > Match);
            _taught.Add(t);
        }
        _seen.Clear();
    }

    public void Forget()
    {
        lock (_lock) _taught.Clear();
        _seen.Clear();
    }

    // 창 크기가 바뀌었을 때 등
    public void Reset() => _seen.Clear();

    // 칸 자리를 다시 맞출 때마다 새 칸으로 남아서, 오래 켜 두면 끝없이 늘어남 -> 넘치면 비움 (칸 하나에 20KB. 판 하나는 150칸쯤)
    public void Trim()
    {
        if (_seen.Count > 1500) _seen.Clear();
    }

    private const double Match = 0.94;

    public static float[] Patch(Frame f, Fit fit, Quad q)
    {
        var p = new float[W * H * 3];
        f.Cut(q.Grow(Margin), fit, W, H, p);
        return p;
    }

    // 이 칸은 사실 이 패 (사람이 알려 줌)
    public static Taught Lesson(Frame f, Fit fit, Quad q, int tile) => new(tile, Patch(f, fit, q).Select(v => (byte)Math.Clamp(v + 0.5f, 0, 255)).ToArray());

    public Look Tile(Frame f, Fit fit, Quad q) => Top(Odds(f, fit, q));

    // 이 칸이 어느 패일 확률 서른일곱에 "패가 없음"(None) 까지. 여러 칸을 한꺼번에 맞춰 볼 때 씀 (v3.9.3)
    public float[] Odds(Frame f, Fit fit, Quad q)
    {
        var p = Patch(f, fit, q);
        // 그림이 그대로면 다시 안 봄. 헷갈렸던 칸은 조금만 바뀌어도 다시 봄: 디스코드는 화면이 바뀐 직후에 흐릿했다가 서서히 또렷해짐
        // 원래: 확실하든 아니든 2.5 안쪽이면 처음 본 답을 그대로 씀 (흐릿할 때 잘못 본 답이 계속 남았음)
        if (_seen.TryGetValue(q, out var old) && Near(old.Patch, p, Top(old.Odds).Sure > 0.97 ? 2.5f : 0.8f)) return old.Odds;
        var odds = Judge(p);
        _seen[q] = (p, odds);
        return odds;
    }

    public static Look Top(float[] odds)
    {
        int top = 0;
        for (int i = 1; i < odds.Length; i++) if (odds[i] > odds[top]) top = i;
        return top == None ? new(-1, odds[top]) : new(top, odds[top]);
    }

    // 자리를 찾느라 둘레를 훑을 때: 한 번 보고 마는 칸이라 기억하지 않음
    public Look Glance(Frame f, Fit fit, Quad q) => Top(Judge(Patch(f, fit, q)));

    private float[] Judge(float[] p)
    {
        Taught[] taught;
        lock (_lock) taught = _taught.ToArray();
        if (taught.Length > 0)
        {
            var shape = Normal((float[])p.Clone());
            double spread = SpreadOf(p);
            // 대비도 비슷해야 같은 칸 (v3.9.3. 원래: 모양만 봐서, 밋밋한 칸을 한 번 알려 주면 엉뚱한 칸까지 그 패로 읽힐 수 있었음)
            var (best, like) = taught.Select(t => (t, t.Useful && t.Spread < spread * 1.8 + 4 && spread < t.Spread * 1.8 + 4 ? Same(t.Shape, shape) : 0)).MaxBy(x => x.Item2);
            if (like > Match)
            {
                var sure = new float[None + 1];
                sure[best.Tile < 0 ? None : best.Tile] = 1;
                return sure;
            }
        }
        return TileNet.Value.Run(p);
    }

    internal static bool Near(float[] a, float[] b, float limit = 2.5f)
    {
        float sum = 0;
        for (int i = 0; i < a.Length; i++) sum += Math.Abs(a[i] - b[i]);
        return sum / a.Length < limit;
    }

    // 색마다 평균에서 얼마나 퍼졌는지 = 무늬가 얼마나 뚜렷한지. 진짜 백(모서리가 보임) 27~36, 색이 입혀진 백 19~30, 빈 책상보 5~13 (재 봄)
    private static double SpreadOf(float[] v)
    {
        double sum = 0;
        for (int k = 0; k < 3; k++)
        {
            double mean = 0;
            for (int i = k; i < v.Length; i += 3) mean += v[i];
            mean /= v.Length / 3;
            for (int i = k; i < v.Length; i += 3) sum += (v[i] - mean) * (v[i] - mean);
        }
        return Math.Sqrt(sum / v.Length);
    }

    // 밝기·색·대비를 지운 모양 (색마다 평균 0, 크기 1)
    //  원래(v3.9.2): 세 색을 한꺼번에 평균 냄 -> 책상보 색만 같아도 "같은 모양" 이었음
    private static float[] Normal(float[] v)
    {
        float size = 0;
        for (int k = 0; k < 3; k++)
        {
            float mean = 0;
            for (int i = k; i < v.Length; i += 3) mean += v[i];
            mean /= v.Length / 3;
            for (int i = k; i < v.Length; i += 3) { v[i] -= mean; size += v[i] * v[i]; }
        }
        size = MathF.Sqrt(size) + 1e-3f;
        for (int i = 0; i < v.Length; i++) v[i] /= size;
        return v;
    }

    private static double Same(float[] a, float[] b)
    {
        float s = 0;
        for (int i = 0; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }

    // ================= 글자 =================
    // 0~9 숫자, 10~13 동남서북 (한자·한글·영어 머리글자), 14 그 밖
    public const int GlyphW = 20, GlyphH = 28;
    public const int East = 10, Other = 14;

    // 칸 안의 글자들을 왼쪽부터. pitch = 숫자 하나의 너비 (칸 높이에 비해, 0 이면 안 씀): 붙어 버린 숫자를 가름
    public static List<(int Glyph, double Sure)> Glyphs(Frame f, Fit fit, Quad q, double wide, double pitch = 0)
    {
        const int h = 40;
        int w = (int)Math.Round(h * wide);
        var patch = new float[w * h * 3];
        f.Cut(q, fit, w, h, patch);
        // 글자는 어두운 바탕에 밝은 색: 세 색 중 제일 밝은 값
        var g = new float[w * h];
        for (int i = 0; i < g.Length; i++) g[i] = Math.Max(patch[i * 3], Math.Max(patch[i * 3 + 1], patch[i * 3 + 2]));
        return Split(g, w, h, pitch * h).Select(r => Glyph(g, w, r)).ToList();
    }

    internal readonly record struct Box(int X0, int Y0, int X1, int Y1);

    internal static List<Box> Split(float[] g, int w, int h, double pitch)
    {
        var boxes = new List<Box>();
        var sorted = (float[])g.Clone();
        Array.Sort(sorted);
        float dark = sorted[sorted.Length / 3], light = sorted[(int)(sorted.Length * 0.985)];
        if (light - dark < 40) return boxes;
        float cut = dark + (light - dark) * 0.5f;
        var column = new int[w];
        for (int x = 0; x < w; x++) for (int y = 0; y < h; y++) if (g[y * w + x] > cut) column[x]++;
        for (int x = 0; x < w; x++)
        {
            if (column[x] == 0) continue;
            int from = x;
            while (x < w && column[x] > 0) x++;
            Add(from, x);
        }
        return boxes;

        void Add(int x0, int x1)
        {
            int y0 = h, y1 = 0;
            for (int y = 0; y < h; y++)
                for (int x = x0; x < x1; x++)
                    if (g[y * w + x] > cut) { y0 = Math.Min(y0, y); y1 = Math.Max(y1, y + 1); break; }
            if (y1 - y0 < h * 0.28) return;                                   // 점, 줄 조각
            int n = pitch > 0 ? (int)Math.Round((x1 - x0) / pitch) : 1;
            if (n <= 1) { boxes.Add(new(x0, y0, x1, y1)); return; }
            for (int i = 0; i < n; i++) boxes.Add(new(x0 + (x1 - x0) * i / n, y0, x0 + (x1 - x0) * (i + 1) / n, y1));
        }
    }

    // 글자 하나를 가운데 맞춰 정해진 크기로 (가로세로 비율은 그대로)
    internal static float[] Fitted(float[] g, int w, Box b)
    {
        int bw = b.X1 - b.X0, bh = b.Y1 - b.Y0;
        double k = Math.Min((GlyphW - 4) / (double)bw, (GlyphH - 4) / (double)bh);
        double ox = (GlyphW - bw * k) / 2, oy = (GlyphH - bh * k) / 2;
        var v = new float[GlyphW * GlyphH];
        float lo = float.MaxValue, hi = 0;
        int rows = g.Length / w;
        for (int y = 0; y < GlyphH; y++)
            for (int x = 0; x < GlyphW; x++)
            {
                double sx = Math.Clamp((x + 0.5 - ox) / k + b.X0 - 0.5, Math.Max(0, b.X0 - 1), Math.Min(w - 1, b.X1)), sy = Math.Clamp((y + 0.5 - oy) / k + b.Y0 - 0.5, 0, rows - 1);
                int x0 = (int)sx, y0 = (int)sy, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, rows - 1);
                float fx = (float)(sx - x0), fy = (float)(sy - y0);
                float s = (g[y0 * w + x0] * (1 - fx) + g[y0 * w + x1] * fx) * (1 - fy) + (g[y1 * w + x0] * (1 - fx) + g[y1 * w + x1] * fx) * fy;
                v[y * GlyphW + x] = s;
                lo = Math.Min(lo, s);
                hi = Math.Max(hi, s);
            }
        for (int i = 0; i < v.Length; i++) v[i] = (v[i] - lo) * 255 / Math.Max(1, hi - lo);
        return v;
    }

    private static (int, double) Glyph(float[] g, int w, Box b)
    {
        var a = GlyphNet.Value.Run(Fitted(g, w, b));
        int top = Array.IndexOf(a, a.Max());
        return (top, a[top]);
    }
}
