namespace KshMahjong.Core;

// 네 명이 두는 연습 판 (문제에 쓸 자연스러운 버림패를 얻으려고)
//  - 울지 않음(멘젠). 손을 제일 빨리 만드는 패를 버리고, 텐파이하면 리치
//  - 누가 리치하면: 텐파이면 밀고, 이샹텐은 반반, 그보다 멀면 제일 안전한 패로 내림
//  - 씨앗(seed)이 같으면 늘 같은 판
public sealed class SelfPlay
{
    public sealed record Outcome(int? Winner, int? Loser, int WinTile, WinResult? Result, int Turn, int[] FinalShanten);

    private readonly Random _rng;
    private readonly int[] _wall;
    private int _next;
    private readonly List<int>[] _hands = new List<int>[4];
    private readonly List<RiverTile>[] _rivers = new List<RiverTile>[4];
    private readonly bool[] _riichi = new bool[4];
    private readonly bool[] _folding = new bool[4];
    private readonly int _indicator, _ura;
    public int RoundWind { get; }
    public int Dealer { get; }

    // 버리기 직전마다 (자리, 그 자리에서 보이는 판). true 를 돌려주면 판을 여기서 끝냄
    public Func<int, HandView, bool>? OnTurn { get; set; }
    // 버린 직후 (자리, 패, 론 당한 자리 목록) - 통계용
    public Action<int, HandView, int, bool[]>? OnDiscard { get; set; }

    public SelfPlay(int seed)
    {
        _rng = new Random(seed);
        _wall = NewWall();
        _rng.Shuffle(_wall);
        RoundWind = _rng.Next(5) < 3 ? Tiles.East : Tiles.South;
        Dealer = _rng.Next(4);
        for (int p = 0; p < 4; p++)
        {
            _hands[p] = _wall.Skip(p * 13).Take(13).ToList();
            _rivers[p] = new List<RiverTile>();
        }
        _indicator = _wall[52];
        _ura = _wall[53];
        _next = 66;   // 왕패 14장
    }

    private static int[] NewWall()
    {
        var w = new List<int>(136);
        for (int k = 0; k < 34; k++)
            for (int i = 0; i < 4; i++) w.Add(i == 0 && Tiles.RedOf(k) is >= 0 and var red ? red : k);
        return w.ToArray();
    }

    private int WindOf(int p) => Tiles.East + (p - Dealer + 4) % 4;

    public HandView View(int p) => new()
    {
        Hand = _hands[p].ToArray(),
        Rivers = Enumerable.Range(0, 4).Select(i => (IReadOnlyList<RiverTile>)_rivers[(p + i) % 4].ToArray()).ToArray(),
        DoraIndicators = new[] { _indicator },
        RoundWind = RoundWind,
        SeatWind = WindOf(p),
        Turn = _rivers[p].Count + 1,
    };

    public Outcome Play()
    {
        for (int step = 0; step < 70; step++)
        {
            int p = (Dealer + step) % 4;
            int tile = _wall[_next++];
            _hands[p].Add(tile);
            if (Win(p, tile, true) is { } tsumo) return End(p, null, tile, tsumo);

            var view = View(p);
            if (OnTurn?.Invoke(p, view) == true) return End(null, null, -1, null);

            int discard = Choose(p, view, out bool riichi);
            _hands[p].Remove(discard);
            _rivers[p].Add(new RiverTile(discard, riichi, discard == tile));
            bool declared = riichi;

            var ron = new bool[4];
            for (int i = 1; i < 4; i++) ron[(p + i) % 4] = CanRon((p + i) % 4, discard);
            OnDiscard?.Invoke(p, view, discard, ron);
            for (int i = 1; i < 4; i++)
            {
                int q = (p + i) % 4;
                if (!ron[q]) continue;
                _hands[q].Add(discard);
                if (Win(q, discard, false) is { } r) return End(q, p, discard, r);
                _hands[q].Remove(discard);
            }
            if (declared) _riichi[p] = true;
        }
        return End(null, null, -1, null);
    }

