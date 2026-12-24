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

    // 울어서 몸통이 두셋만 남은 손: 만들 수 있는 몸통·머리를 빠짐없이 다 대 보고 센 것과 같은지 (넷이면 조합이 너무 많음)
    [Fact]
    public void AgreesWithTryingEveryMeld()
    {
        var rng = new Random(5);
        for (int n = 0; n < 240; n++)
        {
            int melds = n % 8 == 0 ? 3 : n % 3;
            var c = Some(rng, melds * 3 + 1 + rng.Next(2));
            Assert.Equal(ByTryingEveryMeld(c, melds), Shanten.Normal(c, melds));
        }
    }

    // 받는 패를 표에서 한꺼번에 찾은 답이 "한 장씩 넣어 보고 다시 센 것" 과 같은지
    [Fact]
    public void AcceptsAgreeWithTryingEveryTile()
    {
        var rng = new Random(11);
        for (int n = 0; n < 4000; n++)
        {
            int melds = n % 5;
            var c = Some(rng, melds * 3 + 1 + rng.Next(2));
            int now = All(c, melds);
            ulong expected = 0;
            for (int k = 0; k < 34; k++)
            {
                if (c[k] >= 4) continue;
                c[k]++;
                if (All(c, melds) < now) expected |= 1UL << k;
                c[k]--;
            }
            Assert.Equal(expected, Shanten.Accepts(c, out int shanten, melds));
            Assert.Equal(now, shanten);
            Assert.Equal(now == 0 ? expected : 0, Shanten.Waits(c, melds));
        }
    }

    // 14장을 한 번 펴 놓고 "이걸 버리면" 을 묻는 것이 진짜로 빼고 센 것과 같은지. 탕야오·혼일색처럼 일부만 보는 손도
    [Fact]
    public void FanAgreesWithTakingTheTileOut()
    {
        var rng = new Random(23);
        var fan = new Shanten.Fan();
        var after = new int[34];
        for (int n = 0; n < 1500; n++)
        {
            int melds = n % 5, honor = 27 + rng.Next(7), suit = rng.Next(3);
            var c = Some(rng, melds * 3 + 2);
            var whole = Shanten.Hand.Of(c);
            Check(c, whole);
            Check(c.Select((x, k) => Tiles.IsYaochu(k) ? 0 : x).ToArray(), whole.Simples());
            Check(c.Select((x, k) => k < 27 && k / 9 != suit ? 0 : x).ToArray(), whole.Flush(suit));
            Check(c.Select((x, k) => k == honor ? Math.Max(0, x - 3) : x).ToArray(), whole.Aside(honor, c[honor]));

            void Check(int[] part, Shanten.Hand hand)
            {
                fan.Load(hand, melds);
                fan.After(after);
                Assert.Equal(Shanten.Normal(part, melds), fan.Normal);
                Assert.Equal(Shanten.Accepts(part, out _, melds), fan.Accepts(Array.IndexOf(part, 0)));
                for (int k = 0; k < 34; k++)
                {
                    if (part[k] == 0) { Assert.False(fan.Has(k)); continue; }
                    part[k]--;
                    Assert.Equal(Shanten.Accepts(part, out int shanten, melds), fan.Accepts(k));
                    Assert.Equal(shanten, after[k]);
                    part[k]++;
                }
            }
        }
    }

    // 치또이쯔·국사무쌍까지 (안 울었을 때만)
    private static int All(int[] c, int melds) => melds < 4 ? Shanten.Normal(c, melds) : Math.Min(Shanten.Normal(c, melds), Math.Min(Shanten.SevenPairs(c), Shanten.ThirteenOrphans(c)));

    // 아무 손: 고르게 / 한 색에 몰아서 / 요구패 위주 / 같은 패를 여러 장씩
    private static int[] Some(Random rng, int tiles)
    {
        var c = new int[34];
        int kind = rng.Next(4), suit = rng.Next(3) * 9;
        while (tiles > 0)
        {
            int k = kind switch { 1 => rng.Next(4) == 0 ? 27 + rng.Next(7) : suit + rng.Next(9), 2 => rng.Next(3) switch { 0 => rng.Next(34), 1 => 27 + rng.Next(7), _ => rng.Next(3) * 9 + rng.Next(2) * 8 }, _ => rng.Next(34) };
            int add = Math.Min(Math.Min(kind == 3 ? rng.Next(1, 4) : 1, tiles), 4 - c[k]);
            c[k] += add;
            tiles -= add;
        }
        return c;
    }

    private static int ByTryingEveryMeld(int[] c, int melds)
    {
        var use = new int[34];
        int best = 99;
        Go(0, melds, 0);
        return best - 1;

        void Go(int from, int left, int missing)
        {
            if (left == 0)
            {
                for (int k = 0; k < 34; k++) if (use[k] <= 2) best = Math.Min(best, missing + Need(k, 2));
                return;
            }
            for (int m = from; m < 55; m++)         // 커쯔 34 + 순쯔 21
            {
                if (m < 34)
                {
                    if (use[m] > 1) continue;
                    int cost = Need(m, 3);
                    use[m] += 3;
                    Go(m, left - 1, missing + cost);
                    use[m] -= 3;
                    continue;
                }
                int a = (m - 34) / 7 * 9 + (m - 34) % 7;
                if (use[a] == 4 || use[a + 1] == 4 || use[a + 2] == 4) continue;
                int run = Need(a, 1) + Need(a + 1, 1) + Need(a + 2, 1);
                use[a]++; use[a + 1]++; use[a + 2]++;
                Go(m, left - 1, missing + run);
                use[a]--; use[a + 1]--; use[a + 2]--;
            }
        }

        // k 를 n 장 더 쓸 때 새로 뽑아야 하는 장수
        int Need(int k, int n) => Math.Max(0, use[k] + n - c[k]) - Math.Max(0, use[k] - c[k]);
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
