namespace KshMahjong.Core.Screen;

// 상대 셋이 컴퓨터인지 이름표로 확인
//  - 작혼 AI 방의 컴퓨터는 이름이 셋 다 "CPU(簡単)", "AI(Easy)" 처럼 "무엇(난이도)" 꼴임 (공식 안내서와 Steam 화면에서 확인)
//  - 사람 이름은 겹칠 수 없음. 그래서 (1) 세 이름표 글자 모양이 같고 (2) 괄호가 있으면 컴퓨터 셋. 글자를 읽지 않으니 어느 나라 말이든 됨
//  - 난이도를 섞은 방은 괄호 앞까지만 같음
public static class Names
{
    // Same = 셋이 같은 이름인데 괄호가 없음 (못 본 나라 말일 수 있음) -> 사람에게 이름표를 보여 주고 한 번 물음
    public enum Verdict { Unreadable, People, Same, Computers }

    // 이름표 글자 모양 (밝기, 한 점에 한 바이트)
    public sealed record Tag(byte[] Pixels, int Width, int Height);
    public sealed record Result(Verdict Verdict, double Left, double Right, bool Paren, Tag Tag);

    private const double Dots = 900;            // 화면 높이 1 을 몇 점으로 볼지

    private readonly record struct Gray(float[] V, int W, int H);

    // 흰 글자만 남김: 세 색 중 제일 어두운 값 (색이 있는 배경은 낮아짐)
    private static Gray Cut(Frame f, Fit fit, Quad q)
    {
        int w = (int)((q.B.X - q.A.X) * Dots), h = (int)((q.D.Y - q.A.Y) * Dots);
        var c = new float[w * h * 3];
        f.Cut(q, fit, w, h, c);
        var g = new float[w * h];
        for (int i = 0; i < g.Length; i++) g[i] = Math.Min(c[i * 3], Math.Min(c[i * 3 + 1], c[i * 3 + 2]));
        return new(g, w, h);
    }

    // known: 사람이 "컴퓨터 맞음" 이라고 해 둔 이름표
    public static Result Check(Frame f, Fit fit, IReadOnlyList<Tag>? known = null)
    {
        var nothing = new Result(Verdict.Unreadable, 0, 0, false, new(Array.Empty<byte>(), 0, 0));
        var view = fit.View;                        // 이름표 높이는 화면 비율마다 다름
        var top = Cut(f, fit, view.NameTop);
        if (Text(top) is not { } box) return nothing;
        var tag = Crop(top, box);
        double half = Math.Min(1.12, Math.Max(fit.X, f.Width - fit.X) / fit.Scale);
        var left = Cut(f, fit, Quad.Box(-half, view.NameSides.From, half - 0.68, view.NameSides.High));
        var right = Cut(f, fit, Quad.Box(0.68, view.NameSides.From, half - 0.68, view.NameSides.High));

        var letters = Letters(tag);
        int open = Paren(tag, letters);
        var pixels = tag.V.Select(v => (byte)Math.Clamp(v, 0, 255)).ToArray();
        double l = Best(left, tag), r = Best(right, tag);
        if (open > 0 && Math.Min(l, r) < Same)
        {
            // 난이도가 섞인 방: 여는 괄호까지만
            var head = Crop(tag, (0, 0, open, tag.H));
            double hl = Best(left, head), hr = Best(right, head);
            if (Math.Min(hl, hr) > 0.86) (l, r) = (hl, hr);
        }
        bool same = Math.Min(l, r) > Same;
        // 옆 이름표가 가려졌을 뿐인지 (메뉴를 펼쳤을 때 등), 정말 다른 이름인지
        bool hidden = Math.Min(l, r) < Same && Math.Max(l, r) > Same && open > 0;
        var label = new Tag(pixels, tag.W, tag.H);
        bool sure = open > 0 || same && known != null && known.Any(k => Alike(k, tag));
        return new(same ? sure ? Verdict.Computers : Verdict.Same : hidden ? Verdict.Unreadable : Verdict.People, l, r, open > 0, label);
    }

    // 폭이 거의 같고 겹쳐서 닮음 (자르는 자리가 한두 점 달라도 되게 둘레를 넓혀서 봄)
    private static bool Alike(Tag a, Gray b)
    {
        if (Math.Abs(a.Width - b.W) > 4 || Math.Abs(a.Height - b.H) > 4) return false;
        const int pad = 5;
        var big = new float[(b.W + 2 * pad) * (b.H + 2 * pad)];
        for (int y = 0; y < b.H; y++) Array.Copy(b.V, y * b.W, big, (y + pad) * (b.W + 2 * pad) + pad, b.W);
        return Best(new(big, b.W + 2 * pad, b.H + 2 * pad), new(a.Pixels.Select(v => (float)v).ToArray(), a.Width, a.Height)) > Same;
    }

    private const double Same = 0.8;

