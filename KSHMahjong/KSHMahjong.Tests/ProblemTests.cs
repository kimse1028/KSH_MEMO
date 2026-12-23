namespace KSHMahjong.Tests;

public class ProblemTests
{
    public static IEnumerable<object[]> Cases() =>
        from mode in Enum.GetValues<Mode>() from level in Enumerable.Range(1, 4) select new object[] { mode, level };

    [Theory]
    [MemberData(nameof(Cases))]
    public void ProblemsAreFairAndExplained(Mode mode, int level)
    {
        for (int i = 0; i < (mode == Mode.Judge ? 2 : 4); i++)
        {
            var p = ProblemMaker.Make(mode, level, 1000 * level + i);
            Assert.Equal(mode, p.Mode);
            Assert.Equal(14, p.View.Hand.Count);
            Assert.Equal(p.View.Hand.Distinct().Count(), p.Options.Count);
            Assert.Equal(Grade.Best, p.Best.Grade);
            Assert.NotNull(p.Rival);
            Assert.All(p.Options, o => Assert.True(o.Value <= p.Best.Value + 1e-9));
            // 네 장 넘게 보이는 패는 없음
            Assert.All(Enumerable.Range(0, 34), k => Assert.True(p.View.Hand.Concat(p.View.Visible).Count(t => Tiles.Kind(t) == k) <= 4));

            foreach (var chosen in new[] { p.Best, p.Rival!, p.Options[^1] })
            {
                var e = Explain.For(p, chosen);
                Assert.InRange(e.Reasons.Count, 2, 3);
                Assert.NotEmpty(e.Rows);
                Assert.NotEmpty(e.Lesson);
                foreach (var text in e.Reasons.SelectMany(r => new[] { r.Title, r.Detail }).Concat(e.Rows.SelectMany(r => new[] { r.BestText, r.OtherText })))
                {
                    Assert.False(string.IsNullOrWhiteSpace(text));
                    Assert.DoesNotContain("NaN", text);
                    Assert.DoesNotContain("{", text);
                }
                Assert.All(e.Rows, r => { Assert.InRange(r.Best, 0, 1); Assert.InRange(r.Other, 0, 1); });
            }
        }
    }

    [Fact]
    public void SameSeedSameProblem()
    {
        var a = ProblemMaker.Make(Mode.Attack, 2, 77);
        var b = ProblemMaker.Make(Mode.Attack, 2, 77);
        Assert.Equal(a.View.Hand, b.View.Hand);
        Assert.Equal(a.Best.Tile, b.Best.Tile);
    }

    [Fact]
    public void SavedViewComesBackTheSame()
    {
        foreach (var mode in Enum.GetValues<Mode>())
        {
            var p = ProblemMaker.Make(mode, 2, 5);
            var back = SavedView.From(p.View).ToView()!;
            Assert.Equal(p.View.Hand, back.Hand);
            Assert.Equal(p.View.Rivers.Select(r => r.ToArray()), back.Rivers.Select(r => r.ToArray()));
            var again = ProblemMaker.Judge(mode, back)!;
            Assert.Equal(p.Best.Tile, again.Best.Tile);
        }
    }

    // 밀기·접기의 방향: 비싼 텐파이는 밀고, 싸고 느린 손은 접음
    [Fact]
    public void PushesGoodHandsAndFoldsBadOnes()
    {
        static IReadOnlyList<RiverTile> R(string s, int riichi = -1) => Tiles.Parse(s).Select((t, i) => new RiverTile(t, i == riichi)).ToArray();
        PushFold.Line Top(string hand, string dora, int turn, bool threatDealer)
        {
            var v = new HandView
            {
                Hand = Tiles.Parse(hand), Turn = turn, DoraIndicators = Tiles.Parse(dora), SeatWind = threatDealer ? Tiles.North : Tiles.South,
                Rivers = new[] { R("1z9p2z8m4z1p9m"), R("4z1m9s3z6z8p2m", 5), R("2z9m9p1p7z1s1m"), R("1z3z9s9m2p1p8p") },
            };
            return new PushFold(v, 1).Solve(3000)[0];
        }
        // 만관급 양면 텐파이: 5통(무스지)을 버리고 밈
        var push = Top("234m678m340p567s88s5p", "7s", 8, false);
        Assert.Equal(PushFold.Attitude.Push, push.Attitude);
        Assert.True(push.WinRate > 0.35);
        // 14순, 오야 리치, 싸고 나쁜 이샹텐: 안전패
        var fold = Top("13m57p24688s123s55z6p", "9m", 14, true);
        Assert.True(fold.FirstRisk < 0.03, $"{Tiles.Name(fold.Tile)} {fold.FirstRisk:P1}");
        Assert.True(fold.Points < 0);
    }
}
