using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace KshMahjong.Core;

// 샹텐(텐파이까지 몇 장)과 받는 패
//  - 색마다 "몸통 m 개 + 머리 j 개를 만들려면 몇 장 더 필요한지" 표를 만들어 두고 네 색을 합침.
//    필요한 장수의 최소 - 1 = 샹텐. 같은 패 4장 제한까지 맞는 정확한 값
//  - 표에는 "무엇을 뽑으면 그 칸이 한 장 줄어드는지" 도 같이 있음. 네 색을 합쳐 제일 좋은 칸만 찾으면 받는 패가 한 번에 나옴
//    (원래(v3.9.2): 34종을 하나씩 넣어 보고 다시 셈. 훈수 시간의 절반이 여기서 갔음)
//  - 표는 처음 보는 모양만 그때 계산해서 넣음
//  - 치또이쯔·국사무쌍은 따로 세서 작은 쪽
public static class Shanten
{
    private const int Inf = 15;
    private const ulong CostReady = 1UL << 63, DrawsReady = 1UL << 62, CostBits = (1UL << 40) - 1;
    private static readonly int[] Pow5 = { 1, 5, 25, 125, 625, 3125, 15625, 78125, 390625 };

    // 한 색의 모양 하나. 칸 = 몸통 수 x 2 + 머리 수 (열 칸)
    //  Cost:  0~39비트 = 칸마다 필요한 장수 (4비트씩), 40~57비트 = 8·9번 칸의 뽑을 패
    //  Draws: 1~7번 칸의 뽑을 패 (9비트씩, 뽑으면 그 칸이 한 장 줄어드는 숫자). 0번 칸은 필요한 것이 없음
    private struct Shape { public ulong Cost, Draws; }
    private static readonly Shape[] Suits = new Shape[1953125];     // 5^9
    private static readonly Shape[] Honors = new Shape[78125];      // 5^7

    // ---------- 한 색 표 ----------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Cost(int suit, int index)
    {
        ulong v = Volatile.Read(ref (suit == 3 ? Honors : Suits)[index].Cost);
        return v != 0 ? v : Measure(suit, index);
    }

    private static ulong Measure(int suit, int index)
    {
        ulong v = suit == 3 ? ComputeHonors(index) : ComputeSuit(index);
        // 그사이 다른 스레드가 뽑을 패까지 채워 놨으면 덮지 않음
        Interlocked.CompareExchange(ref (suit == 3 ? Honors : Suits)[index].Cost, v, 0);
        return v;
    }

    // 뽑을 패까지 든 모양
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ref readonly Shape Whole(int suit, int index)
    {
        ref var shape = ref (suit == 3 ? Honors : Suits)[index];
        if ((Volatile.Read(ref shape.Cost) & DrawsReady) == 0) FindDraws(ref shape, suit, index);
        return ref shape;
    }

    private static void FindDraws(ref Shape shape, int suit, int index)
    {
        ulong cost = Cost(suit, index) & CostBits, low = 0, high = 0;
        for (int d = 0, x = index; d < (suit == 3 ? 7 : 9); d++, x /= 5)
        {
            if (x % 5 == 4) continue;           // 넉 장 다 있으면 더 못 뽑음
            ulong then = Cost(suit, index + Pow5[d]);
            for (int c = 1; c < 10; c++)
            {
                if ((then >> c * 4 & 15) >= (cost >> c * 4 & 15)) continue;
                if (c < 8) low |= 1UL << (c - 1) * 9 + d; else high |= 1UL << 40 + (c - 8) * 9 + d;
            }
        }
        shape.Draws = low;
        Volatile.Write(ref shape.Cost, cost | high | CostReady | DrawsReady);       // 다 적은 다음에 "준비됨"
    }

    private static ulong ComputeHonors(int index)
    {
        Span<int> best = stackalloc int[10];
        best.Fill(Inf);
        best[0] = 0;
        Span<int> next = stackalloc int[10];
        for (int i = 0, x = index; i < 7; i++, x /= 5)
        {
            int n = x % 5;
            best.CopyTo(next);
            for (int m = 0; m <= 4; m++)
                for (int j = 0; j <= 1; j++)
                {
                    int cur = best[m * 2 + j];
                    if (cur >= Inf) continue;
                    if (m < 4) next[(m + 1) * 2 + j] = Math.Min(next[(m + 1) * 2 + j], cur + Math.Max(0, 3 - n));
                    if (j == 0) next[m * 2 + 1] = Math.Min(next[m * 2 + 1], cur + Math.Max(0, 2 - n));
                }
            next.CopyTo(best);
        }
        return Pack(best);
    }

