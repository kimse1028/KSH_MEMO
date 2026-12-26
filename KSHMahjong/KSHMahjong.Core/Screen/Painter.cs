using System.IO.Compression;

namespace KshMahjong.Core.Screen;

// 점검용 그림: 무료 패 그림(앱의 Assets/Tiles)을 작혼 카메라 자리에 원근으로 놓아 대국 화면처럼 만듦. 앱을 쓸 때는 안 돌아감
//  (남의 게임 그림은 저장소에 두지 않으므로 여기서 그려서 씀. KSHMahjong.Tests 와 점검 모드가 같이 씀)
internal sealed class Painter
{
    private sealed record Texture(int W, int H, byte[] Rgba);
    private readonly Lazy<Texture[]> _faces;

    // png: 패 번호 -> 무늬 그림 파일
    public Painter(Func<int, Stream> png) => _faces = new(() => Enumerable.Range(0, Tiles.Ids).Select(id => { using var s = png(id); return LoadFace(s); }).ToArray());

    // 그릴 판 고르기: 컴퓨터끼리 둔 첫 국에서 here 가 참이 되는 첫 내 차례. seed 번 판에 없으면 그다음 판들에서 찾음 (v3.10)
    //  원래: 점검마다 판 번호를 하나씩 못 박았음 -> 컴퓨터가 두는 법(Policy)이 바뀌면 그 판에 그런 자리가 없어짐
    public static Round Scene(int seed, Func<Round, bool> here)
    {
        const int most = 500;
        for (int n = seed; n < seed + most; n++)
        {
            var round = new Match(n, false).Current;
            var bot = new Bot();
            foreach (var step in round.Play())
            {
                if (step is not Ask ask) continue;
                if (ask.Seat == 0 && ask.MyTurn && here(round)) return round;
                ask.Answer = bot.Choose(round.View(ask.Seat), ask);
            }
        }
        throw new InvalidOperationException($"{seed}번부터 {most}판에 그런 자리가 없음");
    }

    // 규칙 엔진의 판 -> 작혼이 보여 주는 모양 (울려 나간 패는 버림패에서 빠지고, 몸통은 오른쪽부터)
    public static Shot ShotOf(Round r, Pt dora, double tall = 0)
    {
        var view = Camera.Of(tall);
        var v = r.View(0);
        var shot = new Shot { Dealer = r.Dealer, Turn = r.Turn };
        int size = 13 - 3 * v.Melds[0].Count;
        // 작혼은 손패를 종류 순으로 늘어놓고, 뽑은 패만 끝에 둠
        var hand = v.Drawn ? v.Hand.SkipLast(1).OrderBy(Tiles.SortKey).Append(v.Hand[^1]).ToList() : v.Hand.OrderBy(Tiles.SortKey).ToList();
        for (int i = 0; i < Math.Min(size, hand.Count); i++) shot.Hand.Add(new(hand[i], 1, view.Hand(i, false)));
        if (hand.Count > size) shot.Drawn = new(hand[size], 1, view.Hand(size, v.Drawn));
        for (int s = 0; s < 4; s++)
        {
            int n = 0;
            double x = 0;
            bool turned = false;
            foreach (var t in v.Rivers[s])
            {
                // 리치한 패가 울려 나가면 다음 패를 눕힘
                bool side = t.Riichi || turned;
                if (t.Called) { turned = side; continue; }
                turned = false;
                int row = Math.Min(n / 6, 3);
                if (n % 6 == 0 && n / 6 <= 3) x = 0;
                shot.Rivers[s].Add(new(t.Tile, 1, view.River(s, row, x, side), side));
                x += Camera.RiverStep(side);
                n++;
            }
            double at = 0;
            foreach (var m in v.Melds[s])
            {
                var tiles = new List<Seen>();
                if (m.Type == MeldKind.ClosedKan)
                {
                    int[] show = { -1, m.Tiles[1], m.Tiles[2], -1 };
                    // 빨간 5 는 앞면으로 (작혼과 같음)
                    if (m.Tiles.FirstOrDefault(Tiles.IsRed, -1) is >= 0 and var red) show[1] = red;
                    if (show[1] == show[2] && Tiles.IsRed(show[1])) show[2] = Tiles.Kind(show[1]);
                    foreach (int id in show.Reverse()) { tiles.Add(new(id, 1, view.Meld(s, at, false))); at += Camera.MeldStep(false); }
                }
                else
                {
                    var plain = m.Tiles.ToList();
                    int added = m.Type == MeldKind.AddedKan ? plain[^1] : -1;
                    if (added >= 0) plain.RemoveAt(plain.Count - 1);
                    plain.Remove(m.Called);
                    plain.Insert(m.From == 3 ? 0 : m.From == 1 ? plain.Count : 1, m.Called);
                    int where = m.From == 3 ? 0 : m.From == 1 ? plain.Count - 1 : 1;
                    for (int i = plain.Count - 1; i >= 0; i--)
                    {
                        bool side = i == where;
                        tiles.Add(new(plain[i], 1, view.Meld(s, at, side), side));
                        if (side && added >= 0) tiles.Add(new(added, 1, view.Meld(s, at, true, true), true));
                        at += Camera.MeldStep(side);
                    }
                }
                shot.Melds[s].Add(new(m, tiles));
            }
        }
        for (int i = 0; i < v.DoraIndicators.Count; i++) shot.Dora.Add(new(v.DoraIndicators[i], 1, Camera.Dora(dora, i)));
        for (int s = 0; s < 4; s++) shot.Scores[s] = v.Scores[s];
        (shot.Sticks, shot.Honba) = (v.Sticks, v.Honba);
        return shot;
    }

