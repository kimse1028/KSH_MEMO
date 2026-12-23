using System.Numerics;

namespace KshMahjong.Core;

// 버리는 패마다 "앞으로 어떻게 될까" (정답 고르는 기준)
//  혼자 뽑는다고 보고, 남은 순 안에 텐파이할 확률·화료 확률·평균 점수를 끝까지 계산함 ("1인 마작" 계산).
//  상대가 먼저 나는 것(깎임)과 론으로 나는 것(늘어남)은 뺐음. 둘이 거의 상쇄돼서 양면 리치 화료율이 실제 대국 통계(50%대)와 비슷하게 나옴
//   - 뽑을 때마다: 샹텐이 줄어드는 패면 손에 넣고 제일 기대 점수가 큰 패를 버림, 아니면 그대로 버림
//   - 이샹텐이면 샹텐은 그대로지만 모양이 좋아지는 교체(예: 간짱 -> 양면)도 한 번까지 셈
//   - 텐파이하면 리치. 점수 = 론 60% + 쯔모 40%, 뒷도라 확률까지
public sealed class HandSolver
{
    // 13장 손패 하나의 앞날. [k] = k 번 더 뽑을 수 있을 때
    private sealed class Node
    {
        public double[] Ready = null!, Win = null!, Points = null!;
    }

    public sealed record Choice(
        int Tile,                // 버리는 패 (id)
        int Shanten,             // 버린 뒤 샹텐
        ulong Accepts,           // 받는 패 종류
        int AcceptTiles,         // 받는 패 장수 (안 보이는 것만)
        double ReadyRate, double WinRate,
        double ExpectedPoints)   // 화료 확률 x 점수
    {
        // 났을 때 평균 점수
        public double AverageWin => WinRate > 1e-9 ? ExpectedPoints / WinRate : 0;
        public int AcceptKinds => BitOperations.PopCount(Accepts);
    }

    private readonly int[] _unseen;       // 종류마다 안 보이는 장수 (내 손·버림패·도라 표시패 뺀 것)
    private readonly bool[] _redUnseen = new bool[3];
    private readonly int _unseenTotal;
    private readonly int _draws;
    private readonly bool _dealer;
    private readonly int _roundWind, _seatWind;
    private readonly int[] _doraOf = new int[34];   // 이 종류 한 장이 도라 몇 개인지
    private readonly double[] _uraChance = new double[34];   // 이 종류가 뒷도라일 확률
    private readonly int[] _root;
    private readonly int _rootReds;

    private readonly Dictionary<UInt128, Node> _nodes = new();
    private readonly Dictionary<UInt128, double> _scores = new();
    public int NodeCount => _nodes.Count;

    // draws: 앞으로 뽑을 수 있는 횟수
    public HandSolver(HandView hand, int draws)
    {
        _draws = Math.Max(1, draws);
        _dealer = hand.SeatWind == Tiles.East;
        _roundWind = hand.RoundWind;
        _seatWind = hand.SeatWind;
        _unseen = hand.UnseenKinds();
        _unseenTotal = _unseen.Sum();
        for (int s = 0; s < 3; s++) _redUnseen[s] = !hand.Hand.Contains(34 + s) && !hand.Visible.Contains(34 + s);
        foreach (int ind in hand.DoraIndicators) _doraOf[Tiles.DoraFrom(ind)]++;
        for (int k = 0; k < 34; k++) _uraChance[Tiles.DoraFrom(k)] = (double)_unseen[k] / Math.Max(1, _unseenTotal);
        _root = Tiles.Counts(hand.Hand);
        _rootReds = Reds(hand.Hand);
    }

    public static int Reds(IEnumerable<int> ids)
    {
        int r = 0;
        foreach (int id in ids) if (Tiles.IsRed(id)) r |= 1 << (id - 34);
        return r;
    }

