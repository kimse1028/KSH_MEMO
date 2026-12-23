namespace KSHMahjong.Tests;

// 실시간 훈수: 답이 뻔한 자리에서 뻔한 답을 내는지, 같은 자리에선 늘 같은 답인지, 어떤 자리에서도 멈추지 않는지
public class CoachTests
{
    private static readonly int[] Even = { 25000, 25000, 25000, 25000 };

    // 컴퓨터 넷이 두는 판에서 자리 0 이 골라야 하는 자리들
    private static IEnumerable<(GameView View, Ask Ask)> Spots(int seed, Func<GameView, Ask, bool> want)
    {
        var bot = new Bot();
        var r = new Round(seed, Even, seed % 8, 7, seed % 4);
        foreach (var s in r.Play())
        {
            if (s is not Ask a) continue;
            var v = r.View(a.Seat);
            a.Answer = bot.Choose(v, a);
            if (a.Seat == 0 && want(v, a)) yield return (v, a);
        }
    }

    private static (GameView View, Ask Ask) First(Func<GameView, Ask, bool> want)
        => Enumerable.Range(1, 3000).SelectMany(seed => Spots(seed, want)).First();

    [Fact]
    public void WinningIsBetterThanPassing()
    {
        // 오라스가 아니면 쯔모·론은 늘 추천이어야 함
        foreach (var kind in new[] { ActKind.Tsumo, ActKind.Ron })
        {
            var (v, a) = First((v, a) => v.RoundIndex < 4 && a.Can(kind));
            Assert.Equal(kind, new Coach(v, a).Solve(stages: 2).Best.Act.Kind);
        }
    }

    [Fact]
    public void SameSeedGivesSameAnswer()
    {
        var (v, a) = First((v, a) => a.MyTurn && v.Turn >= 6);
        var x = new Coach(v, a, 7).Solve(stages: 1);
        var y = new Coach(v, a, 7).Solve(stages: 1);
        Assert.Equal(x.Choices.Select(c => (c.Act, c.WinRate, c.DealInRate)), y.Choices.Select(c => (c.Act, c.WinRate, c.DealInRate)));
    }

    // 확률은 확률답게: 0~1, 네 순위 합 1, 난 판 + 쏘인 판 + 남 쯔모 + 유국이 전체를 안 넘음 (남끼리 쏜 판이 나머지)
    [Fact]
    public void RatesAddUp()
    {
        foreach (var (v, a) in Enumerable.Range(1, 6).SelectMany(s => Spots(s, (v, a) => v.Turn % 5 == 2)))
        {
            var advice = new Coach(v, a).Solve(stages: 1);
            Assert.Equal(a.Acts.Count, advice.Choices.Count);
            Assert.Equal(0, advice.Best.Behind);
            foreach (var c in advice.Choices)
            {
                Assert.InRange(c.WinRate + c.DealInRate + c.LoseToTsumoRate + c.DrawRate, 0, 1 + 1e-9);
                Assert.Equal(1, c.Rank.Sum(), 6);
                Assert.InRange(c.FirstRisk, 0, 1);
                Assert.True(c.Behind >= 0);
            }
        }
    }

    // 리치 앞에서 현물 버리기는 바로 쏘일 확률 0 (다른 리치가 없을 때)
    [Fact]
    public void GenbutsuCannotDealIntoTheRiichi()
    {
        var (v, a) = First((v, a) => a.MyTurn && Enumerable.Range(1, 3).Count(q => v.Riichi[q]) == 1
            && v.Hand.Any(t => v.Rivers[Enumerable.Range(1, 3).First(q => v.Riichi[q])].Any(x => Tiles.Kind(x.Tile) == Tiles.Kind(t))));
        int seat = Enumerable.Range(1, 3).First(q => v.Riichi[q]);
        var coach = new Coach(v, a);
        foreach (int t in v.Hand.Where(t => v.Rivers[seat].Any(x => Tiles.Kind(x.Tile) == Tiles.Kind(t)))) Assert.Equal(0, coach.Danger(seat)!.Rate(Tiles.Kind(t)));
        Assert.Contains(coach.Solve(stages: 1).Choices, c => c.Act.IsDiscard && c.FirstRisk > 0);
    }

    // 치·퐁한 직후엔 못 버리는 패(쿠이카에)가 있음. 그 패가 제일 버리고 싶은 패여도 다른 패를 골라야 함
    // (여기서 버릴 패를 못 찾아 멈추던 것을 고침)
    [Fact]
    public void CallingWithSwapTilesNeverGetsStuck()
    {
        int asked = 0;
        foreach (var (v, a) in Enumerable.Range(1, 60).SelectMany(s => Spots(s, (v, a) => a.Can(ActKind.Chi) && v.Melds[0].Count >= 1)))
        {
            var advice = new Coach(v, a).Solve(stages: 1);
            Assert.All(advice.Choices, c => Assert.True(c.Runs > 0));
            asked++;
        }
        Assert.True(asked >= 5, $"치를 물은 자리가 {asked}번뿐");
    }

    // 이유 글: 어떤 자리에서도 한 줄 이상, 세 줄 이하, 빈 자리({0} 같은 것)나 NaN 이 안 남음
    [Fact]
    public void ReasonsAreAlwaysReadable()
    {
        foreach (var (v, a) in Enumerable.Range(100, 14).SelectMany(s => Spots(s, (v, a) => !a.MyTurn || v.Turn % 4 == 1)))
        {
            var coach = new Coach(v, a);
            var advice = coach.Solve(stages: 1);
            foreach (var other in advice.Choices.Skip(1).Take(4))
            {
                var why = CoachExplain.For(coach, advice, other);
                Assert.InRange(why.Count, 1, 3);
                Assert.All(why, r =>
                {
                    Assert.False(string.IsNullOrWhiteSpace(r.Title));
                    Assert.DoesNotContain("NaN", r.Title + r.Detail);
                    Assert.DoesNotContain("{", r.Title + r.Detail);
                });
                Assert.Equal(why.Count, why.Select(r => r.Title).Distinct().Count());
            }
        }
    }
}