    private static ulong Pack(ReadOnlySpan<int> best)
    {
        ulong v = CostReady;
        for (int i = 0; i < 10; i++) v |= (ulong)Math.Min(best[i], Inf) << (i * 4);
        return v;
    }

    // 1 -> 9 로 가면서 (바로 앞에서 시작한 순쯔 수, 그 앞 순쯔 수, 몸통, 머리) 마다 최소 장수
    private static ulong ComputeSuit(int index)
    {
        Span<int> c = stackalloc int[9];
        for (int i = 0, x = index; i < 9; i++, x /= 5) c[i] = x % 5;
        const int size = 5 * 5 * 5 * 2;
        Span<byte> cur = stackalloc byte[size];
        Span<byte> nxt = stackalloc byte[size];
        cur.Fill(Inf);
        cur[0] = 0;
        for (int i = 0; i < 9; i++)
        {
            nxt.Fill(Inf);
            int have = c[i];
            for (int a = 0; a <= 4; a++)            // i-1 에서 시작한 순쯔
                for (int b = 0; a + b <= 4; b++)    // i-2 에서 시작한 순쯔
                    for (int m = 0; m <= 4; m++)
                        for (int j = 0; j <= 1; j++)
                        {
                            int cost = cur[((a * 5 + b) * 5 + m) * 2 + j];
                            if (cost >= Inf) continue;
                            int maxRun = i <= 6 ? Math.Min(4 - m, 4 - a - b) : 0;
                            for (int r = 0; r <= maxRun; r++)
                                for (int t = 0; t <= 1; t++)
                                {
                                    if (m + r + t > 4) break;
                                    for (int p = 0; p <= 1 - j; p++)
                                    {
                                        int need = a + b + r + 3 * t + 2 * p;
                                        if (need > 4) break;
                                        int total = cost + Math.Max(0, need - have);
                                        int k = ((r * 5 + a) * 5 + m + r + t) * 2 + j + p;
                                        if (total < nxt[k]) nxt[k] = (byte)total;
                                    }
                                }
                        }
            var swap = cur; cur = nxt; nxt = swap;
        }
        Span<int> best = stackalloc int[10];
        best.Fill(Inf);
        for (int m = 0; m <= 4; m++)
            for (int j = 0; j <= 1; j++)
                best[m * 2 + j] = cur[m * 2 + j];   // a = b = 0 (9 를 넘어가는 순쯔 없음)
        return Pack(best);
    }

    private static int SuitIndex(ReadOnlySpan<int> counts, int suit)
    {
        int index = 0, n = suit == 3 ? 7 : 9, from = suit * 9;
        for (int i = 0; i < n; i++) index += counts[from + i] * Pow5[i];
        return index;
    }

    // ---------- 색 합치기 ----------
    //  칸마다 한 바이트씩 펴서 열 칸을 한꺼번에. 장수를 15 - 장수로 뒤집어 큰 쪽이 좋게 둠
    //  (0 = 안 됨. 옆으로 밀 때 들어오는 빈칸이 저절로 "안 됨" 이 됨). 두 색을 더하면 30 - 장수

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Lanes(ulong cost)
    {
        var w = Vector128.WidenLower(Vector128.CreateScalar(~cost & CostBits).AsByte());
        return ((w | w << 4) & Vector128.Create((ushort)0x0F0F)).AsByte();
    }

