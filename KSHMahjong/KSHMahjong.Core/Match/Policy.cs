namespace KshMahjong.Core;

// 컴퓨터가 두는 법 (한 번 판단에 수 마이크로초). 훈수의 시뮬레이션에서 네 명 모두 이걸로 둠
//  - 버리는 패마다: 화료 확률(샹텐·받는 패 장수) x 어림 점수 - 쏘일 확률 x 잃을 점수. 제일 큰 것
//    밀어서 얻을 게 없으면(0 보다 작으면) 접기 = 그냥 제일 안전한 패
//  - 울기: 울었을 때 값이 안 울었을 때보다 뚜렷하게 크면. 역이 남는 길(역패·탕야오·혼일색·또이또이)로만 샹텐을 셈
//  스레드마다 하나씩 만들어 씀 (버퍼를 재사용)
internal sealed class Policy
{
    // 사람 대국 통계(화료·방총·리치·울기 비율)와 비슷하게 맞춘 값. 여기를 바꾸면 PolicyTests 의 비율도 볼 것
    //  CallRatio: 운 뒤의 값이 안 울 때의 이만큼만 돼도 욺. PushOne·PushFar: 누가 리치했을 때 이샹텐·그 밖에서 계속 미는 값
    //  Slower: 다른 길이 샹텐 하나 느릴 때 빼는 값. FlushFrom: 한 색 + 자패가 이만큼 모이면 혼일색 길도 봄. PairsFrom: 두 장짜리가 이만큼이면 또이또이 길도 봄
    //  원래(v3.9.2): PushOne 250, PushFar 600, 멘젠에서는 혼일색·또이또이 길을 안 봄
    internal static double CallRatio = 0.85, PushOne = 100, PushFar = 300, Slower = 40, FlushFrom = 8, PairsFrom = 4;

    [Flags]
    private enum Route { None = 0, Closed = 1, Free = 2, Value = 4, Simple = 8, Flush = 16, Triplets = 32 }

    private readonly record struct Way(Route Kind, int Tile, double Han);     // Tile: 역패 종류 / 혼일색 색

    private readonly int[] _after = new int[34];
    private readonly Shanten.Fan[] _fans = new Shanten.Fan[12];     // 길마다: 14장에서 이걸 버리면
    private readonly int[] _best = new int[34];             // 버린 뒤 샹텐 (제일 좋은 길)
    private readonly int[] _wayOf = new int[34];
    private readonly int[] _after2 = new int[12 * 34];      // [길 x 34 + 종류] 그 길에서 버린 뒤 샹텐
    private readonly int[] _unseen = new int[34];
    private readonly double[] _rates = new double[34];
    private readonly double[] _risk = new double[34];       // 종류마다 쏘일 확률 x 잃을 점수
    private readonly Way[] _ways = new Way[12];
    private int _wayCount;

    public readonly record struct Pick(int Kind, bool Riichi, double Value, int Shanten, ulong Accepts, bool Fold);

    public double[] Each { get; } = new double[34];         // 마지막 Discard 에서 종류마다 매긴 값 (안 따진 패는 접을 때의 값). 신경망에 넣어 줌

    // 종류마다 쏘일 확률 x 잃을 점수
    public void Threat(Player[] seats, int p, Board board, int draws, double[] risk)
    {
        Unseen(seats[p], board, out _);
        Risks(seats, p, board, draws);
        _risk.CopyTo(risk, 0);
    }

