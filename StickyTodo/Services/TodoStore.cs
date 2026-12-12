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

    // 점검(스냅샷) 모드에서는 임시 폴더로 바꿔서 실제 데이터를 건드리지 않음
    public static string FolderPath { get; set; } =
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

    // ---------- v5: 이어지는 일 ----------
    // 할 일은 만든 날짜(Days 키)에 한 번만 저장됨. 복사하지 않고 같은 객체를 다른 날에도 보여주므로
    // 어느 날 패널에서 상태/메모를 바꿔도 전부 같이 바뀜(자동 동기화).
    //
    // 날짜 D 패널에 보이는 것
    //  - 이 날 할 일: D에 만든 것
    //  - 이어지는 일: D 이전에 만든 것 중 (D가 오늘 이하일 때만)
    //      * 아직 안 끝난 것(대기/작업중/홀드)  -> 끝날 때까지 매일 이어짐
    //      * D 이후(또는 D 당일)에 끝난 것 -> 그날까진 진행 중이었으니 보여줌
    public static (List<TodoItem> Carried, List<TodoItem> Own) GetDayView(DateOnly date, DateOnly today)
    {
        var own = GetItems(date).Where(i => !string.IsNullOrWhiteSpace(i.Title)).ToList();
        var carried = new List<TodoItem>();
        if (date > today) return (carried, own);   // 미래 날짜에는 이어 붙이지 않음

        foreach (var (key, note) in Data.Days.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!DateOnly.TryParseExact(key, "yyyy-MM-dd", out var origin) || origin >= date) continue;
            foreach (var item in note.Items)
            {
                if (string.IsNullOrWhiteSpace(item.Title)) continue;
                bool stillOpenThatDay = item.Status != TodoStatus.Done
                    || (item.DoneAt is { } d && DateOnly.FromDateTime(d) >= date);
                if (stillOpenThatDay) carried.Add(item);
            }
        }
        return (carried, own);
    }

    // 항목이 원래 저장된 날짜 찾기
    public static DateOnly? FindOrigin(TodoItem item)
    {
        foreach (var (key, note) in Data.Days)
            if (note.Items.Contains(item) && DateOnly.TryParseExact(key, "yyyy-MM-dd", out var d))
                return d;
        return null;
    }

    // 어느 날짜에 있든 그 항목 삭제
    // 반환: 지운 자리 (되돌리기용)
    public static (DateOnly Date, int Index)? RemoveItem(TodoItem item)
    {
        foreach (var key in Data.Days.Keys.ToList())
        {
            var items = Data.Days[key].Items;
            int index = items.IndexOf(item);
            if (index < 0) continue;
            items.RemoveAt(index);
            if (items.Count == 0) Data.Days.Remove(key);
            if (DateOnly.TryParseExact(key, "yyyy-MM-dd", out var d)) return (d, index);
        }
        return null;
    }

    // 지운 자리에 다시 넣기 (되돌리기)
    public static void InsertItem(DateOnly date, int index, TodoItem item)
    {
        var list = GetItems(date).ToList();
        list.Insert(Math.Clamp(index, 0, list.Count), item);
        SetItems(date, list);
    }

    // 점검(스냅샷) 모드에서 예시 데이터로 바꿔 넣을 때만 씀
    public static void ReplaceData(AppData data) => Data = data;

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
