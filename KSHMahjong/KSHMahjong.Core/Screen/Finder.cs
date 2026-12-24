namespace KshMahjong.Core.Screen;

// 캡처한 창 안에서 게임 화면이 어디 있는지 찾기 (디스코드 창은 둘레에 검은 띠와 단추가 있음)
//  0) 검은 띠로 둘러싸인 네모가 보이면 그 자리가 곧 게임 화면임. 비율도 바로 알 수 있음 -> 맞으면 여기서 끝 (1초쯤. 훑는 것은 5초쯤)
//  1) 작게 줄인 그림에서 가운데 점수판의 선들과 겹치는 크기·자리를 전부 훑음
//  2) 원래 크기에서 조금씩 움직여 딱 맞춤. 손패가 보이면 손패 사이 틈까지 같이 봄 (양끝이 멀어서 크기가 정확해짐)
public static class Finder
{
    // Table = 판이 놓인 자리를 화면 자리와 따로 맞췄을 때만 (Reader.Table)
    public readonly record struct Found(Fit Fit, double Score, Fit? Table = null);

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

        // 점들을 미리 칸 번호로 바꿔 둔 것. 크기가 같을 때 자리만 옮겨 가며 훑으면 훨씬 빠름
        public double Along(int at, Step[] steps)
        {
            float sum = 0;
            foreach (ref readonly var s in steps.AsSpan()) sum += Math.Abs(_x[at + s.At] * s.Nx + _y[at + s.At] * s.Ny);
            return sum / steps.Length;
        }
        public Step[] Steps(Dot[] dots, double scale, int skip = 1)
            => dots.Where((_, i) => i % skip == 0).Select(d => new Step((int)Math.Round(d.Y * scale) * W + (int)Math.Round(d.X * scale), d.Nx, d.Ny)).ToArray();
    }

    private readonly record struct Step(int At, float Nx, float Ny);

    private readonly record struct Dot(float X, float Y, float Nx, float Ny);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Camera, Dot[]> Boards = new();
    private static Dot[] Board(Fit f) => Boards.GetOrAdd(f.View, v => Dots(v.Outline, 0.0045));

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
    private static Dot[] HandDots(int tiles, Camera view)
    {
        var (left, step, top) = view.HandGrid;
        var lines = new List<(Pt, Pt)>();
        for (int i = 0; i < tiles; i++)
        {
            double x = left + i * step;
            lines.Add((new(x + 0.001, top + 0.02), new(x + 0.001, top + 0.10)));
            lines.Add((new(x + 0.083, top + 0.02), new(x + 0.083, top + 0.10)));
        }
        return Dots(lines, 0.006);
    }

    private static double Match(Slope s, Dot[] dots, Fit f)
    {
        float sum = 0;
        foreach (ref readonly var d in dots.AsSpan()) sum += s.Along(f.X + d.X * f.Scale, f.Y + d.Y * f.Scale, d.Nx, d.Ny);
        return sum / dots.Length;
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

    // 훑어볼 화면 비율: 16:9 와 그보다 긴 화면, 3:2 쯤, 4:3 (사이 비율은 맞추면서 찾아감)
    private static readonly double[] Shapes = { 0, 0.5, 1 };

    public static Found? Find(Frame frame, Eyes eyes)
    {
        Found? doubtful = null;
        foreach (var box in Boxes(frame))
        {
            var (found, all) = Fitted(frame, box, false, true, 1);
            // 단추가 화면 끝에 걸쳐 있으면 네모가 조금 크게 잡혀서 비율이 틀림 -> 비율까지 맞춰 본 것이 뚜렷이 나으면 그쪽
            // 원래(v3.9.2): 점수판의 선만 견줬음 (4% 넘게 나으면) -> 크기가 2.5% 틀린 자리도 선은 비슷하게 겹쳐서 그쪽을 고르기도 했음. 손패 틈까지 보면 갈림
            if (box.Tall > 0 && Fitted(frame, found.Fit, true, true, 1) is var bent && bent.All > all * 1.02) found = bent.Found;
            double trust = Reader.Trust(frame, found.Fit, eyes), plain = Reader.Trust(frame, box, eyes);
            eyes.Reset();
            // 카메라가 재 놓은 것과 조금 다른 기기: 판의 선에 맞추면 손패와 도라가 어긋남 -> 손패와 도라는 네모 그대로, 판은 선에 맞춘 자리로 (v3.10)
            // 원래(v3.9.2): 이런 기기에서는 "못 찾음"
            Found? here = null;
            if (plain >= Enough && plain > trust * 1.02)
            {
                var table = Table(frame, box);
                here = new Found(box, table.Score, table.Fit);
            }
            else if (trust >= Enough) here = Closer(frame, found, trust, eyes);
            if (here?.Score >= Clear) return here;
            if (here?.Score > (doubtful?.Score ?? -1)) doubtful = here;
        }
        // 손패는 같은 간격으로 놓여서 한 장씩 밀린 자리에서도 잘 읽힘. 점수판의 선까지 겹쳐야 그 자리임 (v3.10)
        //  안 겹치면 (네모 한가운데가 게임 한가운데가 아니거나, 뭔가가 판을 덮음) 처음부터 훑은 자리와 견줘서 뚜렷이 나은 쪽
        //  원래: 손패만 읽히면 바로 그 자리로 정했음
        var swept = Sweep(frame, eyes);
        if (doubtful is not { } first || swept is not { } second) return doubtful ?? swept;
        double Worth(Found x) => Reader.Trust(frame, x.Fit, eyes) + 4 * x.Score;
        var pick = Worth(second) > Worth(first) + 0.5 ? second : first;
        eyes.Reset();
        return pick;
    }

    // 점수판의 선이 이만큼 겹치면 틀림없음. 재 보니 진짜 화면의 맞는 자리는 0.53~0.70, 손패 한 장만큼 밀린 자리는 0.45 까지
    private const double Clear = 0.5;

    // 판의 선만 보고 맞춘 자리 (손패는 안 봄). 카메라가 1% 만 달라도 판이 위아래로 0.03 까지 밀려서 여러 곳에서 출발해 봄
    private static Found Table(Frame frame, Fit box)
    {
        var best = new[] { 0, -0.018, 0.018, -0.036, 0.036 }.Select(y => Refine(frame, box with { Y = box.Y + y * box.Scale }, false, false, 1)).MaxBy(f => f.Score);
        return box.Tall > 0 && Refine(frame, best.Fit, true, false, 1) is var bent && bent.Score > best.Score ? bent : best;
    }

    // 고른 자리의 둘레를 한 번 더 맞춰 보고 나은 쪽
    private static Found Closer(Frame frame, Found pick, double was, Eyes eyes)
    {
        var near = Refine(frame, pick.Fit, false, true, Around);
        double trust = Reader.Trust(frame, near.Fit, eyes);
        eyes.Reset();
        return trust >= was * 0.98 ? near : pick;
    }

    // 한 색으로 된 띠에 닿을 때까지 가운데에서 네모를 넓힘. 창 가득한 화면이면 창 크기가 됨
    //  (디스코드 창은 공유 화면 둘레가 검고, 그 밖에 채널 목록 같은 것이 있음)
    internal static IEnumerable<Fit> Boxes(Frame f)
    {
        var done = new List<Fit>();
        foreach (double at in new[] { 0.5, 0.62, 0.38 })
        {
            int cx = (int)(f.Width * at), cy = f.Height / 2;
            int left = cx - f.Width / 16, right = cx + f.Width / 16, top = cy - f.Height / 16, bottom = cy + f.Height / 16;
            for (bool moved = true; moved;)
            {
                moved = false;
                while (left > 0 && !Plain(f, left - 1, top, 0, bottom - top)) { left--; moved = true; }
                while (right < f.Width && !Plain(f, right, top, 0, bottom - top)) { right++; moved = true; }
                while (top > 0 && !Plain(f, left, top - 1, right - left, 0)) { top--; moved = true; }
                while (bottom < f.Height && !Plain(f, left, bottom, right - left, 0)) { bottom++; moved = true; }
            }
            double w = right - left, h = bottom - top;
            if (h < 200 || w / h is < 1.25 or > 2.5) continue;
            var fit = Fit.Fill(left, top, w, h);
            if (done.Any(d => Math.Abs(d.X - fit.X) + Math.Abs(d.Y - fit.Y) + Math.Abs(d.Scale - fit.Scale) < 6)) continue;
            done.Add(fit);
            yield return fit;
        }
    }

    // 이 줄이 처음부터 끝까지 한 색인지 (영상이라 조금씩은 다름)
    private static bool Plain(Frame f, int x, int y, int w, int h)
    {
        const int dots = 160;
        int low = 255 * 3, high = 0;
        for (int i = 0; i < dots; i++)
        {
            int p = ((y + (int)((long)h * i / dots)) * f.Width + x + (int)((long)w * i / dots)) * 4, v = f.Data[p] + f.Data[p + 1] + f.Data[p + 2];
            low = Math.Min(low, v);
            high = Math.Max(high, v);
            if (high - low > 30) return false;
        }
        return true;
    }

    internal static Found? Sweep(Frame frame, Eyes eyes)
    {
        // 게임 화면 높이 = 창 높이의 38~102%
        var sizes = new List<(double Size, double Tall)>();
        foreach (double tall in Shapes)
            for (double s = frame.Height * 1.02 / (1 + tall / 3); s >= Math.Max(260, frame.Height * 0.38); s /= 1.02) sizes.Add((s, tall));
        var best = new List<Found>();
        // 코어는 절반만: 기다리는 동안에도 가끔 도는 일이라 다른 프로그램을 느리게 하면 안 됨
        Parallel.ForEach(sizes, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) }, pair =>
        {
            var (size, tall) = pair;
            var board = Board(new Fit(1, 0, 0, tall));
            double k = Small / size;
            var (g, w, h) = Resize(frame, k);
            var slope = new Slope(g, w, h);
            // 점수판이 다 보이는 자리만 (가운데 ±0.2 정도), 게임 화면은 창 안에 거의 들어와 있음
            int x0 = (int)(Small * 0.75), x1 = w - x0, y0 = (int)(Small * 0.44), y1 = h - (int)(Small * 0.44);
            if (x1 < x0) { x0 = x1 = w / 2; }
            if (y1 < y0 || x0 < Small * 0.25) return;                             // 점수판이 다 들어올 자리가 없음
            var steps = slope.Steps(board, Small);
            var few = slope.Steps(board, Small, 7);
            var top = new Found(default, 0);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    int at = y * w + x;
                    double rough = slope.Along(at, few);
                    if (rough < Math.Max(0.07, top.Score * 0.8)) continue;       // 아무것도 없는 곳은 자세히 안 봄
                    double v = slope.Along(at, steps);
                    if (v > top.Score) top = new(new Fit(size, (x + 0.5) / k, (y + 0.5) / k, tall), v);
                }
            lock (best) best.Add(top);
        });
        // 줄만 봐서는 크기가 다른 엉뚱한 자리도 비슷하게 나옴 (점수판 안에 닮은 네모가 여럿)
        //  -> 서로 다른 후보 여럿을 딱 맞춰 보고, 거기서 손패와 도라가 진짜 패로 읽히는 쪽을 고름
        var picks = new List<Found>();
        foreach (var b in best.Where(b => b.Score > 0.12).OrderByDescending(b => b.Score))
        {
            if (picks.Any(p => p.Fit.Tall == b.Fit.Tall && Math.Abs(p.Fit.Scale / b.Fit.Scale - 1) < 0.035 && Math.Abs(p.Fit.X - b.Fit.X) + Math.Abs(p.Fit.Y - b.Fit.Y) < 0.03 * b.Fit.Scale)) continue;
            picks.Add(b);
            if (picks.Count == 14) break;
        }
        var tried = picks.Select(p => Refine(frame, p.Fit, p.Fit.Tall > 0, true, 1)).Select(p => (Found: p, Trust: Reader.Trust(frame, p.Fit, eyes))).ToList();
        eyes.Reset();
        if (tried.Count == 0) return null;
        var pick = tried.MaxBy(t => t.Trust + 4 * t.Found.Score);             // 원래: 선을 1배로 -> 손패가 거의 같으면 비율이 조금 틀린 쪽을 고르기도 했음
        if (pick.Trust < Enough) return null;
        return Closer(frame, pick.Found, pick.Trust, eyes);
    }

    internal const double Enough = 2.5;          // 손패 두 장 + 도라, 또는 손패 석 장이 뚜렷하게 읽힘

    // 대충 맞은 자리에서 딱 맞게
    public static Found Refine(Frame frame, Fit fit) => Refine(frame, fit, false, true, 1);

    // 고른 자리의 둘레에서 크기를 조금씩 바꿔 다시 맞춰 봄: 숫자나 패 무늬에 걸려 1% 쯤 어긋난 채로 멈추기도 함
    private static readonly double[] Around = { 1, 0.984, 0.992, 1.008, 1.016 };

    // shape: 화면 비율도 모르니 같이 맞춤 (4:3 에서 출발해 3:2, 16:10 까지). hands = false 면 판의 선만 봄
    private static Found Refine(Frame frame, Fit fit, bool shape, bool hands, params double[] starts) => Fitted(frame, fit, shape, hands, starts).Found;

    // All = 점수판의 선에 손패 틈까지 겹친 정도
    private static (Found Found, double All) Fitted(Frame frame, Fit fit, bool shape, bool hands, params double[] starts)
    {
        // 너무 큰 화면은 1080 쯤으로 줄여서 봄 (선이 두꺼워지지 않게)
        double k = Math.Min(1, 1080 / fit.Scale);
        var (g, w, h) = Resize(frame, k);
        var slope = new Slope(g, w, h);
        int tiles = 0;
        var tops = new List<(Fit Fit, double Board, double All)>();
        foreach (double start in starts)
        {
            Fit f = new(fit.Scale * k * start, fit.X * k, fit.Y * k, fit.Tall);
            f = Climb(slope, null, f, 0.012 / starts.Length, 6 * f.Scale / 600, shape ? 0.08 : 0).Fit;
            var hand = Enumerable.Range(1, 13).Select(n => HandDots(n, f.View)).ToArray();
            // 손패까지: 몇 장인지 모르니 보이는 만큼 (틈이 뚜렷한 장수)
            if (tiles == 0 && hands) for (int n = 13; n >= 4; n -= 3) if (Wide(slope, hand[n - 1], f) > 0.35) { tiles = n; break; }
            if (tiles > 0) f = Climb(slope, hand[tiles - 1], f, 0.006, 3 * f.Scale / 600).Fit;
            double board = Match(slope, Board(f), f);
            tops.Add((f, board, board + (tiles > 0 ? Match(slope, hand[tiles - 1], f) : 0)));
        }
        var best = tops.MaxBy(t => t.All);
        return (new(new Fit(best.Fit.Scale / k, best.Fit.X / k, best.Fit.Y / k, best.Fit.Tall), best.Board), best.All);
    }

    // 조금 어긋나 있어도 되게 가로로 몇 점 옮겨 본 최고
    private static double Wide(Slope s, Dot[] dots, Fit f)
        => Enumerable.Range(-6, 13).Max(d => Match(s, dots, f with { X = f.X + d * f.Scale / 600 }));

    // 점수판 선에 (hand 가 있으면 손패 틈까지) 제일 잘 겹치는 곳으로 조금씩 옮겨 감
    private static Found Climb(Slope s, Dot[]? hand, Fit f, double ds, double dp, double dt = 0)
    {
        // 원래: 점수판과 손패의 점을 한 줄로 이어서 평균. 점 수대로 평균을 내니 같은 값임
        double Value(Fit t)
        {
            var board = Board(t);
            double v = Match(s, board, t);
            return hand == null ? v : (v * board.Length + Match(s, hand, t) * hand.Length) / (board.Length + hand.Length);
        }
        double now = Value(f);
        for (int round = 0; round < 60 && dp > 0.12; round++)
        {
            var at = f;
            double was = now;
            foreach (int i in stackalloc[] { -1, 0, 1 })
                foreach (int x in stackalloc[] { -1, 0, 1 })
                    foreach (int y in stackalloc[] { -1, 0, 1 })
                        for (int k = dt > 0 ? -1 : 0; k <= (dt > 0 ? 1 : 0); k++)
                        {
                            var t = at with { Scale = at.Scale * (1 + i * ds), X = at.X + x * dp, Y = at.Y + y * dp, Tall = dt > 0 ? Math.Clamp(at.Tall + k * dt, 0.2, 1.05) : at.Tall };
                            double v = Value(t);
                            if (v > now) { now = v; f = t; }
                        }
            if (now <= was) { ds /= 1.7; dp /= 1.7; dt /= 1.7; }
        }
        return new(f, now);
    }
}
