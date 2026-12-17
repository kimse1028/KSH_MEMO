using System.Globalization;
using System.Reflection;

namespace HinamizawaGit.Services;

// 지금 실행 중인 프로그램 버전 (노트 앱 AppInfo 와 같은 방식)
public static class AppInfo
{
    // v3.0: KSH Source (KSH Note, KSH Client 와 같은 이름 줄). 원래 값: "Hinamizawa Git"
    public const string Name = "KSH Source";

    public static string Version { get; }
    public static string Commit { get; }
    public static DateTime? BuiltAt { get; }
    public static string ExePath { get; } = Environment.ProcessPath ?? "";

    static AppInfo()
    {
        var asm = typeof(AppInfo).Assembly;
        var info = asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
        int plus = info.IndexOf('+');
        Version = plus >= 0 ? info[..plus] : (info.Length > 0 ? info : "?");
        var sha = plus >= 0 ? info[(plus + 1)..] : "";
        Commit = sha.Length > 7 ? sha[..7] : sha;

        var built = asm.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "BuildTime")?.Value;
        if (DateTime.TryParseExact(built, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
            BuiltAt = utc.ToLocalTime();
    }

    public static string BuildLine
    {
        get
        {
            var parts = new List<string>();
            if (Commit.Length > 0) parts.Add("Commit " + Commit);
            if (BuiltAt is DateTime t) parts.Add("빌드 " + t.ToString("M월 d일 HH:mm", CultureInfo.GetCultureInfo("ko-KR")));
            return parts.Count > 0 ? string.Join(" · ", parts) : "빌드 정보 없음";
        }
    }

    public static string OneLine => $"{Name} {Version} | {BuildLine} | {ExePath}";
}
