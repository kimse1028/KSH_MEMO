using System.Globalization;
using System.Reflection;

namespace StickyTodo.Services;

// 지금 실행 중인 프로그램이 어느 버전인지. 상단 바 마스코트 얼굴에 마우스를 올리면 보임 (v2.3)
//  - 버전: csproj 의 <Version>. 태그(v1.2.3)로 배포할 땐 Actions가 태그 번호로 덮어씀
//  - 커밋: .NET SDK가 git 커밋 해시를 InformationalVersion 뒤에 "+해시"로 자동으로 붙임 (git 폴더에서 빌드할 때만)
//  - 빌드 시각: csproj 에서 AssemblyMetadata("BuildTime", UTC) 로 넣음 -> 내 PC 시간으로 바꿔 보여줌
//  - 실행 위치: 설치본(AppData\Local\Programs)인지 VS 빌드(bin\Debug)인지 구분용
public static class AppInfo
{
    // 앱 이름 (v2.8.1). 창 제목, 알림 영역, 버전 툴팁에 씀. v2.8까지: StickyTodo
    // 실행 파일(StickyTodo.exe), 저장 폴더(%LocalAppData%\StickyTodo), 코드 이름은 그대로 둠
    // (기존 할 일 데이터, 작업표시줄 고정, 자동 실행이 그대로 이어지게)
    // v2.10.1: Hinamizawa Note (캐릭터가 5명이 돼서 마을 이름으로). v2.8.1~2.10.0: "Mion's Note", v2.8까지 "StickyTodo"
    // v3.0: KSH Note (KSH Source, KSH Client 와 같은 이름 줄). 원래 값: "Hinamizawa Note"
    public const string Name = "KSH Note";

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

    // "커밋 7caedf2 · 빌드 12월 11일 18:20"
    public static string BuildLine
    {
        get
        {
            var parts = new List<string>();
            if (Commit.Length > 0) parts.Add("커밋 " + Commit);
            if (BuiltAt is DateTime t) parts.Add("빌드 " + t.ToString("M월 d일 HH:mm", CultureInfo.GetCultureInfo("ko-KR")));
            return parts.Count > 0 ? string.Join(" · ", parts) : "빌드 정보 없음";
        }
    }

    // 점검 모드 기록용 한 줄
    public static string OneLine => $"{Name} {Version} | {BuildLine} | {ExePath}";
}