    // 몸통과 머리를 두 묶음이 어떻게 나눠 맡는 것이 제일 좋은지
    private static Vector128<byte> Merge(Vector128<byte> a, Vector128<byte> b)
    {
        var bare = b & Vector128.Create((ushort)0x00FF).AsByte();        // 머리를 안 맡은 칸 (머리는 한쪽만)
        var r = Take(a, 0) + b;
        r = Vector128.Max(r, Take(a, 1) + Slide(bare, 1));
        r = Vector128.Max(r, Take(a, 2) + Slide(b, 2));
        r = Vector128.Max(r, Take(a, 3) + Slide(bare, 3));
        r = Vector128.Max(r, Take(a, 4) + Slide(b, 4));
        r = Vector128.Max(r, Take(a, 5) + Slide(bare, 5));
        r = Vector128.Max(r, Take(a, 6) + Slide(b, 6));
        r = Vector128.Max(r, Take(a, 7) + Slide(bare, 7));
        r = Vector128.Max(r, Take(a, 8) + Slide(b, 8));
        r = Vector128.Max(r, Take(a, 9) + Slide(bare, 9));
        return Vector128.SubtractSaturate(r, Vector128.Create((byte)Inf)) & TenLanes;
    }

    private static readonly Vector128<byte> TenLanes = Vector128.Create(~0UL, 0xFFFF).AsByte();

    // 한 칸을 모든 칸에
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Take(Vector128<byte> v, byte lane) => Vector128.Shuffle(v, Vector128.Create(lane));

    // n 칸 위로 밀기
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Slide(Vector128<byte> v, byte n) => Vector128.Shuffle(v, Vector128<byte>.Indices - Vector128.Create(n));

    // 나머지가 맡을 칸이 맞은편에 오게 뒤집는 순서: (몸통 x, 머리 j) <-> (몸통 melds - x, 머리 1 - j)
    private static readonly Vector128<byte>[] Turns = Enumerable.Range(0, 5).Select(m => Vector128.Create(Enumerable.Range(0, 16).Select(i => i <= 2 * m + 1 ? (byte)(2 * m + 1 - i) : (byte)255).ToArray())).ToArray();

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<byte> Turn(Vector128<byte> v, Vector128<byte> turn) => Vector128.Shuffle(v, turn);

    // 제일 큰 칸
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Best(Vector128<byte> v)
    {
        v = Vector128.Max(v, Vector128.Shuffle(v.AsUInt64(), Vector128.Create(1UL, 0UL)).AsByte());
        v = Vector128.Max(v, (v.AsUInt64() >>> 32).AsByte());
        v = Vector128.Max(v, (v.AsUInt64() >>> 16).AsByte());
        v = Vector128.Max(v, (v.AsUInt64() >>> 8).AsByte());
        return v.ToScalar();
    }

    // 제일 좋은 칸들에서, 이 색의 무엇을 뽑으면 한 장 줄어드는지 (9비트)
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Drawn(in Shape shape, Vector128<byte> sum, int best)
    {
        ulong got = 0;
        for (uint lanes = Vector128.Equals(sum, Vector128.Create((byte)best)).ExtractMostSignificantBits() & 0x3FE; lanes != 0; lanes &= lanes - 1)
        {
            int c = BitOperations.TrailingZeroCount(lanes);
            got |= c < 8 ? shape.Draws >> (c - 1) * 9 : shape.Cost >> 40 + (c - 8) * 9;
        }
        return got & 0x1FF;
    }

    private const int Zero = 29;            // 합친 값에서 샹텐으로: 샹텐 = 장수 - 1 = (30 - 합) - 1

    // ---------- 샹텐 ----------

    // counts: 34종 장수 (13장 또는 14장, 멘젠). -1 = 화료, 0 = 텐파이
    public static int Of(ReadOnlySpan<int> counts)
    {
        int tiles = 0;
        for (int i = 0; i < 34; i++) tiles += counts[i];
        int melds = Math.Min(4, tiles / 3);   // 13·14장 = 4, 10·11장 = 3 ... (원래: 15장이면 5 가 됐음)
        int s = Normal(counts, melds);
        if (melds == 4) s = Math.Min(s, Math.Min(SevenPairs(counts), ThirteenOrphans(counts)));
        return s;
    }

    public static int Normal(ReadOnlySpan<int> counts, int melds = 4)
    {
        var a = Merge(Lanes(Cost(0, SuitIndex(counts, 0))), Lanes(Cost(1, SuitIndex(counts, 1))));
        var b = Merge(Lanes(Cost(2, SuitIndex(counts, 2))), Lanes(Cost(3, SuitIndex(counts, 3))));
        return Zero - Best(a + Turn(b, Turns[melds]));
    }

