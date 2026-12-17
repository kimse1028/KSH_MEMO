using System.IO;
using System.Text.Json;

namespace KshClient.Services;

// Note / Source 가 지금 쓰는 테마 읽기 (앱 저장 파일은 읽기만 함, 바꿀 땐 편지: Shared/ThemeRequest.cs)
//  - Note: %LocalAppData%\StickyTodo\data.json 의 Theme, DarkMode
//  - Source: %LocalAppData%\HinamizawaGit\settings.json 의 Theme, DarkMode
// 앱이 아직 안 읽어 간 편지가 있으면 그게 곧 적용될 값이라 그걸 보여줌 (Pending = true)
public sealed record AppTheme(CharacterTheme Theme, bool Dark, bool Pending);

public static class AppThemes
{
    public static Func<Product, AppTheme> Read { get; set; } = ReadFromDisk;

    public static AppTheme ReadFromDisk(Product product)
    {
        if (ThemeRequest.Peek(product.ThemeApp) is { } letter)
            return new AppTheme(ThemePalette.TryFind(letter.Theme) ?? Saved(product).Theme, letter.DarkMode, true);
        return Saved(product);
    }

    private static AppTheme Saved(Product product)
    {
        string? key = null;
        bool dark = false;
        try
        {
            if (File.Exists(product.SettingsPath))
            {
                using var stream = new FileStream(product.SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var doc = JsonDocument.Parse(stream);
                if (doc.RootElement.TryGetProperty("Theme", out var t) && t.ValueKind == JsonValueKind.String) key = t.GetString();
                if (doc.RootElement.TryGetProperty("DarkMode", out var d) && d.ValueKind is JsonValueKind.True or JsonValueKind.False) dark = d.GetBoolean();
            }
        }
        catch
        {
            // 앱이 쓰는 중이거나 깨졌으면 기본값
        }
        return new AppTheme(ThemePalette.TryFind(key) ?? ThemePalette.TryFind(product.DefaultTheme)!, dark, false);
    }

    public static void Write(Product product, string theme, bool dark) => ThemeRequest.Write(product.ThemeApp, theme, dark);
}
