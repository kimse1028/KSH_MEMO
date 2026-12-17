using System.Globalization;
using System.Text.Json;

namespace KshUsage.Core;

// claude.ai 내부 주소가 돌려주는 글자를 읽음 (공식 API 가 아니라 모양이 바뀔 수 있음: 모르는 값은 건너뜀)
//   GET https://claude.ai/api/organizations              -> 조직 목록
//   GET https://claude.ai/api/organizations/{id}/usage   -> five_hour / seven_day / seven_day_<모델> / limits[] / extra_usage
// 모양은 원본 claude-usage-widget (MIT, Slavomir Durej) 1.7.7 의 main.js, normalize-usage-limits.js 를 보고 맞춤
public static class UsageParser
{
    public const string Origin = "https://claude.ai";
    public static string OrganizationsUrl => Origin + "/api/organizations";
    public static string UsageUrl(string organizationId) => $"{Origin}/api/organizations/{Uri.EscapeDataString(organizationId)}/usage";

    // 모델별 주간 한도: 알려진 이름은 보기 좋게, 순서도 이대로 (모르는 모델은 뒤에 이름 그대로)
    private static readonly (string Key, string Label)[] KnownModels =
    {
        ("fable", "Fable"),
        ("opus", "Opus"),
        ("sonnet", "Sonnet"),
        ("cowork", "Cowork"),
        ("omelette", "Design"),
        ("oauth_apps", "OAuth 앱"),
    };

    private static readonly string[] RateLimitSigns = { "rate limit", "too many requests", "\"status\":429", "\"status\": 429" };
    private static readonly string[] BlockedSigns = { "Just a moment", "Enable JavaScript and cookies to continue", "cf-challenge", "challenge-platform" };

