using System.Numerics;

namespace KshMahjong.Core;

// 자리 하나를 신경망(Mind)에 넣을 숫자로 바꿈
//  - Planes: 패 34종마다 하나씩 있는 값 (손패, 버림패, 버리면 샹텐이 어떻게 되는지, 쏘일 위험 ...) 이 여러 겹
//  - Whole: 판 전체에 하나뿐인 값 (점수, 국, 리치한 사람 ...)
//  화면만 읽고도 알 수 있는 것만 씀. 상대가 손에서 버렸는지 뽑아서 버렸는지(RiverTile.Drawn)는 앱 안 대국에서만 알아서, 모르면 두 겹 다 0
//  여기를 바꾸면 신경망을 다시 가르쳐야 함 (mind.bin 과 한 벌. MindTests 가 c3 와 같은 비율을 봄)
internal sealed class Sight
{
    public const int PlaneCount = 140, WholeCount = 92;

    public readonly float[] Planes = new float[PlaneCount * 34];
    public readonly float[] Whole = new float[WholeCount];

    private readonly Player[] _seats = { new(), new(), new(), new() };
    private readonly Board _board = new();
    private readonly Policy _policy = new();
    private readonly double[] _rates = new double[34];
    private readonly int[] _after = new int[34];
    private int _plane, _whole;

    private Span<float> Next() => Planes.AsSpan(_plane++ * 34, 34);
    private void Put(double value) => Whole[_whole++] = (float)value;
    private void Put(bool value) => Whole[_whole++] = value ? 1 : 0;
    private void OneOf(int count, int which) { for (int i = 0; i < count; i++) Put(i == which); }

    // riichi: 리치를 걸기로 하고 무엇을 버릴지만 고르는 중
    public void Look(GameView v, Ask ask, bool riichi = false)
    {
        Array.Clear(Planes);
        Array.Clear(Whole);
        _plane = _whole = 0;
        Bot.Load(v, _seats, _board);
        var me = _seats[0];
        int draws = Bot.Draws(v);
        var unseen = v.UnseenKinds();
        bool told = v.Rivers.Skip(1).Any(r => r.Any(t => t.Drawn));        // 상대가 뽑아서 버린 것을 아는 판인지

        Mine(v, ask, me);
        for (int q = 0; q < 4; q++) Shown(v.Melds[q]);
        for (int q = 0; q < 4; q++) River(v.Rivers[q], told);
        Table(v, unseen);
        Risks(v, unseen, draws);
        int shanten = ask.MyTurn ? Turn(ask, me, draws, unseen, riichi) : Offer(me);
        Rest(v, ask, me, draws, shanten, riichi, told);
        if (_plane != PlaneCount || _whole != WholeCount) throw new InvalidOperationException($"겹 {_plane}, 값 {_whole}");
    }

    // ---------- 내 손과 지금 물어보는 패 (9겹) ----------
    private void Mine(GameView v, Ask ask, Player me)
    {
        Levels(me.C, 4);
        var red = Next();
        foreach (int id in v.Hand) if (Tiles.IsRed(id)) red[Tiles.Kind(id)] = 1;
        Span<float> drawn = Next(), drawnRed = Next(), offer = Next(), offerRed = Next();
        if (ask.MyTurn)
        {
            if (!v.Drawn) return;
            drawn[Tiles.Kind(v.Hand[^1])] = 1;
            if (Tiles.IsRed(v.Hand[^1])) drawnRed[Tiles.Kind(v.Hand[^1])] = 1;
            return;
        }
        offer[Tiles.Kind(ask.Tile)] = 1;
        if (Tiles.IsRed(ask.Tile)) offerRed[Tiles.Kind(ask.Tile)] = 1;
    }

    // 장수를 "1장 이상, 2장 이상 ..." 겹으로
    private void Levels(ReadOnlySpan<int> count, int most)
    {
        for (int n = 1; n <= most; n++)
        {
            var p = Next();
            for (int k = 0; k < 34; k++) if (count[k] >= n) p[k] = 1;
        }
    }

    // ---------- 한 사람이 내놓은 몸통 (7겹) ----------
    private void Shown(IReadOnlyList<Meld> melds)
    {
        Span<float> run = Next(), run2 = Next(), triplet = Next(), kan = Next(), hidden = Next(), called = Next(), red = Next();
        foreach (var m in melds)
        {
            if (m.Run) for (int i = 0; i < 3; i++) { if (run[m.Kind + i] > 0) run2[m.Kind + i] = 1; run[m.Kind + i] = 1; }
            else triplet[m.Kind] = 1;
            if (m.Kan) kan[m.Kind] = 1;
            if (!m.Open) hidden[m.Kind] = 1;
            if (m.Called >= 0) called[Tiles.Kind(m.Called)] = 1;
            foreach (int id in m.Tiles) if (Tiles.IsRed(id)) red[Tiles.Kind(id)] = 1;
        }
    }

