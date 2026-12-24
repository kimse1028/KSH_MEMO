using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace KshMahjong.Core;

// 멘젠 손의 생김새로 "났을 때 이 역이 붙어 있을 확률" 어림
internal static class Hints
{
    // [샹텐 1~3][모인 장수]
    private static readonly double[][] San = { new[] { 0, 0, 0, 0, 0, 0, .01, .08, .30, .62 }, new[] { 0, 0, 0, 0, 0, .005, .03, .11, .30, .50 }, new[] { 0, 0, 0, 0, .003, .012, .04, .12, .28, .45 } };
    private static readonly double[][] Itt = { new[] { 0, 0, 0, 0, 0, 0, .002, .07, .38, .70 }, new[] { 0, 0, 0, 0, 0, .002, .02, .13, .35, .60 }, new[] { 0, 0, 0, 0, .001, .005, .035, .16, .33, .55 } };
    private static readonly double[][] Iip = { new[] { 0, 0, 0, .003, .03, .24, .65 }, new[] { 0, 0, 0, .013, .06, .28, .61 }, new[] { 0, 0, .009, .023, .08, .27, .55 } };
    private static readonly double[][] Tan = { new[] { .73, .19, .05, .01, 0, 0, 0 }, new[] { .63, .36, .16, .06, .02, .006, 0 }, new[] { .55, .45, .30, .16, .07, .025, .004 } };
    private static readonly double[][] Pin = { new[] { .43, .36, .15, .10, 0 }, new[] { .38, .36, .19, .13, .05 }, new[] { .35, .35, .27, .18, .07 } };
    private static readonly double[][] PinOne = { new[] { .11, .07, .016, .006, 0 }, new[] { .10, .096, .034, .017, .006 }, new[] { .096, .095, .075, .036, .011 } };

    public static double Han(in Traits t, int shanten)
    {
        int s = Math.Clamp(shanten, 1, 3) - 1;
        uint m = t.Has0, p = t.Has1, q = t.Has2;
        int san = 0;
        for (int n = 0; n < 7; n++) san = Math.Max(san, BitOperations.PopCount(m >> n & 7 | (p >> n & 7) << 3 | (q >> n & 7) << 6));
        int itt = Math.Max(BitOperations.PopCount(m), Math.Max(BitOperations.PopCount(p), BitOperations.PopCount(q)));
        int iip = Math.Max(t.Twin0, Math.Max(t.Twin1, t.Twin2));
        return 2 * San[s][san] + 2 * Itt[s][itt] + Iip[s][iip] + Tan[s][Math.Min(6, t.Yaochu)] + (t.Triplets == 0 ? Pin[s][Math.Min(4, t.Honors)] : t.Triplets == 1 ? PinOne[s][Math.Min(4, t.Honors)] : 0);
    }
}

// 판수 어림에 쓰는 손 생김새. 한 장 버린 손은 바뀌는 데만 다시 셈 (버릴 패마다 34종을 다 훑지 않게)
internal struct Traits
{
    public int Dora, Yaochu, Honors, Triplets;          // 도라 수, 요구패 장수, 자패 장수, 석 장 이상인 종류
    public int Count0, Count1, Count2;                  // 색마다 장수
    public uint Has0, Has1, Has2;                       // 색마다 있는 숫자
    public int Twin0, Twin1, Twin2;                     // 색마다 "이어진 세 숫자에 두 장씩" 이 몇 장까지 찼는지 (이페코)
    private Board _board;

    public readonly int Suited => Count0 + Count1 + Count2;
    public readonly int MostSuited => Math.Max(Count0, Math.Max(Count1, Count2));

    public static Traits Of(int[] c, Board board)
    {
        var t = new Traits { _board = board };
        for (int k = 0; k < 34; k++)
        {
            int n = c[k];
            if (n == 0) continue;
            t.Dora += n * board.Dora[k];
            if (n >= 3) t.Triplets++;
            if (Tiles.IsYaochu(k)) t.Yaochu += n;
            if (k >= 27) { t.Honors += n; continue; }
            t.Count(k / 9) += n;
            t.Has(k / 9) |= 1u << k % 9;
        }
        t.Twin0 = Twin(c, 0);
        t.Twin1 = Twin(c, 9);
        t.Twin2 = Twin(c, 18);
        return t;
    }

    // k 를 버린 손. c 는 이미 버리고 난 손
    public readonly Traits Without(int k, int[] c)
    {
        var t = this;
        t.Dora -= _board.Dora[k];
        if (c[k] == 2) t.Triplets--;
        if (Tiles.IsYaochu(k)) t.Yaochu--;
        if (k >= 27) { t.Honors--; return t; }
        int s = k / 9;
        t.Count(s)--;
        if (c[k] == 0) t.Has(s) &= ~(1u << k % 9);
        if (c[k] <= 1) t.TwinOf(s) = Twin(c, s * 9);
        return t;
    }

    private static int Twin(int[] c, int from)
    {
        int most = 0, a = Math.Min(2, c[from]), b = Math.Min(2, c[from + 1]);
        for (int i = 2; i < 9; i++)
        {
            int d = Math.Min(2, c[from + i]);
            most = Math.Max(most, a + b + d);
            (a, b) = (b, d);
        }
        return most;
    }

    [UnscopedRef] private ref int Count(int s) => ref s == 0 ? ref Count0 : ref s == 1 ? ref Count1 : ref Count2;
    [UnscopedRef] private ref uint Has(int s) => ref s == 0 ? ref Has0 : ref s == 1 ? ref Has1 : ref Has2;
    [UnscopedRef] private ref int TwinOf(int s) => ref s == 0 ? ref Twin0 : ref s == 1 ? ref Twin1 : ref Twin2;
}
