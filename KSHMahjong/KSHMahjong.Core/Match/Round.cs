namespace KshMahjong.Core;

// 한 국: 패를 나눠 주고 누가 나거나 유국될 때까지 (작혼 4인전 규칙)
//  - Play() 를 한 걸음씩 돌리면 일어난 일(Step)이 나오고, 누가 골라야 하면 Ask 가 나옴. Answer 를 채우고 다음으로 넘어감
//    -> 화면(사람), 컴퓨터, 점검이 같은 규칙 코드를 씀. 씨앗과 답이 같으면 늘 같은 판 (이어서 두기 = 답을 다시 넣기)
//  - 규칙: 쿠이카에 금지, 더블론·트리플론 있음, 리치는 1000점·남은 패 4장부터, 안깡 도라는 바로 / 나머지 깡 도라는 버린 뒤,
//    구종구패·사풍연타·사가리치·사깡유국, 유국만관, 책임지불(대삼원·대사희)
public sealed class Round
{
    private sealed class Seat
    {
        public readonly List<int> Hand = new();
        public readonly List<RiverTile> River = new();
        public readonly List<Meld> Melds = new();
        public bool Riichi, DoubleRiichi, Ippatsu, PassedInRiichi, TurnFuriten;
        public ulong Passed;            // 마지막으로 버린 뒤 지나간 패
        public bool RiverCalled;        // 버린 패를 누가 울었음 (유국만관이 깨짐)
        public int PaoDragon = -1, PaoWind = -1;
        public bool Closed => Melds.All(m => !m.Open);
    }

    private readonly Seat[] _seats = { new(), new(), new(), new() };
    private readonly int[] _wall;
    private int _next, _rinshan, _kans, _doraShown = 1, _pendingDora, _order;
    private bool _anyCall;
    private readonly int[] _start;
    private RoundResult? _result;

    public int[] Scores { get; }
    public int Dealer { get; }
    public int RoundIndex { get; }
    public int LastRound { get; }
    public int Honba { get; }
    public int Sticks { get; private set; }
    public int RoundWind => Tiles.East + RoundIndex / 4;
    public int Turn { get; private set; }                      // 지금 차례인 자리
    public int WallLeft => 122 - _kans - _next;
    public RoundResult? Result => _result;

    // 자리 0 = 사람. dealer = 이번 국 오야 자리
    public Round(int seed, int[] scores, int roundIndex, int lastRound, int dealer, int honba = 0, int sticks = 0, int[]? wall = null)
    {
        Scores = (int[])scores.Clone();
        _start = (int[])scores.Clone();
        RoundIndex = roundIndex;
        LastRound = lastRound;
        Dealer = dealer;
        Honba = honba;
        Sticks = sticks;
        if (wall != null) _wall = wall;
        else
        {
            var all = new List<int>(136);
            for (int k = 0; k < 34; k++)
                for (int i = 0; i < 4; i++) all.Add(i == 0 && Tiles.RedOf(k) is >= 0 and var red ? red : k);
            _wall = all.ToArray();
            new Random(seed).Shuffle(_wall);
        }
    }

    // 왕패 = 산의 끝 14장: 영상패 4, 도라 표시패 5, 뒷도라 표시패 5
    private int Rinshan(int i) => _wall[122 + i];
    public IReadOnlyList<int> DoraIndicators => Enumerable.Range(0, _doraShown).Select(i => _wall[126 + i]).ToArray();
    private int[] UraIndicators => Enumerable.Range(0, _doraShown).Select(i => _wall[131 + i]).ToArray();

    public IReadOnlyList<int> HandOf(int seat) => _seats[seat].Hand;
    public IReadOnlyList<Meld> MeldsOf(int seat) => _seats[seat].Melds;
    public IReadOnlyList<RiverTile> RiverOf(int seat) => _seats[seat].River;
    public bool InRiichi(int seat) => _seats[seat].Riichi;
    public int WindOf(int seat) => Tiles.East + (seat - Dealer + 4) % 4;
    public ulong WaitsOf(int seat) => Waits(_seats[seat]);
    public int ShantenOf(int seat) => Shanten.Of(Tiles.Counts(_seats[seat].Hand));

