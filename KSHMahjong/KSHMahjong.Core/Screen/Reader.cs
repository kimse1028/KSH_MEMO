namespace KshMahjong.Core.Screen;

// 화면에서 읽은 패 한 장. At = 화면 어디인지 (눌러서 고칠 때 씀)
public sealed record Seen(int Tile, double Sure, Quad At, bool Side = false);

public sealed record SeenMeld(Meld Meld, IReadOnlyList<Seen> Tiles);

// 화면 한 장에서 읽은 것 전부. 자리 0 = 나, 1 = 하가, 2 = 대면, 3 = 상가
public sealed class Shot
{
    public List<Seen> Hand { get; } = new();                 // 왼쪽부터. 방금 뽑은 패는 Drawn
    public Seen? Drawn { get; set; }
    public List<Seen>[] Rivers { get; } = { new(), new(), new(), new() };
    public List<SeenMeld>[] Melds { get; } = { new(), new(), new(), new() };
    public List<Seen> Dora { get; } = new();
    public int?[] Scores { get; } = new int?[4];
    public int Dealer { get; set; } = -1;                    // 오야 자리
    public int RoundWind { get; set; } = -1;                 // 27 동 28 남
    public int RoundNumber { get; set; }                     // 1~4, 0 = 못 읽음
    public int Honba { get; set; } = -1;
    public int Sticks { get; set; } = -1;
    public int Turn { get; set; } = -1;                      // 노란 불이 켜진 자리
    public string? Problem { get; set; }                     // 앞뒤가 안 맞으면 이유 (움직이는 중이거나 가려짐)

    public Quad? Blank { get; set; }                         // 패가 있는데 못 읽은 칸 (사람이 알려 줄 수 있음)

    public bool Ok => Problem == null;
    public IEnumerable<Seen> All => Hand.Concat(Drawn is { } d ? new[] { d } : Array.Empty<Seen>()).Concat(Rivers.SelectMany(r => r)).Concat(Melds.SelectMany(m => m).SelectMany(m => m.Tiles)).Concat(Dora);

    // 같은 장면인지 (점수 같은 곁가지는 뺌)
    public string Key => string.Join(' ', Hand.Select(t => t.Tile)) + "|" + Drawn?.Tile + "|" + string.Join('/', Rivers.Select(r => string.Join(' ', r.Select(t => t.Tile + (t.Side ? "s" : "")))))
        + "|" + string.Join('/', Melds.Select(m => string.Join(' ', m.Select(x => $"{x.Meld.Type}{x.Meld.Kind}")))) + "|" + string.Join(' ', Dora.Select(t => t.Tile));
}

// 화면 한 장을 판 상태로 읽기: 칸마다 보고(Eyes), 작혼이 패를 놓는 순서대로 이어 붙임
public sealed class Reader
{
    private readonly Eyes _eyes;
    public Reader(Eyes eyes) => _eyes = eyes;

    public Pt? DoraAt { get; private set; }

    public void Reset()
    {
        DoraAt = null;
        _eyes.Reset();
    }

    public Shot Read(Frame f, Fit fit)
    {
        var shot = new Shot();
        DoraAt ??= FindDora(f, fit);
        Parallel.Invoke(
            () => { for (int s = 0; s < 2; s++) River(f, fit, s, shot); },
            () => { for (int s = 2; s < 4; s++) River(f, fit, s, shot); },
            () => { Melds(f, fit, 0, shot); Hand(f, fit, shot); },
            () => { for (int s = 1; s < 4; s++) Melds(f, fit, s, shot); if (DoraAt is { } at) Dora(f, fit, at, shot); });
        Board(f, fit, shot);
        shot.Problem ??= Check(shot);
        return shot;
    }

