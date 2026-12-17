using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KshClient.Services;

// KSH Client 자기 테마 (캐릭터 10명 + 다크 모드). 목록·색·그림은 세 앱 공용 Shared/KshThemes.cs.
// 기본 캐릭터 니나 (Note = 미온, Source = 하뉴)
public static class ThemeManager
{
    public const string DefaultKey = "nina";

    public static IReadOnlyList<CharacterTheme> All => ThemePalette.All;
    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    public static CharacterTheme Find(string? key) => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

    public static double WindowShadowOpacity => IsDark ? 0.38 : 0.18;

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
        var scrim = new SolidColorBrush(Color.FromArgb((byte)(dark ? 110 : 64), 0, 0, 0));
        scrim.Freeze();
        res["ScrimBrush"] = scrim;

        res["MascotHeadImage"] = Image(theme, "head-48.png");
        res["MascotFullImage"] = Image(theme, "full-760.png");
        res["MascotSdImage"] = Image(theme, "sd-384.png");
        res["BackdropOpacity"] = dark ? 0.10 : 0.14;

        bool changed = Current != theme || IsDark != dark || !_applied;
        Current = theme;
        IsDark = dark;
        _applied = true;
        // v3.2: 말투도 같은 캐릭터로 (Shared/Voice)
        KshVoice.Use(theme.Key, KshVoice.Enabled);
        if (changed) Changed?.Invoke();
    }

    private static bool _applied;

    public static BitmapImage Image(CharacterTheme theme, string file) => ThemePalette.Image(theme, file);
    public static Color ColorOf(CharacterTheme theme, bool dark, string name) => ThemePalette.ColorOf(theme, dark, name);
}
