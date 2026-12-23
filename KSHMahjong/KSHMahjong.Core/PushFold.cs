namespace KshMahjong.Core;

// 상대 리치에 밀까 접을까: 버릴 수 있는 패마다 판을 끝까지 수천 번 돌려 평균 점수를 냄 (몬테카를로)
//  한 번마다: 상대 대기를 DangerMap 무게대로 하나 뽑고, 안 보이는 패를 섞어 산으로 씀. 그 뒤로 두 가지 태도를 다 해 봄
//   - 밀기: 손을 제일 빨리 만드는 패를 버림. 텐파이하면 리치. 아직 텐파이가 아닌데 12% 넘게 위험한 패를 버려야 하면 그때 접음
//   - 접기: 매번 제일 안전한 패
//  나머지 두 사람은 접는다고 봄. 모든 선택이 같은 산·같은 상대 손으로 비교돼서(같은 난수) 적은 횟수로도 차이가 잘 보임
public sealed class PushFold
{
    public enum Attitude { Push, Fold }

    // 한 선택의 결과. Points = 이 판에서 평균 점수 이동
    public sealed record Line(int Tile, Attitude Attitude, double Points, double WinRate, double DealInRate, double FirstRisk, int ShantenAfter);

    public const int DefaultTrials = 2400;
    private const double GiveUpRisk = 0.12;

    // 상대 리치 손 점수 (론 기준, 네 명이 두는 연습 판 2만 판에서 난 점수 분포를 둥글린 것). 평균 약 5,800 / 오야 8,600
    private static readonly (int Points, double Share)[] ChildValues =
        { (1300, .06), (2000, .10), (2600, .13), (3900, .15), (5200, .20), (7700, .09), (8000, .17), (12000, .08), (16000, .02) };
    private static readonly (int Points, double Share)[] DealerValues =
        { (2000, .06), (2900, .10), (3900, .08), (5800, .20), (7700, .14), (11600, .11), (12000, .21), (18000, .09), (24000, .01) };

    private readonly HandView _view;
    private readonly HandSolver _values;
    private readonly DangerMap _map;
    private readonly double[] _rates = new double[34];
    private readonly int _threat;
    private readonly bool _threatDealer, _iAmDealer;
    private readonly int[] _unseen;
    private readonly List<int> _pool = new();
    private readonly int _wallLeft;
    private readonly ulong _myRiver;
    private readonly int[] _root;
    private readonly int _rootReds;

    public DangerMap Danger => _map;

    public PushFold(HandView view, int threatSeat)
    {
        _view = view;
        _threat = threatSeat;
        _values = new HandSolver(view, view.DrawsLeft);
        _map = new DangerMap(view, threatSeat);
        for (int k = 0; k < 34; k++) _rates[k] = _map.Rate(k);
        _threatDealer = view.WindOf(threatSeat) == Tiles.East;
        _iAmDealer = view.SeatWind == Tiles.East;
        _unseen = view.UnseenKinds();
        for (int k = 0; k < 34; k++)
            for (int i = 0; i < _unseen[k]; i++)
            {
                int red = Tiles.RedOf(k);
                bool redOut = red >= 0 && !view.Hand.Contains(red) && !view.Visible.Contains(red);
                _pool.Add(i == 0 && redOut ? red : k);
            }
        _wallLeft = Math.Max(0, 70 - view.Rivers.Sum(r => r.Count) - 1);
        foreach (var t in view.Rivers[0]) _myRiver |= 1UL << Tiles.Kind(t.Tile);
        _root = Tiles.Counts(view.Hand);
        _rootReds = HandSolver.Reds(view.Hand);
    }

