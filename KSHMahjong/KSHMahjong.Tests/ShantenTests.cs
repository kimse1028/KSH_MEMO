namespace KSHMahjong.Tests;

public class ShantenTests
{
    private static int[] C(string s) => Tiles.Counts(Tiles.Parse(s));

    [Theory]
    [InlineData("123456789m1122z", 0)]
    [InlineData("123456789m11222z", -1)]
    [InlineData("1122334455667z", 0)]
    [InlineData("19m19p19s1234567z", 0)]
    [InlineData("19m19p19s12345677z", -1)]
    [InlineData("147m258p369s1234z", 6)]
    [InlineData("1111m123p456s77z2z", 1)]      // 1만 4장: 다섯 번째 1만은 못 쓰니 텐파이 아님
    [InlineData("23m456p34567s11z5m", 1)]
    [InlineData("1111222233334m", 0)]
    public void KnownHands(string hand, int expected) => Assert.Equal(expected, Shanten.Of(C(hand)));

    [Fact]
    public void AcceptsOfTextbookShapes()
    {
        // 양면 텐파이: 1·4만
        Assert.Equal("14m", Tiles.Format(Shanten.Each(Shanten.Accepts(C("23m456p345678s11z")))));
        // 3면대기 23456 = 1·4·7
        Assert.Equal("147p", Tiles.Format(Shanten.Each(Shanten.Accepts(C("23456p345678s11z")))));
        // 국사무쌍 13면
        Assert.Equal(13, Shanten.Each(Shanten.Accepts(C("19m19p19s1234567z"))).Count());
    }

    // 표로 계산한 샹텐을 "한 장씩 바꿔 보며 화료까지 몇 번" 과 맞춰 봄 (텐파이·이샹텐)
    [Fact]
    public void AgreesWithBruteForce()
    {
        var rng = new Random(7);
        var hits = new int[3];
        for (int n = 0; n < 4000 || hits.Any(h => h < 40); n++)
        {
            Assert.True(n < 200000);
            var c = NearlyDone(rng);
            int fast = Shanten.Of(c);
            if (fast is < 0 or > 1) { if (fast == 2) hits[2]++; continue; }
            hits[fast]++;
            Assert.Equal(fast == 0, WinsWithOne(c));
            if (fast == 1 && hits[1] < 400)
            {
                bool reaches = false;
                for (int a = 0; a < 34 && !reaches; a++)
                {
                    if (c[a] >= 4) continue;
                    c[a]++;
                    for (int d = 0; d < 34 && !reaches; d++)
                    {
                        if (c[d] == 0) continue;
                        c[d]--;
                        reaches = WinsWithOne(c);
                        c[d]++;
                    }
                    c[a]--;
                }
                Assert.True(reaches);
            }
        }
    }

    // 완성 모양에서 두세 장을 바꾼 13장
    private static int[] NearlyDone(Random rng)
    {
        while (true)
        {
            var c = new int[34];
            for (int i = 0; i < 4; i++)
            {
                if (rng.Next(4) == 0) c[rng.Next(34)] += 3;
                else { int s = rng.Next(3) * 9 + rng.Next(7); c[s]++; c[s + 1]++; c[s + 2]++; }
            }
            c[rng.Next(34)] += 2;
            if (c.Any(x => x > 4)) continue;
            int swaps = rng.Next(1, 4);
            for (int i = 0; i < swaps; i++)
            {
                int d; do d = rng.Next(34); while (c[d] == 0);
                c[d]--;
                if (i == 0) continue;
                int a; do a = rng.Next(34); while (c[a] >= 4);
                c[a]++;
            }
            return c;
        }
    }

    private static bool WinsWithOne(int[] c)
    {
        for (int a = 0; a < 34; a++)
        {
            if (c[a] >= 4) continue;
            c[a]++;
            bool win = Complete(c);
            c[a]--;
            if (win) return true;
        }
        return false;
    }

    private static bool Complete(int[] c)
    {
        if (c.Count(x => x == 2) == 7) return true;
        for (int h = 0; h < 34; h++)
        {
            if (c[h] < 2) continue;
            c[h] -= 2;
            bool ok = Melds(c, 0);
            c[h] += 2;
            if (ok) return true;
        }
        return Enumerable.Range(0, 34).All(k => Tiles.IsYaochu(k) == c[k] > 0);
    }

    private static bool Melds(int[] c, int i)
    {
        while (i < 34 && c[i] == 0) i++;
        if (i == 34) return true;
        if (c[i] >= 3)
        {
            c[i] -= 3;
            bool ok = Melds(c, i);
            c[i] += 3;
            if (ok) return true;
        }
        if (i < 27 && i % 9 <= 6 && c[i + 1] > 0 && c[i + 2] > 0)
        {
            c[i]--; c[i + 1]--; c[i + 2]--;
            bool ok = Melds(c, i);
            c[i]++; c[i + 1]++; c[i + 2]++;
            return ok;
        }
        return false;
    }
}
