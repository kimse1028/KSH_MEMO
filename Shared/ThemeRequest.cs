using System.IO;
using System.Text.Json;
#if !KSH_AVALONIA
using System.Windows;
#endif

namespace Ksh.Themes;

// KSH Client 에서 Note / Source 테마를 바꾸는 편지함 (v3.0, 사용자 "각 앱 테마 설정 할 수 있으면")
//   %LocalAppData%\KSH\theme-requests\note.json   {"Theme":"nina","DarkMode":false}
//   %LocalAppData%\KSH\theme-requests\source.json
//   %LocalAppData%\KSH\theme-requests\usage.json   (v3.1 KSH Usage)
// Client 는 이 파일만 씀 (앱의 저장 파일 data.json / settings.json 은 앱만 씀 -> 둘이 같은 파일에 덮어쓰는 일 없음).
// 앱은 켤 때 한 번 + 켜져 있는 동안 폴더를 지켜보다가 편지가 오면 읽고 지운 뒤 테마를 바꾸고 자기 설정에 저장함.
// 꺼져 있으면 편지가 남아 있다가 다음에 켤 때 적용됨
public static class ThemeRequest
{
    public const string Note = "note";
    public const string Source = "source";
    public const string Usage = "usage";   // v3.1 KSH Usage
    public const string Mahjong = "mahjong";   // v3.6 KSH Mahjong

    public sealed record Letter(string? Theme, bool DarkMode);

    // 점검 모드에서 임시 폴더로 바꿈
    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KSH", "theme-requests");

    public static string PathFor(string app) => Path.Combine(Folder, app + ".json");

    // Client: 편지 쓰기 (임시 파일에 쓰고 바꿔치기 -> 앱이 반쯤 쓴 파일을 읽는 일 없음)
    public static void Write(string app, string? theme, bool dark)
    {
        Directory.CreateDirectory(Folder);
        var tmp = PathFor(app) + "." + Guid.NewGuid().ToString("N")[..6] + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Letter(theme, dark)));
        File.Move(tmp, PathFor(app), overwrite: true);
    }

    // Client: 아직 앱이 안 읽어 간 편지 (앱이 꺼져 있을 때 화면에 "다음에 켤 때 적용" 표시용)
    public static Letter? Peek(string app)
    {
        try
        {
            var path = PathFor(app);
            return File.Exists(path) ? JsonSerializer.Deserialize<Letter>(File.ReadAllText(path)) : null;
        }
        catch
        {
            return null;
        }
    }

    // 앱: 편지 읽고 지움. 없거나 깨졌으면 null (깨진 편지도 지움)
    public static Letter? Take(string app)
    {
        var path = PathFor(app);
        for (int attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                Letter? letter = null;
                try { letter = JsonSerializer.Deserialize<Letter>(File.ReadAllText(path)); }
                catch (JsonException) { }
                File.Delete(path);
                return letter;
            }
            catch (IOException)
            {
                Thread.Sleep(40);   // Client 가 막 쓰는 중이면 잠깐 기다렸다 다시
            }
            catch
            {
                return null;
            }
        }
        return null;
    }

    // 앱: 켜져 있는 동안 편지 지켜보기. 편지가 오면 UI 스레드에서 apply 를 부름. 반환값을 Dispose 하면 그만 봄
    public static IDisposable? Watch(string app, Action<Letter> apply)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var watcher = new FileSystemWatcher(Folder, app + ".json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
            };
            // 같은 편지에 이벤트가 여러 번 와도 Take 가 한 번만 성공함
#if KSH_AVALONIA
            // v3.4: KSH Note Avalonia 판 (Mac 엔 Client 가 없어서 편지가 올 일은 없지만 Windows 에서 같이 쓰려고)
            void Check() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Take(app) is { } letter) apply(letter);
            });
#else
            var dispatcher = Application.Current.Dispatcher;
            void Check() => dispatcher.BeginInvoke(() =>
            {
                if (Take(app) is { } letter) apply(letter);
            });
#endif
            void OnEvent(object? sender, FileSystemEventArgs e) => Check();
            watcher.Created += OnEvent;
            watcher.Changed += OnEvent;
            watcher.Renamed += (s, e) => OnEvent(s, e);
            watcher.Error += (_, _) => Check();   // 이벤트가 넘쳐 놓쳤을 수 있으면 직접 확인 (v3.1)
            watcher.EnableRaisingEvents = true;
            // v3.1: 켤 때 Take 한 뒤 지켜보기를 시작하기 전 사이에 온 편지는 이벤트가 안 옴 -> 시작하자마자 한 번 더 확인.
            // CI 자체 점검에서 KSH Source 가 가끔 켜진 채로 편지를 못 받던 원인 (켤 때 테마 적용이 1.5초 넘게 걸리면 그 사이 편지를 놓침)
            Check();
            return watcher;
        }
        catch
        {
            return null;   // 지켜보기를 못 해도 켤 때 한 번은 읽음
        }
    }
}