    private Outcome End(int? winner, int? loser, int tile, WinResult? result)
        => new(winner, loser, tile, result, _rivers.Max(r => r.Count), _hands.Select(h => Shanten.Of(Tiles.Counts(h))).ToArray());

    public ulong WaitsOf(int p) => _hands[p].Count == 13 && Shanten.Accepts(Tiles.Counts(_hands[p]), out int s) is var acc && s == 0 ? acc : 0;
    public bool InRiichi(int p) => _riichi[p];

    private bool CanRon(int q, int discard)
    {
        ulong waits = WaitsOf(q);
        if ((waits >> Tiles.Kind(discard) & 1) == 0) return false;
        foreach (var t in _rivers[q]) if ((waits >> Tiles.Kind(t.Tile) & 1) != 0) return false;   // 후리텐
        return _riichi[q];   // 다마는 안 하는 판이라 리치한 사람만
    }

    private WinResult? Win(int p, int tile, bool tsumo)
    {
        var c = Tiles.Counts(_hands[p]);
        if (Shanten.Of(c) != -1) return null;
        int dora = _hands[p].Count(Tiles.IsRed) + c[Tiles.DoraFrom(Tiles.Kind(_indicator))];
        if (_riichi[p]) dora += c[Tiles.DoraFrom(Tiles.Kind(_ura))];
        return Score.Evaluate(c, Tiles.Kind(tile), new Score.Context(p == Dealer, RoundWind, WindOf(p), _riichi[p], tsumo), dora);
    }

    private int Choose(int p, HandView view, out bool riichi)
    {
        riichi = false;
        var hand = _hands[p];
        if (_riichi[p]) return hand[^1];

        var c = Tiles.Counts(hand);
        int shanten = Shanten.Of(c);
        var threats = Enumerable.Range(1, 3).Where(i => view.RiichiIndex(i) >= 0).ToArray();
        if (threats.Length > 0 && shanten >= 1)
        {
            if (!_folding[p] && (shanten >= 2 || _rng.Next(2) == 0)) _folding[p] = true;
            if (_folding[p]) return Safest(view, threats);
        }

        int best = -1;
        double bestValue = double.MinValue;
        var unseen = view.UnseenKinds();
        foreach (int id in hand.Distinct())
        {
            int k = Tiles.Kind(id);
            c[k]--;
            ulong acc = Shanten.Accepts(c, out int sh);
            c[k]++;
            int tiles = 0;
            foreach (int a in Shanten.Each(acc)) tiles += unseen[a];
            double value = -100 * sh + tiles - 4 * view.DoraCount(id) - Keep(k, view, unseen) + _rng.NextDouble();
            if (value > bestValue) { bestValue = value; best = id; }
        }
        c[Tiles.Kind(best)]--;
        ulong waits = Shanten.Accepts(c, out int after);
        bool live = Shanten.Each(waits).Sum(k => unseen[k]) > 0;
        // 자기가 버린 패로 나는 대기면 리치 안 함 (후리텐 리치는 실전에서도 드묾)
        bool furiten = _rivers[p].Any(t => (waits >> Tiles.Kind(t.Tile) & 1) != 0) || (waits >> Tiles.Kind(best) & 1) != 0;
        riichi = after == 0 && live && !furiten && view.Turn <= 16;
        return best;
    }

    // 받는 장수가 같을 때 남길 만한 정도 (가운데 패, 역패 > 끝패 > 객풍)
    private double Keep(int k, HandView v, int[] unseen)
    {
        if (Tiles.IsHonor(k))
        {
            bool value = Tiles.IsDragon(k) || k == v.RoundWind || k == v.SeatWind;
            return (value ? 1.5 : 0) + unseen[k] * 0.2;
        }
        int n = k % 9;
        return n is 0 or 8 ? 1.0 : n is 1 or 7 ? 2.0 : 3.0;
    }

    private static int Safest(HandView view, int[] threats)
    {
        var maps = threats.Select(t => new DangerMap(view, t)).ToArray();
        return view.Hand.Distinct().OrderBy(id => maps.Sum(m => m.Rate(Tiles.Kind(id)))).ThenBy(id => view.DoraCount(id)).First();
    }
}