    // 패 앞면 = 상아색 판 + 무늬 (백은 빈 판)
    private static Texture LoadFace(Stream png)
    {
        var glyph = ReadPng(png);
        const int w = 120, h = 159;
        var face = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double gx = (x - w * 0.11) / (w * 0.78) * glyph.W, gy = (y - h * 0.11) / (h * 0.78) * glyph.H;
                double r = 0, g = 0, b = 0, a = 0;
                int n = 0;
                for (int j = 0; j < 2; j++)
                    for (int i = 0; i < 2; i++, n++)
                    {
                        int px = (int)(gx + i), py = (int)(gy + j);
                        if ((uint)px >= (uint)glyph.W || (uint)py >= (uint)glyph.H) continue;
                        int p = (py * glyph.W + px) * 4;
                        double k = glyph.Rgba[p + 3] / 255.0;
                        r += glyph.Rgba[p] * k; g += glyph.Rgba[p + 1] * k; b += glyph.Rgba[p + 2] * k; a += k;
                    }
                a /= n;
                int at = (y * w + x) * 4;
                face[at] = (byte)(238 * (1 - a) + r / n);
                face[at + 1] = (byte)(236 * (1 - a) + g / n);
                face[at + 2] = (byte)(228 * (1 - a) + b / n);
                face[at + 3] = 255;
            }
        return new(w, h, face);
    }

    private static Texture Plain(byte r, byte g, byte b) => new(1, 1, new byte[] { r, g, b, 255 });
    private static readonly Texture Back = Plain(214, 148, 44), Body = Plain(176, 176, 170), Yellow = Plain(250, 210, 60), Red = Plain(190, 40, 36), Dark = Plain(40, 42, 56), Shade = Plain(24, 44, 46), Line = Plain(120, 128, 160);

    // names: 하가, 대면, 상가의 이름표
    public Frame Draw(Shot truth, Pt dora, int width, int height, Fit fit, params string[] names)
    {
        var f = new Frame(width, height);
        var view = fit.View;
        // 디스코드 창처럼 둘레는 검고, 게임 화면 안은 어두운 청록
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                double gy = (y - fit.Y) / fit.Scale;
                bool game = Math.Abs(gy) < view.Half && (view.Tall == 0 || Math.Abs(x - fit.X) / fit.Scale < 8 / 9.0);
                int p = (y * width + x) * 4;
                // 책상 무늬 (한 줄이 한 색이면 디스코드의 검은 띠와 같아 보임. 원래: 무늬 없이 gy 만)
                double cloth = 9 * Math.Sin((x - fit.X) / fit.Scale * 23 + gy * 6);
                f.Data[p] = (byte)(game ? 92 + 20 * gy + cloth : 0);
                f.Data[p + 1] = (byte)(game ? 84 + 24 * gy + cloth : 0);
                f.Data[p + 2] = (byte)(game ? 30 + 10 * gy + cloth : 0);
            }
        Paste(f, fit, Whole(), Dark);
        for (int s = 0; s < 4; s++)
        {
            Paste(f, fit, view.Wind(s), s == truth.Dealer ? Red : Shade);
            if (truth.Turn == s) Paste(f, fit, view.TurnLight(s), Yellow);
            if (truth.Scores[s] is >= 0 and var score) Paste(f, fit, view.Score(s), Number(score, 3.87, Dark));
        }
        foreach (var (from, to) in view.Outline)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y, len = Math.Sqrt(dx * dx + dy * dy), nx = -dy / len * 0.0016, ny = dx / len * 0.0016;
            Paste(f, fit, new(new(from.X - nx, from.Y - ny), new(to.X - nx, to.Y - ny), new(to.X + nx, to.Y + ny), new(from.X + nx, from.Y + ny)), Line);
        }
        // 뒤에 있는 패부터 (앞 패가 뒤 패를 살짝 가림)
        var flat = truth.Rivers.SelectMany(r => r).Concat(truth.Melds.SelectMany(m => m).SelectMany(m => m.Tiles)).OrderBy(t => t.At.Center.Y).ToList();
        foreach (var t in flat)
        {
            // 패의 옆면은 늘 내 쪽(화면 아래)으로 보임: 흰 몸통, 그 밑에 등 색, 그늘. 상가의 다음 칸과 나의 다음 줄은 이 옆면이 반쯤 덮고 있음 (v3.13)
            //  원래(v3.12): 회색 띠 하나 (0.017) -> 진짜 화면에서는 그 자리에 없는 패가 읽히는데 점검에서는 안 나왔음
            double unit = Math.Abs(t.At.B.X - t.At.A.X) > Math.Abs(t.At.B.Y - t.At.A.Y) ? Far(t.At.A, t.At.B) : Far(t.At.A, t.At.D) / Camera.Long;
            Paste(f, fit, t.At.Move(0, unit * 0.50).Grow(0.03), Shade);
            Paste(f, fit, t.At.Move(0, unit * 0.46), Back);
            Paste(f, fit, t.At.Move(0, unit * 0.32), Body);
            Paste(f, fit, t.At.Grow(-0.012), t.Tile < 0 ? Back : _faces.Value[t.Tile]);
        }
        foreach (var t in truth.Hand.Concat(truth.Drawn is { } d ? new[] { d } : Array.Empty<Seen>()))
        {
            Paste(f, fit, t.At.Move(0, -0.012), Back);
            Paste(f, fit, t.At.Grow(-0.015), _faces.Value[t.Tile]);
        }
        Paste(f, fit, Quad.Box(dora.X - 0.02, dora.Y - 0.015, 0.3, 0.14), Shade);
        for (int i = 0; i < 5; i++)
        {
            Paste(f, fit, Camera.Dora(dora, i).Move(0, 0.006), Body);
            Paste(f, fit, Camera.Dora(dora, i).Grow(-0.03), i < truth.Dora.Count ? _faces.Value[truth.Dora[i].Tile] : Back);
        }
        if (truth.Sticks >= 0) Paste(f, fit, Quad.Box(dora.X + 0.066, dora.Y + 0.080, 0.050, 0.040), Number(truth.Sticks, 1.25, Shade));
        if (truth.Honba >= 0) Paste(f, fit, Quad.Box(dora.X + 0.195, dora.Y + 0.080, 0.050, 0.040), Number(truth.Honba, 1.25, Shade));
        // 태블릿은 옆이 짧아서 이름표가 안쪽 (긴 화면은 원래 자리)
        double side = view.NameSides.From + 0.042, far = view.NameTop.A.Y + 0.0035 + view.Tall * 0.003, wide = view.Tall == 0 ? 0.92 : 0.86;
        Pt[] label = { new(0.80 - (0.92 - wide) * 1.5, side), new(0.36, far), new(-wide, side) };
        for (int i = 0; i < names.Length; i++) Label(f, fit, label[i], names[i]);
        return f;

        static double Far(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

        Quad Whole()
        {
            // 점수판 바깥 테두리 (네 자리 바람 칸을 다 덮게)
            Pt a = view.Wind(2).C, b = view.Wind(1).D, c = view.Wind(0).D;
            double left = Math.Min(a.X, c.X), right = -left, top = Math.Min(a.Y, b.Y), bottom = c.Y;
            return new(new(left * 0.94, top), new(right * 0.94, top), new(right * 1.04, bottom), new(left * 1.04, bottom));
        }
    }

    // 네모 칸에 그림을 원근으로 붙임
    private static void Paste(Frame f, Fit fit, Quad quad, Texture t)
    {
        Pt a = fit.At(quad.A), b = fit.At(quad.B), c = fit.At(quad.C), d = fit.At(quad.D);
        double dx1 = b.X - c.X, dx2 = d.X - c.X, sx = a.X - b.X + c.X - d.X, dy1 = b.Y - c.Y, dy2 = d.Y - c.Y, sy = a.Y - b.Y + c.Y - d.Y;
        double det = dx1 * dy2 - dx2 * dy1, g = (sx * dy2 - dx2 * sy) / det, h = (dx1 * sy - sx * dy1) / det;
        double m0 = b.X - a.X + g * b.X, m1 = d.X - a.X + h * d.X, m2 = a.X, m3 = b.Y - a.Y + g * b.Y, m4 = d.Y - a.Y + h * d.Y, m5 = a.Y;
        // 거꾸로: 화면 점 -> 그림 점
        double i0 = m4 - m5 * h, i1 = m2 * h - m1, i2 = m1 * m5 - m2 * m4, i3 = m5 * g - m3, i4 = m0 - m2 * g, i5 = m2 * m3 - m0 * m5, i6 = m3 * h - m4 * g, i7 = m1 * g - m0 * h, i8 = m0 * m4 - m1 * m3;
        int x0 = Math.Max(0, (int)new[] { a.X, b.X, c.X, d.X }.Min()), x1 = Math.Min(f.Width - 1, (int)new[] { a.X, b.X, c.X, d.X }.Max() + 1);
        int y0 = Math.Max(0, (int)new[] { a.Y, b.Y, c.Y, d.Y }.Min()), y1 = Math.Min(f.Height - 1, (int)new[] { a.Y, b.Y, c.Y, d.Y }.Max() + 1);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                double red = 0, green = 0, blue = 0;
                int n = 0;
                for (int k = 0; k < 9; k++)
                {
                    double px = x + (k % 3 + 0.5) / 3, py = y + (k / 3 + 0.5) / 3;
                    double z = i6 * px + i7 * py + i8, s = (i0 * px + i1 * py + i2) / z, v = (i3 * px + i4 * py + i5) / z;
                    if (s < 0 || s >= 1 || v < 0 || v >= 1) continue;
                    int q = ((int)(v * t.H) * t.W + (int)(s * t.W)) * 4;
                    red += t.Rgba[q]; green += t.Rgba[q + 1]; blue += t.Rgba[q + 2];
                    n++;
                }
                if (n == 0) continue;
                int p = (y * f.Width + x) * 4;
                f.Data[p] = (byte)((f.Data[p] * (9 - n) + blue) / 9);
                f.Data[p + 1] = (byte)((f.Data[p + 1] * (9 - n) + green) / 9);
                f.Data[p + 2] = (byte)((f.Data[p + 2] * (9 - n) + red) / 9);
            }
    }

    // 8비트 RGBA PNG 만 (앱의 패 그림이 전부 이 형식)
    private static Texture ReadPng(Stream png)
    {
        var all = new MemoryStream();
        png.CopyTo(all);
        var b = all.ToArray();
        int I(int p) => b[p] << 24 | b[p + 1] << 16 | b[p + 2] << 8 | b[p + 3];
        int w = I(16), h = I(20);
        if (b[24] != 8 || b[25] != 6 || b[28] != 0) throw new NotSupportedException("8비트 RGBA PNG 가 아님");
        var packed = new MemoryStream();
        for (int p = 8; p < b.Length; p += I(p) + 12)
            if (b[p + 4] == 'I' && b[p + 5] == 'D') packed.Write(b, p + 8, I(p));
        packed.Position = 0;
        var raw = new byte[(w * 4 + 1) * h];
        using (var z = new ZLibStream(packed, CompressionMode.Decompress)) z.ReadExactly(raw);
        var o = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            int kind = raw[y * (w * 4 + 1)];
            for (int x = 0; x < w * 4; x++)
            {
                int left = x < 4 ? 0 : o[y * w * 4 + x - 4], up = y == 0 ? 0 : o[(y - 1) * w * 4 + x], corner = x < 4 || y == 0 ? 0 : o[(y - 1) * w * 4 + x - 4];
                int e = left + up - corner, dl = Math.Abs(e - left), du = Math.Abs(e - up), dc = Math.Abs(e - corner);
                int guess = kind switch { 1 => left, 2 => up, 3 => (left + up) / 2, 4 => dl <= du && dl <= dc ? left : du <= dc ? up : corner, _ => 0 };
                o[y * w * 4 + x] = (byte)(raw[y * (w * 4 + 1) + 1 + x] + guess);
            }
        }
        return new(w, h, o);
    }

    // 숫자: 한 글자 = 네모(0~1) 안의 선 몇 개
    private static readonly double[][][] Digits =
    {
        new[] { Arc(0.5, 0.5, 0.5, 0.5, 0, 360) },
        new[] { new[] { 0.15, 0.22, 0.58, 0, 0.58, 1 } },
        new[] { Arc(0.5, 0.29, 0.46, 0.29, 190, 400).Concat(new[] { 0.02, 1, 1.0, 1 }).ToArray() },
        new[] { Arc(0.46, 0.26, 0.43, 0.26, 200, 450), Arc(0.46, 0.75, 0.5, 0.25, 270, 520) },
        new[] { new[] { 0.76, 1, 0.76, 0, 0, 0.7, 1, 0.7 } },
        new[] { new[] { 0.92, 0, 0.16, 0, 0.09, 0.46 }.Concat(Arc(0.47, 0.68, 0.48, 0.32, 228, 510)).ToArray() },
        new[] { Arc(0.5, 0.69, 0.47, 0.31, 0, 360), new[] { 0.82, 0, 0.36, 0.26, 0.04, 0.64 } },
        new[] { new[] { 0.0, 0, 1, 0, 0.36, 1 } },
        new[] { Arc(0.5, 0.25, 0.41, 0.25, 0, 360), Arc(0.5, 0.75, 0.48, 0.25, 0, 360) },
        new[] { Arc(0.5, 0.31, 0.47, 0.31, 0, 360), new[] { 0.18, 1, 0.64, 0.74, 0.96, 0.36 } },
    };

    private static double[] Arc(double x, double y, double rx, double ry, int from, int to)
        => Enumerable.Range(0, 25).Select(i => (from + (to - from) * i / 24.0) * Math.PI / 180).SelectMany(a => new[] { x + rx * Math.Cos(a), y + ry * Math.Sin(a) }).ToArray();

    private static Texture Number(int value, double wide, Texture under)
    {
        const int h = 72;
        const double high = h * 0.64, across = h * 0.30, step = h * 0.45, thick = h * 0.046;
        int w = (int)(h * wide);
        string text = value.ToString();
        var o = new byte[w * h * 4];
        double left = w / 2.0 - ((text.Length - 1) * step + across) / 2, top = (h - high) / 2;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                double near = 99;
                for (int n = 0; n < text.Length; n++)
                {
                    double x0 = left + n * step;
                    if (x < x0 - 6 || x > x0 + across + 6) continue;
                    foreach (var line in Digits[text[n] - '0'])
                        for (int i = 0; i + 3 < line.Length; i += 2)
                        {
                            double ax = x0 + line[i] * across, ay = top + line[i + 1] * high, bx = x0 + line[i + 2] * across - ax, by = top + line[i + 3] * high - ay;
                            double t = Math.Clamp(((x - ax) * bx + (y - ay) * by) / (bx * bx + by * by), 0, 1);
                            near = Math.Min(near, Math.Sqrt(Math.Pow(x - ax - bx * t, 2) + Math.Pow(y - ay - by * t, 2)));
                        }
                }
                double k = Math.Clamp(thick - near + 0.5, 0, 1);
                for (int c = 0; c < 4; c++) o[(y * w + x) * 4 + c] = (byte)(under.Rgba[c] * (1 - k) + 250 * k);
            }
        return new(w, h, o);
    }

    // 이름표에 쓰는 글자 몇 개 (가로 5 x 세로 8 점)
    private static readonly Dictionary<char, string> Letters = new()
    {
        ['A'] = ".###. #...# #...# ##### #...# #...# #...# .....",
        ['I'] = ".###. ..#.. ..#.. ..#.. ..#.. ..#.. .###. .....",
        ['E'] = "##### #.... #.... ####. #.... #.... ##### .....",
        ['a'] = "..... ..... .###. ....# .#### #...# .#### .....",
        ['s'] = "..... ..... .#### #.... .###. ....# ####. .....",
        ['y'] = "..... ..... #...# #...# #...# .#### ....# .###.",
        ['('] = "...#. ..#.. .#... .#... .#... .#... ..#.. ...#.",
        [')'] = ".#... ..#.. ...#. ...#. ...#. ...#. ..#.. .#...",
        ['K'] = "#...# #..#. #.#.. ##... #.#.. #..#. #...# .....",
        ['M'] = "#...# ##.## #.#.# #.#.# #...# #...# #...# .....",
        ['L'] = "#.... #.... #.... #.... #.... #.... ##### .....",
        ['O'] = ".###. #...# #...# #...# #...# #...# .###. .....",
    };

    private static void Label(Frame f, Fit fit, Pt at, string text)
    {
        const double dot = 0.0026;
        foreach (char c in text)
        {
            string rows = Letters[c].Replace(" ", "");
            for (int i = 0; i < 40; i++)
                if (rows[i] == '#') Paste(f, fit, Quad.Box(at.X + i % 5 * dot, at.Y + i / 5 * dot, dot * 1.02, dot * 1.02), White);
            at = new(at.X + 6.4 * dot, at.Y);
        }
    }
    private static readonly Texture White = Plain(248, 248, 248);
}