    // 이 자리가 진짜 게임 화면인지: 왼쪽부터 이어서 뚜렷하게 읽힌 손패 장수 + 도라
    internal static double Trust(Frame f, Fit fit, Eyes eyes)
    {
        double hand = 0;
        for (int i = 0; i < 13; i++)
        {
            var t = eyes.Tile(f, fit, Camera.Hand(i, false));
            if (!t.Face || t.Sure < 0.8) break;
            hand += t.Sure;
        }
        if (hand == 0) return 0;
        var reader = new Reader(eyes);
        return hand + (reader.FindDora(f, fit) is { } at && eyes.Tile(f, fit, Camera.Dora(at, 0)) is { Face: true, Sure: > 0.8 } ? 1 : 0);
    }

    // ================= 버림패 =================
    private void River(Frame f, Fit fit, int seat, Shot shot)
    {
        var to = shot.Rivers[seat];
        for (int row = 0; row < 4; row++)
        {
            double x = 0;
            int n = 0;
            for (; n < (row < 2 ? 6 : 12); n++)
            {
                if (Either(f, fit, s => Camera.River(seat, row, x, s)) is not { } t)
                {
                    // 한 칸 건너 패가 또 있으면 빈칸이 아니라 못 읽은 것 (번쩍이는 효과, 처음 보는 그림)
                    bool more = new[] { false, true }.Any(wide => Either(f, fit, s => Camera.River(seat, row, x + Camera.RiverStep(wide), s)) is { Sure: > 0.9 });
                    if (more) Missing(shot, Camera.River(seat, row, x, false), "버림패 하나를 못 읽음");
                    break;
                }
                to.Add(t);
                x += Camera.RiverStep(t.Side);
            }
            if (n < 6) break;
        }
    }

    private static void Missing(Shot shot, Quad at, string why)
    {
        lock (shot)
        {
            if (shot.Problem != null) return;
            shot.Problem = why;
            shot.Blank = at;
        }
    }

    // 바로 선 패인지 누운 패인지 둘 다 대보고 확실한 쪽
    private Seen? Either(Frame f, Fit fit, Func<bool, Quad> at)
    {
        var up = _eyes.Tile(f, fit, at(false));
        if (up.Face && up.Sure > 0.95) return new(up.Tile, up.Sure, at(false));
        var side = _eyes.Tile(f, fit, at(true));
        if (side.Face && (!up.Face || side.Sure > up.Sure)) return new(side.Tile, side.Sure, at(true), true);
        return up.Face ? new(up.Tile, up.Sure, at(false)) : null;
    }

    // ================= 운 패 =================
    // 오른쪽 끝부터 왼쪽으로 놓여 있음. 울어 온 패는 옆으로 눕고, 누운 자리로 누구 것인지 앎
    private void Melds(Frame f, Fit fit, int seat, Shot shot)
    {
        var row = new List<Seen>();                  // 오른쪽부터
        var groups = new List<(int At, SeenMeld Meld)>();
        var added = new Dictionary<int, Seen>();     // 가깡으로 위에 붙은 패
        double x = 0;
        for (int n = 0; n < 16; n++)
        {
            if (Either(f, fit, s => Camera.Meld(seat, x, s)) is { } t)
            {
                if (t.Side)
                {
                    var up = Camera.Meld(seat, x, true, true);
                    var extra = _eyes.Tile(f, fit, up);
                    if (extra.Face && Tiles.Kind(extra.Tile) == Tiles.Kind(t.Tile)) added[row.Count] = new(extra.Tile, extra.Sure, up, true);
                }
                row.Add(t);
                x += Camera.MeldStep(t.Side);
                continue;
            }
            // 안깡: 뒷면, 앞면 둘, 뒷면
            double step = Camera.MeldStep(false);
            Quad qa = Camera.Meld(seat, x + step, false), qb = Camera.Meld(seat, x + 2 * step, false);
            Look a = _eyes.Tile(f, fit, qa), b = _eyes.Tile(f, fit, qb);
            if (!a.Face || !b.Face || Tiles.Kind(a.Tile) != Tiles.Kind(b.Tile)) break;
            int k = Tiles.Kind(a.Tile), red = Tiles.RedOf(k);
            var four = new[] { k, k, k, red >= 0 ? red : k };
            groups.Add((row.Count, new SeenMeld(new Meld(MeldKind.ClosedKan, four, -1, 0), new Seen[] { new(b.Tile, b.Sure, qb), new(a.Tile, a.Sure, qa) })));
            x += 4 * step;
        }
        if (Group(row, 0, added, groups.Select(g => g.At).ToHashSet()) is not { } open)
        {
            lock (shot) shot.Problem ??= "운 패를 읽는 중";
            return;
        }
        // 안깡은 줄에 안 넣고 세서 바로 오른쪽 몸통과 같은 번호가 됨 -> 안깡이 먼저
        shot.Melds[seat].AddRange(groups.Concat(open).OrderBy(g => g.At).Select(g => g.Meld));
    }