    private bool _drawn;            // Turn 자리가 뽑은 상태인지

    public GameView View(int p)
    {
        int At(int i) => (p + i) % 4;
        var me = _seats[p];
        return new GameView
        {
            Hand = me.Hand.ToArray(),
            Rivers = Enumerable.Range(0, 4).Select(i => (IReadOnlyList<RiverTile>)_seats[At(i)].River.ToArray()).ToArray(),
            Melds = Enumerable.Range(0, 4).Select(i => (IReadOnlyList<Meld>)_seats[At(i)].Melds.ToArray()).ToArray(),
            DoraIndicators = DoraIndicators,
            RoundWind = RoundWind, SeatWind = WindOf(p),
            Turn = me.River.Count + 1,
            Scores = Enumerable.Range(0, 4).Select(i => Scores[At(i)]).ToArray(),
            RoundIndex = RoundIndex, LastRound = LastRound, Honba = Honba, Sticks = Sticks, WallLeft = WallLeft,
            Riichi = Enumerable.Range(0, 4).Select(i => _seats[At(i)].Riichi).ToArray(),
            Drawn = _drawn && Turn == p,
            Furiten = me.Hand.Count % 3 == 1 && Furiten(me),
            PassedSafe1 = _seats[At(1)].Passed, PassedSafe2 = _seats[At(2)].Passed, PassedSafe3 = _seats[At(3)].Passed,
        };
    }

    // ================= 진행 =================

