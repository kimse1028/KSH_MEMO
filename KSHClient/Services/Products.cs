using System.IO;

namespace KshClient.Services;

// 설치 화면에서 고르는 것 하나 (설치 파일의 [Tasks] 이름과 같아야 함: installer/StickyTodo.iss, HinamizawaGit/installer/HinamizawaGit.iss, KSHUsage/installer/KSHUsage.iss, KSHMahjong/installer/KSHMahjong.iss)
public sealed record InstallOption(string Task, string Title, string Description, bool Default);

// KSH Client 가 관리하는 앱 하나
//  - AppId: 앱별 설치 파일(Inno Setup)의 AppId. 설치 목록 레지스트리 키 이름이 "{AppId}_is1" 이라 이걸로 설치 여부/버전/위치를 읽음
//    Hinamizawa Note / Hinamizawa Git 때와 같은 값이라 예전 이름으로 깔린 것도 "설치됨 · 업데이트"로 보임
//  - AssetPrefix: 릴리스 파일 이름 앞부분 (KSHNote-Setup-3.0.0.exe)
//  - ExeName: 실행 파일 이름 (예전 이름 그대로: 작업표시줄 고정, 자동 실행이 이어지게)
//  - QuitSignal: 업데이트/제거 전에 앱을 저장하고 끄게 하는 신호 이름 (없으면 창 닫기)
public sealed record Product(
    string Key, string Name, string Tagline, string Features,
    string AppId, string AssetPrefix, string ExeName,
    string DefaultTheme, string ThemeApp, string SettingsPath, string DataNote,
    IReadOnlyList<InstallOption> Options, string? QuitSignal = null)
{
    public string ProcessName => Path.GetFileNameWithoutExtension(ExeName);
    public string SetupFileName(string version) => $"{AssetPrefix}-Setup-{version}.exe";
}

public static class Products
{
    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    public static readonly Product Note = new(
        "note", "KSH Note", "달력 위에 붙여 두는 할 일 메모",
        "달력 · 이어지는 할 일 · 검색 · 알림 영역",
        "6B1C2E7A-4D3F-4F7E-9A51-3C8E2B7D9F14", "KSHNote", "StickyTodo.exe",
        "mion", ThemeRequest.Note, Path.Combine(LocalAppData, "StickyTodo", "data.json"),
        "할 일 데이터는 지우지 않음. 다시 설치하면 그대로 보임",
        new[]
        {
            new InstallOption("desktopicon", "바탕화면 바로가기", "바탕화면에 KSH Note 아이콘", true),
            new InstallOption("startup", "Windows 시작할 때 실행", "켜 두면 알림 영역에서 바로 열 수 있음", true),
        },
        // 닫기(X)는 알림 영역으로 숨기기라서 창 닫기로는 안 꺼짐 -> 앱이 듣고 있는 종료 신호 (저장하고 꺼짐)
        QuitSignal: "StickyTodo.Quit");

    public static readonly Product Source = new(
        "source", "KSH Source", "SourceTree 같은 Git 앱",   // 원래 "SourceTree 처럼 쓰는 Git 클라이언트" (카드 세 장이 되면서 좁아져 잘림)
        "Pull · Push 미리보기 · 충돌 풀기 · PR",
        "2D9AAE10-9769-4C99-9F74-72457647571A", "KSHSource", "HinamizawaGit.exe",
        "hanyu", ThemeRequest.Source, Path.Combine(LocalAppData, "HinamizawaGit", "settings.json"),
        "설정과 저장소 폴더는 건드리지 않음",
        new[]
        {
            new InstallOption("desktopicon", "바탕화면 바로가기", "바탕화면에 KSH Source 아이콘", true),
            new InstallOption("explorer", "탐색기 폴더 우클릭 메뉴", "폴더를 오른쪽 클릭해서 'KSH Source 로 열기'", true),
        });

    // v3.1: KSH Usage (Claude 사용량 위젯). 닫기(X)는 알림 영역 숨기기라 Note 처럼 종료 신호로 끔
    public static readonly Product Usage = new(
        "usage", "KSH Usage", "Claude 사용량을 한눈에",
        "현재 세션 · 이번 주 · 모델별 한도 · 알림",
        "A681FCD2-A87A-4AE4-AF9F-71EF5D84D738", "KSHUsage", "KSHUsage.exe",
        "rena", ThemeRequest.Usage, Path.Combine(LocalAppData, "KSHUsage", "settings.json"),
        "설정과 claude.ai 로그인은 지우지 않음. 다시 설치하면 그대로 이어짐",
        new[]
        {
            new InstallOption("desktopicon", "바탕화면 바로가기", "바탕화면에 KSH Usage 아이콘", true),
            new InstallOption("startup", "Windows 시작할 때 실행", "켜 두면 로그인하자마자 사용량이 보임", true),
        },
        QuitSignal: "KSHUsage.Quit");

    // v3.6: KSH Mahjong (작혼 실력 훈련). 닫기(X)가 진짜 종료라 종료 신호 없이 창 닫기로 끔
    public static readonly Product Mahjong = new(
        "mahjong", "KSH Mahjong", "작혼 실력 훈련",
        "패 효율 · 수비 · 밀기와 접기 · 대국",   // v3.7 (원래 끝: 복습)
        "7E0B7C52-93A4-4C0D-8F2B-5D61C9E4A38F", "KSHMahjong", "KSHMahjong.exe",
        "satoko", ThemeRequest.Mahjong, Path.Combine(LocalAppData, "KSHMahjong", "settings.json"),
        "설정과 훈련 기록은 지우지 않음. 다시 설치하면 그대로 이어짐",
        new[]
        {
            new InstallOption("desktopicon", "바탕화면 바로가기", "바탕화면에 KSH Mahjong 아이콘", true),
        });

    // 원래 값: new[] { Note, Source } -> v3.1 new[] { Note, Source, Usage }
    public static readonly IReadOnlyList<Product> All = new[] { Note, Source, Usage, Mahjong };

    // 설치 폴더 이름 (Programs\KSH\<이것>): "KSH Note" -> "Note"
    public static string FolderName(Product product) => product.Name.StartsWith("KSH ") ? product.Name[4..] : product.Name;

    public static bool HasTask(Product product, string task) => product.Options.Any(o => o.Task == task);

    // Client 자기 자신 (업데이트 확인용)
    public const string ClientAppId = "23ADAF13-4FF8-4AB9-927B-30025B5E44CC";
    public const string ClientAssetPrefix = "KSHClient";
}
