using System.Numerics;

namespace KshMahjong.Core;

// 안 보이는 것(남의 손패, 산)을 그럴듯하게 하나 정하기. 훈수는 이걸 수백 번 바꿔 가며 끝까지 둬 봄
//  - 리치한 사람: DangerMap 무게로 대기 모양을 하나 뽑고, 나머지는 완성된 몸통으로 채움 -> 늘 텐파이, 후리텐 아님
//  - 안 리치한 사람: 안 보이는 패를 나눠 준 뒤, 지금까지 버린 만큼 "뽑고 필요 없는 것 버리기" 를 해 봄
//    -> 순이 지날수록 손이 되어 있음. 이미 버린 종류는 손에 안 남김. 멘젠이면 텐파이 직전까지만 (텐파이면 보통 리치했을 테니)
internal sealed class World
{
    public readonly Player[] Seats = { new(), new(), new(), new() };       // 0 = 나 (손패는 안 건드림)
    public readonly int[] Wall = new int[136];
    public int WallCount;                                                   // 산 + 왕패로 쓸 패 (앞에서부터 뽑음, 뒤에서부터 뒷도라)
    private readonly int[] _left = new int[34];
    private int _reds;
    private readonly int[] _after = new int[34];
    private readonly double[] _weights = new double[64];

    // unseen: 내가 모르는 패 종류마다 장수. reds: 그중 적5 (비트)
    public void Deal(Random rng, Player[] known, Board board, int[] unseen, int reds, IReadOnlyList<(DangerMap.Threat Threat, int[] Waits)>?[] threats, double[] totals, int[] turns)
    {
        unseen.CopyTo(_left, 0);
        _reds = reds;
        for (int q = 0; q < 4; q++) Seats[q].CopyFrom(known[q]);
        // 리치한 사람부터 (모양이 정해져 있으니)
        for (int q = 1; q < 4; q++)
            if (known[q].Riichi) Ready(rng, Seats[q], threats[q]!, totals[q]);
        for (int q = 1; q < 4; q++)
            if (!known[q].Riichi) Develop(rng, Seats[q], board, turns[q]);

        WallCount = 0;
        for (int k = 0; k < 34; k++)
        {
            int n = _left[k], red = Tiles.RedOf(k);
            bool hasRed = red >= 0 && (_reds & 1 << (red - Tiles.Kinds)) != 0;
            for (int i = 0; i < n; i++) Wall[WallCount++] = i == 0 && hasRed ? red : k;
        }
        rng.Shuffle(Wall.AsSpan(0, WallCount));
    }

    // 종류 하나를 남은 패에서 꺼냄 (적5 는 남은 장수만큼의 확률로)
    private int Draw(Random rng, int kind)
    {
        int red = Tiles.RedOf(kind), n = _left[kind];
        _left[kind]--;
        if (red >= 0 && (_reds & 1 << (red - Tiles.Kinds)) != 0 && rng.Next(n) == 0)
        {
            _reds &= ~(1 << (red - Tiles.Kinds));
            return red;
        }
        return kind;
    }

    private int DrawAny(Random rng)
    {
        int total = 0;
        for (int k = 0; k < 34; k++) total += _left[k];
        int at = rng.Next(total);
        for (int k = 0; k < 34; k++) if ((at -= _left[k]) < 0) return Draw(rng, k);
        throw new InvalidOperationException();
    }

    private void Return(int id)
    {
        _left[Tiles.Kind(id)]++;
        if (id >= Tiles.Kinds) _reds |= 1 << (id - Tiles.Kinds);
    }

    private void Develop(Random rng, Player s, Board board, int turns)
    {
        int size = 13 - 3 * s.MeldCount;
        for (int i = 0; i < size; i++) s.Take(DrawAny(rng));
        int need = s.Need;
        // 울어 놓은 손은 탕야오·역패처럼 갈 길이 정해져 있으니, 내놓은 몸통이 다 중장패면 끝패부터 버림
        bool simple = !s.Closed && need > 0, flush = simple;
        int suit = -1;
        for (int i = 0; i < s.MeldCount; i++)
        {
            var m = s.Melds[i];
            if (m.Run ? m.Kind % 9 is 0 or 6 : Tiles.IsYaochu(m.Kind)) simple = false;
            if (m.Kind >= 27) { if (board.Valued(m.Kind, s.Wind)) simple = flush = false; }
            else if (suit >= 0 && suit != m.Kind / 9) flush = false;
            else suit = m.Kind / 9;
        }
        if (simple) flush = false;
        if (s.MeldCount < 2) flush = false;

        double steps = turns * (s.Closed ? 0.92 : 1.35) + 1;
        for (int n = (int)steps + (rng.NextDouble() < steps - (int)steps ? 1 : 0); n > 0; n--)
        {
            int id = DrawAny(rng);
            s.Take(id);
            Shanten.AfterDiscard(s.C, need, _after);
            int min = 9;
            for (int k = 0; k < 34; k++) if (s.C[k] > 0 && _after[k] < min) min = _after[k];
            // 멘젠은 이샹텐에서 멈춤 (가끔 다마텐)
            if (s.Closed && min <= 0 && rng.NextDouble() > 0.12) { s.Remove(id); Return(id); break; }
            int drop = -1;
            double worst = double.MaxValue;
            for (int k = 0; k < 34; k++)
            {
                if (s.C[k] == 0) continue;
                double v = _after[k] == min ? 0 : 6 * (_after[k] - min);
                if ((s.River >> k & 1) != 0) v -= 9;                      // 이미 버린 종류
                if (simple && Tiles.IsYaochu(k)) v -= 14;
                if (flush && k < 27 && k / 9 != suit) v -= 14;
                v += Use(s.C, k, board, s.Wind) + board.Dora[k] * 1.5 + rng.NextDouble() * 0.5;
                if (v < worst) { worst = v; drop = k; }
            }
            Return(s.Drop(drop));
        }
        s.Waits = Shanten.Accepts(s.C, out int sh, need);
        if (sh != 0) s.Waits = 0;
        s.Shanten = sh;
        s.Accepts = 0;
    }