    public IEnumerable<Step> Play()
    {
        for (int i = 0; i < 4; i++) _seats[(Dealer + i) % 4].Hand.AddRange(_wall.AsSpan(i * 13, 13).ToArray());
        _next = 52;
        Turn = Dealer;
        bool draw = true, rinshan = false;

        while (true)
        {
            int p = Turn;
            var me = _seats[p];
            int drawn = -1;
            ulong banned = 0;

            // ----- 뽑기 -----
            if (draw)
            {
                if (WallLeft <= 0 && !rinshan) { yield return End(Exhausted()); yield break; }
                drawn = rinshan ? Rinshan(_rinshan++) : _wall[_next++];
                me.Hand.Add(drawn);
                me.TurnFuriten = false;
                _drawn = true;
                yield return new Drew(p, drawn, rinshan);
            }
            else
            {
                _drawn = false;
                banned = Swap(me.Melds[^1]);
            }

            // ----- 고르기 -----
            var acts = TurnActs(p, drawn, banned, rinshan);
            Act act;
            if (acts.Count == 1) act = acts[0];             // 리치 중 쯔모기리처럼 고를 게 없으면 묻지 않음
            else
            {
                var ask = new Ask(p, acts, drawn, -1);
                yield return ask;
                act = Legal(ask);
            }

            if (act.Kind == ActKind.Tsumo)
            {
                yield return End(Win(new[] { p }, -1, drawn, rinshan, false));
                yield break;
            }
            if (act.Kind == ActKind.NineKinds) { yield return End(Abort("구종구패")); yield break; }

            if (act.IsKan)
            {
                bool closed = act.Kind == ActKind.ClosedKan;
                int kind = Tiles.Kind(act.Tile);
                Meld meld;
                if (closed)
                {
                    var tiles = me.Hand.Where(t => Tiles.Kind(t) == kind).ToArray();
                    foreach (int t in tiles) me.Hand.Remove(t);
                    me.Melds.Add(meld = new Meld(MeldKind.ClosedKan, tiles, -1, 0));
                }
                else
                {
                    int at = me.Melds.FindIndex(m => m.Type == MeldKind.Pon && m.Kind == kind);
                    me.Hand.Remove(act.Tile);
                    me.Melds[at] = meld = me.Melds[at].Add(act.Tile);
                }
                _drawn = false;
                yield return new CalledMeld(p, meld);

                // 창깡 (안깡은 국사무쌍만)
                var robbers = new List<int>();
                foreach (int q in Others(p))
                {
                    if (!CanRon(q, act.Tile, true) || closed && Shanten.ThirteenOrphans(Tiles.Counts(_seats[q].Hand)) != 0) continue;
                    var ask = new Ask(q, new[] { new Act(ActKind.Ron, act.Tile), new Act(ActKind.Pass) }, act.Tile, p);
                    yield return ask;
                    if (Legal(ask).Kind == ActKind.Ron) robbers.Add(q);
                    else Missed(_seats[q]);
                }
                if (robbers.Count > 0) { yield return End(Win(robbers, p, act.Tile, false, true)); yield break; }

                foreach (var s in _seats) s.Ippatsu = false;
                _anyCall = true;
                _kans++;
                while (_pendingDora > 0) { _pendingDora--; yield return ShowDora(); }
                if (closed) yield return ShowDora(); else _pendingDora++;
                draw = rinshan = true;
                continue;
            }

            // ----- 버리기 -----
            bool declare = act.Kind == ActKind.Riichi;
            int discard = act.Tile, dk = Tiles.Kind(discard);
            me.Hand.RemoveAt(discard == drawn ? me.Hand.Count - 1 : me.Hand.IndexOf(discard));
            me.Ippatsu = false;
            me.Passed = 0;
            me.TurnFuriten = false;
            bool first = me.River.Count == 0 && !_anyCall;
            me.River.Add(new RiverTile(discard, declare, discard == drawn, false, ++_order));
            _drawn = false;
            yield return new Discarded(p, discard, declare);
            while (_pendingDora > 0) { _pendingDora--; yield return ShowDora(); }

            // ----- 다른 사람: 론 > 퐁·깡 > 치 -----
            var answers = new List<(int Seat, Act Act)>();
            var canRon = new List<int>();
            foreach (int q in Others(p))
            {
                var options = Reactions(q, p, discard);
                bool waiting = (Waits(_seats[q]) >> dk & 1) != 0;
                if (options.Any(a => a.Kind == ActKind.Ron)) canRon.Add(q);
                if (options.Count > 0)
                {
                    // 앞사람이 더 센 걸 골랐으면 물어볼 것 없음 (치만 되는데 이미 퐁·론이 나온 경우)
                    int top = answers.Count == 0 ? 0 : answers.Max(a => Strength(a.Act.Kind));
                    var left = options.Where(a => Strength(a.Kind) >= top).ToList();
                    if (left.Count > 0)
                    {
                        left.Add(new Act(ActKind.Pass));
                        var ask = new Ask(q, left, discard, p);
                        yield return ask;
                        var answer = Legal(ask);
                        if (answer.Kind != ActKind.Pass) answers.Add((q, answer));
                    }
                }
                if (waiting && !answers.Any(a => a.Seat == q && a.Act.Kind == ActKind.Ron)) Missed(_seats[q]);
                _seats[q].Passed |= 1UL << dk;
            }
            var rons = answers.Where(a => a.Act.Kind == ActKind.Ron).Select(a => a.Seat).ToList();
            if (rons.Count > 0)
            {
                yield return End(Win(rons.OrderBy(q => (q - p + 4) % 4).ToArray(), p, discard, false, false));
                yield break;
            }

            // 리치는 버린 패가 통과돼야 성립
            if (declare)
            {
                me.Riichi = me.Ippatsu = true;
                me.DoubleRiichi = first;
                Scores[p] -= 1000;
                Sticks++;
                if (_seats.All(s => s.Riichi)) { yield return End(Abort("사가리치")); yield break; }
            }
            if (_kans == 4 && !_seats.Any(s => s.Melds.Count(m => m.Kan) == 4)) { yield return End(Abort("사깡유국")); yield break; }
            if (!_anyCall && _order == 4 && Tiles.IsWind(dk) && _seats.All(s => s.River.Count == 1 && Tiles.Kind(s.River[0].Tile) == dk))
            {
                yield return End(Abort("사풍연타"));
                yield break;
            }

            var call = answers.OrderByDescending(a => Strength(a.Act.Kind)).FirstOrDefault();
            if (answers.Count > 0)
            {
                int q = call.Seat, from = (p - q + 4) % 4;
                var you = _seats[q];
                var c = call.Act;
                int[] mine = c.Kind == ActKind.OpenKan ? you.Hand.Where(t => Tiles.Kind(t) == dk).ToArray() : new[] { c.A, c.B };
                foreach (int t in mine) you.Hand.Remove(t);
                var type = c.Kind switch { ActKind.Chi => MeldKind.Chi, ActKind.Pon => MeldKind.Pon, _ => MeldKind.OpenKan };
                var meld = new Meld(type, mine.Append(discard).ToArray(), discard, from);
                you.Melds.Add(meld);
                me.River[^1] = me.River[^1] with { Called = true };
                me.RiverCalled = true;
                Blame(you, p, dk);
                foreach (var s in _seats) s.Ippatsu = false;
                _anyCall = true;
                Turn = q;
                if (type == MeldKind.OpenKan) { _kans++; _pendingDora++; }
                draw = rinshan = type == MeldKind.OpenKan;
                yield return new CalledMeld(q, meld);
                continue;
            }
            Turn = (p + 1) % 4;
            draw = true;
            rinshan = false;
        }
    }