    // 버릴 수 있는 패 x (밀기, 접기) 마다 평균. 점수 높은 순
    public List<Line> Solve(int trials = DefaultTrials, int seed = 1)
    {
        var tiles = _view.Hand.Distinct().ToArray();
        var after = new int[tiles.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            _root[Tiles.Kind(tiles[i])]--;
            after[i] = Shanten.Of(_root);
            _root[Tiles.Kind(tiles[i])]++;
        }
        int lines = tiles.Length * 2;
        var points = new double[lines];
        var wins = new int[lines];
        var deals = new int[lines];

        int chunks = Math.Max(1, Math.Min(Environment.ProcessorCount, 8));
        var gate = new object();
        Parallel.For(0, chunks, chunk =>
        {
            var worker = new Worker(this);
            var p = new double[lines];
            var w = new int[lines];
            var d = new int[lines];
            for (int t = chunk; t < trials; t += chunks)
            {
                worker.Shuffle(unchecked(seed * 1000003 + t));
                for (int i = 0; i < tiles.Length; i++)
                    for (int a = 0; a < 2; a++)
                    {
                        // 텐파이에서 멀어지는 패를 버리고 미는 건 볼 필요 없음 (접기와 같음)
                        var (score, win, deal) = worker.Run(tiles[i], a == 0);
                        p[i * 2 + a] += score;
                        if (win) w[i * 2 + a]++;
                        if (deal) d[i * 2 + a]++;
                    }
            }
            lock (gate)
                for (int i = 0; i < lines; i++) { points[i] += p[i]; wins[i] += w[i]; deals[i] += d[i]; }
        });

        var result = new List<Line>();
        for (int i = 0; i < lines; i++)
            result.Add(new Line(tiles[i / 2], i % 2 == 0 ? Attitude.Push : Attitude.Fold,
                points[i] / trials, (double)wins[i] / trials, (double)deals[i] / trials, _rates[Tiles.Kind(tiles[i / 2])], after[i / 2]));
        return result.OrderByDescending(l => l.Points).ToList();
    }

    private readonly record struct Plan(int Discard, int Shanten, ulong Waits);

    // 스레드마다 하나 (같은 손 모양의 답은 기억해 둠)
    private sealed class Worker(PushFold game)
    {
        private readonly Dictionary<UInt128, Plan> _plans = new();
        private readonly Dictionary<UInt128, double> _wins = new();
        private readonly int[] _wall = new int[game._pool.Count];
        private int _wallCount;
        private ulong _waits;
        private int _value;
        private double[] _luck = new double[80];
        private readonly int[] _c = new int[34];

        public void Shuffle(int seed)
        {
            var rng = new Random(seed);
            var all = game._map.All;
            double pick = rng.NextDouble() * game._map.Total;
            int i = 0;
            while (i < all.Count - 1 && (pick -= all[i].Threat.Weight) > 0) i++;
            var (threat, waits) = all[i];
            _waits = 0;
            foreach (int w in waits) _waits |= 1UL << w;

            game._pool.CopyTo(_wall);
            _wallCount = game._pool.Count;
            Take(threat.A);
            Take(threat.B);
            rng.Shuffle(_wall.AsSpan(0, _wallCount));
            for (int n = 0; n < _luck.Length; n++) _luck[n] = rng.NextDouble();

            double v = rng.NextDouble();
            var table = game._threatDealer ? DealerValues : ChildValues;
            _value = table[^1].Points;
            foreach (var (points, share) in table)
                if ((v -= share) <= 0) { _value = points; break; }
        }

        private void Take(int kind)
        {
            for (int i = 0; i < _wallCount; i++)
                if (Tiles.Kind(_wall[i]) == kind) { _wall[i] = _wall[--_wallCount]; return; }
        }

