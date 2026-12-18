using Avalonia.Input;
using Avalonia.Media;

namespace KSHNote.Services;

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

    // 공용 대사표(Shared/Voice) 글자 중 Windows 이름을 Mac 이름으로 ("알림 영역" -> "메뉴 막대", "작업표시줄" -> "Dock")
    public static string Words(string text)
        => IsMac ? text.Replace("알림 영역", "메뉴 막대").Replace("작업표시줄", "Dock") : text;
}