    public static int SevenPairs(ReadOnlySpan<int> counts)
    {
        int pairs = 0, kinds = 0;
        for (int i = 0; i < 34; i++)
        {
            if (counts[i] > 0) kinds++;
            if (counts[i] >= 2) pairs++;
        }
        return 6 - pairs + Math.Max(0, 7 - kinds);
    }

    public static int ThirteenOrphans(ReadOnlySpan<int> counts)
    {
        int kinds = 0;
        bool pair = false;
        for (int i = 0; i < 34; i++)
        {
            if (!Tiles.IsYaochu(i) || counts[i] == 0) continue;
            kinds++;
            if (counts[i] >= 2) pair = true;
        }
        return 13 - kinds - (pair ? 1 : 0);
    }

    // ---------- 받는 패 ----------

    // 13장 손패에서 뽑으면 샹텐이 줄어드는 종류 (비트 = 종류). shanten 에 지금 샹텐
    // melds: 손 안에서 만들 몸통 수 (안 울었으면 4, 하나 울면 3 ...). 치또이쯔·국사무쌍은 4일 때만
    public static ulong Accepts(ReadOnlySpan<int> counts, out int shanten, int melds = 4) => Accepts(Hand.Of(counts), out shanten, melds, out _);

    // normal: 치또이쯔·국사무쌍을 빼고 센 샹텐
    internal static ulong Accepts(in Hand hand, out int shanten, int melds, out int normal)
    {
        ref readonly var m = ref Whole(0, hand.M);
        ref readonly var p = ref Whole(1, hand.P);
        ref readonly var s = ref Whole(2, hand.S);
        ref readonly var z = ref Whole(3, hand.Z);
        Vector128<byte> a = Lanes(m.Cost), b = Lanes(p.Cost), c = Lanes(s.Cost), d = Lanes(z.Cost), ab = Merge(a, b), cd = Merge(c, d), turn = Turns[melds];
        int best = Best(ab + Turn(cd, turn));
        normal = Zero - best;
        int kinds = BitOperations.PopCount(hand.Has), pairs = BitOperations.PopCount(hand.Has & ~hand.One);
        ulong ends = hand.Has & Tiles.YaochuMask;
        bool endPair = (ends & ~hand.One) != 0;
        int seven = melds == 4 ? 6 - pairs + Math.Max(0, 7 - kinds) : Inf, orphans = melds == 4 ? 13 - BitOperations.PopCount(ends) - (endPair ? 1 : 0) : Inf;
        shanten = Math.Min(normal, Math.Min(seven, orphans));

        ulong accepts = 0;
        if (normal == shanten)
            accepts = Drawn(m, a + Turn(Merge(cd, b), turn), best) | Drawn(p, b + Turn(Merge(cd, a), turn), best) << 9
                | Drawn(s, c + Turn(Merge(ab, d), turn), best) << 18 | Drawn(z, d + Turn(Merge(ab, c), turn), best) << 27;
        if (seven == shanten) accepts |= hand.One | (kinds < 7 ? AllKinds & ~hand.Has : 0);
        if (orphans == shanten) accepts |= Tiles.YaochuMask & (~hand.Has | (endPair ? 0 : hand.One));
        return accepts;
    }

    public static ulong Accepts(ReadOnlySpan<int> counts) => Accepts(counts, out _);

    // 텐파이면 대기, 아니면 0 (받는 패 전부보다 쌈)
    public static ulong Waits(ReadOnlySpan<int> counts, int melds)
    {
        if (Normal(counts, melds) > 0 && (melds < 4 || SevenPairs(counts) > 0 && ThirteenOrphans(counts) > 0)) return 0;
        ulong accepts = Accepts(counts, out int shanten, melds);
        return shanten == 0 ? accepts : 0;
    }

    // 14장에서 종류마다 "이걸 버리면 샹텐" 을 한 번에 (없는 패는 Inf). 하나씩 Of 를 부르는 것보다 몇 배 빠름
    public static void AfterDiscard(ReadOnlySpan<int> counts, int melds, Span<int> after)
    {
        var fan = new Fan();
        fan.Load(Hand.Of(counts), melds);
        fan.After(after);
    }