        public (double Points, bool Win, bool DealIn) Run(int first, bool push)
        {
            var c = _c;
            game._root.CopyTo(c, 0);
            int reds = game._rootReds;
            int wall = 0, left = Math.Min(game._wallLeft, _wallCount), step = 0;
            ulong safe = 0, river = game._myRiver, mine = 0;
            bool riichi = false;
            int discard = first;

            while (true)
            {
                // ----- 내가 버림 -----
                int kind = Tiles.Kind(discard);
                c[kind]--;
                if (Tiles.IsRed(discard)) reds &= ~(1 << (discard - 34));
                bool declare = false;
                if (push && !riichi)
                {
                    ulong accepts = Shanten.Accepts(c, out int sh);
                    if (sh == 0) { mine = accepts; declare = true; }
                }
                if ((_waits >> kind & 1) != 0) return (-_value, false, true);
                if (declare) riichi = true;
                double stick = riichi ? -1000 : 0;
                safe |= 1UL << kind;
                river |= 1UL << kind;
                bool furiten = (mine & river) != 0;

                // ----- 다른 세 명 -----
                for (int q = 1; q < 4; q++)
                {
                    if (wall >= left)
                        return (stick + (riichi ? 1500 : -1000), false, false);   // 유국: 나도 텐파이면 받고, 아니면 냄
                    int tile = Tiles.Kind(_wall[wall++]);
                    if (q == game._threat)
                    {
                        if ((_waits >> tile & 1) != 0)
                            return (stick - Score.TsumoShare(_value, game._threatDealer, game._iAmDealer), false, false);
                        if (riichi && !furiten && (mine >> tile & 1) != 0)
                            return (1000 + Win(c, reds, tile, false), true, false);
                        safe |= 1UL << tile;
                    }
                    else
                    {
                        double luck = _luck[step++ % _luck.Length];
                        if (luck < 0.012) return (stick, false, false);          // 다른 사람이 리치에 쏘임
                        // 접는 사람이 내 대기를 버릴 때 (안전패 위주라 뽑은 패를 그대로 버리는 것보다 드묾)
                        if (riichi && !furiten && (mine >> tile & 1) != 0 && luck < 0.45)
                            return (1000 + Win(c, reds, tile, false), true, false);
                    }
                }

                // ----- 내가 뽑음 -----
                if (wall >= left) return (stick + (riichi ? 1500 : -1000), false, false);
                int drawn = _wall[wall++];
                int dk = Tiles.Kind(drawn);
                if (riichi)
                {
                    if ((mine >> dk & 1) != 0) return (1000 + Win(c, reds, dk, true), true, false);
                    c[dk]++;
                    if (Tiles.IsRed(drawn)) reds |= 1 << (drawn - 34);
                    discard = drawn;
                    continue;
                }
                c[dk]++;
                if (Tiles.IsRed(drawn)) reds |= 1 << (drawn - 34);
                if (push)
                {
                    var plan = Best(c, reds);
                    discard = plan.Discard;
                    int pk = Tiles.Kind(discard);
                    if (plan.Shanten > 0 && (safe >> pk & 1) == 0 && game._rates[pk] > GiveUpRisk) push = false;
                }
                if (!push) discard = Safest(c, reds, safe);
            }
        }

        private double Win(int[] c, int reds, int tile, bool tsumo)
        {
            var key = HandSolver.Key(c, reds, tile * 2 % 64) ^ ((UInt128)(uint)(tile * 2 + (tsumo ? 1 : 0)) << 120);
            if (_wins.TryGetValue(key, out double v)) return v;
            c[tile]++;
            v = game._values.PointsIf(c, reds, tile, tsumo);
            c[tile]--;
            _wins[key] = v;
            return v;
        }

        private static int Id(int[] c, int reds, int kind)
        {
            int red = Tiles.RedOf(kind);
            return red >= 0 && c[kind] == 1 && (reds & 1 << (red - 34)) != 0 ? red : kind;
        }

        private int Safest(int[] c, int reds, ulong safe)
        {
            int best = -1;
            double rate = double.MaxValue;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] == 0) continue;
                double r = (safe >> k & 1) != 0 ? 0 : game._rates[k];
                if (r < rate) { rate = r; best = k; }
            }
            return Id(c, reds, best);
        }

        private Plan Best(int[] c, int reds)
        {
            var key = HandSolver.Key(c, reds, 0);
            if (_plans.TryGetValue(key, out var plan)) return plan;
            double bestValue = double.MinValue;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] == 0) continue;
                c[k]--;
                ulong acc = Shanten.Accepts(c, out int sh);
                c[k]++;
                int tiles = 0;
                foreach (int a in Shanten.Each(acc)) tiles += game._unseen[a];
                double value = -100 * sh + tiles - 30 * game._rates[k];
                if (value > bestValue) { bestValue = value; plan = new Plan(k, sh, acc); }
            }
            plan = plan with { Discard = Id(c, reds, plan.Discard) };
            _plans[key] = plan;
            return plan;
        }
    }
}
