namespace KshMahjong.Core.Screen;

// 화면에서 읽은 패 한 장. At = 화면 어디인지 (눌러서 고칠 때 씀). Tile -1 = 패가 놓여 있는데 무슨 패인지 모름 (v3.10)
public sealed record Seen(int Tile, double Sure, Quad At, bool Side = false)
{
    public double None { get; init; }                       // 여기에 패가 없을 확률 (버림패만, v3.13)
}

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
    // 이 장면으로는 훈수를 못 하는 까닭 (움직이는 중이거나 가려짐). v3.10 부터는 손패, 도라, 오야처럼 꼭 있어야 하는 것만
    // 원래: 버림패나 남이 운 패 한 칸만 못 읽어도 여기에 까닭이 적히고 판을 통째로 버렸음
    public string? Problem { get; set; }

    public Quad? Blank { get; set; }                         // 못 읽은 손패 칸 (사람이 알려 줄 수 있음)

    // ----- 얼마나 잘 보였는지 (앞 장면의 기억과 맞춰 볼 때 씀: Steady) -----
    public double[] Ends { get; } = { 1, 1, 1, 1 };          // 버림패가 거기서 끝난 게 얼마나 확실한지 0~1
    public bool[] Blurred { get; } = new bool[4];            // 운 패 자리에 뭔가 있는데 몸통으로 안 나눠짐
    public int HandSeen { get; set; } = 13;                  // 손패 자리에서 뚜렷하게 읽힌 장수
    public int? Round { get; set; }                          // 몇 번째 국인지 (Steady 가 셈). null = 안 셌으니 판만 보고 앎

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

    // 판(버림패, 운 패, 점수판)이 놓인 자리. 보통은 화면 자리(fit)와 같고, 카메라가 재 놓은 것과 조금 다른 기기에서만 따로 맞춘 것 (v3.10)
    public Fit? Table { get; set; }

    // 판 위의 칸을 화면 자리(fit) 단위로
    private Quad On(Fit fit, Func<Camera, Quad> cell)
    {
        if (Table is not { } t) return cell(fit.View);
        var q = cell(t.View);
        Pt To(Pt p) => new((t.X + p.X * t.Scale - fit.X) / fit.Scale, (t.Y + p.Y * t.Scale - fit.Y) / fit.Scale);
        return new(To(q.A), To(q.B), To(q.C), To(q.D));
    }

    public void Reset()
    {
        DoraAt = null;
        Array.Clear(_river);
        Array.Clear(_meld);
        _board = new();
        _noDora.Stop();
        Array.Clear(_short);
        Array.Clear(_wide);
        _eyes.Reset();
    }

    // ================= 칸 맞추기 (v3.9.1) =================
    // 칸이 패 크기의 10% 만 어긋나도 못 읽는 패가 생김. 기기마다 카메라가 조금씩 달라서 (태블릿은 재 놓은 값도 대략임)
    // 버림패 줄마다, 운 패마다 진짜 패가 어디 있는지 둘레를 훑어서 맞춤. 한 번 맞추면 자리를 다시 찾을 때까지 그대로 씀
    private sealed class Aim
    {
        public Pt Shift;                        // 재 놓은 자리에서 얼마나 옮길지
        public int Used;                        // 몇 장으로 맞췄는지 (0 = 아직, 3 부터는 믿을 만함)
        public float[]? Empty;                  // 훑어도 패가 없던 그림. 그대로면 다시 안 훑음
        public double Wait;                     // 움직이는 책상 그림이면 그림이 늘 바뀜 -> 잠깐 쉬고 다시 훑음 (1 = 1/3초. 원래 v3.12: 몇 장)
        public Beat Bad;                        // 이 줄이 얼마나 오래 흐릿하게 읽히는지 (v3.10: 계속 그러면 다시 맞춤)
        public Pt? Moved;                       // 잘 맞던 자리 말고 다른 데서 패가 보였던 곳
        public (float[] Patch, bool Side)? Turn;    // 누운 패인지 바로 선 패인지 넓게 재 본 답
        public Pt Lean;                         // 운 패: 멀어질수록 얼마나 더 옮길지 (길이 1 마다)
        public int Leaned;                      // 몸통 몇 개로 잰 기울기인지
    }
    private readonly Aim?[,] _river = new Aim?[4, 4];
    private readonly Aim?[] _meld = new Aim?[4];
    private Aim _board = new();                 // 가운데 점수판
    private Beat _noDora;                       // 도라가 얼마나 오래 안 보이는지
    private double _step = 1;                   // 지난번에 읽고 나서 얼마나 지났는지 (1 = 1/3초, v3.13)

    // 이 칸들이 가장 또렷하게 읽히는 곳들의 한가운데와, 얼마나 넓게 또렷한지. 어디에도 패가 없으면 null
    private (Pt At, double Wide)? Settle(Frame f, Fit fit, IReadOnlyList<Quad> cells, Pt from, int reach = 2)
    {
        double wide = 0;
        foreach (double step in new[] { 0.0045, 0.002 })
        {
            var at = new List<Pt>();
            // 한 칸에 25곳쯤 봄 (한 곳에 1밀리초) -> 코어마다 나눠서 한꺼번에 (v3.13. 원래: 한 곳씩 차례로라, 줄을 맞추는 장면마다 0.2초 넘게 늦었음)
            int side = reach * 2 + 1, all = side * side;
            var (seen, start) = (new Look[cells.Count * all], from);
            Parallel.For(0, seen.Length, k => seen[k] = _eyes.Glance(f, fit, cells[k / all].Move(start.X + (k % all / side - reach) * step, start.Y + (k % side - reach) * step)));
            for (int c = 0; c < cells.Count; c++)
            {
                var looks = new Dictionary<int, (double Sum, double X, double Y)>();
                for (int k = 0; k < all; k++)
                {
                    var t = seen[c * all + k];
                    if (!t.Face || t.Sure < 0.6) continue;
                    var was = looks.GetValueOrDefault(t.Tile);
                    looks[t.Tile] = (was.Sum + t.Sure, was.X + (k / side - reach) * step * t.Sure, was.Y + (k % side - reach) * step * t.Sure);
                }
                if (looks.Count == 0) continue;
                var best = looks.Values.MaxBy(v => v.Sum);
                if (best.Sum < 1.8) continue;                                 // 한두 군데서만 패로 보인 건 우연
                at.Add(new(best.X / best.Sum, best.Y / best.Sum));
                wide += best.Sum;
            }
            if (at.Count == 0) return null;
            // 석 장 이상이면 가운데 값: 한 장이 날아오는 중에 찍혔어도 안 끌려감. 원래(v3.9.2): 평균
            double Middle(Func<Pt, double> of) => at.Count < 3 ? at.Average(of) : at.Select(of).Order().ElementAt(at.Count / 2);
            from = new(from.X + Middle(p => p.X), from.Y + Middle(p => p.Y));
            reach = 2;
        }
        return (from, wide);
    }

    // 아직 못 맞춘 자리의 첫 칸. 패가 있는데 흐릿하면 둘레에서 찾아 맞춤
    private void Probe(Frame f, Fit fit, Aim spot, Quad up, Quad side, int reach = 2)
    {
        // 원래(v3.9.2): 석 장으로 한 번 맞춘 자리는 그 뒤로 안 봄 (잘못 맞았으면 끝까지 못 읽었음)
        var now = Either(f, fit, s => (s ? side : up).Move(spot.Shift.X, spot.Shift.Y));
        if (now is { Sure: > 0.9 })
        {
            spot.Used = Math.Max(1, spot.Used);                             // 지금 자리로도 잘 읽힘
            spot.Moved = null;
            return;
        }
        if (now != null && spot.Used >= 3) return;                          // 덜 뚜렷할 뿐이면 줄 전체로 맞추는 쪽(Fresh)에 맡김
        if (spot.Wait > 0) { spot.Wait -= _step; return; }
        var patch = Eyes.Patch(f, fit, up);
        if (spot.Empty is { } old && Eyes.Near(old, patch)) return;
        // 누운 패(리치)의 한쪽이 바로 선 다른 패로 보이기도 함 -> 둘 다 대보고 더 넓게 또렷한 쪽
        var found = new[] { up, side }.Select(q => Settle(f, fit, new[] { q }, spot.Shift, reach)).Where(x => x != null).OrderByDescending(x => x!.Value.Wide).FirstOrDefault();
        if (found is not { } at)
        {
            (spot.Empty, spot.Wait) = (patch, 2);
            return;
        }
        // 잘 맞던 자리인데 딴 데서 보이면 패가 날아오는 중일 수 있음 -> 같은 데서 두 번 보여야 옮김
        if (spot.Used >= 3 && !(spot.Moved is { } was && Math.Abs(was.X - at.At.X) + Math.Abs(was.Y - at.At.Y) < 0.003))
        {
            spot.Moved = at.At;
            return;
        }
        (spot.Shift, spot.Used, spot.Empty, spot.Moved) = (at.At, 1, null, null);
    }

    // step = 지난번에 읽고 나서 얼마나 지났는지 (1 = 1/3초, v3.13)
    public Shot Read(Frame f, Fit fit, double step = 1)
    {
        var shot = new Shot();
        _step = step;
        _eyes.Trim();
        // 도라판: 못 찾았거나 찾은 자리에서 한참 안 보이면 다시 찾음 (훑는 데 0.2초쯤이라 가끔만)
        // 원래(v3.9.2): 한 번 찾은 자리를 끝까지 씀
        if (DoraAt == null ? _noDora.Now < 3 || _noDora.Every(5) : _noDora.At(6) || _noDora.At(20) || _noDora.Every(60)) DoraAt = FindDora(f, fit) ?? DoraAt;
        Parallel.Invoke(
            () => { for (int s = 0; s < 2; s++) River(f, fit, s, shot); },
            () => { for (int s = 2; s < 4; s++) River(f, fit, s, shot); },
            () => { Melds(f, fit, 0, shot); Hand(f, fit, shot); },
            () => { for (int s = 1; s < 4; s++) Melds(f, fit, s, shot); if (DoraAt is { } at) Dora(f, fit, at, shot); });
        if (shot.Dora.Count > 0) _noDora.Stop();
        else _noDora.Go(step);
        // 다른 사람은 여러 장 버렸는데 이 사람 줄만 비어 있으면 자리가 많이 어긋난 것일 수 있음 -> 다음 장면에서 그 줄을 넓게 찾아봄 (v3.10)
        //  원래(v3.9.2): 첫 패가 0.009 넘게 어긋나 있으면 버린 패가 하나도 없는 것으로 읽었음
        int most = shot.Rivers.Max(r => r.Count);
        for (int s = 0; s < 4; s++)
        {
            if (most - shot.Rivers[s].Count >= 4 && shot.Rivers[s].Count % 6 == 0) _short[s].Go(step);
            else _short[s].Stop();
            _wide[s] = _short[s].At(1) || _short[s].At(4) || _short[s].At(12) || _short[s].Every(60);
        }
        Board(f, fit, shot);
        Mend(shot);
        if (shot.Dora.Count == 0) shot.Problem ??= "도라가 안 보임";
        return shot;
    }

    // 이 자리가 진짜 게임 화면인지: 왼쪽부터 이어서 뚜렷하게 읽힌 손패 장수 + 도라
    // 한 장은 손가락에 가렸거나 들려 있어도 됨 (v3.10. 원래: 첫 패가 가려져 있으면 못 찾았음)
    internal static double Trust(Frame f, Fit fit, Eyes eyes)
    {
        double hand = 0;
        for (int i = 0, hidden = 0; i < 13; i++)
        {
            var t = eyes.Tile(f, fit, fit.View.Hand(i, false));
            if (t.Face && t.Sure >= 0.8) hand += t.Sure;
            else if (++hidden > 1) break;
        }
        if (hand == 0) return 0;
        var reader = new Reader(eyes);
        return hand + (reader.FindDora(f, fit) is { } at && eyes.Tile(f, fit, Camera.Dora(at, 0)) is { Face: true, Sure: > 0.8 } ? 1 : 0);
    }

    // 잘 읽히던 자리에 게임이 다시 보이는지 (결과 화면이나 다른 창이 덮였다가 돌아옴, v3.10): 손패 두 장, 아니면 손패 한 장과 도라
    // 원래: Trust 가 2.5 를 넘어야 했음. 많이 울어서 손패가 몇 장 없거나 첫 패가 가려져 있으면 그 국 내내 "못 찾음" 이었음
    public bool Shown(Frame f, Fit fit)
    {
        int hand = Enumerable.Range(0, 14).Count(i => _eyes.Tile(f, fit, fit.View.Hand(i, false)) is { Face: true, Sure: > 0.8 });
        return hand >= 2 || hand == 1 && DoraAt is { } at && _eyes.Tile(f, fit, Camera.Dora(at, 0)) is { Face: true, Sure: > 0.8 };
    }

    // ================= 버림패 =================
    private readonly Beat[] _short = new Beat[4];   // 이 사람 버림패만 유난히 적은 게 얼마나 이어지는지
    private readonly bool[] _wide = new bool[4];    // 이번에 줄 첫 칸을 넓게 찾아볼지

    private void River(Frame f, Fit fit, int seat, Shot shot)
    {
        var to = shot.Rivers[seat];
        for (int row = 0; row < 4; row++)
        {
            var before = row > 0 ? _river[seat, row - 1]!.Shift : default;
            var spot = _river[seat, row] ??= new() { Shift = before };
            Quad Cell(Pt shift, double x, bool side) => On(fit, v => v.River(seat, row, x, side)).Move(shift.X, shift.Y);
            (List<Seen> Tiles, double End, bool Dark) Read(Pt shift) => Line(f, fit, spot, (x, side) => Cell(shift, x, side), row < 2 ? 6 : 12, to.All(t => !t.Side), to.Where(t => t.Tile is >= 0 and not Tiles.White).Select(t => t.At).Reverse().ToArray());
            if (_wide[seat] && row == shot.Rivers[seat].Count / 6 && spot.Used < 3) (spot.Empty, spot.Wait) = (null, 0);
            Probe(f, fit, spot, Cell(default, 0, false), Cell(default, 0, true), _wide[seat] ? 6 : 2);
            var line = Read(spot.Shift);
            // 줄이 길어지면 처음 · 가운데 · 끝 패로 한 번씩 더 맞춤. 계속 흐릿하게 읽히면 처음부터 다시 맞춤 (v3.10)
            bool more = spot.Used > 0 && (line.Tiles.Count >= 3 && spot.Used < 3 || line.Tiles.Count >= 6 && spot.Used < 6);
            // 잘 맞은 칸은 0.95 쯤, 빈칸은 "없음" 이 0.95 쯤 나옴. 날아오는 첫 패로 맞춘 자리는 조금 어긋나서 덜 또렷함
            if (line.Tiles.Count > 0 && (line.Tiles.Any(t => t.Sure < 0.92) || line.End < 0.8)) spot.Bad.Go(_step);
            else spot.Bad.Stop();
            if (more || spot.Bad.At(2) || spot.Bad.At(5) || spot.Bad.At(12) || spot.Bad.At(30) || spot.Bad.Every(60))
            {
                // 백은 무늬가 없어서 어긋나도 백으로 보임 -> 자리를 재는 데는 안 씀
                var clear = line.Tiles.Where(t => t.Tile != Tiles.White).ToArray();
                var cells = clear.Length <= 3 ? clear : new[] { clear[0], clear[clear.Length / 2], clear[^1] };
                var flat = cells.Select(t => t.At.Move(-spot.Shift.X, -spot.Shift.Y)).ToArray();
                foreach (var from in more ? new[] { spot.Shift } : new[] { spot.Shift, before, default }.Distinct())
                {
                    if (Settle(f, fit, flat, from, more ? 2 : 3)?.At is not { } shift) continue;
                    var again = Read(shift);
                    // 원래(v3.9.2): 다시 맞춘 자리를 안 견주고 그대로 썼음
                    if (Worth(again.Tiles) >= Worth(line.Tiles) - 0.05) (spot.Shift, line) = (shift, again);
                }
                if (more) spot.Used = line.Tiles.Count;
            }
            to.AddRange(line.Tiles);
            shot.Ends[seat] = line.Dark ? Math.Min(line.End, 0.5) : line.End;
            if (line.Tiles.Count >= 6) continue;
            // 줄이 덜 찼는데 다음 줄에 패가 있으면 이 줄 끝이 가려진 것 (백은 빈 책상보일 수 있어서 안 침, v3.13)
            if (row > 1 || line.Tiles.Count == 0) break;
            var next = _river[seat, row + 1]?.Shift ?? spot.Shift;
            if (Either(f, fit, side => On(fit, v => v.River(seat, row + 1, 0, side)).Move(next.X, next.Y)) is not { Sure: > 0.97, Tile: not Tiles.White }) break;
            double x = line.Tiles.Sum(t => Camera.RiverStep(t.Side));
            for (int i = line.Tiles.Count; i < 6; i++, x += Camera.RiverStep(false)) to.Add(new(-1, 0, Cell(spot.Shift, x, false)));
        }

        static double Worth(List<Seen> line) => line.Sum(t => t.Tile < 0 ? -0.5 : t.Sure);
    }

    private const double Rare = 3;              // 누운 패는 드묾: 없다고 볼 때보다 이만큼 더 그럴듯해야 함

    // 버림패 한 줄을 통째로 읽음 (v3.10). 누운 패(리치)는 한 사람에 하나뿐이고, 그 뒤 패들은 그만큼 밀려서 놓임
    //  -> 누운 패가 없을 때와 몇 번째에 있을 때를 다 놓아 보고, 칸들이 전체로 제일 말이 되는 쪽
    //  - 빈 자리는 줄 끝에만 있음. 못 읽은 칸 다음에 뚜렷한 패가 있으면 그 칸은 "패가 있는데 모름"(-1) 으로 남김
    //  원래(v3.9.2): 왼쪽부터 한 칸씩 정했고, 한 칸이라도 못 읽으면 판을 통째로 버렸음 (색이 입혀진 백 한 장에 훈수가 끊김)
    //  above = 윗줄들에 놓인 패 (이 줄에 가까운 것부터)
    //  돌려주는 것: 패들, 바로 다음 칸이 얼마나 뚜렷이 비었는지, 그 칸이 백으로 보이는데 어두워서 뺀 것인지 (같은 패끼리 칠하는 색이 입혀진 진짜 백일 수도 있음)
    private (List<Seen> Tiles, double End, bool Dark) Line(Frame f, Fit fit, Aim spot, Func<double, bool, Quad> at, int most, bool mayLie, Quad[] above)
    {
        var seen = new Dictionary<(int, bool, bool), (Quad At, Look Best, double None)>();
        var dark = new HashSet<Quad>();         // 백으로 보이는데 어두워서 빈칸으로 본 칸
        // i 번째 칸. past = 앞에 누운 패가 있어서 밀림
        (Quad At, Look Best, double None) Cell(int i, bool past, bool side)
        {
            if (seen.TryGetValue((i, past, side), out var c)) return c;
            var q = at(i * Camera.RiverStep(false) + (past ? Camera.RiverStep(true) - Camera.RiverStep(false) : 0), side);
            var odds = _eyes.Odds(f, fit, q);
            var best = Best(odds);
            double none = odds[Eyes.None];
            // 무늬 있는 책상보의 빈칸이 어렴풋한 백으로 보이기도 함. 그럴 땐 "없음" 도 백의 4분의 1 은 넘게 나오고, 진짜 백은 흐려도 "없음" 이 100분의 1 쯤 (진짜 화면에서 재 봄)
            // 원래(v3.12): 백이 0.85 를 못 넘으면 늘 빈칸 -> 멀리 있는 대면의 백(귀퉁이에 큰 "Wh" 가 겹침)이 0.75 쯤이라 없는 것으로 읽혔음
            if (best is { Tile: Tiles.White, Sure: < 0.85 } && none > best.Sure * 0.1) (best, none) = (best with { Sure = 0.02 }, Math.Min(1, none + best.Sure));
            // 백은 무늬가 없으니 밝기로도 가려냄: 앞에 놓인 패들만큼 안 밝으면 빈 책상보
            else if (best.Tile == Tiles.White && !Bright(f, fit, q, Before(i).Concat(above)))
            {
                (best, none) = (best with { Sure = 0.02 }, Math.Min(1, none + best.Sure));
                dark.Add(q);
            }
            return seen[(i, past, side)] = (q, best, none);
        }
        // 이 줄에서 앞에 놓인 패들 (가까운 것부터, 백 말고)
        IEnumerable<Quad> Before(int i)
        {
            while (--i >= 0) if (Cell(i, false, false) is { Best: { Sure: > 0.5, Tile: not Tiles.White } } c) yield return c.At;
        }
        // 패가 있다고 볼 때와 없다고 볼 때의 값. 못 읽은 패도 있을 수 있으니 바닥이 있음
        double Tile(int i, bool past, bool side = false) => Math.Log(Math.Max(0.02, Cell(i, past, side).Best.Sure));
        double None(int i, bool past, bool side = false) => Math.Log(Math.Max(0.001, Cell(i, past, side).None));

        // 어디까지 볼지: 빈칸이 둘 이어지는 데까지
        int Until(Func<int, bool> none)
        {
            int to = 0;
            for (int empty = 0; to < most && empty < 2; to++) empty = none(to) ? empty + 1 : 0;
            return to;
        }
        int seenTo = Until(i => Cell(i, false, false).None > 0.9);
        // 바로 선 패만 있다고 치고 몇 장인지
        (double Score, int Count) Straight(int lie)
        {
            (double, int) best = (double.MinValue, 0);
            for (int n = lie + 1; n <= seenTo; n++)
            {
                double v = 0;
                for (int i = 0; i < seenTo; i++) v += i == lie ? Tile(i, false, true) : i < n ? Tile(i, lie >= 0 && i > lie) : None(i, lie >= 0);
                if (lie < 0 && mayLie && n < most) v += None(n, false, true);       // 끝이라면 거기에 누운 패도 없어야 함
                if (v > best.Item1) best = (v, n);
            }
            return best;
        }
        var (score, count) = Straight(-1);
        int turned = -1;
        if (mayLie)
        {
            bool plain = Enumerable.Range(0, count).All(i => Cell(i, false, false).Best.Sure > 0.8) && (count == most || Cell(count, false, false).None > 0.9);
            if (plain)
            {
                // 다 뚜렷함: 바로 다음에 누운 패가 있는지, 끝 패가 사실은 누운 패인지만 봄
                // 줄 끝은 거의 늘 빈칸이라 "없음" 보다 세 배는 그럴듯해야 누운 패 (v3.13. 원래: 조금이라도 더 그럴듯하면 -> 그림 있는 책상보의 빈칸에 없는 리치가 생기기도 했음)
                if (count < most && Cell(count, false, true) is { } next && next.Best.Sure > Math.Max(0.3, next.None * Rare)) (turned, count) = (count, count + 1);
                else if (count > 0 && Cell(count - 1, false, true).Best.Sure > 0.3 && Lies(count - 1)) turned = count - 1;
            }
            else
            {
                // 밀린 자리와 안 밀린 자리를 다 봄: 패가 있는 쪽에서만 또렷하고, 어긋난 쪽에서는 "없음" 으로 보여야 맞음
                seenTo = Until(i => Cell(i, false, false).None > 0.9 && Cell(i, true, false).None > 0.9 && Cell(i, false, true).None > 0.5);
                (score, count) = Straight(-1);
                double Other(int lie) => Enumerable.Range(1, Math.Max(0, seenTo - 1)).Sum(i => None(i, lie < 0 || i <= lie));
                score += Other(-1);
                for (int j = 0; j < seenTo; j++)
                {
                    if (Cell(j, false, true).Best.Sure < 0.3) continue;
                    var (v, n) = Straight(j);
                    v += Other(j);
                    if (n == count && j == n - 1 && turned < 0 && Math.Abs(v - score) < 3 ? Lies(j) : v > score + (turned < 0 ? Math.Log(Rare) : 0)) (score, count, turned) = (v, n, j);
                }
            }
        }
        var tiles = new List<Seen>();
        for (int i = 0; i < count; i++)
        {
            var c = Cell(i, turned >= 0 && i > turned, i == turned);
            tiles.Add(new(c.Best.Sure < 0.25 || c.None > c.Best.Sure ? -1 : c.Best.Tile, c.Best.Sure, c.At, i == turned) { None = c.None });
        }
        double end = count >= most ? 1 : Cell(count, turned >= 0, false).None * (mayLie && turned < 0 ? Cell(count, false, true).None : 1);
        return (tiles, end, count < most && dark.Contains(Cell(count, turned >= 0, false).At));

        // 줄 끝 패가 누워 있는지. 바로 선 패로도 누운 패로도 읽힐 때 둘레를 넓게 대봐서 더 넓게 또렷한 쪽. 그림이 그대로면 앞에 잰 답을 씀
        bool Lies(int i)
        {
            var (up, side) = (Cell(i, false, false), Cell(i, false, true));
            if (side.Best.Tile == Tiles.White) return up.Best.Tile != Tiles.White && up.Best.Sure < 0.5 || up.Best.Tile == Tiles.White && WhiteLies(side.At);
            var patch = Eyes.Patch(f, fit, up.At);
            if (spot.Turn is { } old && Eyes.Near(old.Patch, patch)) return old.Side;
            double Wide(Quad q) => Settle(f, fit, new[] { q }, default)?.Wide ?? 0;
            bool lies = Wide(side.At) > Wide(up.At);
            spot.Turn = (patch, lies);
            return lies;
        }

        // 백은 무늬가 없어서 어느 쪽으로도 백으로 읽힘 -> 누웠다면 차지할 오른쪽 끝이 패 색인지 (누운 패의 오른쪽 = 패의 아래쪽)
        bool WhiteLies(Quad side)
        {
            var c = new float[3 * 10 * 3];
            f.Cut(new(side.At(0.25, 0), side.At(0.75, 0), side.At(0.75, 1), side.At(0.25, 1)), fit, 3, 10, c);
            double[] Color(int from, int to) => Enumerable.Range(0, 3).Select(k => Enumerable.Range(from * 3, (to - from) * 3).Average(i => (double)c[i * 3 + k])).ToArray();
            var (middle, edge) = (Color(3, 6), Color(8, 9));
            return Enumerable.Range(0, 3).All(k => Math.Abs(middle[k] - edge[k]) < 8 + middle[k] * 0.12);
        }
    }

    // 백으로 보이는 칸이 옆에 놓인 패들의 하얀 면만큼 밝은지 (v3.13). tiles = 가까운 것부터, 없으면 그렇다고 봄
    //  작혼 화면 35장에서 잼: 바로 옆 패에 견줘 진짜 백은 0.94~1.12 배, 빈 책상보는 아무리 환해도 0.75 배
    //  무늬가 빽빽한 패는 하얀 면이 조금 어둡게 재져서 셋 중 제일 밝은 것과도 견줌. 번쩍이는 효과가 몇 장만 덮으면 진짜 백도 0.74 배까지 내려가니 그쪽은 느슨하게
    private static bool Bright(Frame f, Fit fit, Quad at, IEnumerable<Quad> tiles)
    {
        var faces = tiles.Take(3).Select(t => Light(f, fit, t.Grow(-0.1), 0.7, 0.95)).ToArray();
        double light = Light(f, fit, at.Grow(-0.2), 0.3, 0.8);
        return faces.Length == 0 || light > faces[0] * 0.84 && light > faces.Max() * 0.7;
    }

    // 칸 안의 점들을 어두운 것부터 줄 세워서, from 에서 to 까지의 평균 밝기
    private static double Light(Frame f, Fit fit, Quad q, double from, double to)
    {
        const int w = 18, h = 24;
        var c = new float[w * h * 3];
        f.Cut(q, fit, w, h, c);
        var all = Enumerable.Range(0, w * h).Select(i => c[i * 3] + c[i * 3 + 1] + c[i * 3 + 2]).Order().ToArray();
        return all[(int)(all.Length * from)..(int)(all.Length * to)].Average();
    }

    // 패가 있다고 치면 어느 패인지
    private static Look Best(float[] odds)
    {
        int top = 0;
        for (int i = 1; i < Eyes.None; i++) if (odds[i] > odds[top]) top = i;
        return new(top, odds[top]);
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
        var spot = _meld[seat] ??= new();
        Probe(f, fit, spot, On(fit, v => v.Meld(seat, 0, false)), On(fit, v => v.Meld(seat, 0, true)), 3);      // 판 구석이라 더 많이 어긋남
        if (_hunt[seat])
        {
            _hunt[seat] = false;
            Hunt(f, fit, seat, spot);
        }
        var (melds, clear, score) = Groups(f, fit, seat, spot.Shift, spot.Lean);
        if (melds.Count > 0 && spot.Used > 0) spot.Used = 3;         // 몸통으로 딱 나눠졌으면 맞게 맞춘 것
        // 둘째, 셋째 몸통은 멀리 있어서 카메라가 조금만 달라도 칸이 어긋남 -> 아는 몸통의 제일 먼 패로 얼마나 기울었는지 재서 다시 봄 (v3.10)
        // 원래(v3.9.2): 첫 칸에서 맞춘 만큼만 똑같이 옮김
        if (melds.Count > spot.Leaned)
        {
            spot.Leaned = melds.Count;
            double wide = melds.SelectMany(m => m.Tiles).Sum(t => Camera.MeldStep(t.Side)) - melds.Count(m => m.Meld.Type == MeldKind.AddedKan) * Camera.MeldStep(true)
                + melds.Count(m => m.Meld.Type == MeldKind.ClosedKan) * 2 * Camera.MeldStep(false);
            if (melds[^1].Meld.Type != MeldKind.ClosedKan && melds[^1].Tiles[0] is var far && far.Tile != Tiles.White && Settle(f, fit, new[] { far.At }, default)?.At is { } off)
            {
                double x = wide - Camera.MeldStep(far.Side);
                var lean = new Pt(spot.Lean.X + off.X / x, spot.Lean.Y + off.Y / x);
                var again = Groups(f, fit, seat, spot.Shift, lean);
                if (again.Melds.Count > melds.Count || again.Melds.Count == melds.Count && again.Score > score - 0.05) (melds, clear, spot.Lean) = (again.Melds, again.Clear, lean);
            }
        }
        shot.Melds[seat].AddRange(melds);
        shot.Blurred[seat] = !clear;
    }

    // 다음 장면에서 이 사람의 운 패를 넓게 찾아봄 (운 게 분명한데 제자리에 안 보일 때. v3.10)
    public void Seek(int seat) => _hunt[seat] = true;
    private readonly bool[] _hunt = new bool[4];

    private void Hunt(Frame f, Fit fit, int seat, Aim spot)
    {
        const double step = 0.007;
        var spots = (from i in Enumerable.Range(-9, 19) from j in Enumerable.Range(-8, 17) from side in new[] { false, true } select (At: new Pt(i * step, j * step), Side: side)).ToArray();
        var looks = new Look[spots.Length];
        Parallel.For(0, spots.Length, i => looks[i] = _eyes.Glance(f, fit, On(fit, v => v.Meld(seat, 0, spots[i].Side)).Move(spots[i].At.X, spots[i].At.Y)));
        // 또렷하게 보인 곳마다 자리를 맞추고 몸통으로 나눠 봄. 몸통은 석 장이 딱 맞아야 해서 우연히는 거의 안 됨
        var found = Enumerable.Range(0, spots.Length).Where(i => looks[i].Face && looks[i].Sure > 0.85 && looks[i].Tile != Tiles.White).OrderByDescending(i => looks[i].Sure).ToList();
        (Pt Shift, int Melds, double Score) best = (spot.Shift, Groups(f, fit, seat, spot.Shift, spot.Lean).Melds.Count, 0);
        for (int tries = 0; found.Count > 0 && tries < 10; tries++)
        {
            var (at, side) = spots[found[0]];
            found.RemoveAll(i => spots[i].Side == side && Math.Abs(spots[i].At.X - at.X) < step * 1.5 && Math.Abs(spots[i].At.Y - at.Y) < step * 1.5);
            if (Settle(f, fit, new[] { On(fit, v => v.Meld(seat, 0, side)) }, at)?.At is not { } shift) continue;
            var (melds, _, score) = Groups(f, fit, seat, shift, default);
            if (melds.Count > best.Melds || melds.Count == best.Melds && melds.Count > 0 && score > best.Score) best = (shift, melds.Count, score);
        }
        if (best.Melds > 0 && best.Shift != spot.Shift) (spot.Shift, spot.Lean, spot.Leaned, spot.Used, spot.Empty) = (best.Shift, default, 0, 3, null);
    }

    private readonly record struct Part(double Score, double Wide, SeenMeld Meld);

    // 몸통마다 놓이는 꼴이 정해져 있음 (누운 패는 꼭 하나, 치는 누운 패가 왼쪽 끝) -> 꼴을 다 대보고 확률이 전체로 제일 높은 것 (v3.10)
    //  한 칸이 흐릿해도 나머지 두 장으로 무슨 몸통인지 앎. 끝까지 모르겠으면 거기까지만 돌려줌 (Clear = false)
    //  원래(v3.9.2): 칸마다 패를 먼저 정한 다음 나눠 봤고, 한 칸이라도 틀리면 "운 패를 읽는 중" 으로 판을 통째로 버렸음
    private (List<SeenMeld> Melds, bool Clear, double Score) Groups(Frame f, Fit fit, int seat, Pt shift, Pt lean)
    {
        double one = Camera.MeldStep(false), lie = Camera.MeldStep(true);
        var seen = new Dictionary<(int, bool, bool), (Quad At, float[] Odds)>();
        (Quad At, float[] Odds) Cell(double x, bool side, bool up = false)
        {
            var key = ((int)Math.Round(x * 1000), side, up);
            if (seen.TryGetValue(key, out var c)) return c;
            var q = On(fit, v => v.Meld(seat, x, side, up)).Move(shift.X + lean.X * x, shift.Y + lean.Y * x);
            return seen[key] = (q, _eyes.Odds(f, fit, q));
        }
        return From(0, 0);

        (List<SeenMeld> Melds, bool Clear, double Score) From(double x, int made)
        {
            if (made == 4) return (new(), true, 0);
            double up = Cell(x, false).Odds[Eyes.None], side = Cell(x, true).Odds[Eyes.None];
            // 여기서 끝이려면 그 옆 두 칸도 비어 있어야 함 (안깡 끝의 뒷면은 빈 칸처럼 보임)
            double beyond = Log(Cell(x + one, false).Odds[Eyes.None], 0.001) + Log(Cell(x + 2 * one, false).Odds[Eyes.None], 0.001);
            (List<SeenMeld> Melds, bool Clear, double Score) best = (new(), up > 0.5 && side > 0.5 && beyond > -3, Log(up, 0.001) + Log(side, 0.001) + beyond);
            foreach (var part in Parts(x, up > 0.9 && side > 0.9).Where(p => p.Score > -6).OrderByDescending(p => p.Score).Take(3))
            {
                var rest = From(x + part.Wide, made + 1);
                if (part.Score + rest.Score > best.Score) best = (rest.Melds.Prepend(part.Meld).ToList(), rest.Clear, part.Score + rest.Score);
            }
            return best;
        }

        IEnumerable<Part> Parts(double x, bool nothing)
        {
            // 안깡: 뒷면, 앞면 둘, 뒷면
            var (a, b) = (Cell(x + one, false), Cell(x + 2 * one, false));
            if (a.Odds[Eyes.None] < 0.5 && b.Odds[Eyes.None] < 0.5)
            {
                int k = Enumerable.Range(0, 34).MaxBy(k => Of(a.Odds, k) * Of(b.Odds, k)), red = Tiles.RedOf(k);
                var four = new[] { k, k, k, red >= 0 ? red : k };
                yield return new(Log(Of(a.Odds, k)) + Log(Of(b.Odds, k)) + Log(Cell(x, false).Odds[Eyes.None], 0.1) + Log(Cell(x + 3 * one, false).Odds[Eyes.None], 0.1), 4 * one,
                    new SeenMeld(new Meld(MeldKind.ClosedKan, four, -1, 0), new Seen[] { new(k, Of(b.Odds, k), b.At), new(k, Of(a.Odds, k), a.At) }));
            }
            if (nothing) yield break;
            foreach (int size in new[] { 3, 4 })
                for (int turned = 0; turned < size; turned++)                 // 누운 패가 오른쪽에서 몇 번째인지
                {
                    var cells = new (Quad At, float[] Odds)[size];
                    double at = x, sideAt = 0;
                    for (int i = 0; i < size; i++)
                    {
                        if (i == turned) sideAt = at;
                        cells[i] = Cell(at, i == turned);
                        at += i == turned ? lie : one;
                    }
                    // 같은 패 석 장(넉 장), 아니면 이어진 석 장 (누운 패가 왼쪽 끝, 나머지는 작은 것부터)
                    var ways = Enumerable.Range(0, 34).Select(k => Enumerable.Repeat(k, size).ToArray()).ToList();
                    if (size == 3 && turned == 2)
                        for (int k = 0; k < 27; k++)
                            if (k % 9 < 7) ways.AddRange(new[] { new[] { k + 2, k + 1, k }, new[] { k + 2, k, k + 1 }, new[] { k + 1, k, k + 2 } });
                    var tried = ways.Select(w => (Kinds: w, Score: w.Select((k, i) => Log(Of(cells[i].Odds, k))).Sum())).OrderByDescending(w => w.Score).Take(2).ToArray();
                    if (tried[0].Score < -6 || tried[0].Score - tried[1].Score < 1) continue;       // 못 읽거나 둘 중 어느 것인지 모름
                    var kinds = tried[0].Kinds;
                    bool same = kinds[0] == kinds[1];
                    var part = Enumerable.Range(0, size).Select(i => new Seen(Id(cells[i].Odds, kinds[i]), Of(cells[i].Odds, kinds[i]), cells[i].At, i == turned)).Reverse().ToList();     // 왼쪽부터
                    var called = part[size - 1 - turned];
                    int from = turned == size - 1 ? 3 : turned == 0 ? 1 : 2;             // 왼쪽 = 상가, 오른쪽 끝 = 하가
                    var meld = new Meld(!same ? MeldKind.Chi : size == 4 ? MeldKind.OpenKan : MeldKind.Pon, part.Where(t => t != called).Append(called).Select(t => t.Tile).ToList(), called.Tile, from);
                    // 가깡: 누운 패 위에 한 장 더
                    if (size == 3 && same && Cell(sideAt, true, true) is var extra && Of(extra.Odds, kinds[0]) > 0.5)
                    {
                        var added = new Seen(Id(extra.Odds, kinds[0]), Of(extra.Odds, kinds[0]), extra.At, true);
                        meld = meld.Add(added.Tile);
                        part.Add(added);
                    }
                    yield return new(tried[0].Score, at - x, new SeenMeld(meld, part));
                }
        }

        static double Log(double p, double least = 0.02) => Math.Log(Math.Max(p, least));
        static double Of(float[] odds, int kind) => odds[kind] + (Tiles.RedOf(kind) is >= 0 and var red ? odds[red] : 0);
        static int Id(float[] odds, int kind) => Tiles.RedOf(kind) is >= 0 and var red && odds[red] > odds[kind] ? red : kind;
    }

    // ================= 손패 =================
    // 몇 장인지도 손패만 보고 앎 (v3.10): 운 몸통마다 석 장씩 줄어서 13 · 10 · 7 · 4 · 1 장이고, 뽑은 패가 하나 더 있을 수 있음
    //  원래(v3.9.2): 13 에서 내가 운 몸통 수만큼 뺐음. 운 패를 못 읽으면 그 국이 끝날 때까지 "손패를 못 읽음" 이었음
    private void Hand(Frame f, Fit fit, Shot shot)
    {
        (Quad At, Look Look, double None) Cell(Quad q)
        {
            var odds = _eyes.Odds(f, fit, q);
            var best = (At: q, Look: Eyes.Top(odds), None: (double)odds[Eyes.None]);
            if (best.Look is { Face: true, Sure: >= 0.8 }) return best;
            // 손가락으로 누른 패는 위로 떠 있음. 원래(v3.9.2): 0.03 한 군데만
            foreach (double up in new[] { 0.03, 0.055 })
            {
                var lifted = _eyes.Odds(f, fit, q.Move(0, -up));
                var t = Eyes.Top(lifted);
                if (t.Face && t.Sure > Math.Max(0.6, best.Look.Face ? best.Look.Sure : 0)) best = (q.Move(0, -up), t, lifted[Eyes.None]);
            }
            return best;
        }
        var row = new List<(Quad At, Look Look, double None)>();
        for (int i = 0, empty = 0; i < 14 && empty < 3; i++)
        {
            row.Add(Cell(fit.View.Hand(i, false)));
            empty = row[^1].None > 0.9 ? empty + 1 : 0;
        }
        shot.HandSeen = row.Count(c => c.Look is { Face: true, Sure: > 0.8 });
        if (shot.HandSeen == 0)
        {
            shot.Problem = "손패가 안 보임";
            return;
        }

        static double Log(double p) => Math.Log(Math.Max(0.02, p));
        double None(int i) => i < row.Count ? row[i].None : 1;
        (double Score, int Size, int Drawn, (Quad At, Look Look, double None) Apart) pick = (double.MinValue, 0, 0, default);
        for (int size = 13; size > 0; size -= 3)
        {
            double tiles = Enumerable.Range(0, size).Sum(i => Log(1 - None(i))) + (shot.Melds[0].Count == (13 - size) / 3 ? 1 : 0);
            if (tiles < pick.Score - 1) continue;
            // 뽑은 패는 조금 떨어져 있음. 울고 나서 버릴 차례면 붙어 있을 수도 있음
            var apart = Cell(fit.View.Hand(size, true));
            var close = size < row.Count ? row[size] : (At: default, Look: new Look(-1, 1), None: 1);
            double rest = Log(None(size + 1)) + Log(None(size + 2));
            bool far = apart.Look.Face && (!close.Look.Face || apart.Look.Sure >= close.Look.Sure);
            double none = tiles + rest + Log(apart.None) + Log(close.None), drawn = tiles + rest + Log(1 - (far ? apart : close).None);
            if (Math.Max(none, drawn) > pick.Score) pick = (Math.Max(none, drawn), size, none >= drawn ? 0 : far ? 1 : 2, apart);
        }

        for (int i = 0; i < pick.Size; i++)
        {
            var c = i < row.Count ? row[i] : (At: fit.View.Hand(i, false), Look: new Look(-1, 1), None: 1);
            if (c.Look.Face && c.Look.Sure >= 0.25) shot.Hand.Add(new(c.Look.Tile, c.Look.Sure, c.At));
            else
            {
                shot.Hand.Add(new(-1, 0, c.At));
                shot.Problem ??= "손패를 못 읽음";
                shot.Blank ??= c.At;
            }
        }
        if (pick.Drawn == 1) shot.Drawn = new(pick.Apart.Look.Tile, pick.Apart.Look.Sure, pick.Apart.At);
        else if (pick.Drawn == 2) shot.Drawn = new(row[pick.Size].Look.Tile, row[pick.Size].Look.Sure, row[pick.Size].At);
        // 손패로 보아 운 몸통 수와 안 맞으면 (가려졌거나 운 패를 못 읽음) 앞 장면의 기억으로 맞춰 봐야 함
        if (shot.Melds[0].Count != (13 - pick.Size) / 3) shot.Problem ??= "내가 운 패를 못 읽음";
    }

    // ================= 도라 =================
    private void Dora(Frame f, Fit fit, Pt at, Shot shot)
    {
        for (int i = 0; i < 5; i++)
        {
            var q = Camera.Dora(at, i);
            var odds = _eyes.Odds(f, fit, q);
            var t = Eyes.Top(odds);
            // 메뉴나 결과 화면 뒤에서 어두워지면 뒤집어 놓은 패가 어렴풋이 백으로 보임 (v3.13. 원래: 백도 그대로 믿어서 도라가 백 넉 장으로 늘었음)
            if (!t.Face || t.Tile == Tiles.White && (t.Sure < 0.85 && odds[Eyes.None] > t.Sure * 0.1 || !Bright(f, fit, q, shot.Dora.Select(d => d.At)))) break;
            shot.Dora.Add(new(t.Tile, t.Sure, q));
        }
    }

    // 도라 판은 화면 왼쪽 끝에 붙어 있음 (폰의 카메라 구멍만큼 안으로 들어옴) -> 가로로 훑어서 찾음
    private Pt? FindDora(Frame f, Fit fit)
    {
        double left = Math.Max(-1.22, -fit.X / fit.Scale);
        var (from, to) = fit.View.DoraRows;
        var spots = new List<Pt>();
        for (double x = -0.845; x >= left; x -= 0.0055)
            for (double y = from; y <= to; y += 0.0075) spots.Add(new(x, y));
        var found = new System.Collections.Concurrent.ConcurrentBag<(Pt At, int Tile, double Sure)>();
        Parallel.ForEach(spots, p =>
        {
            var t = _eyes.Glance(f, fit, Camera.Dora(p, 0));
            if (t.Face && t.Sure > 0.6) found.Add((p, t.Tile, t.Sure));
        });
        // 같은 패로 읽힌 자리들의 가운데. 깡으로 둘째 칸도 열려 있을 수 있으니 뚜렷한 것 중 제일 왼쪽이 첫 칸
        // 무늬 없는 데가 어렴풋이 백으로 보이는 것은 뺌 (v3.10. 원래: 넣어서, 도라판 왼쪽 가장자리를 첫 칸으로 잡을 수 있었음)
        var near = found.GroupBy(x => x.Tile).SelectMany(Clusters).Where(g => g[0].Tile != Tiles.White || g.Max(x => x.Sure) > 0.9)
            .Select(g => (Sum: g.Sum(x => x.Sure), g)).ToArray();
        if (near.Length == 0) return null;
        double most = near.Max(g => g.Sum);
        var first = near.Where(g => g.Sum > most * 0.35).MinBy(g => g.g.Average(x => x.At.X)).g;
        double sum = first.Sum(x => x.Sure);
        var at = new Pt(first.Sum(x => x.At.X * x.Sure) / sum, first.Sum(x => x.At.Y * x.Sure) / sum);
        // 성기게 훑은 것이라 더 촘촘히 맞춤 (v3.10. 백은 무늬가 없어서 그대로 둠)
        if (first[0].Tile != Tiles.White && Settle(f, fit, new[] { Camera.Dora(at, 0) }, default)?.At is { } shift) at = new(at.X + shift.X, at.Y + shift.Y);
        return at;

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
        // 점수 넷이 다 안 읽히면 점수판이 조금 어긋난 것일 수 있음 -> 제일 많이 읽히는 자리들의 한가운데로
        // 원래: 재 놓은 자리에서 한 번만 읽음
        int?[] Scores(Pt shift) => Enumerable.Range(0, 4).Select(s => Number(Eyes.Glyphs(f, fit, On(fit, v => v.Score(s)).Move(shift.X, shift.Y), 3.87, 0.45))).ToArray();
        var scores = Scores(_board.Shift);
        if (scores.All(v => v != null)) _board.Used = 1;
        else if (_board.Used == 0 && _board.Wait > 0) _board.Wait -= _step;
        else if (_board.Used == 0)
        {
            _board.Wait = 5;
            var spots = (from i in Enumerable.Range(-3, 7) from j in Enumerable.Range(-3, 7) select new Pt(i * 0.003, j * 0.003)).ToArray();
            var read = new int[spots.Length];
            Parallel.For(0, spots.Length, i => read[i] = Scores(spots[i]).Count(v => v != null));
            int most = read.Max();
            if (most > scores.Count(v => v != null))
            {
                var best = spots.Where((_, i) => read[i] == most).ToArray();
                _board.Shift = new(best.Average(p => p.X), best.Average(p => p.Y));
                scores = Scores(_board.Shift);
            }
        }
        scores.CopyTo(shot.Scores, 0);
        Quad At(Quad q) => q.Move(_board.Shift.X, _board.Shift.Y);

        // 오야(동) 칸은 빨간색. 안 뚜렷하면 네 칸 글자가 동남서북으로 도는 자리로 앎
        var reds = Enumerable.Range(0, 4).Select(s =>
        {
            var c = new float[6 * 6 * 3];
            f.Cut(At(On(fit, v => v.Wind(s))), fit, 6, 6, c);
            return Enumerable.Range(0, 36).Average(i => c[i * 3 + 2] - Math.Max(c[i * 3], c[i * 3 + 1]));
        }).ToArray();
        int red = Array.IndexOf(reds, reds.Max());
        if (reds[red] > 25 && reds.Where((_, s) => s != red).All(v => v < reds[red] * 0.4)) shot.Dealer = red;
        else
        {
            var winds = Enumerable.Range(0, 4).Select(s => Eyes.Glyphs(f, fit, At(On(fit, v => v.Wind(s))), 1).Where(g => g.Glyph is >= Eyes.East and < Eyes.Other).OrderByDescending(g => g.Sure).FirstOrDefault((-1, 0))).ToArray();
            var fits = Enumerable.Range(0, 4).Select(d => (Dealer: d, Count: Enumerable.Range(0, 4).Count(s => winds[s].Item1 == Eyes.East + (s - d + 4) % 4))).OrderByDescending(x => x.Count).ToArray();
            if (fits[0].Count >= 2 && fits[0].Count > fits[1].Count) shot.Dealer = fits[0].Dealer;
        }

        var name = Eyes.Glyphs(f, fit, At(On(fit, v => v.RoundName)), 2.19);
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
            f.Cut(At(On(fit, v => v.TurnLight(s))), fit, 8, 2, c);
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
    // 같은 패는 넉 장, 적5는 한 장뿐. 넘치면 버림패 가운데 제일 흐릿하게 읽은 것이 틀린 것이니 "모름" 으로 둠
    // 원래(Check, v3.9.2): 판을 통째로 버리고 다음 장면을 기다렸음 (그 칸이 계속 그렇게 읽히면 끝까지 막힘)
    internal static void Mend(Shot s)
    {
        for (int kind = 0; kind < 34; kind++)
        {
            int red = Tiles.RedOf(kind);
            int Count(Func<int, bool> of) => s.Hand.Count(t => of(t.Tile)) + (s.Drawn is { } d && of(d.Tile) ? 1 : 0) + s.Melds.SelectMany(m => m).Sum(m => m.Meld.Tiles.Count(of)) + s.Dora.Count(t => of(t.Tile))
                + s.Rivers.SelectMany(r => r).Count(t => of(t.Tile));
            bool Fix(Func<int, bool> of, int tile)
            {
                var at = s.Rivers.SelectMany((r, seat) => r.Select((t, i) => (Seat: seat, Index: i, t.Tile, t.Sure))).Where(t => of(t.Tile)).OrderBy(t => t.Sure).Take(1).ToArray();
                if (at.Length == 0) return false;
                s.Rivers[at[0].Seat][at[0].Index] = s.Rivers[at[0].Seat][at[0].Index] with { Tile = tile, Sure = 0.3 };
                return true;
            }
            bool Same(int id) => id >= 0 && Tiles.Kind(id) == kind;
            while (red >= 0 && Count(id => id == red) > 1) if (!Fix(id => id == red, kind)) { s.Problem ??= $"{Tiles.Name(red)}이 두 장으로 읽힘"; break; }
            while (Count(Same) > 4) if (!Fix(Same, -1)) { s.Problem ??= $"{Tiles.Name(kind)}이 다섯 장으로 읽힘"; break; }
        }
    }
}