    // ---------- 한 사람의 버림패 (15겹) ----------
    private void River(IReadOnlyList<RiverTile> river, bool told)
    {
        Span<int> count = stackalloc int[34];
        foreach (var t in river) count[Tiles.Kind(t.Tile)]++;
        Levels(count, 3);
        Span<float> red = Next(), thrown = Next(), kept = Next(), last = Next(), last2 = Next(), last3 = Next(), late = Next(), early = Next(), first6 = Next(), middle = Next(), riichi = Next(), called = Next();
        int n = river.Count;
        for (int i = 0; i < n; i++)
        {
            var t = river[i];
            int k = Tiles.Kind(t.Tile);
            if (Tiles.IsRed(t.Tile)) red[k] = 1;
            if (told) (t.Drawn ? thrown : kept)[k] = 1;
            if (i == n - 1) last[k] = 1;
            if (i == n - 2) last2[k] = 1;
            if (i == n - 3) last3[k] = 1;
            late[k] = Math.Max(0, 1 - (n - 1 - i) / 18f);                       // 가장 나중에 버린 때
            if (early[k] == 0) early[k] = Math.Max(0.05f, 1 - i / 20f);         // 가장 먼저 버린 때
            if (i < 6) first6[k] = 1; else if (i < 12) middle[k] = 1;
            if (t.Riichi) riichi[k] = 1;
            if (t.Called) called[k] = 1;
        }
    }

    // ---------- 도라, 안 보이는 장수, 바람, 패의 생김새 (18겹) ----------
    private void Table(GameView v, int[] unseen)
    {
        Levels(_board.Dora, 2);
        var indicator = Next();
        foreach (int id in v.DoraIndicators) indicator[Tiles.Kind(id)] = 1;
        Levels(unseen, 4);
        Next()[v.RoundWind] = 1;
        for (int q = 0; q < 4; q++) Next()[v.WindOf(q)] = 1;
        Span<float> value = Next(), number = Next(), edge = Next(), honor = Next(), dragon = Next(), five = Next();
        for (int k = 0; k < 34; k++)
        {
            if (k >= 27)
            {
                honor[k] = 1;
                if (k >= 31) dragon[k] = 1;
                value[k] = k >= 31 ? 0.5f : (k == v.RoundWind ? 0.5f : 0) + (k == v.SeatWind ? 0.5f : 0);
                continue;
            }
            int n = k % 9;
            number[k] = (n + 1) / 9f;
            if (n is 0 or 8) edge[k] = 1;
            if (n == 4) five[k] = 1;
        }
    }

    // ---------- 쏘일 위험 (7겹) ----------
    private void Risks(GameView v, int[] unseen, int draws)
    {
        for (int q = 1; q < 4; q++)
        {
            Span<float> safe = Next(), rate = Next();
            ulong s = _seats[q].Safe;
            Odds.Danger(unseen, s, _rates);
            for (int k = 0; k < 34; k++)
            {
                if ((s >> k & 1) != 0) safe[k] = 1;
                rate[k] = Math.Min(1, (float)_rates[k] * 4);
            }
        }
        _policy.Threat(_seats, 0, _board, draws, _rates);
        var sum = Next();
        for (int k = 0; k < 34; k++) sum[k] = Math.Min(2, (float)_rates[k] / 1000);
    }