    // 이 패가 손에서 하는 일 (이웃한 패가 많을수록 큼)
    private static double Use(int[] c, int k, Board board, int wind)
    {
        double v = (c[k] - 1) * 1.6;
        if (k >= 27) return v + (board.Valued(k, wind) ? 0.5 : 0) - 0.4;
        int n = k % 9;
        if (n > 0) v += Math.Min(1, c[k - 1]) * 1.2;
        if (n < 8) v += Math.Min(1, c[k + 1]) * 1.2;
        if (n > 1) v += Math.Min(1, c[k - 2]) * 0.7;
        if (n < 7) v += Math.Min(1, c[k + 2]) * 0.7;
        return v + (n is 0 or 8 ? 0 : n is 1 or 7 ? 0.25 : 0.5);
    }

    private void Ready(Random rng, Player s, IReadOnlyList<(DangerMap.Threat Threat, int[] Waits)> all, double total)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            double pick = rng.NextDouble() * total;
            int i = 0;
            while (i < all.Count - 1 && (pick -= all[i].Threat.Weight) > 0) i++;
            var (threat, _) = all[i];
            bool single = threat.Shape == DangerMap.Shape.Tanki, pair = threat.Shape == DangerMap.Shape.Shanpon;
            if (_left[threat.A] == 0 || !single && (threat.A == threat.B ? _left[threat.A] < 2 : _left[threat.B] == 0)) continue;
            s.Take(Draw(rng, threat.A));
            if (!single) s.Take(Draw(rng, threat.B));
            bool ok = true;
            for (int g = single ? s.Need : s.Need - 1; g > 0 && ok; g--) ok = TakeSet(rng, s);
            if (ok && !single) ok = TakePair(rng, s);
            if (ok)
            {
                s.Waits = Shanten.Accepts(s.C, out int sh, s.Need);
                if (sh == 0 && s.Waits != 0 && (s.Waits & s.Safe) == 0) { s.Shanten = 0; s.Accepts = s.Waits; return; }
            }
            Undo(s);
        }
        // 못 만들면 (패가 거의 안 남은 막판) 아무 패나. 대기는 모르는 채로
        while (s.C.Sum() < 13 - 3 * s.MeldCount) s.Take(DrawAny(rng));
        s.Waits = Shanten.Accepts(s.C, out int last, s.Need) & ~s.Safe;
        if (last != 0) s.Waits = 0;
        s.Shanten = 0;
    }

    private void Undo(Player s)
    {
        for (int k = 0; k < 34; k++) while (s.C[k] > 0) Return(s.Drop(k));
    }

    private bool TakeSet(Random rng, Player s)
    {
        double total = 0;
        int n = 0;
        for (int suit = 0; suit < 27; suit += 9)
            for (int i = 0; i <= 6; i++) total += _weights[n++] = _left[suit + i] * _left[suit + i + 1] * _left[suit + i + 2];
        // 커쯔는 겹친 패를 일부러 남기니 우연히 나오는 것보다 자주 나옴
        for (int k = 0; k < 34; k++) total += _weights[n++] = _left[k] < 3 ? 0 : (_left[k] == 3 ? 1 : 4) * 6.0;
        if (total <= 0) return false;
        double pick = rng.NextDouble() * total;
        int at = 0;
        while (at < n - 1 && (pick -= _weights[at]) > 0) at++;
        if (_weights[at] <= 0) return false;
        if (at >= 21) { for (int i = 0; i < 3; i++) s.Take(Draw(rng, at - 21)); return true; }
        int low = at / 7 * 9 + at % 7;
        for (int i = 0; i < 3; i++) s.Take(Draw(rng, low + i));
        return true;
    }

    private bool TakePair(Random rng, Player s)
    {
        double total = 0;
        for (int k = 0; k < 34; k++) total += _weights[k] = _left[k] * (_left[k] - 1);
        if (total <= 0) return false;
        double pick = rng.NextDouble() * total;
        int at = 0;
        while (at < 33 && (pick -= _weights[at]) > 0) at++;
        if (_left[at] < 2) return false;
        s.Take(Draw(rng, at));
        s.Take(Draw(rng, at));
        return true;
    }
}