    // 패 줄을 몸통으로 나눔 (오른쪽부터 3장이나 4장, 누운 패는 꼭 하나). 끝까지 나눠지는 방법을 찾음
    private static List<(int At, SeenMeld Meld)>? Group(List<Seen> row, int at, Dictionary<int, Seen> added, HashSet<int> cuts)
    {
        if (at == row.Count) return new();
        foreach (int size in new[] { 3, 4 })
        {
            if (at + size > row.Count || Enumerable.Range(at + 1, size - 1).Any(cuts.Contains)) continue;
            var part = row.GetRange(at, size);
            part.Reverse();                                                   // 왼쪽부터
            int side = part.FindIndex(t => t.Side);
            if (side < 0 || part.Count(t => t.Side) != 1) continue;
            var kinds = part.Select(t => Tiles.Kind(t.Tile)).ToArray();
            bool same = kinds.All(k => k == kinds[0]);
            var sorted = kinds.Order().ToArray();
            bool run = size == 3 && side == 0 && sorted[2] < 27 && sorted[1] == sorted[0] + 1 && sorted[2] == sorted[0] + 2 && sorted[0] / 9 == sorted[2] / 9;
            if (!same && !run) continue;
            int from = side == 0 ? 3 : side == size - 1 ? 1 : 2;             // 왼쪽 = 상가, 오른쪽 끝 = 하가
            var rest = Group(row, at + size, added, cuts);
            if (rest == null) continue;
            var called = part[side];
            var tiles = part.Where(t => t != called).Append(called).Select(t => t.Tile).ToList();
            var meld = new Meld(run ? MeldKind.Chi : size == 4 ? MeldKind.OpenKan : MeldKind.Pon, tiles, called.Tile, from);
            int sideAt = at + size - 1 - side;
            var seen = new List<Seen>(part);
            if (size == 3 && same && added.TryGetValue(sideAt, out var extra)) { meld = meld.Add(extra.Tile); seen.Add(extra); }
            rest.Insert(0, (at, new SeenMeld(meld, seen)));
            return rest;
        }
        return null;
    }

    // ================= 손패 =================
    private void Hand(Frame f, Fit fit, Shot shot)
    {
        int size = 13 - 3 * shot.Melds[0].Count;
        for (int i = 0; i < size; i++)
        {
            var q = Camera.Hand(i, false);
            var t = _eyes.Tile(f, fit, q);
            // 손가락으로 누른 패는 위로 떠 있음
            if (!t.Face || t.Sure < 0.5)
            {
                var up = _eyes.Tile(f, fit, q.Move(0, -0.03));
                if (up.Face && up.Sure > Math.Max(0.6, t.Face ? t.Sure : 0)) { t = up; q = q.Move(0, -0.03); }
            }
            if (!t.Face) { Missing(shot, q, "손패를 못 읽음"); return; }
            shot.Hand.Add(new(t.Tile, t.Sure, q));
        }
        // 뽑은 패는 조금 떨어져 있음. 울고 나서 버릴 차례면 붙어 있을 수도 있음
        Quad apart = Camera.Hand(size, true), close = Camera.Hand(size, false);
        Look a = _eyes.Tile(f, fit, apart), b = _eyes.Tile(f, fit, close);
        if (a.Face && (!b.Face || a.Sure >= b.Sure)) shot.Drawn = new(a.Tile, a.Sure, apart);
        else if (b.Face) shot.Drawn = new(b.Tile, b.Sure, close);
    }

