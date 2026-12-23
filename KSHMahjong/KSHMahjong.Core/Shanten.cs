using System.Runtime.CompilerServices;

namespace KshMahjong.Core;

// 샹텐(텐파이까지 몇 장)과 받는 패
//  - 색마다 "몸통 m 개 + 머리 j 개를 만들려면 몇 장 더 필요한지" 표를 만들어 두고 네 색을 합침.
//    필요한 장수의 최소 - 1 = 샹텐. 같은 패 4장 제한까지 맞는 정확한 값
//  - 표는 처음 보는 모양만 그때 계산해서 넣음 (한 색 5^9 칸, 칸마다 4비트 x 10)
//  - 치또이쯔·국사무쌍은 따로 세서 작은 쪽
public static class Shanten
{
    private const int Inf = 15;
    private static readonly ulong[] SuitTable = new ulong[1953125];   // 5^9
    private static readonly ulong[] HonorTable = new ulong[78125];    // 5^7
    private const ulong Ready = 1UL << 63;
    private static readonly int[] Pow5 = { 1, 5, 25, 125, 625, 3125, 15625, 78125, 390625 };

    // ---------- 한 색 표 ----------

    // 결과 비트: (m * 2 + j) 번째 4비트 = 필요한 장수 (15 = 안 됨)
    private static ulong SuitCost(int index)
    {
        ulong v = SuitTable[index];
        if (v != 0) return v;
        Span<int> c = stackalloc int[9];
        for (int i = 0, x = index; i < 9; i++, x /= 5) c[i] = x % 5;
        v = ComputeSuit(c);
        SuitTable[index] = v;
        return v;
    }

    private static ulong HonorCost(int index)
    {
        ulong v = HonorTable[index];
        if (v != 0) return v;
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
        v = Pack(best);
        HonorTable[index] = v;
        return v;
    }

    private static ulong Pack(ReadOnlySpan<int> best)
    {
        ulong v = Ready;
        for (int i = 0; i < 10; i++) v |= (ulong)Math.Min(best[i], Inf) << (i * 4);
        return v;
    }

