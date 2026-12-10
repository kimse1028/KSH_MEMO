using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using StickyTodo.Models;

namespace StickyTodo.Services;

// 앱 전체가 같이 쓰는 저장소 (하나만 존재).
// 할 일 패널이 저장하면 Changed 이벤트로 달력이 다시 그려짐
public static class TodoStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string FolderPath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StickyTodo");

    public static string FilePath => Path.Combine(FolderPath, "data.json");

    public static AppData Data { get; private set; } = new();

    public static event Action? Changed;

    public static string Key(DateOnly date) => date.ToString("yyyy-MM-dd");

    public static List<TodoItem> GetItems(DateOnly date)
        => Data.Days.TryGetValue(Key(date), out var note) ? note.Items : new List<TodoItem>();

    // 날짜의 할 일 목록 교체. 비었으면 그 날짜는 파일에서 뺌
    public static void SetItems(DateOnly date, List<TodoItem> items)
    {
        if (items.Count == 0) Data.Days.Remove(Key(date));
        else Data.Days[Key(date)] = new DayNote { Items = items };
    }

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath))
                Data = JsonSerializer.Deserialize<AppData>(File.ReadAllText(FilePath), Options) ?? new AppData();
        }
        catch (Exception)
        {
            // 깨진 파일은 지우지 않고 백업만 하고 빈 상태로 시작
            try { File.Copy(FilePath, FilePath + $".broken_{DateTime.Now:yyyyMMdd_HHmmss}", true); } catch { }
            Data = new AppData();
        }
        MigrateFromV1();
    }

    // v1 data.json(날짜 없이 Items 하나) -> 항목을 만든 날짜(CreatedAt) 기준으로 나눠 담음
    private static void MigrateFromV1()
    {
        if (Data.Items is not { Count: > 0 } oldItems) { Data.Items = null; return; }

        try { File.Copy(FilePath, FilePath + ".v1_backup", false); } catch { }

        foreach (var group in oldItems.Where(i => !string.IsNullOrWhiteSpace(i.Title))
                                      .GroupBy(i => DateOnly.FromDateTime(i.CreatedAt)))
        {
            var list = GetItems(group.Key).ToList();
            list.AddRange(group);
            SetItems(group.Key, list);
        }

        Data.Items = null;
        Save();
    }

    public static void Save()
    {
        try
        {
            Data.Version = 3;
            Directory.CreateDirectory(FolderPath);
            var json = JsonSerializer.Serialize(Data, Options);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, overwrite: true); // 저장 도중 꺼져도 원본 안 깨지게 바꿔치기
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[StickyTodo] 저장 실패: {ex.Message}");
        }
        Changed?.Invoke();
    }
}