    // ================= 버리기 =================
    // seats: 나 기준 0~3. me.C 는 14장. banned: 쿠이카에로 못 버리는 패
    public Pick Discard(Player[] seats, int p, Board board, int draws, ulong banned = 0)
    {
        var me = seats[p];
        Unseen(me, board, out int unseenTotal);
        bool threat = Risks(seats, p, board, draws);
        FindWays(me, board, me.C, me.Need, me.Closed);

        Compare(me);
        var whole = Traits.Of(me.C, board);
        double bestValue = double.MinValue;
        var pick = new Pick(-1, false, 0, 9, 0, false);
        double foldBest = double.MaxValue;
        int foldKind = -1, low = 9;
        for (int k = 0; k < 34; k++) if (me.C[k] > 0 && (banned >> k & 1) == 0 && _best[k] < low) low = _best[k];
        for (int k = 0; k < 34; k++)
        {
            if (me.C[k] == 0 || (banned >> k & 1) != 0) continue;
            // 접을 때: 위험이 제일 낮은 패 (같으면 여러 장 있는 것, 그다음 쓸모없는 것)
            Each[k] = -_risk[k] - 200;
            double fold = _risk[k] - (me.C[k] >= 2 ? 6 : 0) + (low == _best[k] ? 0 : 3) + board.Dora[k] * 4;
            if (fold < foldBest) { foldBest = fold; foldKind = k; }
        }
        // 길마다: 그 길의 샹텐이 제일 낮아지는 패들 가운데 값이 제일 큰 것
        for (int w = 0; w < _wayCount; w++)
        {
            int min = 9;            // 버릴 수 있는 패만 (쿠이카에로 막힌 패가 제일 좋을 수도 있음)
            for (int k = 0; k < 34; k++) if (me.C[k] > 0 && (banned >> k & 1) == 0 && _after2[w * 34 + k] < min) min = _after2[w * 34 + k];
            if (min >= 9) continue;
            for (int k = 0; k < 34; k++)
            {
                if (me.C[k] == 0 || (banned >> k & 1) != 0) continue;
                int sh = _after2[w * 34 + k];
                if (sh > min + (threat ? 1 : 0)) continue;
                ulong accepts = AcceptsAfter(me, w, k);
                me.C[k]--;
                double value = Worth(me, board, w, k, sh, accepts, whole.Without(k, me.C), draws, unseenTotal, threat, out bool riichi);
                me.C[k]++;
                value -= _risk[k] + (w > 0 && _wayCount > 1 ? Slower * (_best[k] - low) : 0);
                if (value > Each[k]) Each[k] = value;
                if (value > bestValue) { bestValue = value; pick = new Pick(k, riichi, value, sh, accepts, false); }
            }
        }
        if (threat && foldKind >= 0 && bestValue < -_risk[foldKind])
        {
            return new Pick(foldKind, false, -_risk[foldKind], _best[foldKind], AcceptsAfter(me, _wayOf[foldKind], foldKind), true);
        }
        // 남은 패가 전부 막혔으면(33 에 45 로 3 을 치) 규칙으론 못 우는 자리. 끝까지 두기에서만 나오니 아무거나 버림
        if (pick.Kind < 0) return pick with { Kind = foldKind >= 0 ? foldKind : Array.FindIndex(me.C, n => n > 0) };
        return pick;
    }

    // 지금 손(13장)의 값: 울지 말지 비교할 때
    public double Standing(Player[] seats, int p, Board board, int draws)
    {
        var me = seats[p];
        Unseen(me, board, out int total);
        bool threat = Risks(seats, p, board, draws);
        FindWays(me, board, me.C, me.Need, me.Closed);
        double best = 0;
        var hand = Shanten.Hand.Of(me.C);
        var traits = Traits.Of(me.C, board);
        for (int w = 0; w < _wayCount; w++)
        {
            ulong accepts = Along(me, hand, _ways[w], out int sh);
            double v = ValueOf(me, board, _ways[w], sh, accepts, traits, draws, total, threat, out _);
            if (v > best) best = v;
        }
        return best;
    }

