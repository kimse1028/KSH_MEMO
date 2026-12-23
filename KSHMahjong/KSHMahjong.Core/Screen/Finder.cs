namespace KshMahjong.Core.Screen;

// 캡처한 창 안에서 게임 화면이 어디 있는지 찾기 (디스코드 창은 둘레에 검은 띠와 단추가 있음)
//  1) 작게 줄인 그림에서 가운데 점수판의 선들과 겹치는 크기·자리를 전부 훑음
//  2) 원래 크기에서 조금씩 움직여 딱 맞춤. 손패가 보이면 손패 사이 틈까지 같이 봄 (양끝이 멀어서 크기가 정확해짐)
public static class Finder
{
    public readonly record struct Found(Fit Fit, double Score);

    // 밝기의 기울기 (가로, 세로). 세기는 둘레에 비해 얼마나 뚜렷한지로 0~1
    private sealed class Slope
    {
        public readonly int W, H;
        private readonly float[] _x, _y;

        public Slope(float[] gray, int w, int h)
        {
            W = w; H = h;
            _x = new float[w * h];
            _y = new float[w * h];
            for (int y = 1; y < h - 1; y++)
                for (int x = 1; x < w - 1; x++)
                {
                    int i = y * w + x;
                    float gx = gray[i + 1] - gray[i - 1] + (gray[i + 1 - w] - gray[i - 1 - w] + gray[i + 1 + w] - gray[i - 1 + w]) / 2;
                    float gy = gray[i + w] - gray[i - w] + (gray[i + w - 1] - gray[i - w - 1] + gray[i + w + 1] - gray[i - w + 1]) / 2;
                    float size = MathF.Sqrt(gx * gx + gy * gy), k = size < 6 ? 0 : 1 / (size + 24);        // 어두운 화면의 약한 선도 세게
                    _x[i] = gx * k;
                    _y[i] = gy * k;
                }
        }

        // 방향까지 맞는 만큼
        public float Along(double px, double py, float nx, float ny)
        {
            int x = (int)Math.Round(px), y = (int)Math.Round(py);
            if ((uint)x >= (uint)W || (uint)y >= (uint)H) return 0;
            int i = y * W + x;
            return Math.Abs(_x[i] * nx + _y[i] * ny);
        }
    }

    private readonly record struct Dot(float X, float Y, float Nx, float Ny);

    private static readonly Dot[] Board = Dots(Camera.Outline(), 0.0045);

