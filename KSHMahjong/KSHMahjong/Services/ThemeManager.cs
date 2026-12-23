using Avalonia;

namespace KshMahjong.Services;

// 캐릭터 테마 (목록·색은 공용 Shared/KshThemes.cs, 넣는 일은 Shared/Avalonia/KshUi.cs)
// 기본 캐릭터 사토코 = 부활동 게임에서 함정과 수읽기 담당 (Note = 미온, Source = 하뉴, Usage = 레나, Client = 니나)
public static class ThemeManager
{
    public const string DefaultKey = "satoko";

    public static CharacterTheme Current { get; private set; } = Find(DefaultKey);
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static CharacterTheme Find(string? key) => ThemePalette.TryFind(key) ?? ThemePalette.TryFind(DefaultKey)!;

    public static void Apply(string? key, bool dark)
    {
        Current = Find(key);
        IsDark = dark;
        KshUi.Apply(Application.Current!, Current, dark);
        Application.Current!.Resources["SdOpacity"] = dark ? 0.92 : 1.0;
        KshVoice.Use(Current.Key, KshVoice.Enabled);
        Changed?.Invoke();
    }
}
