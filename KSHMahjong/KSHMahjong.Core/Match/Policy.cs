namespace KshMahjong.Core;

// 컴퓨터가 두는 법 (한 번 판단에 수 마이크로초). 훈수의 시뮬레이션에서 네 명 모두 이걸로 둠
//  - 버리는 패마다: 화료 확률(샹텐·받는 패 장수) x 어림 점수 - 쏘일 확률 x 잃을 점수. 제일 큰 것
//    밀어서 얻을 게 없으면(0 보다 작으면) 접기 = 그냥 제일 안전한 패
//  - 울기: 울었을 때 값이 안 울었을 때보다 뚜렷하게 크면. 역이 남는 길(역패·탕야오·혼일색·또이또이)로만 샹텐을 셈
//  스레드마다 하나씩 만들어 씀 (버퍼를 재사용)
internal sealed class Policy
{
    // 사람 대국 통계(화료·방총·리치·울기 비율)와 비슷하게 맞춘 값. 여기를 바꾸면 PolicyTests 의 비율도 볼 것
    internal static double OpenReady = 2.8, OpenOne = 2.4, OpenFar = 2.4, CallRatio = 0.85, PushReady = 0, PushOne = 250, PushFar = 600;

    [Flags]
    private enum Route { None = 0, Closed = 1, Free = 2, Value = 4, Simple = 8, Flush = 16, Triplets = 32 }

    private readonly record struct Way(Route Kind, int Tile, double Han);     // Tile: 역패 종류 / 혼일색 색

    private readonly int[] _part = new int[34];
    private readonly int[] _after = new int[34];
    private readonly int[] _best = new int[34];             // 버린 뒤 샹텐 (제일 좋은 길)
    private readonly int[] _wayOf = new int[34];
    private readonly int[] _unseen = new int[34];
    private readonly double[] _rates = new double[34];
    private readonly double[] _risk = new double[34];       // 종류마다 쏘일 확률 x 잃을 점수
    private readonly Way[] _ways = new Way[12];
    private int _wayCount;

    public readonly record struct Pick(int Kind, bool Riichi, double Value, int Shanten, ulong Accepts, bool Fold);