    // 14장에서 버릴 수 있는 패마다 계산. 샹텐이 뒤로 가는 패는 받는 패만 (기대값은 maxStepBack 안에서만)
    public List<Choice> Solve(bool includeStepBack = true)
    {
        var c = (int[])_root.Clone();
        int shantenNow = Shanten.Of(c);
        // 이샹텐 이하에서만 모양 바꾸기까지 (량샹텐부터는 경우가 너무 많고 차이도 작음)
        int changes = shantenNow <= 1 ? 1 : 0;
        var result = new List<Choice>();
        for (int k = 0; k < 34; k++)
        {
            if (c[k] == 0) continue;
            foreach (var (id, reds) in Discards(c, _rootReds, k))
            {
                c[k]--;
                ulong acc = Shanten.Accepts(c, out int sh);
                int tiles = Count(acc, c);
                double ready = 0, win = 0, points = 0;
                if (sh == shantenNow || includeStepBack && sh == shantenNow + 1 && shantenNow <= 1)
                {
                    var node = Get(c, reds, sh, sh == shantenNow ? changes : 0);
                    ready = node.Ready[_draws];
                    win = node.Win[_draws];
                    points = node.Points[_draws];
                }
                result.Add(new Choice(id, sh, acc, tiles, ready, win, points));
                c[k]++;
            }
        }
        result.Sort((a, b) =>
        {
            int x = b.ExpectedPoints.CompareTo(a.ExpectedPoints);
            if (x != 0) return x;
            x = a.Shanten.CompareTo(b.Shanten);
            return x != 0 ? x : b.AcceptTiles.CompareTo(a.AcceptTiles);
        });
        return result;
    }

    // k 를 버리는 방법: 적5 와 그냥 5 가 같이 있으면 둘 다 (문제에서 고를 수 있으니)
    private static IEnumerable<(int Id, int Reds)> Discards(int[] c, int reds, int k)
    {
        int red = Tiles.RedOf(k);
        bool hasRed = red >= 0 && (reds & 1 << (red - 34)) != 0;
        if (!hasRed) { yield return (k, reds); yield break; }
        if (c[k] > 1) yield return (k, reds);
        yield return (red, reds & ~(1 << (red - 34)));
    }

    // 계산 안에서 버릴 땐 그냥 5 부터
    private static int RedsAfter(int[] c, int reds, int k)
    {
        int red = Tiles.RedOf(k);
        return red >= 0 && c[k] == 1 ? reds & ~(1 << (red - 34)) : reds;
    }

    private int Left(int k, int[] c) => Math.Max(0, _unseen[k] - Math.Max(0, c[k] - _root[k]));

    private int Count(ulong kinds, int[] c)
    {
        int n = 0;
        foreach (int k in Shanten.Each(kinds)) n += Left(k, c);
        return n;
    }

    internal static UInt128 Key(int[] c, int reds, int extra)
    {
        ulong lo = 0, hi = 0;
        for (int i = 0; i < 20; i++) lo = lo << 3 | (uint)c[i];
        for (int i = 20; i < 34; i++) hi = hi << 3 | (uint)c[i];
        return new UInt128(hi << 12 | (uint)(reds << 6) | (uint)extra, lo);
    }

    private Node Get(int[] c, int reds, int shanten, int changes)
    {
        var key = Key(c, reds, changes);
        if (_nodes.TryGetValue(key, out var node)) return node;
        node = shanten == 0 ? Tenpai(c, reds) : Build(c, reds, shanten, changes);
        _nodes[key] = node;
        return node;
    }

    private readonly record struct Branch(double Weight, Node[] Next);

