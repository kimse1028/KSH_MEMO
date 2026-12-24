namespace KSHMahjong.Tests;

// 컴퓨터가 두는 법(Policy): 훈수의 시뮬레이션이 네 명 모두 이걸로 두니, 여기가 사람과 많이 다르면 확률도 틀림
public class PolicyTests
{
    // 넷이 둔 1,500국의 비율이 사람 대국 통계(화료 22% 안팎, 방총 12% 안팎, 유국 16% 안팎) 근처인지.
    // 2026-12-24 에 잰 값: 화료 20.0, 방총 11.6, 유국 20.7, 리치 27.8, 울기 26.5 (6,000국)
    [Fact]
    public void PlaysRoughlyLikePeople()
    {
        int wins = 0, deals = 0, draws = 0, riichi = 0, called = 0;
        const int rounds = 1500;
        Parallel.For(0, rounds, seed =>
        {
            var bot = new Bot();
            var r = new Round(seed, new[] { 25000, 25000, 25000, 25000 }, seed % 8, 7, seed % 4);
            foreach (var s in r.Play()) if (s is Ask a) a.Answer = bot.Choose(r.View(a.Seat), a);
            Interlocked.Add(ref wins, r.Result!.Wins.Count);
            if (r.Result.Kind == EndKind.Ron) Interlocked.Increment(ref deals);
            if (r.Result.Wins.Count == 0) Interlocked.Increment(ref draws);
            Interlocked.Add(ref riichi, Enumerable.Range(0, 4).Count(r.InRiichi));
            Interlocked.Add(ref called, Enumerable.Range(0, 4).Count(q => r.MeldsOf(q).Any(m => m.Open)));
        });
        double hands = rounds * 4;
        Assert.InRange(wins / hands, 0.17, 0.25);
        Assert.InRange(deals / hands, 0.08, 0.15);
        Assert.InRange(draws / (double)rounds, 0.14, 0.27);
        Assert.InRange(riichi / hands, 0.17, 0.33);
        Assert.InRange(called / hands, 0.2, 0.42);
    }

    // 한 색과 자패가 많이 모였으면 다른 색 양면보다 혼일색 (원래(v3.9.2): 받는 패 장수만 보고 2만을 버렸음)
    [Theory]
    [InlineData("22345667m35p1133z", "35p")]
    [InlineData("2345678m67p44z66z1z", "67p")]
    // 고립된 끝패부터
    [InlineData("23467m24567p356s9s", "9s")]
    [InlineData("1267m234p223488s7z", "7z")]
    public void Discards(string hand, string any)
    {
        var tiles = Tiles.Parse(hand);
        var view = new GameView
        {
            Hand = tiles, Rivers = Enumerable.Range(0, 4).Select(_ => (IReadOnlyList<RiverTile>)Array.Empty<RiverTile>()).ToArray(), DoraIndicators = Tiles.Parse("4z"),
            Scores = new[] { 25000, 25000, 25000, 25000 }, RoundIndex = 0, LastRound = 7, WallLeft = 60, Turn = 3, Riichi = new bool[4],
        };
        var ask = new Ask(0, tiles.Distinct().Select(t => new Act(ActKind.Discard, t)).ToArray(), -1, -1);
        Assert.Contains(new Bot().Choose(view, ask).Tile, Tiles.Parse(any));
    }
}
