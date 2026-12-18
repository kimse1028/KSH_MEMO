using Avalonia;
using Avalonia.Media.Imaging;

namespace KshUsage.Services;

// KSH Usage 테마 (캐릭터 10명 + 다크 모드). 목록·색·그림은 KSH 앱 공용 Shared/KshThemes.cs, 넣는 일은 Shared/Avalonia/KshUi.cs.
// 기본 캐릭터 레나 (Note = 미온, Source = 하뉴, Client = 니나). WPF 판 KSHUsage/Services/ThemeManager.cs 와 같은 규칙
public static class ThemeManager
{
    public const string DefaultKey = "rena";

    public static IReadOnlyList<CharacterTheme> All => ThemePalette.All;
    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; }

    public static event Action? Changed;

    public static CharacterTheme Find(string? key) => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

    private static bool _applied;

    public static void Apply(string? key, bool dark)
    {
        var theme = Find(key);
        var app = Application.Current!;
        KshUi.Apply(app, theme, dark);
        var res = app.Resources;
        // 사용량 막대 평소 색: 밝은 테마는 캐릭터 강조색, 다크는 흐린 베이지 (다크 강조색 앰버가 주의 노랑과 같아서)
        res["UsageBarBrush"] = res[dark ? "SecondaryBrush" : "AccentBrush"];
        // 위젯 오른쪽 아래 SD: 글자를 가리지 않게 아주 옅게
        res["WatermarkOpacity"] = dark ? 0.09 : 0.13;

        bool changed = Current != theme || IsDark != dark || !_applied;
        Current = theme;
        IsDark = dark;
        _applied = true;
        KshVoice.Use(theme.Key, KshVoice.Enabled);
        if (changed) Changed?.Invoke();
    }

    public static Bitmap Image(CharacterTheme theme, string file) => ThemePalette.Image(theme, file);
}