    private Node Build(int[] c, int reds, int shanten, int changes)
    {
        var node = New();
        var branches = new List<Branch>();
        ulong accepts = Shanten.Accepts(c);
        var next = new List<Node>();
        for (int k = 0; k < 34; k++)
        {
            int left = Left(k, c);
            if (left == 0 || c[k] >= 4) continue;
            bool forward = (accepts >> k & 1) != 0;
            if (!forward && changes == 0) continue;

            // 적5 를 뽑는 경우를 따로
            int redId = Tiles.RedOf(k);
            bool redLeft = redId >= 0 && _redUnseen[redId - 34] && (reds & 1 << (redId - 34)) == 0;
            for (int asRed = 0; asRed <= (redLeft ? 1 : 0); asRed++)
            {
                double w = asRed == 1 ? 1 : left - (redLeft ? 1 : 0);
                if (w <= 0) continue;
                int r = asRed == 1 ? reds | 1 << (redId - 34) : reds;
                c[k]++;
                next.Clear();
                int want = forward ? shanten - 1 : shanten;
                ulong tried = 0;
                for (int d = 0; d < 34; d++)
                {
                    if (c[d] == 0 || d == k || (tried >> d & 1) != 0) continue;
                    c[d]--;
                    if (Quick(c) == want)
                    {
                        c[d]++;
                        int rr = RedsAfter(c, r, d);
                        c[d]--;
                        next.Add(Get(c, rr, want, forward ? changes : 0));
                    }
                    c[d]++;
                }
                c[k]--;
                if (next.Count == 0) continue;
                branches.Add(new Branch(w, (forward ? next : next.Append(node)).ToArray()));
            }
        }

        double weights = 0;
        foreach (var b in branches) weights += b.Weight;
        for (int left = 1; left <= _draws; left++)
        {
            // 뽑아서 버린 패만큼 산이 줄어듦. 거의 모든 패가 쓸모 있을 때(모양 바꾸기) 확률 합이 1을 안 넘게
            double total = Math.Max(Math.Max(1, weights), _unseenTotal - (_draws - left));
            double stay = 1, ready = 0, win = 0, points = 0;
            foreach (var b in branches)
            {
                double p = Math.Min(1, b.Weight / total);
                Node pick = b.Next[0];
                for (int i = 1; i < b.Next.Length; i++)
                    if (Better(b.Next[i], pick, left - 1)) pick = b.Next[i];
                stay -= p;
                ready += p * pick.Ready[left - 1];
                win += p * pick.Win[left - 1];
                points += p * pick.Points[left - 1];
            }
            stay = Math.Max(0, stay);
            node.Ready[left] = ready + stay * node.Ready[left - 1];
            node.Win[left] = win + stay * node.Win[left - 1];
            node.Points[left] = points + stay * node.Points[left - 1];
        }
        return node;
    }

    private static bool Better(Node a, Node b, int k)
        => a.Points[k] != b.Points[k] ? a.Points[k] > b.Points[k] : a.Ready[k] > b.Ready[k];

    private static int Quick(int[] c) => Shanten.Of(c);

    private Node New() => new()
    {
        Ready = new double[_draws + 1], Win = new double[_draws + 1], Points = new double[_draws + 1],
    };

    private Node Tenpai(int[] c, int reds)
    {
        var node = New();
        Array.Fill(node.Ready, 1);
        double tiles = 0, sum = 0;
        foreach (int k in Shanten.Each(Shanten.Accepts(c)))
        {
            int left = Left(k, c);
            if (left == 0) continue;
            int redId = Tiles.RedOf(k);
            bool redLeft = redId >= 0 && _redUnseen[redId - 34] && (reds & 1 << (redId - 34)) == 0;
            c[k]++;
            tiles += left;
            if (redLeft)
            {
                sum += WinPoints(c, reds | 1 << (redId - 34), k);
                left--;
            }
            if (left > 0) sum += left * WinPoints(c, reds, k);
            c[k]--;
        }
        if (tiles == 0) return node;
        double average = sum / tiles;
        for (int left = 1; left <= _draws; left++)
        {
            double p = Math.Min(1, tiles / Math.Max(1, _unseenTotal - (_draws - left)));
            node.Win[left] = p + (1 - p) * node.Win[left - 1];
            node.Points[left] = node.Win[left] * average;
        }
        return node;
    }

    // 리치하고 났을 때 평균 점수 (론 60%, 쯔모 40%, 뒷도라 확률 반영)
    private double WinPoints(int[] c, int reds, int win)
    {
        var key = Key(c, reds, win);
        if (_scores.TryGetValue(key, out double cached)) return cached;
        double value = AveragePoints(c, reds, win);
        _scores[key] = value;
        return value;
    }

    // 텐파이 모양 c(화료패까지 14장)로 났을 때 점수: 도라·적도라 + 뒷도라 확률까지 넣은 평균
    public double AveragePoints(int[] c, int reds, int win) => 0.6 * PointsIf(c, reds, win, false) + 0.4 * PointsIf(c, reds, win, true);

    public double PointsIf(int[] c, int reds, int win, bool tsumo)
    {
        int dora = BitOperations.PopCount((uint)reds);
        double uraNone = 1, uraMany = 0;
        for (int k = 0; k < 34; k++)
        {
            if (c[k] == 0) continue;
            dora += c[k] * _doraOf[k];
            uraNone -= _uraChance[k];
            if (c[k] >= 2) uraMany += _uraChance[k];
        }
        uraNone = Math.Max(0, uraNone);
        double uraOne = Math.Max(0, 1 - uraNone - uraMany);
        var r = Score.Evaluate(c, win, new Score.Context(_dealer, _roundWind, _seatWind, true, tsumo), dora);
        if (r == null) return 0;
        if (r.Yakuman) return r.Total;
        return uraNone * r.Total
               + uraOne * Score.Points(r.Han + 1, r.Fu, _dealer, tsumo)
               + uraMany * Score.Points(r.Han + 2, r.Fu, _dealer, tsumo);
    }

