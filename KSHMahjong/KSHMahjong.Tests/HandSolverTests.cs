namespace KSHMahjong.Tests;

// 버리는 패 고르기: 널리 알려진 정석과 같은 답이 나오는지
public class HandSolverTests
{
    internal static HandView View(string hand, int turn = 6, string dora = "3z", string river = "", int seat = Tiles.South) => new()
    {
        Hand = Tiles.Parse(hand), Turn = turn, SeatWind = seat, DoraIndicators = Tiles.Parse(dora),
        Rivers = new IReadOnlyList<RiverTile>[] { Array.Empty<RiverTile>(), Tiles.Parse(river).Select(t => new RiverTile(t)).ToArray(), Array.Empty<RiverTile>(), Array.Empty<RiverTile>() },
    };

    private static List<HandSolver.Choice> Solve(string hand, int turn = 6, string dora = "3z")
    {
        var v = View(hand, turn, dora);
        return new HandSolver(v, v.DrawsLeft).Solve();
    }

    private static string Best(string hand, int turn = 6, string dora = "3z") => Tiles.Name(Solve(hand, turn, dora)[0].Tile);

    [Theory]
    [InlineData("234m567p34s79s88p1z6z", "발", "동")]      // 외톨이 자패부터 (어느 쪽이든)
    [InlineData("234m567p34s79s88p678m", "7삭", "9삭")]    // 양면과 간짱이 남으면 간짱을 끊어 양면 리치
    [InlineData("234m567p34s12s88p678m", "1삭", "2삭")]    // 변짱보다 양면
    [InlineData("234m78p5667s22p35m9s", "9삭", "9삭")]    // 도움 안 되는 끝패
    public void Textbook(string hand, string a, string b) => Assert.Contains(Best(hand), new[] { a, b });

    [Fact]
    public void KeepsTheDoraWhenSpeedIsTheSame()
    {
        // 외톨이 3만과 7통: 도라가 아닌 쪽을 버림
        Assert.Equal("7통", Best("123s456s78s55z3m7p99p", 6, "2m"));
        Assert.Equal("3만", Best("123s456s78s55z3m7p99p", 6, "6p"));
    }

    [Fact]
    public void ProbabilitiesStayInRange()
    {
        foreach (var hand in new[] { "23456m345p34678s5p", "24m35p1123567s789p", "2467m2357p34688s1z", "334455m67p2355s7s4s", "19m19p19s1234567z5m" })
            foreach (var c in Solve(hand))
            {
                Assert.InRange(c.ReadyRate, 0, 1.0000001);
                Assert.InRange(c.WinRate, 0, c.ReadyRate + 1e-9);
                Assert.True(c.ExpectedPoints >= 0);
            }
    }

    [Fact]
    public void MoreDrawsNeverHurt()
    {
        double early = Solve("234m567p34s79s88p678m", 4)[0].WinRate, late = Solve("234m567p34s79s88p678m", 12)[0].WinRate;
        Assert.True(early > late);
    }

    // 텐파이 확률을 직접 뽑아 보기(몬테카를로)와 맞춤: 양면 8장, 12번 뽑기
    [Fact]
    public void WinRateMatchesRandomDraws()
    {
        var v = View("234m567p34s88p678m1z", 6);
        var choice = new HandSolver(v, 12).Solve().First(c => c.Tile == Tiles.East);
        Assert.Equal(8, choice.AcceptTiles);
        int unseen = v.UnseenKinds().Sum();
        double miss = 1;
        for (int i = 0; i < 12; i++) miss *= (double)(unseen - 8 - i) / (unseen - i);
        Assert.Equal(1 - miss, choice.WinRate, 6);
        // 양면 리치 6순: 실제 대국 통계(50%대 중반~60%대)와 비슷한 크기
        Assert.InRange(choice.WinRate, 0.5, 0.7);
    }

    [Fact]
    public void SeesTheYakuBehindTheScore()
    {
        // 345 삼색이 보이는 손
        var v = View("345m345p34s88p678m1z", 6);
        var solver = new HandSolver(v, v.DrawsLeft);
        solver.Solve();
        var rates = solver.YakuRates(Tiles.East);
        Assert.InRange(rates["삼색동순"], 0.3, 0.7);       // 5삭이면 삼색, 2삭이면 아님
        Assert.Equal(1, rates["핑후"], 3);
        Assert.Equal(1, rates["탕야오"], 3);
    }
}
