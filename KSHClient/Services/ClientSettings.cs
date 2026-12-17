using System.IO;
using System.Text.Json;

namespace KshClient.Services;

// KSH Client 설정: %LocalAppData%\KSH\client.json (Client 자기 테마, 창 위치).
// Note / Source 테마는 여기가 아니라 각 앱 설정에 있음 (Client 는 편지로 부탁만 함, Shared/ThemeRequest.cs)
public sealed class ClientSettings
{
    public string? Theme { get; set; }
    public bool DarkMode { get; set; }
    // v3.2: 인사·오류·확인 글을 캐릭터 말투로 (끄면 v3.1 글 그대로)
    public bool Voice { get; set; } = true;
    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }

    public static string FolderPath { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KSH");

    private static string FilePath => Path.Combine(FolderPath, "client.json");

    public static ClientSettings Current { get; private set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Current = JsonSerializer.Deserialize<ClientSettings>(File.ReadAllText(FilePath), Json) ?? new ClientSettings();
        }
        catch
        {
            Current = new ClientSettings();
        }
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Json));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch
        {
            // 저장 못 해도 계속 (다음에 다시)
        }
    }
}