    private static int Strength(ActKind k) => k switch { ActKind.Ron => 3, ActKind.Pon or ActKind.OpenKan => 2, ActKind.Chi => 1, _ => 0 };

    private static Act Legal(Ask ask)
        => ask.Answer is { } a && ask.Acts.Contains(a) ? a : throw new InvalidOperationException($"고를 수 없는 답: {ask.Answer} (자리 {ask.Seat})");

    // 물어보는 차례: 컴퓨터(1~3) 먼저, 사람(0)은 마지막 (컴퓨터가 론했으면 사람에게 치를 물을 일이 없음)
    private static IEnumerable<int> Others(int p) => new[] { 1, 2, 3, 0 }.Where(q => q != p);

    private NewDora ShowDora()
    {
        _doraShown = Math.Min(5, _doraShown + 1);
        return new NewDora(_wall[126 + _doraShown - 1]);
    }

    private Ended End(RoundResult r)
    {
        _result = r;
        return new Ended(r);
    }

    // ================= 밖에서 읽은 판 =================

    // 이 규칙으로 두지 않은 판(화면에서 읽은 작혼 판)에서 지금 내가 고를 수 있는 것. 고를 게 없으면 null
    //  - from < 0: 내 차례 (v.Hand 의 마지막이 뽑은 패. v.Drawn 이 false 면 방금 울었음), 아니면 from 자리가 tile 을 버림
    //  - passed: 내가 마지막으로 버린 뒤 (리치했으면 리치한 뒤) 지나간 패. 내 대기가 들어 있으면 론을 못 함
    public static Ask? AskFor(GameView v, int tile, int from, ulong passed = 0, bool rinshan = false)
    {
        var wall = new int[136];
        for (int i = 0; i < v.DoraIndicators.Count && i < 5; i++) wall[126 + i] = v.DoraIndicators[i];
        int kans = v.Melds.Sum(m => m.Count(x => x.Kan));
        var r = new Round(0, v.Scores.ToArray(), v.RoundIndex, v.LastRound, v.DealerSeat, v.Honba, v.Sticks, wall)
        {
            _kans = kans, _next = 122 - kans - v.WallLeft, _doraShown = Math.Max(1, v.DoraIndicators.Count),
            _anyCall = v.Melds.Any(m => m.Count > 0), Turn = from < 0 ? 0 : from,
        };
        for (int i = 0; i < 4; i++)
        {
            r._seats[i].River.AddRange(v.Rivers[i]);
            r._seats[i].Melds.AddRange(v.Melds[i]);
            r._seats[i].Riichi = v.Riichi[i];
        }
        var me = r._seats[0];
        me.Hand.AddRange(v.Hand);
        if (from < 0)
        {
            int drawn = v.Drawn ? v.Hand[^1] : -1;
            var acts = r.TurnActs(0, drawn, drawn < 0 && me.Melds.Count > 0 && me.Melds[^1].Called >= 0 ? Swap(me.Melds[^1]) : 0, rinshan);
            return acts.Count > 1 ? new Ask(0, acts, drawn, -1) : null;
        }
        if ((Waits(me) & passed) != 0) me.TurnFuriten = true;
        var calls = r.Reactions(0, from, tile);
        if (calls.Count == 0) return null;
        calls.Add(new Act(ActKind.Pass));
        return new Ask(0, calls, tile, from);
    }

