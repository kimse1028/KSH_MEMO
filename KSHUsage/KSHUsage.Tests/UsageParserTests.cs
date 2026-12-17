using KshUsage.Core;

namespace KshUsage.Tests;

public class UsageParserTests
{
    // 사용자 화면(2026-12-17 목 오후 2:56 KST)과 같은 값: 세션 17% 오후 6:40, 이번 주 69% 금 오전 2:00, Fable 77% (limits[] 로만 옴)
    public const string Sample = """
    {
      "five_hour": { "utilization": 17.0, "resets_at": "2026-12-17T09:40:00.412+00:00" },
      "seven_day": { "utilization": 69.0, "resets_at": "2026-12-17T17:00:00.412+00:00" },
      "seven_day_oauth_apps": null,
      "seven_day_opus": null,
      "seven_day_sonnet": { "utilization": 12.5, "resets_at": "2026-12-17T17:00:00+00:00" },
      "seven_day_fable": null,
      "extra_usage": { "is_enabled": false, "monthly_limit": null, "used_credits": null, "utilization": null, "currency": "usd" },
      "limits": [
        { "kind": "session", "percent": 17 },
        { "kind": "weekly_scoped", "percent": 77, "resets_at": "2026-12-17T17:00:00+00:00",
          "scope": { "model": { "display_name": "Fable" } } },
        { "kind": "weekly_scoped", "percent": 40, "resets_at": "2026-12-17T17:00:00+00:00",
          "scope": { "model": { "display_name": "Sonnet" } } },
        { "kind": "weekly_scoped", "percent": 3, "scope": { "model": { "display_name": "Haiku Next" } } },
        { "kind": "weekly_scoped", "percent": null, "scope": { "model": { "display_name": "Broken" } } }
      ]
    }
    """;

    [Fact]
    public void Reads_session_week_and_models()
    {
        var s = UsageParser.ParseUsage(Sample);
        Assert.Equal(17, s.Session!.Percent);
        Assert.Equal("현재 세션", s.Session.Label);
        Assert.Equal(new DateTimeOffset(2026, 12, 17, 9, 40, 0, 412, TimeSpan.Zero), s.Session.ResetsAt);
        Assert.Equal(69, s.Weekly!.Percent);

        var models = s.Models.ToList();
        // 알려진 순서(Fable, Opus, Sonnet ...) 다음 모르는 모델. 예전 칸(seven_day_sonnet 12.5)이 limits[] (40) 보다 먼저
        Assert.Equal(new[] { "Fable", "Sonnet", "Haiku Next" }, models.Select(m => m.Label));
        Assert.Equal(77, models[0].Percent);
        Assert.Equal(12.5, models[1].Percent);
        Assert.Null(models[2].ResetsAt);
        Assert.Equal("seven_day_haiku_next", models[2].Key);

        Assert.NotNull(s.Extra);
        Assert.False(s.Extra!.Enabled);
        Assert.Equal("USD", s.Extra.Currency);
    }

    [Fact]
    public void Extra_usage_percent_from_amounts()
    {
        var s = UsageParser.ParseUsage("""
        { "five_hour": { "utilization": 0, "resets_at": null },
          "extra_usage": { "is_enabled": true, "monthly_limit": 5000, "used_credits": 1250, "currency": "EUR" } }
        """);
        Assert.Null(s.Session!.ResetsAt);
        Assert.Null(s.Weekly);
        Assert.True(s.Extra!.Enabled);
        Assert.Equal(25, s.Extra.Percent);
        Assert.Equal("€12.50", KoreanFormat.Money(s.Extra.UsedMinor!.Value, s.Extra.Currency));
    }

