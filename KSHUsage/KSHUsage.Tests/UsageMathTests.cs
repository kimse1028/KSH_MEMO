using KshUsage.Core;

namespace KshUsage.Tests;

public class UsageMathTests
{
    private static readonly TimeZoneInfo Seoul = TimeZoneInfo.CreateCustomTimeZone("KST", TimeSpan.FromHours(9), "KST", "KST");

    // 2026-12-17 (목) 오후 2:56 KST
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 5, 56, 0, TimeSpan.Zero);

    private static UsageLimit Session(double percent, DateTimeOffset? reset) => new("five_hour", "현재 세션", LimitKind.Session, percent, reset);
    private static UsageLimit Week(double percent, DateTimeOffset? reset) => new("seven_day", "이번 주", LimitKind.Weekly, percent, reset);

    [Theory]
    [InlineData(0, UsageLevel.Normal)]
    [InlineData(74.9, UsageLevel.Normal)]
    [InlineData(75, UsageLevel.Warn)]
    [InlineData(89.9, UsageLevel.Warn)]
    [InlineData(90, UsageLevel.Danger)]
    [InlineData(130, UsageLevel.Danger)]
    public void Levels(double percent, UsageLevel level) => Assert.Equal(level, UsageMath.Level(percent));

    [Fact]
    public void Session_elapsed_and_remaining_like_claude_ai()
    {
        // 오후 6:40 초기화, 지금 오후 2:56 -> 3시간 44분 남음, 5시간 중 1시간 16분 지남
        var s = Session(17, new DateTimeOffset(2026, 12, 17, 9, 40, 0, TimeSpan.Zero));
        Assert.Equal(TimeSpan.FromMinutes(224), UsageMath.Remaining(s, Now));
        Assert.Equal(76.0 / 300, UsageMath.Elapsed(s, Now)!.Value, 6);
        Assert.Equal("3시간 44분", KoreanFormat.Span(UsageMath.Remaining(s, Now)!.Value));
        Assert.Equal("오후 6:40", KoreanFormat.When(s.ResetsAt!.Value, Now, Seoul));
    }

    [Fact]
    public void No_reset_means_not_started()
    {
        var s = Session(0, null);
        Assert.Null(UsageMath.Remaining(s, Now));
        Assert.Null(UsageMath.Elapsed(s, Now));
        Assert.Null(UsageMath.Projected(s, Now));
    }

    [Fact]
    public void Projection_needs_some_elapsed_time()
    {
        // 창이 시작한 지 5분 (전체의 1.7%) -> 예측 안 함
        var s = Session(10, Now + TimeSpan.FromHours(5) - TimeSpan.FromMinutes(5));
        Assert.Null(UsageMath.Projected(s, Now));
        // 절반 지나서 30% -> 60%
        var half = Session(30, Now + TimeSpan.FromHours(2.5));
        Assert.Equal(60, UsageMath.Projected(half, Now)!.Value, 6);
        Assert.Null(UsageMath.RunsOutAt(half, Now));
    }

    [Fact]
    public void Runs_out_before_reset()
    {
        // 주의 절반(3.5일) 지나서 70% -> 하루에 20% -> 1.5일 뒤 100%
        var w = Week(70, Now + TimeSpan.FromDays(3.5));
        Assert.Equal(140, UsageMath.Projected(w, Now)!.Value, 6);
        var at = UsageMath.RunsOutAt(w, Now)!.Value;
        Assert.Equal(Now + TimeSpan.FromDays(1.5), at);
        Assert.Equal(Now, UsageMath.RunsOutAt(Week(100, Now + TimeSpan.FromDays(1)), Now));
    }

    [Fact]
    public void Summary_for_user_screen_is_relaxed()
    {
        // 이번 주 69%, 금 오전 2:00 (KST) 초기화 = 7일 중 6일 13시간쯤 지남 -> 초기화 때 약 74%
        var snapshot = UsageParser.ParseUsage(UsageParserTests.Sample);
        var sum = UsageMath.Summary(snapshot, Now, Seoul)!;
        Assert.Equal(UsageLevel.Normal, sum.Level);
        Assert.Equal("여유 있음", sum.Headline);
        Assert.Equal("지금 속도면 이번 주 초기화 때 약 74%", sum.Detail);
    }

    [Fact]
    public void Summary_priorities()
    {
        var reset = Now + TimeSpan.FromHours(2);
        var full = new UsageSnapshot(new[] { Session(100, reset), Week(50, Now + TimeSpan.FromDays(2)) }, null);
        var a = UsageMath.Summary(full, Now, Seoul)!;
        Assert.Equal("세션 한도를 다 씀", a.Headline);
        Assert.Equal("오후 4:56 초기화 · 2시간 남음", a.Detail);
        Assert.Equal(UsageLevel.Danger, a.Level);

        var weekFull = new UsageSnapshot(new[] { Session(100, reset), Week(100, Now + TimeSpan.FromDays(2)) }, null);
        Assert.Equal("이번 주 한도를 다 씀", UsageMath.Summary(weekFull, Now, Seoul)!.Headline);

        var fast = new UsageSnapshot(new[] { Session(20, reset), Week(70, Now + TimeSpan.FromDays(3.5)) }, null);
        var f = UsageMath.Summary(fast, Now, Seoul)!;
        Assert.Equal("이번 주 한도가 빠듯함", f.Headline);
        Assert.Equal("지금 속도면 토 오전 2:56쯤 다 씀", f.Detail);
        Assert.Equal(UsageLevel.Warn, f.Level);

        var close = new UsageSnapshot(new[] { Week(80, Now + TimeSpan.FromDays(0.5)) }, null);
        Assert.Equal("이번 주 사용량 주의", UsageMath.Summary(close, Now, Seoul)!.Headline);

        var fresh = new UsageSnapshot(new[] { Week(1, Now + TimeSpan.FromDays(6.9)) }, null);
        Assert.Equal("이번 주가 막 시작됨", UsageMath.Summary(fresh, Now, Seoul)!.Detail);

        Assert.Null(UsageMath.Summary(new UsageSnapshot(Array.Empty<UsageLimit>(), null), Now, Seoul));
    }
}
