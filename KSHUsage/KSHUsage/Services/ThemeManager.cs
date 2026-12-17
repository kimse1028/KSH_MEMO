using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KshUsage.Services;

// KSH Usage 테마 (캐릭터 10명 + 다크 모드). 목록·색·그림은 KSH 앱 공용 Shared/KshThemes.cs.
// 기본 캐릭터 레나 (사용자 지정 2026-12-17. Note = 미온, Source = 하뉴, Client = 니나)
public static class ThemeManager
{
    public const string DefaultKey = "rena";

    public static IReadOnlyList<CharacterTheme> All => ThemePalette.All;
    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    public static CharacterTheme Find(string? key) => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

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
        // 사용량 막대 평소 색: 밝은 테마는 캐릭터 강조색, 다크는 강조색(앰버)이 주의 노랑과 같아서 흐린 베이지 (CI 캡처 07-dark 에서 41% 가 81% 와 같은 색이었음)
        res["UsageBarBrush"] = res[dark ? "SecondaryBrush" : "AccentBrush"];

        res["MascotHeadImage"] = Image(theme, "head-48.png");
        res["MascotSdImage"] = Image(theme, "sd-384.png");
        res["MascotProfileImage"] = Image(theme, "profile-144.png");
        // 위젯 오른쪽 아래 SD: 글자를 가리지 않게 아주 옅게 (Client 카드 0.12 와 비슷)
        res["WatermarkOpacity"] = dark ? 0.09 : 0.13;
        res["ShadowOpacity"] = dark ? 0.42 : 0.16;

        bool changed = Current != theme || IsDark != dark || !_applied;
        Current = theme;
        IsDark = dark;
        _applied = true;
        KshVoice.Use(theme.Key, KshVoice.Enabled);   // 3.2: 말투도 캐릭터를 따라감 (켜고 끄기는 설정 Voice)
        if (changed) Changed?.Invoke();
    }

    private static bool _applied;

    public static BitmapImage Image(CharacterTheme theme, string file) => ThemePalette.Image(theme, file);
    public static Uri IconUri(CharacterTheme theme) => ThemePalette.IconUri(theme);
}
