using Avalonia;
using Avalonia.Media.Imaging;

namespace KshClient.Services;

// KSH Client 자기 테마 (캐릭터 10명 + 다크 모드). 목록·색·그림은 KSH 앱 공용 Shared/KshThemes.cs, 넣는 일은 Shared/Avalonia/KshUi.cs.
// 기본 캐릭터 니나 (Note = 미온, Source = 하뉴, Usage = 레나). WPF 판 KSHClient/Services/ThemeManager.cs 와 같은 규칙
public static class ThemeManager
{
    public const string DefaultKey = "nina";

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
        app.Resources["BackdropOpacity"] = dark ? 0.10 : 0.14;

        bool changed = Current != theme || IsDark != dark || !_applied;
        Current = theme;
        IsDark = dark;
        _applied = true;
        // v3.2: 말투도 같은 캐릭터로 (Shared/Voice)
        KshVoice.Use(theme.Key, KshVoice.Enabled);
        if (changed) Changed?.Invoke();
    }

    public static Bitmap Image(CharacterTheme theme, string file) => ThemePalette.Image(theme, file);
}
