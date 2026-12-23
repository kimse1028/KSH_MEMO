namespace KSHMahjong.Tests;

public class ProgressTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 20, 0, 0, TimeSpan.FromHours(9));
    private static readonly Problem Sample = ProblemMaker.Make(Mode.Defense, 1, 3);

    [Fact]
    public void LevelGoesUpAndDown()
    {
        var p = new Progress();
        int moves = 0;
        for (int i = 0; i < 8; i++) moves += p.Add(Sample, true, 3, Now);
        Assert.Equal(1, moves);
        Assert.Equal(2, p.LevelOf(Mode.Defense));
        // 2단계인데 1단계 문제는 안 셈
        for (int i = 0; i < 10; i++) Assert.Equal(0, p.Add(Sample, false, 3, Now));
        p.Of(Mode.Defense).Level = 1;
        for (int i = 0; i < 10; i++) p.Add(Sample, false, 3, Now);
        Assert.Equal(1, p.LevelOf(Mode.Defense));   // 1단계 아래는 없음
    }

    [Fact]
    public void WrongAnswersComeBackLater()
    {
        var p = new Progress();
        p.Add(Sample, false, 5, Now);
        Assert.Empty(p.DueReviews(Now));
        Assert.Single(p.DueReviews(Now.AddMinutes(11)));
        var t = Now.AddMinutes(11);
        foreach (int days in new[] { 1, 3, 7 })
        {
            p.Add(Sample, true, 5, t, review: true);
            Assert.Empty(p.DueReviews(t.AddDays(days).AddMinutes(-1)));
            t = t.AddDays(days);
            Assert.Single(p.DueReviews(t));
        }
        p.Add(Sample, true, 5, t, review: true);
        Assert.Empty(p.Reviews);                    // 네 번 맞히면 졸업
    }

    [Fact]
    public void WeakestStreakAndFile()
    {
        var p = new Progress();
        for (int i = 0; i < 5; i++) p.Add(Sample, i % 2 == 0, 4, Now.AddDays(-i));
        Assert.Equal(Sample.Skill, p.Weakest());
        Assert.Equal(5, p.Streak(Now));
        Assert.Equal(5, p.Streak(Now.AddDays(1)));  // 오늘 아직 안 풀었어도 이어짐
        Assert.Equal(0, p.Streak(Now.AddDays(2)));

        var back = Progress.FromJson(p.ToJson())!;
        Assert.Equal(p.Skills[Sample.Skill].Recent, back.Skills[Sample.Skill].Recent);
        Assert.Equal(p.Reviews.Count, back.Reviews.Count);
        Assert.Null(Progress.FromJson("{깨짐"));
        Assert.Empty(Progress.FromJson("{\"Reviews\":[{\"Mode\":\"Attack\",\"View\":{\"Hand\":[1]}}]}")!.Reviews);
    }
}