    // ================= 도라 =================
    private void Dora(Frame f, Fit fit, Pt at, Shot shot)
    {
        for (int i = 0; i < 5; i++)
        {
            var q = Camera.Dora(at, i);
            var t = _eyes.Tile(f, fit, q);
            if (!t.Face) break;
            shot.Dora.Add(new(t.Tile, t.Sure, q));
        }
    }

    // 도라 판은 화면 왼쪽 끝에 붙어 있음 (폰의 카메라 구멍만큼 안으로 들어옴) -> 가로로 훑어서 찾음
    private Pt? FindDora(Frame f, Fit fit)
    {
        double left = Math.Max(-1.22, -fit.X / fit.Scale);
        var spots = new List<Pt>();
        for (double x = -0.845; x >= left; x -= 0.0055)
            for (double y = -0.468; y <= -0.415; y += 0.0075) spots.Add(new(x, y));
        var found = new System.Collections.Concurrent.ConcurrentBag<(Pt At, int Tile, double Sure)>();
        Parallel.ForEach(spots, p =>
        {
            var t = _eyes.Tile(f, fit, Camera.Dora(p, 0));
            if (t.Face && t.Sure > 0.6) found.Add((p, t.Tile, t.Sure));
        });
        if (found.IsEmpty) return null;
        // 같은 패로 읽힌 자리들의 가운데. 깡으로 둘째 칸도 열려 있을 수 있으니 뚜렷한 것 중 제일 왼쪽이 첫 칸
        var near = found.GroupBy(x => x.Tile).SelectMany(Clusters).Select(g => (Sum: g.Sum(x => x.Sure), g)).ToArray();
        double most = near.Max(g => g.Sum);
        var first = near.Where(g => g.Sum > most * 0.35).MinBy(g => g.g.Average(x => x.At.X)).g;
        double sum = first.Sum(x => x.Sure);
        return new(first.Sum(x => x.At.X * x.Sure) / sum, first.Sum(x => x.At.Y * x.Sure) / sum);

        static IEnumerable<List<(Pt At, int Tile, double Sure)>> Clusters(IEnumerable<(Pt At, int Tile, double Sure)> same)
        {
            var now = new List<(Pt At, int Tile, double Sure)>();
            foreach (var x in same.OrderBy(x => x.At.X))
            {
                if (now.Count > 0 && x.At.X - now[^1].At.X > 0.02) { yield return now; now = new(); }
                now.Add(x);
            }
            if (now.Count > 0) yield return now;
        }
    }

