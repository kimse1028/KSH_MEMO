namespace KshMahjong.Services;

// 훈련 기록 파일 (progress.json). 한 문제 풀 때마다 바로 저장 -> 중간에 꺼도 안 없어짐
public static class Records
{
    public static string FilePath => Path.Combine(Settings.FolderPath, "progress.json");
    public static Progress Current { get; private set; } = new();

    public static void Load()
    {
        Current = new Progress();
        try
        {
            if (!File.Exists(FilePath)) return;
            if (Progress.FromJson(File.ReadAllText(FilePath)) is { } saved) Current = saved;
            else File.Move(FilePath, FilePath + ".broken", overwrite: true);   // 깨진 파일은 지우지 않고 옆에 남김
        }
        catch
        {
            // 못 읽으면 빈 기록으로 시작
        }
    }

    public static void Save() => Settings.WriteFile(FilePath, Current.ToJson());
}