    private static Dot[] Dots(IEnumerable<(Pt From, Pt To)> lines, double step)
    {
        var dots = new List<Dot>();
        foreach (var (a, b) in lines)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
            int n = Math.Max(2, (int)(len / step));
            for (int i = 0; i <= n; i++) dots.Add(new((float)(a.X + dx * i / n), (float)(a.Y + dy * i / n), (float)(-dy / len), (float)(dx / len)));
        }
        return dots.ToArray();
    }

    // 손패 13장 사이 틈과 위쪽 선 (장수가 적어도 왼쪽부터 있으니 첫 몇 장만 봐도 됨)
    private static Dot[] HandDots(int tiles)
    {
        var (left, step, top) = Camera.HandGrid;
        var lines = new List<(Pt, Pt)>();
        for (int i = 0; i < tiles; i++)
        {
            double x = left + i * step;
            lines.Add((new(x + 0.001, top + 0.02), new(x + 0.001, top + 0.10)));
            lines.Add((new(x + 0.083, top + 0.02), new(x + 0.083, top + 0.10)));
        }
        return Dots(lines, 0.006);
    }

    private static double Match(Slope s, Dot[] dots, Fit f, int skip = 1)
    {
        float sum = 0;
        int n = 0;
        for (int i = 0; i < dots.Length; i += skip, n++)
        {
            ref readonly var d = ref dots[i];
            sum += s.Along(f.X + d.X * f.Scale, f.Y + d.Y * f.Scale, d.Nx, d.Ny);
        }
        return sum / n;
    }

    // 밝기 그림을 scale 배로 줄이거나 늘림 (줄일 땐 평균)
    private static (float[] Gray, int W, int H) Resize(Frame f, double scale)
    {
        int w = Math.Max(8, (int)(f.Width * scale)), h = Math.Max(8, (int)(f.Height * scale));
        var g = new float[w * h];
        double k = 1 / scale;
        int n = Math.Max(1, (int)Math.Round(k));
        Parallel.For(0, h, y =>
        {
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                int count = 0;
                int sx = (int)(x * k), sy = (int)(y * k);
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        int px = sx + i, py = sy + j;
                        if (px >= f.Width || py >= f.Height) continue;
                        int p = (py * f.Width + px) * 4;
                        sum += f.Data[p] * 0.114f + f.Data[p + 1] * 0.587f + f.Data[p + 2] * 0.299f;
                        count++;
                    }
                g[y * w + x] = sum / Math.Max(1, count);
            }
        });
        return (g, w, h);
    }

    private const double Small = 230;           // 훑을 때 게임 화면 높이를 이만큼으로 줄임

    public static Found? Find(Frame frame, Eyes eyes)
    {
        // 게임 화면 높이 = 창 높이의 38~102%
        var sizes = new List<double>();
        for (double s = frame.Height * 1.02; s >= Math.Max(260, frame.Height * 0.38); s /= 1.02) sizes.Add(s);
        var best = new List<Found>();
        // 코어는 절반만: 기다리는 동안에도 가끔 도는 일이라 다른 프로그램을 느리게 하면 안 됨
        Parallel.ForEach(sizes, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, size =>
        {
            double k = Small / size;
            var (g, w, h) = Resize(frame, k);
            var slope = new Slope(g, w, h);
            // 점수판이 다 보이는 자리만 (가운데 ±0.2 정도), 게임 화면은 창 안에 거의 들어와 있음
            int x0 = (int)(Small * 0.75), x1 = w - x0, y0 = (int)(Small * 0.44), y1 = h - (int)(Small * 0.44);
            if (x1 < x0) { x0 = x1 = w / 2; }
            var top = new Found(default, 0);
            for (int y = y0; y <= Math.Max(y0, y1); y++)
                for (int x = x0; x <= x1; x++)
                {
                    var f = new Fit(Small, x, y);
                    double rough = Match(slope, Board, f, 7);
                    if (rough < Math.Max(0.07, top.Score * 0.8)) continue;       // 아무것도 없는 곳은 자세히 안 봄
                    double v = Match(slope, Board, f);
                    if (v > top.Score) top = new(new Fit(size, (x + 0.5) / k, (y + 0.5) / k), v);
                }
            lock (best) best.Add(top);
        });
        // 줄만 봐서는 크기가 다른 엉뚱한 자리도 비슷하게 나옴 (점수판 안에 닮은 네모가 여럿)
        //  -> 서로 다른 후보 여럿을 딱 맞춰 보고, 거기서 손패와 도라가 진짜 패로 읽히는 쪽을 고름
        var picks = new List<Found>();
        foreach (var b in best.Where(b => b.Score > 0.12).OrderByDescending(b => b.Score))
        {
            if (picks.Any(p => Math.Abs(p.Fit.Scale / b.Fit.Scale - 1) < 0.035 && Math.Abs(p.Fit.X - b.Fit.X) + Math.Abs(p.Fit.Y - b.Fit.Y) < 0.03 * b.Fit.Scale)) continue;
            picks.Add(b);
            if (picks.Count == 14) break;
        }
        var tried = picks.Select(p => Refine(frame, p.Fit)).Select(p => (Found: p, Trust: Reader.Trust(frame, p.Fit, eyes))).ToList();
        eyes.Reset();
        if (tried.Count == 0) return null;
        var pick = tried.MaxBy(t => t.Trust + t.Found.Score);
        if (pick.Trust < Enough) return null;
        var near = Refine(frame, pick.Found.Fit, Around);
        double trust = Reader.Trust(frame, near.Fit, eyes);
        eyes.Reset();
        return trust >= pick.Trust * 0.98 ? near : pick.Found;
    }

    internal const double Enough = 2.5;          // 손패 두 장 + 도라, 또는 손패 석 장이 뚜렷하게 읽힘

    // 대충 맞은 자리에서 딱 맞게
    public static Found Refine(Frame frame, Fit fit) => Refine(frame, fit, 1);

    // 고른 자리의 둘레에서 크기를 조금씩 바꿔 다시 맞춰 봄: 숫자나 패 무늬에 걸려 1% 쯤 어긋난 채로 멈추기도 함
    private static readonly double[] Around = { 1, 0.984, 0.992, 1.008, 1.016 };

    private static Found Refine(Frame frame, Fit fit, params double[] starts)
    {
        // 너무 큰 화면은 1080 쯤으로 줄여서 봄 (선이 두꺼워지지 않게)
        double k = Math.Min(1, 1080 / fit.Scale);
        var (g, w, h) = Resize(frame, k);
        var slope = new Slope(g, w, h);
        var hand = Enumerable.Range(1, 13).Select(n => HandDots(n)).ToArray();
        int tiles = 0;
        var tops = new List<(Fit Fit, double Board, double All)>();
        foreach (double start in starts)
        {
            Fit f = new(fit.Scale * k * start, fit.X * k, fit.Y * k);
            f = Climb(slope, Board, f, 0.012 / starts.Length, 6 * f.Scale / 600).Fit;
            // 손패까지: 몇 장인지 모르니 보이는 만큼 (틈이 뚜렷한 장수)
            if (tiles == 0) for (int n = 13; n >= 4; n -= 3) if (Wide(slope, hand[n - 1], f) > 0.35) { tiles = n; break; }
            if (tiles > 0) f = Climb(slope, Board.Concat(hand[tiles - 1]).ToArray(), f, 0.006, 3 * f.Scale / 600).Fit;
            double board = Match(slope, Board, f);
            tops.Add((f, board, board + (tiles > 0 ? Match(slope, hand[tiles - 1], f) : 0)));
        }
        var best = tops.MaxBy(t => t.All);
        return new(new Fit(best.Fit.Scale / k, best.Fit.X / k, best.Fit.Y / k), best.Board);
    }

    // 조금 어긋나 있어도 되게 가로로 몇 점 옮겨 본 최고
    private static double Wide(Slope s, Dot[] dots, Fit f)
        => Enumerable.Range(-6, 13).Max(d => Match(s, dots, f with { X = f.X + d * f.Scale / 600 }));

    private static Found Climb(Slope s, Dot[] dots, Fit f, double ds, double dp)
    {
        double now = Match(s, dots, f);
        for (int round = 0; round < 60 && dp > 0.12; round++)
        {
            var at = f;
            double was = now;
            foreach (int i in stackalloc[] { -1, 0, 1 })
                foreach (int x in stackalloc[] { -1, 0, 1 })
                    foreach (int y in stackalloc[] { -1, 0, 1 })
                    {
                        var t = new Fit(at.Scale * (1 + i * ds), at.X + x * dp, at.Y + y * dp);
                        double v = Match(s, dots, t);
                        if (v > now) { now = v; f = t; }
                    }
            if (now <= was) { ds /= 1.7; dp /= 1.7; }
        }
        return new(f, now);
    }
}