    // ================= 버리기 =================
    // seats: 나 기준 0~3. me.C 는 14장. banned: 쿠이카에로 못 버리는 패
    public Pick Discard(Player[] seats, int p, Board board, int draws, ulong banned = 0)
    {
        var me = seats[p];
        Unseen(me, board, out int unseenTotal);
        bool threat = Risks(seats, p, board, draws);
        FindWays(me, board, me.C, me.Need, me.Closed);

        Compare(me, me.C, me.Need);
        int min = 9;            // 버릴 수 있는 패만 (쿠이카에로 막힌 패가 제일 좋을 수도 있음)
        for (int k = 0; k < 34; k++) if (me.C[k] > 0 && (banned >> k & 1) == 0 && _best[k] < min) min = _best[k];
        double bestValue = double.MinValue;
        var pick = new Pick(-1, false, 0, 9, 0, false);
        double foldBest = double.MaxValue;
        int foldKind = -1;
        for (int k = 0; k < 34; k++)
        {
            if (me.C[k] == 0 || (banned >> k & 1) != 0) continue;
            // 접을 때: 위험이 제일 낮은 패 (같으면 여러 장 있는 것, 그다음 쓸모없는 것)
            double fold = _risk[k] - (me.C[k] >= 2 ? 6 : 0) + (min == _best[k] ? 0 : 3) + board.Dora[k] * 4;
            if (fold < foldBest) { foldBest = fold; foldKind = k; }
            if (_best[k] > min + (threat ? 1 : 0)) continue;

            me.C[k]--;
            double value = Worth(me, board, k, _best[k], draws, unseenTotal, threat, out ulong accepts, out bool riichi);
            me.C[k]++;
            value -= _risk[k];
            if (value > bestValue) { bestValue = value; pick = new Pick(k, riichi, value, _best[k], accepts, false); }
        }
        if (threat && foldKind >= 0 && bestValue < -_risk[foldKind])
        {
            me.C[foldKind]--;
            ulong accepts = AcceptsOf(me, foldKind);
            me.C[foldKind]++;
            return new Pick(foldKind, false, -_risk[foldKind], _best[foldKind], accepts, true);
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
        for (int w = 0; w < _wayCount; w++)
        {
            Part(me.C, _ways[w], out int need, out int cost, me.Need);
            int sh = ShantenOf(_ways[w], need, cost);
            double v = ValueOf(me, board, _ways[w], sh, AcceptsOfWay(_ways[w], need, cost), draws, total, threat, out _);
            if (v > best) best = v;
        }
        return best;
    }

    // 버리고 난 13장의 샹텐·받는 패·대기를 적어 둠
    public void Settle(Player me, Board board)
    {
        if (me.Riichi) return;
        ulong shape = Shanten.Accepts(me.C, out int sh, me.Need);
        me.Waits = sh == 0 ? shape : 0;
        if (me.Closed) { me.Shanten = sh; me.Accepts = shape; return; }
        FindWays(me, board, me.C, me.Need, false);
        int best = 9;
        ulong accepts = 0;
        for (int w = 0; w < _wayCount; w++)
        {
            Part(me.C, _ways[w], out int need, out int cost, me.Need);
            int s = ShantenOf(_ways[w], need, cost);
            if (s > best) continue;
            if (s < best) accepts = 0;
            best = s;
            accepts |= AcceptsOfWay(_ways[w], need, cost);
        }
        me.Shanten = best;
        me.Accepts = accepts;
    }

    // Discard 로 고른 패를 버린 뒤: 이미 계산한 값을 그대로 씀
    public static void Settle(Player me, in Pick pick)
    {
        me.Shanten = pick.Shanten;
        me.Accepts = pick.Accepts;
        if (me.Closed) { me.Waits = pick.Shanten == 0 ? pick.Accepts : 0; return; }
        ulong shape = Shanten.Accepts(me.C, out int sh, me.Need);
        me.Waits = sh == 0 ? shape : 0;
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
        if (closed) { _ways[_wayCount++] = new Way(Route.Closed, -1, 0); return; }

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

    // 그 길에 쓰는 패만 _part 에. cost = 미리 모자란 장수 (역패 두 장 -> 한 장)
    private void Part(int[] c, in Way way, out int need, out int cost, int melds)
    {
        c.AsSpan().CopyTo(_part);
        need = melds;
        cost = 0;
        switch (way.Kind)
        {
            case Route.Value:
                cost = Math.Max(0, 3 - c[way.Tile]);
                _part[way.Tile] = Math.Max(0, c[way.Tile] - 3);
                need--;
                break;
            case Route.Simple:
                for (int s = 0; s < 27; s += 9) _part[s] = _part[s + 8] = 0;
                for (int k = 27; k < 34; k++) _part[k] = 0;
                break;
            case Route.Flush:
                for (int k = 0; k < 27; k++) if (k / 9 != way.Tile) _part[k] = 0;
                break;
        }
    }

    private int ShantenOf(in Way way, int need, int cost)
    {
        if (way.Kind == Route.Closed)
        {
            Shanten.Accepts(_part, out int sh, need);
            return sh;
        }
        return way.Kind == Route.Triplets ? TripletShanten(_part, need) : Shanten.Normal(_part, need) + cost;
    }

    private static int TripletShanten(int[] c, int need)
    {
        int three = 0, two = 0, one = 0;
        for (int k = 0; k < 34; k++) { if (c[k] >= 3) three++; else if (c[k] == 2) two++; else if (c[k] == 1) one++; }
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

    private ulong AcceptsOfWay(in Way way, int need, int cost)
    {
        if (way.Kind == Route.Triplets)
        {
            ulong t = 0;
            int now = TripletShanten(_part, need);
            for (int k = 0; k < 34; k++)
            {
                if (_part[k] is 0 or >= 3) continue;
                _part[k]++;
                if (TripletShanten(_part, need) < now) t |= 1UL << k;
                _part[k]--;
            }
            return t;
        }
        ulong a = Shanten.Accepts(_part, out _, need);
        if (way.Kind == Route.Simple) a &= SimpleMask;
        if (way.Kind == Route.Flush) a &= 0x1FFUL << way.Tile * 9 | HonorMask;
        if (cost > 0) a |= 1UL << way.Tile;
        return a;
    }

    private const ulong HonorMask = 0x7FUL << 27;
    private static readonly ulong SimpleMask = 0xFEUL | 0xFEUL << 9 | 0xFEUL << 18;

    // 종류마다 버린 뒤 샹텐 (_best) 과 그 길 (_wayOf)
    private void Compare(Player me, int[] c, int melds)
    {
        Array.Fill(_best, 9);
        for (int w = 0; w < _wayCount; w++)
        {
            var way = _ways[w];
            Part(c, way, out int need, out int cost, melds);
            if (way.Kind == Route.Triplets)
            {
                for (int k = 0; k < 34; k++)
                {
                    if (c[k] == 0) continue;
                    _part[k]--;
                    Put(k, TripletShanten(_part, need), w);
                    _part[k]++;
                }
                continue;
            }
            Shanten.AfterDiscard(_part, need, _after);
            int whole = way.Kind == Route.Closed ? 9 : Shanten.Normal(_part, need) + cost;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] == 0) continue;
                int s;
                if (way.Kind == Route.Value && k == way.Tile) s = c[k] > 3 ? whole : whole + 1;
                else s = _part[k] == 0 ? whole : _after[k] + cost;        // 그 길에서 안 쓰는 패는 버려도 그대로
                Put(k, s, w);
            }
        }

        void Put(int k, int s, int w)
        {
            if (s < _best[k] || s == _best[k] && _ways[w].Han > _ways[_wayOf[k]].Han) { _best[k] = s; _wayOf[k] = w; }
        }
    }

