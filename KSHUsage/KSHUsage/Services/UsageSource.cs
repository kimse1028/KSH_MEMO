using System.Windows;

namespace KshUsage.Services;

// 위젯이 쓰는 바깥 일 (점검 모드는 가짜로 바꿔 끼움: Snapshot.cs)
public interface IUsageSource
{
    // WebView2 런타임이 없으면 false (로그인도 읽기도 못 함 -> 설치 안내)
    bool Available { get; }
    Task<IReadOnlyList<Organization>> OrganizationsAsync(CancellationToken ct);
    // 사용량 + claude.ai 가 준 원문 (마지막 값 저장용)
    Task<(UsageSnapshot Snapshot, string Body)> UsageAsync(string organizationId, CancellationToken ct);
    // 로그인 창을 띄움. 로그인 쿠키가 생기면 true
    Task<bool> LoginAsync(Window? owner);
    Task UseSessionKeyAsync(string key);
    Task SignOutAsync();
}

// 진짜: claude.ai (보이지 않는 WebView2 + 로그인 창)
public sealed class ClaudeSource : IUsageSource
{
    public bool Available => ClaudeWeb.RuntimeVersion() != null;

    public async Task<IReadOnlyList<Organization>> OrganizationsAsync(CancellationToken ct)
    {
        var (body, status) = await ClaudeWeb.GetTextAsync(UsageParser.OrganizationsUrl, ct);
        return UsageParser.ParseOrganizations(body, status);
    }

    public async Task<(UsageSnapshot Snapshot, string Body)> UsageAsync(string organizationId, CancellationToken ct)
    {
        var (body, status) = await ClaudeWeb.GetTextAsync(UsageParser.UsageUrl(organizationId), ct);
        return (UsageParser.ParseUsage(body, status), body);
    }

    public Task<bool> LoginAsync(Window? owner) => LoginWindow.RunAsync(owner);

    public Task UseSessionKeyAsync(string key) => ClaudeWeb.UseSessionKeyAsync(key);

    public Task SignOutAsync() => ClaudeWeb.SignOutAsync();
}