    // 버리고 난 13장의 샹텐·받는 패·대기를 적어 둠
    public void Settle(Player me, Board board)
    {
        ulong shape = Shanten.Accepts(me.C, out int sh, me.Need);
        me.Waits = sh == 0 ? shape : 0;
        if (me.Riichi)
        {
            // 원래(v3.9.2): 아무것도 안 하고 돌아가서 대기가 비어 있었음 -> 리치한 손은 끝까지 둬도 한 번도 안 나는 것으로 셌음
            (me.Shanten, me.Accepts) = (sh, me.Waits);
            return;
        }
        FindWays(me, board, me.C, me.Need, me.Closed);
        var hand = Shanten.Hand.Of(me.C);
        if (me.Closed)
        {
            me.Shanten = sh;
            me.Accepts = shape;
            for (int w = 1; w < _wayCount; w++)
            {
                ulong more = Along(me, hand, _ways[w], out int s);
                if (s > sh + 1) continue;
                me.Shanten = Math.Max(me.Shanten, s);
                me.Accepts |= more;
            }
            if (sh == 0) me.Shanten = 0;
            return;
        }
        int best = 9;
        ulong accepts = 0;
        for (int w = 0; w < _wayCount; w++)
        {
            ulong more = Along(me, hand, _ways[w], out int s);
            if (s > best) continue;
            if (s < best) accepts = 0;
            best = s;
            accepts |= more;
        }
        me.Shanten = best;
        me.Accepts = accepts;
    }

    // Discard 로 고른 패를 버린 뒤: 이미 계산한 값을 그대로 씀
    public static void Settle(Player me, in Pick pick)
    {
        me.Shanten = pick.Shanten;
        me.Accepts = pick.Accepts;
        me.Waits = Shanten.Waits(me.C, me.Need);
    }

    // ================= 울기 =================
    // 안 울면 null. a·b 는 손에서 내놓는 종류
    public (bool Run, int A, int B)? Call(Player[] seats, int q, Board board, int kind, bool next, int draws, bool red)
    {
        var me = seats[q];
        bool pon = me.C[kind] >= 2, valued = pon && kind >= 27 && board.Valued(kind, me.Wind);
        bool useful = (me.Accepts >> kind & 1) != 0;
        if (!valued && !useful) return null;
        if (me.Closed && me.Shanten == 0) return null;             // 멘젠 텐파이는 리치·다마로

        double stand = -1, best = 0;
        (bool, int, int)? choice = null;
        void Try(bool run, int a, int b)
        {
            if (stand < 0) stand = Standing(seats, q, board, draws);
            me.C[a]--;
            me.C[b]--;
            int low = run ? Math.Min(kind, Math.Min(a, b)) : kind;
            bool closed = me.Closed;
            int dora = (run ? board.Dora[low] + board.Dora[low + 1] + board.Dora[low + 2] : board.Dora[kind] * 3) + (red ? 1 : 0);
            me.AddMeld(new MeldShape(low, run, true, false), dora);
            ulong banned = 1UL << kind;
            if (run && kind == low && kind % 9 <= 5) banned |= 1UL << (kind + 3);
            if (run && kind == low + 2 && kind % 9 >= 3) banned |= 1UL << (kind - 3);
            var pick = Discard(seats, q, board, draws, banned);
            me.MeldCount--;
            me.MeldDora -= dora;
            me.Closed = closed;
            me.C[a]++;
            me.C[b]++;
            if (pick.Kind < 0 || pick.Fold || pick.Shanten > me.Shanten) return;
            if (pick.Value > best && pick.Value > stand * CallRatio) { best = pick.Value; choice = (run, a, b); }
        }
        if (pon) Try(false, kind, kind);
        if (next && kind < 27)
        {
            int n = kind % 9;
            if (n >= 2 && me.C[kind - 2] > 0 && me.C[kind - 1] > 0) Try(true, kind - 2, kind - 1);
            if (n is >= 1 and <= 7 && me.C[kind - 1] > 0 && me.C[kind + 1] > 0) Try(true, kind - 1, kind + 1);
            if (n <= 6 && me.C[kind + 1] > 0 && me.C[kind + 2] > 0) Try(true, kind + 1, kind + 2);
        }
        return choice;
    }

