using System.Text.Json;

namespace KshMahjong.Services;

// 설정: %LocalAppData%\KSHMahjong\settings.json (Mac: ~/Library/Application Support/KSHMahjong)
//  - Theme, DarkMode: KSH Client 가 이 두 값을 읽어 카드에 보여줌 (이름 바꾸지 말 것, KSHClient/Services/AppThemes.cs)
//  - 훈련 기록은 옆의 progress.json (Services/Records.cs)
public sealed class Settings
{
    public string? Theme { get; set; }
    public bool DarkMode { get; set; }
    public bool Voice { get; set; } = true;
    public int Seconds { get; set; } = DefaultSeconds;      // 한 문제 제한 시간. 0 = 없음

    public bool South { get; set; } = true;                 // 대국 길이: 반장전 / 동풍전
    public bool CoachAfter { get; set; }                    // 대국 훈수: 고른 뒤 보기 (아니면 바로 보기)
    public bool Strong { get; set; } = true;                // 대국 상대: 고수 = 훈수와 같은 AI (v3.12). 아니면 보통 = 원래 컴퓨터

    // 창을 마지막으로 둔 자리 (v3.11): 위치는 화면 픽셀, 크기는 논리 크기. null = 아직 (화면에 맞춰 엶)
    public WindowPlace? Place { get; set; }
    public sealed record WindowPlace(int X, int Y, double Width, double Height, bool Maximized);

    public static readonly int[] SecondChoices = { 5, 10, 20, 0 };
    public const int DefaultSeconds = 10;

    public static string FolderPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KSHMahjong");
    public static string FilePath => Path.Combine(FolderPath, "settings.json");
    public static Settings Current { get; private set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath)) Current = JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Json) ?? new Settings();
        }
        catch
        {
            Current = new Settings();
        }
        if (!SecondChoices.Contains(Current.Seconds)) Current.Seconds = DefaultSeconds;
    }

    public static void Save() => WriteFile(FilePath, JsonSerializer.Serialize(Current, Json));

    // 임시 파일에 쓰고 바꿔 끼움 -> 쓰다가 꺼져도 원래 파일은 그대로
    internal static void WriteFile(string path, string text)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            File.WriteAllText(path + ".tmp", text);
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch
        {
            // 저장 못 해도 계속 (다음에 다시)
        }
    }
}