    // ================= 할 수 있는 것 =================

    private List<Act> TurnActs(int p, int drawn, ulong banned, bool rinshan)
    {
        var me = _seats[p];
        var acts = new List<Act>();
        var c = Tiles.Counts(me.Hand);
        int need = 4 - me.Melds.Count;
        if (drawn >= 0)
        {
            if (Shanten.Of(c) == -1 && Evaluate(p, c, drawn, true, rinshan, false) != null) acts.Add(new(ActKind.Tsumo, drawn));
            if (me.River.Count == 0 && !_anyCall && Enumerable.Range(0, 34).Count(k => Tiles.IsYaochu(k) && c[k] > 0) >= 9) acts.Add(new(ActKind.NineKinds));
            if (WallLeft > 0 && _kans < 4)
            {
                for (int k = 0; k < 34; k++)
                    if (c[k] == 4 && (!me.Riichi || SameWaits(me, c, k, drawn))) acts.Add(new(ActKind.ClosedKan, me.Hand.First(t => Tiles.Kind(t) == k)));
                if (!me.Riichi)
                    foreach (var m in me.Melds)
                        if (m.Type == MeldKind.Pon && c[m.Kind] > 0) acts.Add(new(ActKind.AddedKan, me.Hand.First(t => Tiles.Kind(t) == m.Kind)));
            }
        }
        if (me.Riichi)
        {
            acts.Add(new(ActKind.Discard, drawn));
            return acts;
        }
        if (drawn >= 0 && me.Closed && Scores[p] >= 1000 && WallLeft >= 4)
        {
            Span<int> after = stackalloc int[34];
            Shanten.AfterDiscard(c, need, after);
            foreach (int t in me.Hand.Distinct())
                if (after[Tiles.Kind(t)] == 0 && HasWait(c, Tiles.Kind(t), need)) acts.Add(new(ActKind.Riichi, t));
        }
        foreach (int t in me.Hand.Distinct())
            if ((banned >> Tiles.Kind(t) & 1) == 0) acts.Add(new(ActKind.Discard, t));
        return acts;
    }

    private static bool HasWait(int[] c, int discard, int need)
    {
        c[discard]--;
        ulong w = Shanten.Accepts(c, out int s, need);
        c[discard]++;
        return s == 0 && w != 0;
    }

    // 리치한 뒤 안깡: 방금 뽑은 패로, 대기가 그대로일 때만
    private static bool SameWaits(Seat me, int[] c, int k, int drawn)
    {
        if (Tiles.Kind(drawn) != k) return false;
        int need = 4 - me.Melds.Count;
        c[k]--;
        ulong before = Shanten.Accepts(c, out _, need);
        c[k] = 0;
        ulong after = Shanten.Accepts(c, out int s, need - 1);
        c[k] = 4;
        return s == 0 && before == after;
    }

    // 쿠이카에: 방금 운 패와 같은 패, 치면 반대쪽 끝도 못 버림
    private static ulong Swap(Meld m)
    {
        int k = Tiles.Kind(m.Called);
        ulong banned = 1UL << k;
        if (!m.Run) return banned;
        if (k == m.Kind && k % 9 <= 5) banned |= 1UL << (k + 3);
        if (k == m.Kind + 2 && k % 9 >= 3) banned |= 1UL << (k - 3);
        return banned;
    }