    // ================= 점수판 =================
    private void Board(Frame f, Fit fit, Shot shot)
    {
        for (int s = 0; s < 4; s++) shot.Scores[s] = Number(Eyes.Glyphs(f, fit, Camera.Score(s), 3.87, 0.45));

        // 오야(동) 칸은 빨간색. 안 뚜렷하면 네 칸 글자가 동남서북으로 도는 자리로 앎
        var reds = Enumerable.Range(0, 4).Select(s =>
        {
            var c = new float[6 * 6 * 3];
            f.Cut(Camera.Wind(s), fit, 6, 6, c);
            return Enumerable.Range(0, 36).Average(i => c[i * 3 + 2] - Math.Max(c[i * 3], c[i * 3 + 1]));
        }).ToArray();
        int red = Array.IndexOf(reds, reds.Max());
        if (reds[red] > 25 && reds.Where((_, s) => s != red).All(v => v < reds[red] * 0.4)) shot.Dealer = red;
        else
        {
            var winds = Enumerable.Range(0, 4).Select(s => Eyes.Glyphs(f, fit, Camera.Wind(s), 1).Where(g => g.Glyph is >= Eyes.East and < Eyes.Other).OrderByDescending(g => g.Sure).FirstOrDefault((-1, 0))).ToArray();
            var fits = Enumerable.Range(0, 4).Select(d => (Dealer: d, Count: Enumerable.Range(0, 4).Count(s => winds[s].Item1 == Eyes.East + (s - d + 4) % 4))).OrderByDescending(x => x.Count).ToArray();
            if (fits[0].Count >= 2 && fits[0].Count > fits[1].Count) shot.Dealer = fits[0].Dealer;
        }

        var name = Eyes.Glyphs(f, fit, Camera.RoundName, 2.19);
        // "東1局", "동1국" 은 세 글자: 바람, 숫자. 다르게 갈렸으면 제일 뚜렷한 글자로
        bool three = name.Count == 3 && name[0].Glyph is >= Eyes.East and < Eyes.Other;
        var wind = three ? name[0] : name.Where(g => g.Glyph is >= Eyes.East and < Eyes.Other).OrderByDescending(g => g.Sure).FirstOrDefault((-1, 0));
        var number = three && name[1].Glyph is >= 1 and <= 4 ? name[1] : name.Where(g => g.Glyph is >= 1 and <= 4).OrderByDescending(g => g.Sure).FirstOrDefault((0, 0));
        if (wind.Item2 > (three ? 0.5 : 0.75)) shot.RoundWind = Tiles.East + wind.Item1 - Eyes.East;
        if (number.Item2 > 0.8) shot.RoundNumber = number.Item1;

        double top = 0;
        for (int s = 0; s < 4; s++)
        {
            var c = new float[8 * 2 * 3];
            f.Cut(Camera.TurnLight(s), fit, 8, 2, c);
            double yellow = Enumerable.Range(0, 16).Average(i => Math.Min(c[i * 3 + 1], c[i * 3 + 2]) - c[i * 3]);
            if (yellow > 45 && yellow > top) { top = yellow; shot.Turn = s; }
        }
        if (DoraAt is { } at)
        {
            shot.Sticks = Count(f, fit, Quad.Box(at.X + 0.066, at.Y + 0.080, 0.050, 0.040));
            shot.Honba = Count(f, fit, Quad.Box(at.X + 0.195, at.Y + 0.080, 0.050, 0.040));
        }
    }

    private static int Count(Frame f, Fit fit, Quad q) => Number(Eyes.Glyphs(f, fit, q, 1.25)) ?? -1;

    private static int? Number(List<(int Glyph, double Sure)> glyphs)
    {
        // 칸 끝에 걸친 점수판 모서리
        while (glyphs.Count > 1 && glyphs[0].Glyph == Eyes.Other) glyphs.RemoveAt(0);
        while (glyphs.Count > 1 && glyphs[^1].Glyph == Eyes.Other) glyphs.RemoveAt(glyphs.Count - 1);
        if (glyphs.Count is 0 or > 6 || glyphs.Any(g => g.Glyph > 9 || g.Sure < 0.5)) return null;
        int v = 0;
        foreach (var g in glyphs) v = v * 10 + g.Glyph;
        return v;
    }

    // ================= 앞뒤가 맞는지 =================
    private static string? Check(Shot s)
    {
        if (s.Dora.Count == 0) return "도라가 안 보임";
        var kinds = new int[34];
        var reds = new int[37];
        IEnumerable<int> ids = s.Hand.Select(t => t.Tile).Concat(s.Drawn is { } d ? new[] { d.Tile } : Array.Empty<int>()).Concat(s.Rivers.SelectMany(r => r).Select(t => t.Tile))
            .Concat(s.Melds.SelectMany(m => m).SelectMany(m => m.Meld.Tiles)).Concat(s.Dora.Select(t => t.Tile));
        foreach (int id in ids)
        {
            if (++kinds[Tiles.Kind(id)] > 4) return $"{Tiles.Name(Tiles.Kind(id))}이 다섯 장으로 읽힘";
            if (Tiles.IsRed(id) && ++reds[id] > 1) return $"{Tiles.Name(id)}이 두 장으로 읽힘";
        }
        return null;
    }
}