    // 손 하나를 색마다 표 번호 하나로 접은 것. 일부 패만 볼 때(탕야오 길, 혼일색 길) 다시 안 세고 여기서 덜어 냄
    internal struct Hand
    {
        public int M, P, S, Z;                  // 색마다 표 번호
        public ulong Has, One, Two;             // 있는 종류, 딱 한 장인 종류, 딱 두 장인 종류

        public static Hand Of(ReadOnlySpan<int> counts)
        {
            var h = new Hand { M = SuitIndex(counts, 0), P = SuitIndex(counts, 1), S = SuitIndex(counts, 2), Z = SuitIndex(counts, 3) };
            for (int k = 0; k < 34; k++)
            {
                int n = counts[k];
                if (n == 0) continue;
                ulong bit = 1UL << k;
                h.Has |= bit;
                if (n == 1) h.One |= bit; else if (n == 2) h.Two |= bit;
            }
            return h;
        }

        // 2~8 만
        public readonly Hand Simples()
        {
            const ulong keep = 0xFEUL | 0xFEUL << 9 | 0xFEUL << 18;
            return new Hand { M = Middle(M), P = Middle(P), S = Middle(S), Has = Has & keep, One = One & keep, Two = Two & keep };
            static int Middle(int index) => index % Pow5[8] / 5 * 5;
        }

        // 한 색과 자패만
        public readonly Hand Flush(int suit)
        {
            ulong keep = 0x1FFUL << suit * 9 | 0x7FUL << 27;
            return new Hand { M = suit == 0 ? M : 0, P = suit == 1 ? P : 0, S = suit == 2 ? S : 0, Z = Z, Has = Has & keep, One = One & keep, Two = Two & keep };
        }

        // 자패 하나를 석 장까지 따로 빼 둠
        public readonly Hand Aside(int honor, int count)
        {
            ulong bit = 1UL << honor;
            var h = this with { Z = Z - Math.Min(3, count) * Pow5[honor - 27], Has = Has & ~bit, One = One & ~bit, Two = Two & ~bit };
            if (count > 3) { h.Has |= bit; h.One |= bit; }
            return h;
        }
    }

    // 14장 한 벌을 두고 "이걸 버리면" 을 종류마다 물을 때. 색끼리 합친 것을 한 번만 해 두고 버린 색만 바꿔 끼움
    internal struct Fan
    {
        [InlineArray(4)] private struct Four<T> { private T _0; }

        private Hand _hand;
        private Four<int> _index;
        private Four<Vector128<byte>> _suit, _rest;             // 색마다 / 그 색을 뺀 셋을 합쳐 뒤집은 것
        private Vector128<byte> _ab, _ac, _ad, _bc, _bd, _cd, _turn;
        private bool _crossed;
        private int _melds, _pairs, _kinds, _orphans, _orphanPairs;
        public int Normal { get; private set; }                 // 안 버렸을 때 (치또이쯔·국사무쌍 빼고)

        public readonly bool Has(int k) => (_hand.Has >> k & 1) != 0;

        public void Load(in Hand hand, int melds)
        {
            _hand = hand;
            _melds = melds;
            _turn = Turns[melds];
            (_index[0], _index[1], _index[2], _index[3]) = (hand.M, hand.P, hand.S, hand.Z);
            Vector128<byte> a = Lanes(Cost(0, hand.M)), b = Lanes(Cost(1, hand.P)), c = Lanes(Cost(2, hand.S)), d = Lanes(Cost(3, hand.Z));
            (_suit[0], _suit[1], _suit[2], _suit[3]) = (a, b, c, d);
            (_ab, _cd) = (Merge(a, b), Merge(c, d));
            _rest[0] = Turn(Merge(_cd, b), _turn);
            _rest[1] = Turn(Merge(_cd, a), _turn);
            _rest[2] = Turn(Merge(_ab, d), _turn);
            _rest[3] = Turn(Merge(_ab, c), _turn);
            _crossed = false;
            Normal = Zero - Best(a + _rest[0]);
            _kinds = BitOperations.PopCount(hand.Has);
            _pairs = BitOperations.PopCount(hand.Has & ~hand.One);
            _orphans = BitOperations.PopCount(hand.Has & Tiles.YaochuMask);
            _orphanPairs = BitOperations.PopCount(hand.Has & ~hand.One & Tiles.YaochuMask);
        }