    // 1 -> 9 로 가면서 (바로 앞에서 시작한 순쯔 수, 그 앞 순쯔 수, 몸통, 머리) 마다 최소 장수
    private static ulong ComputeSuit(ReadOnlySpan<int> c)
    {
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

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong Cost(int suit, int index) => suit == 3 ? HonorCost(index) : SuitCost(index);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int At(ulong v, int m, int j) => (int)(v >> ((m * 2 + j) * 4)) & 15;

    // 두 묶음 합치기: 몸통·머리를 나눠 맡을 때 가장 적게 드는 쪽
    private static ulong Merge(ulong a, ulong b, int melds)
    {
        ulong v = Ready;
        for (int m = 0; m <= 4; m++)
        {
            int c0 = Inf, c1 = Inf;
            if (m <= melds)
                for (int x = 0; x <= m; x++)
                {
                    int a0 = At(a, x, 0), a1 = At(a, x, 1), b0 = At(b, m - x, 0), b1 = At(b, m - x, 1);
                    c0 = Math.Min(c0, a0 + b0);
                    c1 = Math.Min(c1, Math.Min(a0 + b1, a1 + b0));
                }
            v |= (ulong)Math.Min(c0, Inf) << (m * 8) | (ulong)Math.Min(c1, Inf) << (m * 8 + 4);
        }
        return v;
    }

    private static int MergeOne(ulong a, ulong b, int melds)
    {
        int best = Inf;
        for (int x = 0; x <= melds; x++)
            best = Math.Min(best, Math.Min(At(a, x, 0) + At(b, melds - x, 1), At(a, x, 1) + At(b, melds - x, 0)));
        return best;
    }

    // ---------- 샹텐 ----------

    // counts: 34종 장수 (13장 또는 14장, 멘젠). -1 = 화료, 0 = 텐파이
    public static int Of(ReadOnlySpan<int> counts)
    {
        int tiles = 0;
        for (int i = 0; i < 34; i++) tiles += counts[i];
        int melds = tiles / 3;   // 13·14장 = 4, 10·11장 = 3 ...
        int s = Normal(counts, melds);
        if (melds == 4) s = Math.Min(s, Math.Min(SevenPairs(counts), ThirteenOrphans(counts)));
        return s;
    }

    public static int Normal(ReadOnlySpan<int> counts, int melds = 4)
    {
        ulong a = Merge(Cost(0, SuitIndex(counts, 0)), Cost(1, SuitIndex(counts, 1)), melds);
        ulong b = Merge(Cost(2, SuitIndex(counts, 2)), Cost(3, SuitIndex(counts, 3)), melds);
        return MergeOne(a, b, melds) - 1;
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
    public static ulong Accepts(ReadOnlySpan<int> counts, out int shanten, int melds = 4)
    {
        Span<int> index = stackalloc int[4];
        Span<ulong> cost = stackalloc ulong[4];
        for (int s = 0; s < 4; s++)
        {
            index[s] = SuitIndex(counts, s);
            cost[s] = Cost(s, index[s]);
        }
        ulong mp = Merge(cost[0], cost[1], melds), sz = Merge(cost[2], cost[3], melds);
        int normal = MergeOne(mp, sz, melds) - 1;
        int seven = melds == 4 ? SevenPairs(counts) : Inf, orphans = melds == 4 ? ThirteenOrphans(counts) : Inf;
        shanten = Math.Min(normal, Math.Min(seven, orphans));

        ulong accepts = 0;
        if (normal == shanten)
        {
            Span<ulong> rest = stackalloc ulong[4]
            {
                Merge(cost[1], sz, melds), Merge(cost[0], sz, melds), Merge(mp, cost[3], melds), Merge(mp, cost[2], melds),
            };
            for (int k = 0; k < 34; k++)
            {
                if (counts[k] >= 4) continue;
                int s = k / 9;
                if (MergeOne(rest[s], Cost(s, index[s] + Pow5[k % 9]), melds) - 1 < shanten) accepts |= 1UL << k;
            }
        }
        if (seven == shanten)
        {
            int kinds = 0;
            for (int k = 0; k < 34; k++) if (counts[k] > 0) kinds++;
            for (int k = 0; k < 34; k++)
                if (counts[k] == 1 || (counts[k] == 0 && kinds < 7)) accepts |= 1UL << k;
        }
        if (orphans == shanten)
        {
            bool pair = false;
            for (int k = 0; k < 34; k++) if (Tiles.IsYaochu(k) && counts[k] >= 2) pair = true;
            for (int k = 0; k < 34; k++)
                if (Tiles.IsYaochu(k) && (counts[k] == 0 || (!pair && counts[k] == 1))) accepts |= 1UL << k;
        }
        return accepts;
    }

    public static ulong Accepts(ReadOnlySpan<int> counts) => Accepts(counts, out _);

    // 14장에서 종류마다 "이걸 버리면 샹텐" 을 한 번에 (없는 패는 Inf). 하나씩 Of 를 부르는 것보다 몇 배 빠름
    public static void AfterDiscard(ReadOnlySpan<int> counts, int melds, Span<int> after)
    {
        Span<int> index = stackalloc int[4];
        Span<ulong> cost = stackalloc ulong[4];
        for (int s = 0; s < 4; s++)
        {
            index[s] = SuitIndex(counts, s);
            cost[s] = Cost(s, index[s]);
        }
        ulong mp = Merge(cost[0], cost[1], melds), sz = Merge(cost[2], cost[3], melds);
        Span<ulong> rest = stackalloc ulong[4]
        {
            Merge(cost[1], sz, melds), Merge(cost[0], sz, melds), Merge(mp, cost[3], melds), Merge(mp, cost[2], melds),
        };
        int pairs = 0, kinds = 0, orphans = 0, orphanPairs = 0;
        for (int k = 0; k < 34; k++)
        {
            int n = counts[k];
            if (n == 0) continue;
            kinds++;
            if (n >= 2) pairs++;
            if (!Tiles.IsYaochu(k)) continue;
            orphans++;
            if (n >= 2) orphanPairs++;
        }
        for (int k = 0; k < 34; k++)
        {
            int n = counts[k];
            if (n == 0) { after[k] = Inf; continue; }
            int s = k / 9;
            int best = MergeOne(rest[s], Cost(s, index[s] - Pow5[k % 9]), melds) - 1;
            if (melds == 4)
            {
                int p = pairs - (n == 2 ? 1 : 0), d = kinds - (n == 1 ? 1 : 0);
                best = Math.Min(best, 6 - p + Math.Max(0, 7 - d));
                bool y = Tiles.IsYaochu(k);
                int o = orphans - (y && n == 1 ? 1 : 0), op = orphanPairs - (y && n == 2 ? 1 : 0);
                best = Math.Min(best, 13 - o - (op > 0 ? 1 : 0));
            }
            after[k] = best;
        }
    }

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