    // 글자가 있는 네모 (밝은 줄 묶음 중 제일 두꺼운 것)
    private static (int X0, int Y0, int X1, int Y1)? Text(Gray g)
    {
        var sorted = (float[])g.V.Clone();
        Array.Sort(sorted);
        float dark = sorted[sorted.Length / 3], light = sorted[(int)(sorted.Length * 0.99)];
        if (light < 110 || light - dark < 70) return null;
        float cut = dark + (light - dark) * 0.45f;
        var rows = new int[g.H];
        for (int y = 0; y < g.H; y++) for (int x = 0; x < g.W; x++) if (g.V[y * g.W + x] > cut) rows[y]++;
        (int From, int To) band = (0, 0);
        for (int y = 0; y < g.H; y++)
        {
            // 글자 줄은 켜진 점이 조금씩, 초상화 테두리 같은 가로줄은 거의 다 켜짐
            if (rows[y] < 2 || rows[y] > g.W * 0.62) continue;
            int from = y;
            while (y < g.H && rows[y] >= 2 && rows[y] <= g.W * 0.62) y++;
            if (y - from > band.To - band.From) band = (from, y);
        }
        if (band.To - band.From < 9) return null;
        int x0 = g.W, x1 = 0;
        for (int y = band.From; y < band.To; y++)
            for (int x = 0; x < g.W; x++)
                if (g.V[y * g.W + x] > cut) { x0 = Math.Min(x0, x); x1 = Math.Max(x1, x + 1); }
        return x1 - x0 < 12 ? null : (Math.Max(0, x0 - 1), Math.Max(0, band.From - 1), Math.Min(g.W, x1 + 1), Math.Min(g.H, band.To + 1));
    }

    private static Gray Crop(Gray g, (int X0, int Y0, int X1, int Y1) b)
    {
        int w = b.X1 - b.X0, h = b.Y1 - b.Y0;
        var v = new float[w * h];
        for (int y = 0; y < h; y++) Array.Copy(g.V, (y + b.Y0) * g.W + b.X0, v, y * w, w);
        return new(v, w, h);
    }

    private static List<Eyes.Box> Letters(Gray g)
    {
        var sorted = (float[])g.V.Clone();
        Array.Sort(sorted);
        float cut = sorted[sorted.Length / 3] + (sorted[(int)(sorted.Length * 0.98)] - sorted[sorted.Length / 3]) * 0.42f;
        var list = new List<Eyes.Box>();
        bool On(int x) { for (int y = 0; y < g.H; y++) if (g.V[y * g.W + x] > cut) return true; return false; }
        for (int x = 0; x < g.W; x++)
        {
            if (!On(x)) continue;
            int from = x;
            while (x < g.W && On(x)) x++;
            list.Add(new(from, 0, x, g.H));
        }
        return list;
    }

    // 끝 글자가 ")" 이고, 좌우를 뒤집은 "(" 가 앞쪽에 있는지. 있으면 "(" 바로 뒤 자리
    private static int Paren(Gray g, List<Eyes.Box> letters)
    {
        if (letters.Count < 4) return 0;
        var last = letters[^1];
        int w = last.X1 - last.X0;
        if (w > g.H * 0.5 || w < 2) return 0;
        // ")" 는 가운데가 오른쪽으로 불룩함
        double Lean(int x0, int x1, double from, double to)
        {
            double sum = 0, at = 0;
            for (int y = (int)(g.H * from); y < (int)(g.H * to); y++)
                for (int x = x0; x < x1; x++) { float v = Math.Max(0, g.V[y * g.W + x] - 60); sum += v; at += v * (x - x0 + 0.5); }
            return sum == 0 ? 0.5 : at / sum / (x1 - x0);
        }
        bool Bulge(Eyes.Box b, int side)
        {
            double mid = Lean(b.X0, b.X1, 0.35, 0.68), end = (Lean(b.X0, b.X1, 0, 0.2) + Lean(b.X0, b.X1, 0.82, 1)) / 2;
            return (mid - end) * side > 0.12;
        }
        if (!Bulge(last, 1)) return 0;
        for (int i = 1; i < letters.Count - 1; i++)
        {
            var b = letters[i];
            if (Math.Abs(b.X1 - b.X0 - w) <= Math.Max(2, w * 0.5) && Bulge(b, -1)) return b.X1;
        }
        return 0;
    }

    // 넓은 그림 안에서 이 모양과 제일 닮은 곳 (밝기를 지운 닮음 0~1)
    private static double Best(Gray big, Gray small)
    {
        int n = small.V.Length;
        if (big.W < small.W || big.H < small.H) return 0;
        float mean = small.V.Average();
        var t = small.V.Select(v => v - mean).ToArray();
        double size = Math.Sqrt(t.Sum(v => (double)v * v)) + 1e-6;
        var rows = new double[big.H - small.H + 1];
        Parallel.For(0, rows.Length, y =>
        {
            double top = 0;
            for (int x = 0; x + small.W <= big.W; x++)
            {
                double sum = 0, square = 0, cross = 0;
                for (int j = 0; j < small.H; j++)
                {
                    var a = big.V.AsSpan((y + j) * big.W + x, small.W);
                    var b = t.AsSpan(j * small.W, small.W);
                    float s = 0, q = 0, c = 0;
                    for (int i = 0; i < a.Length; i++) { s += a[i]; q += a[i] * a[i]; c += a[i] * b[i]; }
                    sum += s; square += q; cross += c;
                }
                double spread = Math.Sqrt(Math.Max(1, square - sum * sum / n));
                if (spread / Math.Sqrt(n) < 12) continue;                          // 밋밋한 곳
                top = Math.Max(top, cross / (spread * size));
            }
            rows[y] = top;
        });
        return rows.Max();
    }
}