    private List<Act> Reactions(int q, int p, int tile)
    {
        var acts = new List<Act>();
        var you = _seats[q];
        if (CanRon(q, tile, false)) acts.Add(new(ActKind.Ron, tile));
        if (you.Riichi || WallLeft <= 0) return acts;
        int k = Tiles.Kind(tile);
        var same = you.Hand.Where(t => Tiles.Kind(t) == k).ToArray();
        if (same.Length == 3 && _kans < 4) acts.Add(new(ActKind.OpenKan, tile));
        if (same.Length >= 2 && LeavesDiscard(you, k, k, 1UL << k))
        {
            // 적5 를 내놓을지 남길지도 고를 수 있음
            var plain = same.Where(t => !Tiles.IsRed(t)).ToArray();
            int red = same.FirstOrDefault(Tiles.IsRed, -1);
            if (plain.Length >= 2) acts.Add(new(ActKind.Pon, tile, plain[0], plain[1]));
            if (red >= 0) acts.Add(new(ActKind.Pon, tile, red, plain[0]));
        }
        if ((p + 1) % 4 == q && k < 27)
        {
            int n = k % 9;
            foreach (var (a, b) in new[] { (-2, -1), (-1, 1), (1, 2) })
            {
                if (n + a < 0 || n + b > 8) continue;
                ulong banned = 1UL << k;
                if (a == 1 && n <= 5) banned |= 1UL << (k + 3);
                if (b == -1 && n >= 3) banned |= 1UL << (k - 3);
                var first = you.Hand.Where(t => Tiles.Kind(t) == k + a).Distinct().ToArray();
                var second = you.Hand.Where(t => Tiles.Kind(t) == k + b).Distinct().ToArray();
                if (first.Length == 0 || second.Length == 0 || !LeavesDiscard(you, k + a, k + b, banned)) continue;
                foreach (int x in first) foreach (int y in second) acts.Add(new(ActKind.Chi, tile, x, y));
            }
        }
        return acts;
    }

    // 울고 나서 버릴 수 있는 패가 남는지 (쿠이카에)
    private static bool LeavesDiscard(Seat you, int a, int b, ulong banned)
    {
        var c = Tiles.Counts(you.Hand);
        c[a]--;
        c[b]--;
        for (int k = 0; k < 34; k++) if (c[k] > 0 && (banned >> k & 1) == 0) return true;
        return false;
    }

    private static ulong Waits(Seat s)
        => s.Hand.Count % 3 == 1 && Shanten.Accepts(Tiles.Counts(s.Hand), out int sh, 4 - s.Melds.Count) is var acc && sh == 0 ? acc : 0;

    private static bool Furiten(Seat s)
    {
        ulong waits = Waits(s);
        if (waits == 0) return false;
        if (s.PassedInRiichi || s.TurnFuriten) return true;
        foreach (var t in s.River) if ((waits >> Tiles.Kind(t.Tile) & 1) != 0) return true;
        return false;
    }

    private static void Missed(Seat s)
    {
        s.TurnFuriten = true;
        if (s.Riichi) s.PassedInRiichi = true;
    }

    private bool CanRon(int q, int tile, bool chankan)
    {
        var s = _seats[q];
        if ((Waits(s) >> Tiles.Kind(tile) & 1) == 0 || Furiten(s)) return false;
        var c = Tiles.Counts(s.Hand);
        c[Tiles.Kind(tile)]++;
        return Evaluate(q, c, tile, false, false, chankan) != null;
    }

    // ================= 점수 =================

    // c: 화료패까지 넣은 손 (내놓은 몸통 빼고)
    private WinResult? Evaluate(int p, int[] c, int tile, bool tsumo, bool rinshan, bool chankan)
    {
        var s = _seats[p];
        int dora = 0;
        var ids = s.Hand.Concat(s.Melds.SelectMany(m => m.Tiles)).Concat(tsumo ? Array.Empty<int>() : new[] { tile }).ToArray();
        dora += ids.Count(Tiles.IsRed);
        IEnumerable<int> indicators = s.Riichi ? DoraIndicators.Concat(UraIndicators) : DoraIndicators;
        foreach (int ind in indicators) { int d = Tiles.DoraFrom(ind); dora += ids.Count(t => Tiles.Kind(t) == d); }
        var ctx = new Score.Context(p == Dealer, RoundWind, WindOf(p), s.Riichi, tsumo, s.Ippatsu, s.DoubleRiichi,
            WallLeft == 0 && !rinshan && !chankan, rinshan && tsumo, chankan, tsumo && s.River.Count == 0 && !_anyCall);
        return Score.Evaluate(c, Tiles.Kind(tile), ctx, dora, s.Melds.Select(m => m.Shape).ToArray());
    }

