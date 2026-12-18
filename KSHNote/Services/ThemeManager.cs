using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace KSHNote.Services;

// 캐릭터 테마 + 다크 모드 (WPF 판 StickyTodo/Services/ThemeManager.cs 와 같은 규칙)
//  - 색 목록은 네 앱 공용 Shared/KshThemes.cs (ThemePalette)
//  - Application.Resources 의 "...Brush" 와 그림(MascotHeadImage ...)·진하기를 갈아 끼움. 화면은 전부 DynamicResource 라 바로 바뀜
//  - 코드로 그린 곳(달력 칸, 검색 결과)은 Changed 에서 다시 그림
public static class ThemeManager
{
    public const string DefaultKey = "mion";

    public static IReadOnlyList<CharacterTheme> All => ThemePalette.All;

    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; } = true;

    public static event Action? Changed;

    public static CharacterTheme Find(string? key)
        => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

    // 창 그림자 진하기: 어두운 바탕은 진하게, 밝은 바탕은 옅게
    public static double WindowShadowOpacity => IsDark ? 0.38 : 0.2;

    private static bool _applied;

    public static void Apply(string? key, bool dark)
    {
        var theme = Find(key);
        var app = Application.Current!;
        var res = app.Resources;
        foreach (var (name, hex) in dark ? ThemePalette.DarkColors : theme.Colors)
            res[name + "Brush"] = new ImmutableSolidColorBrush(Color.Parse(hex));

        // 입력칸 글자 선택 바탕 = 강조색 35%
        var accent = Color.Parse((dark ? ThemePalette.DarkColors : theme.Colors)["Accent"]);
        res["SelectionBrush"] = new ImmutableSolidColorBrush(Color.FromArgb(0x59, accent.R, accent.G, accent.B));

        res["MascotHeadImage"] = ThemePalette.Image(theme, "head-48.png");
        res["MascotSdImage"] = ThemePalette.Image(theme, "sd-384.png");
        res["MascotFullImage"] = ThemePalette.Image(theme, "full-760.png");

        res["BackdropOpacity"] = dark ? 0.09 : 0.12;
        res["PanelMascotOpacity"] = dark ? 0.14 : 0.2;
        res["EmptyMascotOpacity"] = dark ? 0.55 : 0.75;

        // Fluent 기본 컨트롤(입력칸 오른쪽 클릭 메뉴 등)도 밝기를 맞춤
        app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;

        bool changed = Current != theme || IsDark != dark;
        Current = theme;
        IsDark = dark;
        KshVoice.Use(theme.Key, KshVoice.Enabled);
        if (changed || !_applied) Changed?.Invoke();
        _applied = true;
    }

    public static IBrush Brush(string key)
        => Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var value) && value is IBrush b
            ? b : Brushes.Magenta;

    public static Color ColorOf(CharacterTheme theme, bool dark, string name) => ThemePalette.ColorOf(theme, dark, name);

    public static double Contrast(Color a, Color b) => ThemePalette.Contrast(a, b);
}
