using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace StickyTodo.Services;

// v2.10 캐릭터 테마 + 다크 모드 (설정 화면, SettingsPanel)
//  - 캐릭터 테마: 쓰르라미 울 적에 5명(미온/레나/리카/하뉴/사토코) + 걸즈 밴드 크라이 5명(니나/모모카/스바루/토모/루파, v3.0).
//    그림(상단 바 얼굴, 달력 뒤 전신, SD, 아이콘)과 색이 같이 바뀜. 색은 사용자가 만든 캐릭터 컨셉 시트에서 뽑음
//  - 목록과 색은 KSH 세 앱이 같이 씀: Shared/KshThemes.cs (ThemePalette). v2.10 까지는 이 파일에 직접 적었음
//  - 다크 모드: 그림은 고른 캐릭터 그대로, 색만 v2.9까지의 원래 어두운 색 (웜 다크 + 앰버)
//  - 밝은 기본 모드는 따로 없음 (캐릭터 테마가 곧 밝은 모드)
// 바꾸는 방법: Application.Resources 의 "...Brush" 를 새 붓으로 갈아 끼움. XAML 은 전부 DynamicResource 라 바로 바뀜.
// 코드로 그리는 곳(달력 칸, 검색 결과 줄 등)은 Changed 이벤트에서 다시 그림 (MainWindow.OnThemeChanged)
public static class ThemeManager
{
    public const string DefaultKey = "mion";

    public static IReadOnlyList<CharacterTheme> All => ThemePalette.All;

    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; } = true;

    // 테마가 바뀐 뒤 (코드로 그린 화면 다시 그리기, 창/알림 영역 아이콘 바꾸기)
    public static event Action? Changed;

    // 모르는 이름(null 포함)이면 미온 (v2.10: All[0] = 미온)
    public static CharacterTheme Find(string? key)
        => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

    // 창 그림자 진하기: 어두운 바탕은 진하게, 밝은 바탕은 옅게 (밝은 바탕에 진한 그림자는 지저분해 보임)
    public static double WindowShadowOpacity => IsDark ? 0.38 : 0.2;

    public static void Apply(string? key, bool dark)
    {
        var theme = Find(key);
        var res = Application.Current.Resources;
        foreach (var (name, hex) in dark ? ThemePalette.DarkColors : theme.Colors)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            res[name + "Brush"] = brush;
        }

        // 그림 (XAML 에서 DynamicResource MascotHeadImage 등으로 씀)
        res["MascotHeadImage"] = Image(theme, "head-48.png");
        res["MascotSdImage"] = Image(theme, "sd-384.png");
        res["MascotFullImage"] = Image(theme, "full-760.png");

        // 그림 진하기. 다크는 원래 값 (달력 뒤 9%, 패널 SD 14%, 빈 날 SD 55%).
        // 밝은 바탕에선 같은 값이면 너무 흐려서 조금씩 올림
        res["BackdropOpacity"] = dark ? 0.09 : 0.12;
        res["PanelMascotOpacity"] = dark ? 0.14 : 0.2;
        res["EmptyMascotOpacity"] = dark ? 0.55 : 0.75;

        bool changed = Current != theme || IsDark != dark;
        Current = theme;
        IsDark = dark;
        KshVoice.Use(theme.Key, KshVoice.Enabled);   // v3.2: 말투도 캐릭터를 따라감 (켜고 끄기는 AppData.Voice)
        if (changed || !_applied) Changed?.Invoke();
        _applied = true;
    }

    private static bool _applied;

    // 색 이름 전체 (점검 모드: 캐릭터 테마마다 빠진 색이 없는지)
    public static IEnumerable<string> ColorNames => ThemePalette.ColorNames;

    public static Color ColorOf(CharacterTheme theme, bool dark, string name) => ThemePalette.ColorOf(theme, dark, name);

    public static Uri PackUri(CharacterTheme theme, string file) => ThemePalette.PackUri(theme, file);

    public static Uri IconUri(CharacterTheme theme) => ThemePalette.IconUri(theme);

    public static BitmapImage Image(CharacterTheme theme, string file) => ThemePalette.Image(theme, file);

    // 글자 대비 (WCAG). 점검 모드에서 테마마다 글자가 바탕에 묻히지 않는지 확인용
    public static double Contrast(Color a, Color b) => ThemePalette.Contrast(a, b);
}