    private RoundResult Win(IReadOnlyList<int> winners, int loser, int tile, bool rinshan, bool chankan)
    {
        var wins = new List<WinInfo>();
        bool first = true;
        foreach (int w in winners)
        {
            var s = _seats[w];
            var c = Tiles.Counts(s.Hand);
            if (loser >= 0) c[Tiles.Kind(tile)]++;
            var r = Evaluate(w, c, tile, loser < 0, rinshan, chankan)!;
            var hand = loser >= 0 ? s.Hand.Append(tile).ToArray() : s.Hand.ToArray();
            wins.Add(new WinInfo(w, loser, tile, r, hand, s.Melds.ToArray(), s.Riichi));

            int honba = first ? Honba : 0;
            // 책임지불: 대삼원·대사희를 완성시킨 패를 준 사람
            int pao = r.Yaku.Any(y => y.Name == "대삼원") ? s.PaoDragon : r.Yaku.Any(y => y.Name == "대사희") ? s.PaoWind : -1;
            if (loser >= 0)
            {
                int payer = loser;
                if (pao >= 0 && pao != loser)
                {
                    Scores[pao] -= r.Total / 2;
                    Scores[loser] -= r.Total / 2 + honba * 300;
                }
                else Scores[payer] -= r.Total + honba * 300;
            }
            else if (pao >= 0) Scores[pao] -= r.Total + honba * 300;
            else
                for (int i = 1; i < 4; i++)
                {
                    int q = (w + i) % 4;
                    Scores[q] -= Score.TsumoShare(r.Total, w == Dealer, q == Dealer) + honba * 100;
                }
            Scores[w] += r.Total + honba * 300 + (first ? Sticks * 1000 : 0);
            if (first) Sticks = 0;
            first = false;
        }
        bool stays = winners.Contains(Dealer);
        return new RoundResult(loser < 0 ? EndKind.Tsumo : EndKind.Ron, wins, loser, loser < 0 ? "쯔모" : "론", Delta(),
            Enumerable.Range(0, 4).Select(winners.Contains).ToArray(), stays, DoraIndicators, wins.Any(w => w.Riichi) ? UraIndicators : Array.Empty<int>(), Sticks);
    }

    private int[] Delta() => Scores.Select((s, i) => s - _start[i]).ToArray();

    // 큰 역만을 먹여 준 사람 기억
    private void Blame(Seat you, int from, int kind)
    {
        if (Tiles.IsDragon(kind) && you.Melds.Count(m => Tiles.IsDragon(m.Kind)) == 3) you.PaoDragon = from;
        if (Tiles.IsWind(kind) && you.Melds.Count(m => Tiles.IsWind(m.Kind)) == 4) you.PaoWind = from;
    }

    private RoundResult Abort(string reason) => new(EndKind.Abort, Array.Empty<WinInfo>(), -1, reason, Delta(), new bool[4], true, DoraIndicators, Array.Empty<int>(), Sticks);

    private RoundResult Exhausted()
    {
        var tenpai = _seats.Select(s => Waits(s) != 0).ToArray();
        string reason = "유국";
        var mangan = Enumerable.Range(0, 4).Where(p => !_seats[p].RiverCalled && _seats[p].River.Count > 0 && _seats[p].River.All(t => Tiles.IsYaochu(Tiles.Kind(t.Tile)))).ToArray();
        if (mangan.Length > 0)
        {
            reason = "유국만관";
            foreach (int w in mangan)
                for (int i = 1; i < 4; i++)
                {
                    int q = (w + i) % 4, pay = w == Dealer || q == Dealer ? 4000 : 2000;
                    Scores[q] -= pay;
                    Scores[w] += pay;
                }
        }
        else
        {
            int n = tenpai.Count(t => t);
            if (n is > 0 and < 4)
                for (int p = 0; p < 4; p++) Scores[p] += tenpai[p] ? 3000 / n : -3000 / (4 - n);
        }
        return new RoundResult(EndKind.Draw, Array.Empty<WinInfo>(), -1, reason, Delta(), tenpai, tenpai[Dealer], DoraIndicators, Array.Empty<int>(), Sticks);
    }
}