    [Theory]
    [InlineData("<!DOCTYPE html><html><title>Just a moment...</title>", null, FetchErrorKind.Blocked)]
    [InlineData("<html><body>login</body></html>", 200, FetchErrorKind.Blocked)]
    [InlineData("{\"type\":\"error\",\"error\":{\"type\":\"permission_error\",\"message\":\"Invalid authorization\"}}", 403, FetchErrorKind.SignedOut)]
    [InlineData("{\"type\":\"error\",\"error\":{\"type\":\"account_session_invalid\",\"message\":\"x\"}}", null, FetchErrorKind.SignedOut)]
    [InlineData("{\"type\":\"error\",\"error\":{\"type\":\"rate_limit_error\",\"message\":\"x\"}}", 200, FetchErrorKind.RateLimited)]
    [InlineData("Too Many Requests", 429, FetchErrorKind.RateLimited)]
    [InlineData("", 401, FetchErrorKind.SignedOut)]
    [InlineData("", 200, FetchErrorKind.BadResponse)]
    [InlineData("{\"detail\": [1,2", 200, FetchErrorKind.BadResponse)]
    [InlineData("{\"type\":\"error\",\"error\":{\"type\":\"not_found_error\",\"message\":\"Not found\"}}", 404, FetchErrorKind.BadResponse)]
    public void Classifies_failures(string body, int? status, FetchErrorKind kind)
    {
        var ex = Assert.Throws<UsageFetchException>(() => UsageParser.ParseUsage(body, status));
        Assert.Equal(kind, ex.Kind);
    }

    [Fact]
    public void Ignores_text_around_json()
    {
        // 브라우저 JSON 보기에 붙는 글자 (예: "Pretty-print" 확인란)
        var s = UsageParser.ParseUsage("Pretty-print\n{\"five_hour\":{\"utilization\":\"42.4\",\"resets_at\":\"2026-12-17T09:40:00Z\"}}");
        Assert.Equal(42.4, s.Session!.Percent, 3);
    }

    [Fact]
    public void Wrong_shape_is_bad_response()
    {
        var ex = Assert.Throws<UsageFetchException>(() => UsageParser.ParseUsage("[1,2,3]"));
        Assert.Equal(FetchErrorKind.BadResponse, ex.Kind);
    }

    [Fact]
    public void Organizations_keep_chat_only_and_pick_personal_paid()
    {
        var orgs = UsageParser.ParseOrganizations("""
        [
          { "uuid": "api-1", "name": "API only", "capabilities": ["api"] },
          { "uuid": "team-1", "name": "Acme", "capabilities": ["chat", "claude_pro"], "raven_type": "team" },
          { "uuid": "me-1", "name": "Me", "capabilities": ["chat", "claude_max"] },
          { "id": "free-1", "name": "Free", "capabilities": ["chat"] }
        ]
        """);
        Assert.Equal(new[] { "team-1", "me-1", "free-1" }, orgs.Select(o => o.Id));
        Assert.Equal("Team", orgs[0].Plan);
        Assert.Equal("Max", orgs[1].Plan);
        Assert.Null(orgs[2].Plan);
        Assert.Equal("me-1", UsageParser.PickDefault(orgs, null)!.Id);
        Assert.Equal("team-1", UsageParser.PickDefault(orgs, "team-1")!.Id);
        Assert.Equal("me-1", UsageParser.PickDefault(orgs, "gone")!.Id);
        Assert.Null(UsageParser.PickDefault(Array.Empty<Organization>(), null));
    }

    [Fact]
    public void Organizations_error_is_signed_out()
    {
        var ex = Assert.Throws<UsageFetchException>(() => UsageParser.ParseOrganizations("{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\"}}", 401));
        Assert.Equal(FetchErrorKind.SignedOut, ex.Kind);
    }

    [Theory]
    [InlineData("Fable", "fable")]
    [InlineData("Claude Design", "claude_design")]
    [InlineData("  OAuth -- Apps ", "oauth_apps")]
    public void Model_key_like_original(string name, string key) => Assert.Equal(key, UsageParser.ModelKey(name));

    [Fact]
    public void Usage_url_escapes_id() => Assert.Equal("https://claude.ai/api/organizations/a%2Fb/usage", UsageParser.UsageUrl("a/b"));
}