    // 브라우저가 받은 글자(+ HTTP 상태) -> JSON. 실패는 종류를 나눠 UsageFetchException 으로
    public static JsonDocument ParseBody(string? body, int? status = null)
    {
        var text = (body ?? "").Trim();
        var lower = text.ToLowerInvariant();
        if (status == 429 || RateLimitSigns.Any(lower.Contains))
            throw new UsageFetchException(FetchErrorKind.RateLimited, "잠깐 너무 자주 물어봄");
        if (BlockedSigns.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase)))
            throw new UsageFetchException(FetchErrorKind.Blocked, "claude.ai 보안 확인 화면에 막힘");
        if (text.Length == 0)
            throw new UsageFetchException(status is 401 or 403 ? FetchErrorKind.SignedOut : FetchErrorKind.BadResponse, "빈 응답");

        var doc = TryParse(text) ?? TryParse(Inner(text));
        if (doc == null)
        {
            if (status is 401 or 403) throw new UsageFetchException(FetchErrorKind.SignedOut, "로그인이 필요함");
            if (text.StartsWith('<')) throw new UsageFetchException(FetchErrorKind.Blocked, "JSON 대신 웹 페이지가 옴");
            throw new UsageFetchException(FetchErrorKind.BadResponse, "알 수 없는 응답: " + Short(text));
        }

        // {"type":"error","error":{"type":"permission_error","message":"..."}}
        if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var error))
        {
            string type = "", message = "";
            if (error.ValueKind == JsonValueKind.Object)
            {
                type = Str(error, "type") ?? "";
                message = Str(error, "message") ?? "";
            }
            else if (error.ValueKind == JsonValueKind.String)
            {
                message = error.GetString() ?? "";
            }
            doc.Dispose();
            if (type.Contains("rate_limit", StringComparison.OrdinalIgnoreCase))
                throw new UsageFetchException(FetchErrorKind.RateLimited, "잠깐 너무 자주 물어봄");
            if (status is 401 or 403 || type is "authentication_error" or "permission_error" or "account_session_invalid")
                throw new UsageFetchException(FetchErrorKind.SignedOut, "로그인이 필요함");
            throw new UsageFetchException(FetchErrorKind.BadResponse, Short(message.Length > 0 ? message : type));
        }
        if (status is 401 or 403)
        {
            doc.Dispose();
            throw new UsageFetchException(FetchErrorKind.SignedOut, "로그인이 필요함");
        }
        return doc;
    }

    public static UsageSnapshot ParseUsage(string body, int? status = null)
    {
        using var doc = ParseBody(body, status);
        return ParseUsage(doc.RootElement);
    }

    public static UsageSnapshot ParseUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new UsageFetchException(FetchErrorKind.BadResponse, "사용량 모양이 다름");

        var limits = new List<UsageLimit>();
        if (Window(root, "five_hour") is { } session)
            limits.Add(new UsageLimit("five_hour", "현재 세션", LimitKind.Session, session.Percent, session.ResetsAt));
        if (Window(root, "seven_day") is { } week)
            limits.Add(new UsageLimit("seven_day", "이번 주", LimitKind.Weekly, week.Percent, week.ResetsAt));

        // 모델별: 예전 방식 seven_day_<모델> 칸 + 새 방식 limits[] (kind = weekly_scoped). 같은 모델은 한 번만
        var models = new Dictionary<string, UsageLimit>();
        foreach (var prop in root.EnumerateObject())
        {
            if (!prop.Name.StartsWith("seven_day_", StringComparison.Ordinal)) continue;
            var key = prop.Name["seven_day_".Length..];
            if (Window(root, prop.Name) is { } w)
                models[key] = new UsageLimit(prop.Name, ModelLabel(key, null), LimitKind.Model, w.Percent, w.ResetsAt);
        }
        if (root.TryGetProperty("limits", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var limit in list.EnumerateArray())
            {
                if (limit.ValueKind != JsonValueKind.Object || Str(limit, "kind") != "weekly_scoped") continue;
                if (Num(limit, "percent") is not double percent) continue;
                string? name = null;
                if (limit.TryGetProperty("scope", out var scope) && scope.ValueKind == JsonValueKind.Object
                    && scope.TryGetProperty("model", out var model) && model.ValueKind == JsonValueKind.Object)
                    name = Str(model, "display_name");
                if (string.IsNullOrWhiteSpace(name)) continue;
                var key = ModelKey(name);
                if (models.ContainsKey(key)) continue;   // 예전 칸에 이미 있으면 그걸 씀 (원본과 같은 규칙)
                models[key] = new UsageLimit("seven_day_" + key, ModelLabel(key, name), LimitKind.Model, percent, Time(limit, "resets_at"));
            }
        }
        limits.AddRange(models
            .OrderBy(m => Array.FindIndex(KnownModels, k => k.Key == m.Key) is var i && i >= 0 ? i : KnownModels.Length)
            .ThenBy(m => m.Value.Label, StringComparer.OrdinalIgnoreCase)
            .Select(m => m.Value));

        return new UsageSnapshot(limits, Extra(root));
    }

    // "Fable" -> "fable", "Claude Design" -> "claude_design" (원본 scopedFieldKey 와 같음)
    public static string ModelKey(string displayName)
    {
        var chars = displayName.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) ? c : '_');
        var key = new string(chars.ToArray());
        while (key.Contains("__")) key = key.Replace("__", "_");
        return key.Trim('_');
    }

    private static string ModelLabel(string key, string? displayName)
    {
        foreach (var (k, label) in KnownModels)
            if (k == key) return label;
        if (!string.IsNullOrWhiteSpace(displayName)) return displayName.Trim();
        var words = key.Split('_', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(w => char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static (double Percent, DateTimeOffset? ResetsAt)? Window(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var w) || w.ValueKind != JsonValueKind.Object) return null;
        if (Num(w, "utilization") is not double percent) return null;
        return (percent, Time(w, "resets_at"));
    }

    private static ExtraUsage? Extra(JsonElement root)
    {
        if (!root.TryGetProperty("extra_usage", out var e) || e.ValueKind != JsonValueKind.Object) return null;
        bool enabled = e.TryGetProperty("is_enabled", out var en) && en.ValueKind == JsonValueKind.True;
        long? limit = Whole(e, "monthly_limit");
        long? used = Whole(e, "used_credits");
        double? percent = Num(e, "utilization");
        if (percent == null && limit is > 0 && used != null) percent = used.Value * 100.0 / limit.Value;
        var currency = (Str(e, "currency") ?? "USD").ToUpperInvariant();
        return new ExtraUsage(enabled, percent, used, limit, currency);
    }

    // ---------- 조직 ----------

    public static IReadOnlyList<Organization> ParseOrganizations(string body, int? status = null)
    {
        using var doc = ParseBody(body, status);
        return ParseOrganizations(doc.RootElement);
    }

    // 채팅을 쓰는 조직만 (API 전용 조직은 사용량이 없음)
    public static IReadOnlyList<Organization> ParseOrganizations(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
            throw new UsageFetchException(FetchErrorKind.BadResponse, "조직 목록 모양이 다름");
        var result = new List<Organization>();
        foreach (var org in root.EnumerateArray())
        {
            if (org.ValueKind != JsonValueKind.Object) continue;
            var id = Str(org, "uuid") ?? Str(org, "id");
            if (string.IsNullOrEmpty(id)) continue;
            var caps = org.TryGetProperty("capabilities", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
                : null;
            if (caps != null && !caps.Contains("chat")) continue;
            var raven = Str(org, "raven_type");
            bool team = raven is "team" or "enterprise";
            string? plan = raven == "enterprise" ? "Enterprise"
                : team ? "Team"
                : caps?.Contains("claude_max") == true ? "Max"
                : caps?.Contains("claude_pro") == true ? "Pro"
                : null;
            result.Add(new Organization(id, Str(org, "name") ?? "", team, plan));
        }
        return result;
    }

    // 기본 조직: 전에 고른 것 > 개인 유료 요금제(Max/Pro) > 팀 > 첫 번째
    public static Organization? PickDefault(IReadOnlyList<Organization> orgs, string? savedId)
    {
        if (orgs.Count == 0) return null;
        return orgs.FirstOrDefault(o => o.Id == savedId)
               ?? orgs.FirstOrDefault(o => !o.IsTeam && o.Plan != null)
               ?? orgs.FirstOrDefault(o => o.IsTeam)
               ?? orgs[0];
    }

    // ---------- 도움 ----------

    private static JsonDocument? TryParse(string text)
    {
        try { return JsonDocument.Parse(text); }
        catch (JsonException) { return null; }
    }

    // 브라우저가 JSON 앞뒤에 다른 글자(예: 보기 좋게 버튼)를 붙였으면 { } / [ ] 사이만
    private static string Inner(string text)
    {
        int start = text.IndexOfAny(new[] { '{', '[' });
        if (start < 0) return text;
        char close = text[start] == '{' ? '}' : ']';
        int end = text.LastIndexOf(close);
        return end > start ? text[start..(end + 1)] : text;
    }

    private static string? Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Num(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number) return v.GetDouble();
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        return null;
    }

    private static long? Whole(JsonElement e, string name) => Num(e, name) is double d ? (long)Math.Round(d) : null;

    private static DateTimeOffset? Time(JsonElement e, string name)
        => Str(e, name) is { } s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : null;

    private static string Short(string text)
    {
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length > 80 ? text[..80] + "…" : text;
    }
}