    // 안깡·가깡: 샹텐이 안 뒤로 가고 위협이 없거나 텐파이일 때
    public bool WantsKan(Player[] seats, int p, Board board, int kind, int draws)
    {
        var me = seats[p];
        if (me.Riichi) return true;
        Unseen(me, board, out _);
        bool threat = Risks(seats, p, board, draws);
        Span<int> after = stackalloc int[34];
        Shanten.AfterDiscard(me.C, me.Need, after);
        int now = after.ToArray().Min(), n = me.C[kind];
        me.C[kind] = 0;
        int then = Shanten.Normal(me.C, n == 4 ? me.Need - 1 : me.Need);
        me.C[kind] = n;
        return then <= now && (!threat || then == 0);
    }

    // ================= 속 계산 =================

    private void Unseen(Player me, Board board, out int total)
    {
        total = 0;
        for (int k = 0; k < 34; k++)
        {
            int u = 4 - board.Seen[k] - me.C[k];
            _unseen[k] = u = u < 0 ? 0 : u;
            total += u;
        }
    }

    // 다른 세 명에게 쏘일 위험. 위협이 하나라도 있으면 true
    private bool Risks(Player[] seats, int p, Board board, int draws)
    {
        Array.Clear(_risk);
        bool threat = false;
        for (int q = 0; q < 4; q++)
        {
            if (q == p) continue;
            var s = seats[q];
            double chance, loss;
            if (s.Riichi)
            {
                chance = 1;
                loss = (s.Dealer ? 8800 : 5900) + board.Bonus;
                threat = true;
            }
            else if (!s.Closed)
            {
                // 내놓은 몸통 수와 순으로 텐파이 확률 어림
                int passed = 18 - draws;
                chance = s.MeldCount switch { 1 => 0.04 + 0.018 * passed, 2 => 0.12 + 0.035 * passed, 3 => 0.45 + 0.035 * passed, _ => 0.95 };
                chance = Math.Clamp(chance, 0, 0.95);
                loss = Odds.Points(1.4 + s.MeldDora, s.Dealer);
                if (chance > 0.5) threat = true;
            }
            else
            {
                chance = Math.Max(0, 0.015 * (12 - draws));       // 늦은 순의 다마텐
                if (chance <= 0) continue;
                loss = s.Dealer ? 6500 : 4300;
            }
            Odds.Danger(_unseen, s.Safe, _rates);
            for (int k = 0; k < 34; k++) _risk[k] += chance * _rates[k] * loss;
        }
        return threat;
    }

    // 역이 남는 길 찾기
    private void FindWays(Player me, Board board, int[] c, int need, bool closed)
    {
        _wayCount = 0;
        if (closed)
        {
            _ways[_wayCount++] = new Way(Route.Closed, -1, 0);
            int honors = 0, pairs = 0;
            for (int k = 27; k < 34; k++) honors += c[k];
            for (int k = 0; k < 34; k++) if (c[k] >= 2) pairs++;
            for (int s = 0; s < 3; s++)
            {
                int own = honors;
                for (int i = 0; i < 9; i++) own += c[s * 9 + i];
                if (own >= FlushFrom) _ways[_wayCount++] = new Way(Route.Flush, s, 2.3);
            }
            if (pairs >= PairsFrom) _ways[_wayCount++] = new Way(Route.Triplets, -1, 2.2);
            return;
        }

        bool free = false, simple = true, triplets = true;
        int suits = 0, extra = 0;
        for (int i = 0; i < me.MeldCount; i++)
        {
            var m = me.Melds[i];
            if (m.Run) { triplets = false; if (m.Kind % 9 is 0 or 6) simple = false; }
            else if (Tiles.IsYaochu(m.Kind)) simple = false;
            if (m.Kind < 27) suits |= 1 << m.Kind / 9;
            else if (board.Valued(m.Kind, me.Wind)) { free = true; extra += m.Kind == board.RoundWind && m.Kind == me.Wind ? 2 : 1; }
        }
        if (free) _ways[_wayCount++] = new Way(Route.Free, -1, extra);
        else if (need > 0)
            for (int k = 27; k < 34; k++)
                if (c[k] >= 2 && _wayCount < 4 && board.Valued(k, me.Wind)) _ways[_wayCount++] = new Way(Route.Value, k, 1);
        if (simple) _ways[_wayCount++] = new Way(Route.Simple, -1, 1 + extra);
        if ((suits & (suits - 1)) == 0)
            for (int s = 0; s < 3; s++)
                if (suits == 0 || suits == 1 << s)
                {
                    int own = 0;
                    for (int i = 0; i < 9; i++) own += c[s * 9 + i];
                    if (own + 3 * me.MeldCount >= 6) _ways[_wayCount++] = new Way(Route.Flush, s, 2 + extra);
                }
        if (triplets) _ways[_wayCount++] = new Way(Route.Triplets, -1, 2 + extra);
    }

