namespace KshUsage.Core;

// 한도 종류: 5시간 세션 / 7일 전체 / 7일 모델별 (Fable, Opus ...)
public enum LimitKind { Session, Weekly, Model }

// 사용량 단계: 보통(캐릭터 색) / 주의(노랑, 75% 부터) / 위험(빨강, 90% 부터)
public enum UsageLevel { Normal, Warn, Danger }

// 한도 하나. Percent 는 claude.ai 가 준 그대로 (0~100, 넘을 수도 있음). ResetsAt 이 없으면 아직 시작 안 한 창
public sealed record UsageLimit(string Key, string Label, LimitKind Kind, double Percent, DateTimeOffset? ResetsAt)
{
    // 한도 창 길이: 세션 5시간, 나머지 7일
    public TimeSpan Window => Kind == LimitKind.Session ? TimeSpan.FromHours(5) : TimeSpan.FromDays(7);
}

// 추가 사용량 (월 한도를 정해 두고 한도를 넘겨 쓰는 것). 금액은 claude.ai 가 주는 최소 단위 (달러면 센트)
public sealed record ExtraUsage(bool Enabled, double? Percent, long? UsedMinor, long? LimitMinor, string Currency);

// 한 번 읽어 온 사용량 전부
public sealed record UsageSnapshot(IReadOnlyList<UsageLimit> Limits, ExtraUsage? Extra)
{
    public UsageLimit? Session => Limits.FirstOrDefault(l => l.Kind == LimitKind.Session);
    public UsageLimit? Weekly => Limits.FirstOrDefault(l => l.Kind == LimitKind.Weekly);
    public IEnumerable<UsageLimit> Models => Limits.Where(l => l.Kind == LimitKind.Model);
}

// claude.ai 조직 (개인 요금제도 조직 하나로 옴). Plan: "Max" / "Pro" / "Team" / "Enterprise" / null
public sealed record Organization(string Id, string Name, bool IsTeam, string? Plan);

// 읽기 실패 종류. 화면 문구와 다음 행동(다시 로그인할지, 기다렸다 다시 할지)이 갈림
public enum FetchErrorKind
{
    SignedOut,       // 로그인 만료 / 로그아웃됨 -> 다시 로그인
    Blocked,         // Cloudflare 확인 화면 -> 로그인 창을 한 번 열어 통과
    RateLimited,     // 너무 자주 물음 -> 잠깐 뒤 다시
    BadResponse,     // 모르는 모양 (claude.ai 가 바뀌었을 수 있음)
    Network,         // 인터넷 / 시간 초과
    NoOrganization,  // 채팅 쓰는 조직이 없음
}

public sealed class UsageFetchException(FetchErrorKind kind, string message) : Exception(message)
{
    public FetchErrorKind Kind { get; } = kind;
}
