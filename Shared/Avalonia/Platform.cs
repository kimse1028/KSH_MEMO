using Avalonia.Input;
using Avalonia.Media;

namespace Ksh.Ui;

// 운영체제마다 다른 것 한 곳에 (v3.4 Mac 판)
//  - 단축키: Windows/Linux = Ctrl, Mac = ⌘(Command). 툴팁·메뉴 글자도 따라감 ("Ctrl+F" / "⌘F")
//  - 아이콘 자리 이름: Windows "알림 영역", Mac "메뉴 막대"
//  - 글꼴: Windows Segoe UI + 맑은 고딕(WPF 판과 같음), Mac Apple SD Gothic Neo (Mac 한글 기본 글꼴)
public static class Platform
{
    // 점검 모드에서 Mac 화면을 Linux 에서 미리 볼 때 바꿈 (--mac)
    public static bool IsMac { get; set; } = OperatingSystem.IsMacOS();
    public static bool IsWindows => !IsMac && OperatingSystem.IsWindows();

    public static KeyModifiers Command => IsMac ? KeyModifiers.Meta : KeyModifiers.Control;

    // 툴팁·메뉴에 보이는 단축키 글자. key = "F", "N", ",", "Z" ...
    public static string Shortcut(string key) => IsMac ? "⌘" + key : "Ctrl+" + key;

    public static string TrayPlace => IsMac ? "메뉴 막대" : "알림 영역";

    public static FontFamily UiFont => new(IsMac
        ? "Apple SD Gothic Neo, Helvetica Neue, $Default"
        : OperatingSystem.IsWindows()
            ? "Segoe UI Variable Text, Segoe UI, Malgun Gothic, $Default"
            : "Noto Sans CJK KR, Noto Sans KR, NanumGothic, $Default");

    // 고정폭 (diff, 해시, 세션 키). 한글은 각 운영체제 한글 글꼴로 대체
    public static FontFamily MonoFont => new(IsMac
        ? "SF Mono, Menlo, DejaVu Sans Mono, Apple SD Gothic Neo, $Default"   // DejaVu 는 Linux 컨테이너에서 Mac 모양 미리보기용 (Mac 엔 없음)
        : OperatingSystem.IsWindows()
            ? "Cascadia Mono, Consolas, D2Coding, Malgun Gothic, $Default"
            : "DejaVu Sans Mono, Noto Sans Mono CJK KR, Noto Sans CJK KR, $Default");

    // 공용 대사표(Shared/Voice) 글자 중 Windows 이름을 Mac 이름으로 ("알림 영역" -> "메뉴 막대", "작업표시줄" -> "Dock")
    public static string Words(string text)
        => IsMac ? text.Replace("알림 영역", "메뉴 막대").Replace("작업표시줄", "Dock") : text;

    // v3.5: Mac 에서 Windows 이름이 섞인 안내 글 고치기 (KshVoice.Filter 로 대사표 전체에 씀)
    //   Git for Windows -> Git, git.exe -> git, 이 PC/PC 에 -> 이 Mac/Mac 에, 탐색기 -> Finder, Ctrl+ -> ⌘
    public static string MacWords(string text)
    {
        if (!IsMac) return text;
        return Words(text)
            .Replace("Git for Windows 를", "Git 을").Replace("Git for Windows 만", "Git 만").Replace("Git for Windows", "Git")
            .Replace("git.exe 를", "git 을").Replace("git.exe", "git")
            .Replace("이 PC", "이 Mac").Replace("내 PC", "내 Mac").Replace("PC 에", "Mac 에").Replace("PC 의", "Mac 의").Replace("PC 로", "Mac 으로")
            .Replace("탐색기", "Finder").Replace("Ctrl+Shift+", "⇧⌘").Replace("Ctrl+", "⌘").Replace("Ctrl + ", "⌘");
    }
}