    // 그 길에 쓰는 패만. need = 만들 몸통 수, cost = 미리 모자란 장수 (역패 두 장 -> 한 장)
    private static Shanten.Hand Part(Player me, in Shanten.Hand hand, in Way way, out int need, out int cost)
    {
        need = me.Need;
        cost = 0;
        switch (way.Kind)
        {
            case Route.Value:
                cost = Math.Max(0, 3 - me.C[way.Tile]);
                need--;
                return hand.Aside(way.Tile, me.C[way.Tile]);
            case Route.Simple: return hand.Simples();
            case Route.Flush: return hand.Flush(way.Tile);
            default: return hand;
        }
    }

    // 이 길에서 받는 패로 치는 것만
    private static ulong Only(in Way way, int cost, ulong accepts)
    {
        if (way.Kind == Route.Simple) accepts &= SimpleMask;
        if (way.Kind == Route.Flush) accepts &= 0x1FFUL << way.Tile * 9 | HonorMask;
        return cost > 0 ? accepts | 1UL << way.Tile : accepts;
    }

    // 13장 손이 이 길로 갈 때: 받는 패와 샹텐
    private ulong Along(Player me, in Shanten.Hand hand, in Way way, out int shanten)
    {
        if (way.Kind == Route.Triplets) return Triplets(hand, me.Need, out shanten);
        var part = Part(me, hand, way, out int need, out int cost);
        ulong accepts = Shanten.Accepts(part, out int least, need, out int normal);
        shanten = way.Kind == Route.Closed ? least : normal + cost;
        return Only(way, cost, accepts);
    }

    // 14장에서 k 를 버렸을 때 w 길로 받는 패 (Compare 다음에)
    private ulong AcceptsAfter(Player me, int w, int k)
    {
        ref readonly var way = ref _ways[w];
        if (way.Kind == Route.Triplets || way.Kind == Route.Value && k == way.Tile)
        {
            me.C[k]--;
            ulong a = Along(me, Shanten.Hand.Of(me.C), way, out _);
            me.C[k]++;
            return a;
        }
        return Only(way, way.Kind == Route.Value ? Math.Max(0, 3 - me.C[way.Tile]) : 0, _fans[w].Accepts(k));
    }

    // 또이또이 길: 커쯔 재료만 세면 됨. 받는 패 = 샹텐이 줄어드는 한 장짜리·두 장짜리
    private static ulong Triplets(in Shanten.Hand hand, int need, out int shanten)
    {
        int one = System.Numerics.BitOperations.PopCount(hand.One), two = System.Numerics.BitOperations.PopCount(hand.Two), three = System.Numerics.BitOperations.PopCount(hand.Has) - one - two;
        shanten = TripletShanten(three, two, one, need);
        ulong accepts = 0;
        if (one > 0 && TripletShanten(three, two + 1, one - 1, need) < shanten) accepts |= hand.One;
        if (two > 0 && TripletShanten(three + 1, two - 1, one, need) < shanten) accepts |= hand.Two;
        return accepts;
    }

