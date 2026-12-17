namespace KshUsage.Core;

// 한 줄 요약 (claude.ai 사용량 화면 맨 위 "순조롭습니다..." 같은 것): 큰 글자 + 작은 설명 + 색 단계
//  Headline/Detail = 원래 글자. 3.2 캐릭터 말투는 화면 쪽이 Kind + 조각(Subject/When/Left/Day)으로 다시 만듦 (Shared/Voice "usage.*")
public sealed record PaceSummary(string Headline, string Detail, UsageLevel Level)
{
    public PaceKind Kind { get; init; } = PaceKind.OnPace;
    public string Subject { get; init; } = "";   // 한도 이름: 세션 / 이번 주 / Fable
    public string? When { get; init; }           // 다 쓴 한도: 초기화 시각, 빠듯한 한도: 다 쓰는 시각 ("오후 3:16")
    public string? Left { get; init; }           // 다 쓴 한도: 초기화까지 남은 시간 ("3시간 44분")
    public string? Day { get; init; }            // 순조로움: 초기화 날 ("내일")
}

public enum PaceKind { OnPace, Tight, Maxed }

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

    // 3.1.2: claude.ai 사용량 화면처럼 "지금 속도로 초기화 전에 100% 에 닿는가" 만 봄
    //  (사용자 "클로드 공식 쪽 계산이 맞는데 우리 건 왜 주의하래": 이번 주 82%, 7일 중 7일째 -> claude.ai 는 "순조롭습니다", 우리는 "이번 주 사용량 주의")
    //  1) 다 쓴 한도가 있으면: 그중 가장 늦게 풀리는 것 (그때까지 못 씀)
    //  2) 지금 속도면 초기화 전에 다 쓰는 한도가 있으면: 그중 가장 먼저 닿는 것 (세션·이번 주·모델별 다 봄)
    //  3) 아니면 "순조로움 / 내일 초기화까지 여유 있게 쓸 수 있을 것 같음"
    // 원래: 세션 90% 넘으면 "세션 한도가 거의 다 참", 이번 주 예상 85% 넘으면 "이번 주 사용량 주의", 아니면 "여유 있음 / 지금 속도면 초기화 때 약 n%"
    public static PaceSummary? Summary(UsageSnapshot snapshot, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var session = snapshot.Session;
        var week = snapshot.Weekly;
        if (session == null && week == null) return null;

        var maxed = snapshot.Limits.Where(l => l.Percent >= 100)
            .OrderByDescending(l => l.ResetsAt ?? DateTimeOffset.MaxValue).FirstOrDefault();
        if (maxed != null)
            return new PaceSummary($"{Name(maxed)} 한도를 다 씀", Reset(maxed, now, zone), UsageLevel.Danger)
            {
                Kind = PaceKind.Maxed, Subject = Name(maxed),
                When = maxed.ResetsAt is { } mr ? KoreanFormat.When(mr, now, zone) : null,
                Left = maxed.ResetsAt is { } ml ? KoreanFormat.Span(ml - now) : null,
            };

        var tight = snapshot.Limits.Select(l => (Limit: l, At: RunsOutAt(l, now)))
            .Where(x => x.At != null).OrderBy(x => x.At).FirstOrDefault();
        if (tight.Limit != null)
        {
            var at = KoreanFormat.When(tight.At!.Value, now, zone);
            return new PaceSummary($"{Name(tight.Limit)} 한도가 빠듯함", $"지금 속도면 {at}쯤 다 씀", UsageLevel.Warn)
            {
                Kind = PaceKind.Tight, Subject = Name(tight.Limit), When = at,
            };
        }

        var until = week?.ResetsAt ?? session?.ResetsAt;
        var day = until is { } r ? KoreanFormat.Day(r, now, zone) : null;
        return new PaceSummary("순조로움",
            day != null ? $"{day} 초기화까지 여유 있게 쓸 수 있을 것 같음" : "여유 있게 쓸 수 있을 것 같음",
            UsageLevel.Normal) { Kind = PaceKind.OnPace, Day = day };
    }

    // 요약에 쓰는 한도 이름: 세션 / 이번 주 / Fable
    private static string Name(UsageLimit limit) => limit.Kind switch
    {
        LimitKind.Session => "세션",
        LimitKind.Weekly => "이번 주",
        _ => limit.Label,
    };

    private static string Reset(UsageLimit limit, DateTimeOffset now, TimeZoneInfo? zone)
        => limit.ResetsAt is { } r ? $"{KoreanFormat.When(r, now, zone)} 초기화 · {KoreanFormat.Span(r - now)} 남음" : "초기화 시각 모름";
}