    // ---------- 내 차례: 버리는 패마다 (18겹) ----------
    private int Turn(Ask ask, Player me, int draws, int[] unseen, bool riichi)
    {
        Span<float> may = Next(), mayRed = Next(), mayRiichi = Next(), mayKan = Next(), mayAdd = Next();
        ulong banned = ~0UL;
        foreach (var a in ask.Acts)
        {
            int k = a.Tile < 0 ? -1 : Tiles.Kind(a.Tile);
            if (a.Kind == ActKind.Riichi) mayRiichi[k] = 1;
            if (a.Kind == ActKind.ClosedKan) mayKan[k] = 1;
            if (a.Kind == ActKind.AddedKan) mayAdd[k] = 1;
            if (a.Kind != (riichi ? ActKind.Riichi : ActKind.Discard)) continue;
            (Tiles.IsRed(a.Tile) ? mayRed : may)[k] = 1;
            banned &= ~(1UL << k);
        }
        Span<float> best = Next(), back = Next(), ready = Next(), one = Next(), two = Next(), three = Next(), tiles = Next(), kinds = Next(), furiten = Next(), accepts = Next();
        var fan = new Shanten.Fan();
        fan.Load(Shanten.Hand.Of(me.C), me.Need);
        fan.After(_after);
        int low = 9;
        for (int k = 0; k < 34; k++) if (me.C[k] > 0 && _after[k] < low) low = _after[k];
        int most = -1;
        ulong mostAccepts = 0;
        for (int k = 0; k < 34; k++)
        {
            if (me.C[k] == 0) continue;
            int s = _after[k];
            if (s == low) best[k] = 1; else if (s == low + 1) back[k] = 1;
            if (s <= 0) ready[k] = 1; else if (s == 1) one[k] = 1; else if (s == 2) two[k] = 1; else three[k] = 1;
            ulong a = fan.Accepts(k);
            int n = 0;
            for (ulong left = a; left != 0; left &= left - 1) n += unseen[BitOperations.TrailingZeroCount(left)];
            tiles[k] = n / 40f;
            kinds[k] = BitOperations.PopCount(a) / 20f;
            if (s <= 0 && ((a & me.River) != 0 || (a >> k & 1) != 0)) furiten[k] = 1;
            if (s == low && n > most) (most, mostAccepts) = (n, a);
        }
        for (int k = 0; k < 34; k++) if ((mostAccepts >> k & 1) != 0) accepts[k] = 1;      // 제일 많이 받는 버리기를 했을 때 받는 패

        // 어림 계산(Policy)이 매긴 값: 화료 확률 x 점수 - 위험
        Span<float> worth = Next(), behind = Next(), pick = Next();
        if (banned != ~0UL)
        {
            var choice = _policy.Discard(_seats, 0, _board, draws, banned);
            pick[choice.Kind] = 1;
            double top = double.MinValue;
            for (int k = 0; k < 34; k++) if (me.C[k] > 0 && (banned >> k & 1) == 0) top = Math.Max(top, _policy.Each[k]);
            for (int k = 0; k < 34; k++)
            {
                if (me.C[k] == 0 || (banned >> k & 1) != 0) continue;
                worth[k] = (float)Math.Clamp(_policy.Each[k] / 4000, -1, 3);
                behind[k] = (float)Math.Clamp((_policy.Each[k] - top) / 1000, -1, 0);
            }
        }
        return low;
    }

    // ---------- 남이 버린 패: 위 18겹 가운데 지금 손(13장)이 받는 패와 대기만 ----------
    private int Offer(Player me)
    {
        ulong a = Shanten.Accepts(me.C, out int s, me.Need);
        var accepts = Planes.AsSpan((_plane + 14) * 34, 34);
        var ready = Planes.AsSpan((_plane + 7) * 34, 34);
        for (int k = 0; k < 34; k++)
        {
            if ((a >> k & 1) == 0) continue;
            accepts[k] = 1;
            if (s == 0) ready[k] = 1;
        }
        _plane += 18;
        return s;
    }