    // 석 장 이상, 두 장, 한 장인 종류 수로
    private static int TripletShanten(int three, int two, int one, int need)
    {
        three = Math.Min(three, need);
        int rest = need - three, sum = 0, pairs = two;
        int use = Math.Min(rest, pairs);
        sum += use;
        rest -= use;
        pairs -= use;
        int ones = Math.Min(rest, one);
        sum += ones * 2;
        one -= ones;
        rest -= ones;
        sum += rest * 3;
        sum += pairs > 0 ? 0 : one > 0 ? 1 : 2;
        return sum - 1;
    }

    private const ulong HonorMask = 0x7FUL << 27;
    private static readonly ulong SimpleMask = 0xFEUL | 0xFEUL << 9 | 0xFEUL << 18;

    // 종류마다 버린 뒤 샹텐 (_best) 과 그 길 (_wayOf)
    private void Compare(Player me)
    {
        Array.Fill(_best, 9);
        var c = me.C;
        var hand = Shanten.Hand.Of(c);
        for (int w = 0; w < _wayCount; w++)
        {
            ref readonly var way = ref _ways[w];
            if (way.Kind == Route.Triplets)
            {
                int one = System.Numerics.BitOperations.PopCount(hand.One), two = System.Numerics.BitOperations.PopCount(hand.Two), three = System.Numerics.BitOperations.PopCount(hand.Has) - one - two;
                int from1 = TripletShanten(three, two, one - 1, me.Need), from2 = TripletShanten(three, two - 1, one + 1, me.Need), from3 = TripletShanten(three - 1, two + 1, one, me.Need), from4 = TripletShanten(three, two, one, me.Need);
                for (int k = 0; k < 34; k++) if (c[k] > 0) Put(k, c[k] switch { 1 => from1, 2 => from2, 3 => from3, _ => from4 }, w);
                continue;
            }
            ref var fan = ref _fans[w];
            fan.Load(Part(me, hand, way, out int need, out int cost), need);
            fan.After(_after);
            int whole = way.Kind == Route.Closed ? 9 : fan.Normal + cost;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] == 0) continue;
                int s;
                if (way.Kind == Route.Value && k == way.Tile) s = c[k] > 3 ? whole : whole + 1;
                else s = !fan.Has(k) ? whole : _after[k] + cost;        // 그 길에서 안 쓰는 패는 버려도 그대로
                Put(k, s, w);
            }
        }

        void Put(int k, int s, int w)
        {
            _after2[w * 34 + k] = s;
            if (s < _best[k] || s == _best[k] && _ways[w].Han > _ways[_wayOf[k]].Han) { _best[k] = s; _wayOf[k] = w; }
        }
    }

    private double Worth(Player me, Board board, int w, int k, int shanten, ulong accepts, in Traits traits, int draws, int unseen, bool threat, out bool riichi)
    {
        double best = ValueOf(me, board, _ways[w], shanten, accepts, traits, draws, unseen, threat, out riichi);
        // 이미 버린 패로 나는 대기 (후리텐): 론이 안 됨
        if (shanten == 0 && ((accepts & me.River) != 0 || (accepts >> k & 1) != 0)) { best *= 0.55; if (Tiles34(accepts) < 5) riichi = false; }
        return best;
    }

    private int Tiles34(ulong accepts)
    {
        int n = 0;
        while (accepts != 0)
        {
            n += _unseen[System.Numerics.BitOperations.TrailingZeroCount(accepts)];
            accepts &= accepts - 1;
        }
        return n;
    }

    // 13장 손의 값 = 화료 확률 x 어림 점수 - (위협이 있으면) 계속 미는 값
    private double ValueOf(Player me, Board board, in Way way, int shanten, ulong accepts, in Traits traits, int draws, int unseen, bool threat, out bool riichi)
    {
        riichi = false;
        int tiles = Tiles34(accepts);
        double advance = tiles / (double)Math.Max(1, unseen);
        bool closed = way.Kind == Route.Closed;
        if (shanten == 0 && me.Closed && !closed) return double.MinValue / 4;       // 멘젠 텐파이면 멘젠 길에서 셈
        if (shanten == 0)
        {
            riichi = closed && board.WallLeft >= 4 && tiles > 0 && !me.Dama;
            // 끝패·자패 대기는 남이 잘 버림
            if ((accepts & (HonorMask | ~SimpleMask & 0x7FFFFFFUL)) != 0) advance *= 1.12;
        }
        double win = Odds.Win(shanten, advance, draws, threat, !closed);
        double value = (shanten == 0 ? Ready(me, board, accepts, riichi) : Odds.Points(Han(me, board, way, shanten, traits), me.Dealer)) + board.Bonus + (me.Dealer ? 500 : 0);
        double v = win * value;
        if (shanten == 0) v += (1 - win) * 0.35 * 1500;             // 유국 때 텐파이 값
        if (threat) v -= shanten == 0 ? 0 : shanten == 1 ? PushOne : PushFar;
        // 같은 값일 때 쓸모 있는 모양을 남기는 작은 차이
        return v + tiles * 1.2 - shanten * 30;
    }

    // 났을 때 어림 판수
    private static double Han(Player me, Board board, in Way way, int shanten, in Traits traits)
    {
        double han = me.MeldDora + me.RedCount + traits.Dora;
        for (int k = 27; k < 34; k++)
            if (me.C[k] >= 2 && board.Valued(k, me.Wind) && !(way.Kind == Route.Value && way.Tile == k)) han += me.C[k] >= 3 ? 1 : 0.35;
        if (way.Kind != Route.Closed)
        {
            if (way.Kind != Route.Simple && traits.Yaochu == 0 && AllSimpleMelds(me)) han += 0.5;
            return han + way.Han;
        }
        han += Luck + 1;                                                // 리치 + 쯔모·일발·뒷도라 평균
        han += Hints.Han(traits, shanten);
        if (traits.Suited - traits.MostSuited <= shanten) han += 2;
        return han;
    }

    private const double Luck = 0.75;

    // 내가 가진 장수 (내놓은 몸통까지)
    private static int Own(Player me, int k)
    {
        int n = me.C[k];
        for (int i = 0; i < me.MeldCount; i++)
        {
            var m = me.Melds[i];
            if (m.Run) n += k >= m.Kind && k <= m.Kind + 2 ? 1 : 0;
            else if (m.Kind == k) n += m.Kan ? 4 : 3;
        }
        return n;
    }

    // 텐파이: 기다리는 패마다 진짜 점수를 매겨 평균 (역이 없는 쪽은 0점)
    private double Ready(Player me, Board board, ulong accepts, bool riichi)
    {
        int dora = me.MeldDora + me.RedCount, tiles = 0;
        for (int k = 0; k < 34; k++) if (me.C[k] > 0) dora += me.C[k] * board.Dora[k];
        double sum = 0;
        var ctx = new Score.Context(me.Dealer, board.RoundWind, me.Wind, riichi, false);
        for (ulong left = accepts; left != 0; left &= left - 1)
        {
            int k = System.Numerics.BitOperations.TrailingZeroCount(left), n = _unseen[k];
            if (n == 0 || Own(me, k) >= 4) continue;
            tiles += n;
            me.C[k]++;
            if (Score.Evaluate(me.C, k, ctx, dora + board.Dora[k], me.Melds.AsSpan(0, me.MeldCount)) is { } r) sum += n * (r.Yakuman ? r.Total : Odds.Points(r.Han + (riichi ? Luck : 0), me.Dealer));
            me.C[k]--;
        }
        return tiles == 0 ? 0 : sum / tiles;
    }

    private static bool AllSimpleMelds(Player me)
    {
        for (int i = 0; i < me.MeldCount; i++)
            if (me.Melds[i].Run ? me.Melds[i].Kind % 9 is 0 or 6 : Tiles.IsYaochu(me.Melds[i].Kind)) return false;
        return true;
    }
}