        public readonly void After(Span<int> after)
        {
            for (int k = 0; k < 34; k++)
            {
                if (!Has(k)) { after[k] = Inf; continue; }
                int s = k / 9, best = Zero - Best(Lanes(Cost(s, _index[s] - Pow5[k % 9])) + _rest[s]);
                if (_melds == 4) best = Math.Min(best, Math.Min(Seven(1UL << k), Orphans(1UL << k)));
                after[k] = best;
            }
        }

        // k 를 버리고 남은 패가 받는 것 (Shanten.Accepts 와 같은 답). 없는 종류면 하나도 안 버린 것
        public ulong Accepts(int k)
        {
            ulong bit = Has(k) ? 1UL << k : 0;
            int seven = _melds == 4 ? Seven(bit) : Inf, orphans = _melds == 4 ? Orphans(bit) : Inf, normal, shanten;
            ulong accepts = 0;
            if (bit == 0)
            {
                normal = Normal;
                shanten = Math.Min(normal, Math.Min(seven, orphans));
                if (normal == shanten)
                    for (int s = 0; s < 4; s++) accepts |= Drawn(Whole(s, _index[s]), _suit[s] + _rest[s], Zero - normal) << s * 9;
            }
            else
            {
                int own = k / 9;
                ref readonly var shape = ref Whole(own, _index[own] - Pow5[k % 9]);
                Vector128<byte> lanes = Lanes(shape.Cost), sum = lanes + _rest[own];
                int best = Best(sum);
                normal = Zero - best;
                shanten = Math.Min(normal, Math.Min(seven, orphans));
                if (normal == shanten)
                {
                    if (!_crossed)
                    {
                        (_ac, _ad, _bc, _bd) = (Merge(_suit[0], _suit[2]), Merge(_suit[0], _suit[3]), Merge(_suit[1], _suit[2]), Merge(_suit[1], _suit[3]));
                        _crossed = true;
                    }
                    accepts = Drawn(shape, sum, best) << own * 9;
                    for (int s = 0; s < 4; s++)
                        if (s != own) accepts |= Drawn(Whole(s, _index[s]), _suit[s] + Turn(Merge(Without(own, s), lanes), _turn), best) << s * 9;
                }
            }
            if (seven > shanten && orphans > shanten) return accepts;
            ulong one = _hand.One & ~bit | _hand.Two & bit, none = AllKinds & ~_hand.Has | _hand.One & bit;
            if (seven == shanten) accepts |= one | (_kinds - ((_hand.One & bit) != 0 ? 1 : 0) < 7 ? none : 0);
            if (orphans == shanten) accepts |= Tiles.YaochuMask & (_orphanPairs - ((_hand.Two & bit & Tiles.YaochuMask) != 0 ? 1 : 0) > 0 ? none : none | one);
            return accepts;
        }

        // 두 색을 뺀 나머지 둘을 합친 것
        private readonly Vector128<byte> Without(int s, int t) => (1 << s | 1 << t) switch { 3 => _cd, 5 => _bd, 9 => _bc, 6 => _ad, 10 => _ac, _ => _ab };

        // bit 를 버렸을 때의 치또이쯔·국사무쌍 샹텐
        private readonly int Seven(ulong bit) => 6 - (_pairs - ((_hand.Two & bit) != 0 ? 1 : 0)) + Math.Max(0, 7 - (_kinds - ((_hand.One & bit) != 0 ? 1 : 0)));

        private readonly int Orphans(ulong bit)
        {
            bit &= Tiles.YaochuMask;
            return 13 - (_orphans - ((_hand.One & bit) != 0 ? 1 : 0)) - (_orphanPairs - ((_hand.Two & bit) != 0 ? 1 : 0) > 0 ? 1 : 0);
        }
    }

    private const ulong AllKinds = (1UL << 34) - 1;

    // 비트 -> 종류 목록
    public static IEnumerable<int> Each(ulong kinds)
    {
        while (kinds != 0)
        {
            int k = System.Numerics.BitOperations.TrailingZeroCount(kinds);
            yield return k;
            kinds &= kinds - 1;
        }
    }
}