    // ================= 판 전체 값 (92개) =================
    private void Rest(GameView v, Ask ask, Player me, int draws, int shanten, bool riichi, bool told)
    {
        // 점수와 등수 (17)
        int mine = v.Scores[0], rank = 0;
        Put(mine / 50000.0);
        for (int q = 1; q < 4; q++) Put(v.Scores[q] / 50000.0);
        for (int q = 1; q < 4; q++) Put(Math.Clamp((mine - v.Scores[q]) / 30000.0, -1.5, 1.5));
        for (int q = 1; q < 4; q++) Put(Math.Clamp((mine - v.Scores[q]) / 6000.0, -1, 1));
        for (int q = 1; q < 4; q++) if (v.Scores[q] > mine || v.Scores[q] == mine && (v.WindOf(q) - Tiles.East + v.RoundIndex) % 4 < (v.SeatWind - Tiles.East + v.RoundIndex) % 4) rank++;
        OneOf(4, rank);
        int above = v.Scores.Where(s => s > mine).DefaultIfEmpty(mine + 24000).Min(), below = v.Scores.Skip(1).Where(s => s <= mine).DefaultIfEmpty(mine - 24000).Max();
        Put(Math.Min(1, (above - mine) / 12000.0));
        Put(Math.Min(1, (mine - below) / 12000.0));
        Put(v.Scores.Skip(1).Min() < 8000);
        // 국 (14)
        OneOf(9, Math.Min(8, v.RoundIndex));
        Put(Math.Clamp((v.LastRound - v.RoundIndex) / 8.0, 0, 1));
        Put(v.RoundIndex >= v.LastRound);
        Put(Math.Min(1, v.Honba / 5.0));
        Put(Math.Min(1, v.Sticks / 4.0));
        Put(v.LastRound == 3);
        // 순 (2)
        Put(v.WallLeft / 70.0);
        Put(draws / 18.0);
        // 자리마다 (23)
        OneOf(4, v.DealerSeat);
        for (int q = 0; q < 4; q++) Put(v.Riichi[q]);
        for (int q = 1; q < 4; q++) { int at = v.RiichiIndex(q); Put(at < 0 ? 0 : Math.Max(0.1, 1 - (v.Rivers[q].Count - 1 - at) / 12.0)); }
        for (int q = 0; q < 4; q++) Put(v.Melds[q].Count / 4.0);
        for (int q = 0; q < 4; q++) Put(Math.Min(1, v.Rivers[q].Count / 20.0));
        for (int q = 0; q < 4; q++)
        {
            int dora = _seats[q].MeldDora;
            if (q == 0) { dora += me.RedCount; for (int k = 0; k < 34; k++) dora += me.C[k] * _board.Dora[k]; }
            Put(Math.Min(1.4, dora / 5.0));
        }
        // 물음 (17)
        OneOf(7, Math.Clamp(shanten, 0, 6));
        Put(ask.MyTurn);
        int from = ask.MyTurn ? 0 : (ask.From - ask.Seat + 4) % 4;
        for (int q = 1; q < 4; q++) Put(from == q);
        Put(riichi);
        Put(v.Furiten);
        Put(v.Drawn && ask.MyTurn);
        Put(told);
        Put(me.Closed);
        Put(v.DoraIndicators.Count / 5.0);
        // 할 수 있는 것 (10)
        int low = -1, middle = -1, high = -1, pon = -1;
        bool kan = false, win = false, nine = false, call = false;
        foreach (var a in ask.Acts)
        {
            if (a.Kind == ActKind.Chi)
            {
                int k = Tiles.Kind(ask.Tile), x = Math.Min(Tiles.Kind(a.A), Tiles.Kind(a.B)), y = Math.Max(Tiles.Kind(a.A), Tiles.Kind(a.B));
                if (k < x) low = x; else if (k > y) high = x; else middle = x;
                call = true;
            }
            if (a.Kind == ActKind.Pon) { pon = Tiles.Kind(a.A); call = true; }
            kan |= a.IsKan;
            win |= a.Kind is ActKind.Tsumo or ActKind.Ron;
            nine |= a.Kind == ActKind.NineKinds;
        }
        Put(ask.Can(ActKind.Riichi));
        Put(low >= 0); Put(middle >= 0); Put(high >= 0); Put(pon >= 0);
        Put(kan); Put(win); Put(nine); Put(ask.Can(ActKind.Pass)); Put(call);
        // 울면 샹텐이 어떻게 되는지, 어림 계산은 어떻게 하자는지 (9)
        int tile = ask.MyTurn ? -1 : Tiles.Kind(ask.Tile);
        Put(Gain(low, low + 1)); Put(Gain(middle, middle + 2)); Put(Gain(high, high + 1)); Put(Gain(pon, pon));
        int say = -1;
        if (call)
        {
            _policy.Settle(me, _board);
            if (_policy.Call(_seats, 0, _board, tile, low >= 0 || middle >= 0 || high >= 0, draws, Tiles.IsRed(ask.Tile)) is { } c)
                say = !c.Run ? 3 : tile < Math.Min(c.A, c.B) ? 0 : tile > Math.Max(c.A, c.B) ? 2 : 1;
            else say = 4;
        }
        OneOf(5, say);

        double Gain(int a, int b)
        {
            if (a < 0) return 0;
            me.C[a]--;
            me.C[b]--;
            Shanten.AfterDiscard(me.C, me.Need - 1, _after);
            int then = 9;
            for (int k = 0; k < 34; k++) if (me.C[k] > 0) then = Math.Min(then, _after[k]);
            me.C[a]++;
            me.C[b]++;
            return Math.Clamp((shanten - then + 1) / 2.0, -0.5, 1);         // 1 = 한 걸음 나아감, 0.5 = 그대로
        }
    }
}
