using Avalonia.Controls;

namespace KshUsage.Services;

// 위젯이 쓰는 바깥 일 (점검 모드는 가짜로 바꿔 끼움: Snapshot.cs). WPF 판과 같은 모양
public interface IUsageSource
{
    // 로그인 창(웹 엔진)을 쓸 수 있는지. Mac·Windows 는 늘 있음 (Linux 는 WebKitGTK 가 깔려 있어야)
    bool Available { get; }
    Task<IReadOnlyList<Organization>> OrganizationsAsync(CancellationToken ct);
    // 사용량 + claude.ai 가 준 원문 (마지막 값 저장용)
    Task<(UsageSnapshot Snapshot, string Body)> UsageAsync(string organizationId, CancellationToken ct);
    // 로그인 창을 띄움. 로그인 쿠키가 생기면 true
    Task<bool> LoginAsync(Window? owner);
    Task UseSessionKeyAsync(string key);
    Task SignOutAsync();
}
