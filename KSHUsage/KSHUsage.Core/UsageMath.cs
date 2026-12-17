namespace KshUsage.Core;

// 한 줄 요약 (claude.ai 사용량 화면 맨 위 "순조롭습니다..." 같은 것): 큰 글자 + 작은 설명 + 색 단계
public sealed record PaceSummary(string Headline, string Detail, UsageLevel Level);

// 남은 시간, 지난 비율, 지금 속도로 초기화 때 몇 % 가 될지
public static class UsageMath
{
    public const double WarnAt = 75;
    public const double DangerAt = 90;

    // 지난 비율이 이보다 작으면(창이 막 시작) 속도 예측을 안 함 (몇 분 만에 5% 쓰면 1000% 로 보이는 것 방지)
    private const double MinElapsedForPace = 0.08;

    public static UsageLevel Level(double percent)
        => percent >= DangerAt ? UsageLevel.Danger : percent >= WarnAt ? UsageLevel.Warn : UsageLevel.Normal;

    public static TimeSpan? Remaining(UsageLimit limit, DateTimeOffset now)
        => limit.ResetsAt is { } r ? (r > now ? r - now : TimeSpan.Zero) : null;

    // 창이 얼마나 지났는지 0~1 (claude.ai 막대의 흰 눈금 자리). 초기화 시각이 없으면 null
    public static double? Elapsed(UsageLimit limit, DateTimeOffset now)
    {
        if (limit.ResetsAt is not { } reset) return null;
        var start = reset - limit.Window;
        return Math.Clamp((now - start).TotalSeconds / limit.Window.TotalSeconds, 0, 1);
    }

    // 지금 속도 그대로면 초기화 때 몇 % (창 초반이거나 0% 면 null)
    public static double? Projected(UsageLimit limit, DateTimeOffset now)
    {
        if (Elapsed(limit, now) is not double e || e < MinElapsedForPace || limit.Percent <= 0) return null;
        return limit.Percent / e;
    }

    // 지금 속도 그대로면 100% 에 닿는 시각 (초기화 전에 안 닿으면 null)
    public static DateTimeOffset? RunsOutAt(UsageLimit limit, DateTimeOffset now)
    {
        if (limit.ResetsAt is not { } reset || Elapsed(limit, now) is not double e || e < MinElapsedForPace || limit.Percent <= 0) return null;
        if (limit.Percent >= 100) return now;
        var start = reset - limit.Window;
        var perSecond = limit.Percent / (now - start).TotalSeconds;
        var at = now + TimeSpan.FromSeconds((100 - limit.Percent) / perSecond);
        return at < reset ? at : null;
    }

    public static PaceSummary? Summary(UsageSnapshot snapshot, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var session = snapshot.Session;
        var week = snapshot.Weekly;
        if (session == null && week == null) return null;

        if (week is { Percent: >= 100 })
            return new PaceSummary("이번 주 한도를 다 씀", Reset(week, now, zone), UsageLevel.Danger);
        if (session is { Percent: >= 100 })
            return new PaceSummary("세션 한도를 다 씀", Reset(session, now, zone), UsageLevel.Danger);
        if (session is { Percent: >= DangerAt })
            return new PaceSummary("세션 한도가 거의 다 참", Reset(session, now, zone), UsageLevel.Danger);

        if (week != null && Projected(week, now) is double p)
        {
            int shown = (int)Math.Round(Math.Min(p, 999));
            if (RunsOutAt(week, now) is { } runsOut)
                return new PaceSummary("이번 주 한도가 빠듯함",
                    $"지금 속도면 {KoreanFormat.When(runsOut, now, zone)}쯤 다 씀", UsageLevel.Warn);
            if (p >= 85)
                return new PaceSummary("이번 주 사용량 주의", $"지금 속도면 초기화 때 약 {shown}%", UsageLevel.Warn);
            return new PaceSummary("여유 있음", $"지금 속도면 이번 주 초기화 때 약 {shown}%", UsageLevel.Normal);
        }
        if (week != null && week.ResetsAt != null)
            return new PaceSummary("여유 있음", "이번 주가 막 시작됨", UsageLevel.Normal);
        return new PaceSummary("여유 있음", "아직 쓴 양이 거의 없음", UsageLevel.Normal);
    }

    private static string Reset(UsageLimit limit, DateTimeOffset now, TimeZoneInfo? zone)
        => limit.ResetsAt is { } r ? $"{KoreanFormat.When(r, now, zone)} 초기화 · {KoreanFormat.Span(r - now)} 남음" : "초기화 시각 모름";
}