    // 텐파이 13장에서 났을 때 평균 점수 (이유 글용)
    public double AverageOfTenpai(int[] c, int reds)
    {
        double sum = 0;
        int tiles = 0;
        foreach (int k in Shanten.Each(Shanten.Accepts(c)))
        {
            int left = Left(k, c);
            if (left == 0) continue;
            c[k]++;
            sum += left * WinPoints(c, reds, k);
            c[k]--;
            tiles += left;
        }
        return tiles == 0 ? 0 : sum / tiles;
    }

    // ---------- 어떤 역으로 나는지 (이유 글용) ----------

    // 이 패를 버린 뒤 계산대로 끝까지 가 보기를 여러 번: 났을 때 역마다 붙은 비율. Solve 를 먼저 불러야 함
    public Dictionary<string, double> YakuRates(int discard, int runs = 500, int seed = 5)
    {
        var rng = new Random(seed);
        var pool = new List<int>();
        for (int k = 0; k < 34; k++)
            for (int i = 0; i < _unseen[k]; i++)
                pool.Add(i == 0 && Tiles.RedOf(k) is >= 0 and var red && _redUnseen[red - 34] ? red : k);
        var wall = pool.ToArray();
        var seen = new Dictionary<string, double>();
        int wins = 0;
        for (int run = 0; run < runs; run++)
        {
            rng.Shuffle(wall);
            var c = (int[])_root.Clone();
            int reds = _rootReds;
            c[Tiles.Kind(discard)]--;
            if (Tiles.IsRed(discard)) reds &= ~(1 << (discard - 34));
            int shanten = Shanten.Of(c), changes = shanten <= 1 ? 1 : 0;
            for (int n = 0, left = _draws; left > 0 && n < wall.Length; n++, left--)
            {
                int k = Tiles.Kind(wall[n]);
                if (c[k] >= 4) continue;
                bool forward = (Shanten.Accepts(c) >> k & 1) != 0;
                if (!forward && (changes == 0 || shanten == 0)) continue;
                int drawnReds = Tiles.IsRed(wall[n]) ? reds | 1 << (wall[n] - 34) : reds;
                c[k]++;
                if (shanten == 0)
                {
                    int dora = BitOperations.PopCount((uint)drawnReds);
                    for (int d = 0; d < 34; d++) dora += c[d] * _doraOf[d];
                    var r = Score.Evaluate(c, k, new Score.Context(_dealer, _roundWind, _seatWind, true, false), dora);
                    if (r != null)
                    {
                        wins++;
                        foreach (var y in r.Yaku.Select(y => (y.Name, Weight: y.Name == "도라" ? y.Han : 1)).DistinctBy(y => y.Name))
                            seen[y.Name] = seen.GetValueOrDefault(y.Name) + y.Weight;
                    }
                    break;
                }
                // 계산해 둔 것 중 제일 좋은 버림 (없으면 뽑은 패를 그대로 버림)
                int want = forward ? shanten - 1 : shanten, extra = forward ? changes : 0, pick = -1, pickReds = 0;
                double best = forward ? double.MinValue : Look(Take(c, k), reds, changes, left - 1);
                if (!forward) c[k]++;
                for (int d = 0; d < 34; d++)
                {
                    if (c[d] == 0 || d == k) continue;
                    int rr = RedsAfter(c, drawnReds, d);
                    c[d]--;
                    double v = Shanten.Of(c) == want ? Look(c, rr, extra, left - 1) : double.MinValue;
                    c[d]++;
                    if (v > best) { best = v; pick = d; pickReds = rr; }
                }
                if (pick < 0) { c[k]--; continue; }
                c[pick]--;
                reds = pickReds;
                if (forward) shanten--; else changes = 0;
            }
        }
        if (wins == 0) return seen;
        return seen.ToDictionary(x => x.Key, x => x.Value / wins);

        static int[] Take(int[] c, int k) { c[k]--; return c; }
    }

    private double Look(int[] c, int reds, int changes, int left)
        => _nodes.TryGetValue(Key(c, reds, changes), out var n) ? n.Points[left] : double.MinValue;
}