    private ulong AcceptsOf(Player me, int k)
    {
        Part(me.C, _ways[_wayOf[k]], out int need, out int cost, me.Need);
        return AcceptsOfWay(_ways[_wayOf[k]], need, cost);
    }

    private double Worth(Player me, Board board, int k, int shanten, int draws, int unseen, bool threat, out ulong accepts, out bool riichi)
    {
        var way = _ways[_wayOf[k]];
        Part(me.C, way, out int need, out int cost, me.Need);
        accepts = AcceptsOfWay(way, need, cost);
        double best = ValueOf(me, board, way, shanten, accepts, draws, unseen, threat, out riichi);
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
    private double ValueOf(Player me, Board board, in Way way, int shanten, ulong accepts, int draws, int unseen, bool threat, out bool riichi)
    {
        riichi = false;
        int tiles = Tiles34(accepts);
        double advance = tiles / (double)Math.Max(1, unseen);
        bool closed = way.Kind == Route.Closed;
        if (shanten == 0)
        {
            riichi = closed && board.WallLeft >= 4 && tiles > 0 && !me.Dama;
            // 리치하면 상대가 접어서 론이 조금 줆
            advance *= closed ? 2.0 : OpenReady;
            if ((accepts & (HonorMask | ~SimpleMask & 0x7FFFFFFUL)) != 0) advance *= 1.12;
        }
        else if (!closed) advance *= shanten == 1 ? OpenOne : OpenFar;     // 울어서도 나아감
        double win = Odds.Win(shanten, Math.Min(0.95, advance), draws, threat);
        double value = Odds.Points(Han(me, board, way, shanten), me.Dealer) + board.Bonus + (me.Dealer ? 500 : 0);
        double v = win * value;
        if (shanten == 0) v += (1 - win) * 0.35 * 1500;             // 유국 때 텐파이 값
        if (threat) v -= shanten == 0 ? PushReady : shanten == 1 ? PushOne : PushFar;
        // 같은 값일 때 쓸모 있는 모양을 남기는 작은 차이
        return v + tiles * 1.2 - shanten * 30;
    }

    // 났을 때 어림 판수
    private double Han(Player me, Board board, in Way way, int shanten)
    {
        double han = me.MeldDora + me.RedCount;
        int yaochu = 0, flush0 = 0, flush1 = 0, flush2 = 0, honors = 0;
        for (int k = 0; k < 34; k++)
        {
            int n = me.C[k];
            if (n == 0) continue;
            han += n * board.Dora[k];
            if (k >= 27)
            {
                honors += n;
                if (n >= 2 && board.Valued(k, me.Wind) && !(way.Kind == Route.Value && way.Tile == k)) han += n >= 3 ? 1 : 0.35;
            }
            else if (k < 9) flush0 += n; else if (k < 18) flush1 += n; else flush2 += n;
            if (Tiles.IsYaochu(k)) yaochu += n;
        }
        if (way.Kind != Route.Closed)
        {
            if (way.Kind != Route.Simple && yaochu == 0 && AllSimpleMelds(me)) han += 0.5;
            return han + way.Han;
        }
        han += 1.75;                                                    // 리치 + 쯔모·일발·뒷도라 평균
        if (yaochu == 0) han += 0.85; else if (yaochu <= shanten) han += 0.35;
        if (honors == 0) han += 0.25;                                   // 핑후
        int most = Math.Max(flush0, Math.Max(flush1, flush2)), off = flush0 + flush1 + flush2 - most;
        if (off <= shanten) han += 2;
        return han;
    }

    private static bool AllSimpleMelds(Player me)
    {
        for (int i = 0; i < me.MeldCount; i++)
            if (me.Melds[i].Run ? me.Melds[i].Kind % 9 is 0 or 6 : Tiles.IsYaochu(me.Melds[i].Kind)) return false;
        return true;
    }
}
