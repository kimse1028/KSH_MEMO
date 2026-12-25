using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;
using KshMahjong.Core.Screen;

namespace KshMahjong.Services;

// 작혼 같이 보기: 디스코드 창을 1초에 열두 번쯤 찍어서 바뀌면 바로 읽고(Watcher.Follow), 읽은 것을 화면(WatchView)에 알림
//  - 원래(v3.12): 1초에 두세 번 찍고 찍을 때마다 읽었음
//  - 읽기는 뒤에서 돌고 알림은 화면 쪽 순서로 옴
//  - 고쳐 준 패 모양은 screen.json 에 저장 (이 PC 에만. v3.9.1 까지는 확인한 상대 이름표도 있었음)
public sealed class Watch
{
    public static IWindows Windows { get; set; } = new DesktopWindows();
    public static int Pace { get; set; } = 80;              // 한 번 찍고 다음까지 (밀리초). 원래(v3.12): 330

    // 디스코드 쪽에서 화면이 안 나오는 까닭 (v3.8.1): 내려가 있음 / X 로 닫아서 창이 없음 / 다른 창에 다 가려져서 그리기를 멈춤
    public enum Trouble { None, Minimized, Closed, Covered }

    // 한 번 본 결과. Window = null 이면 볼 창을 못 찾음. By = 다 가린 창의 제목 (Covered 일 때)
    // 원래: Look(Window, Seen, Frame, bool Minimized)
    public sealed record Look(ScreenWindow? Window, Watched Seen, Frame? Frame, Trouble Why = Trouble.None, string By = "");

    private readonly Watcher _watcher;
    private CancellationTokenSource? _stop;
    private volatile ScreenWindow? _window;
    private volatile bool _picked;                          // 사람이 고른 창 (못 찾아도 딴 창으로 안 옮김)
    private readonly object _reading = new();
    private volatile bool _again;                           // [다시 읽기] 를 누름 (v3.13)
    private readonly SemaphoreSlim _wake = new(0, 1);       // 쉬던 것을 바로 깨움

    public event Action<Look>? Seen;
    public Follower Follower => _watcher.Follower;

    public Watch()
    {
        var eyes = new Eyes();
        _watcher = new Watcher(eyes);
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) is { } saved)
            {
                foreach (var t in saved.Tiles.Where(t => t.Patch.Length == Eyes.W * Eyes.H * 3 && t.Tile is >= -1 and < Tiles.Ids)) eyes.Teach(new(t.Tile, t.Patch));
            }
        }
        catch
        {
            try { File.Move(FilePath, FilePath + ".broken", overwrite: true); } catch { }     // 지우지 않고 옆에 남김
        }
    }

    public void Start()
    {
        Stop();
        _window = null;
        _picked = false;
        Refreshing = _again = false;
        lock (_reading) _watcher.Reset();
        _stop = new CancellationTokenSource();
        var stop = _stop.Token;
        _ = Task.Run(() => RunAsync(stop), stop);
    }

    public void Stop()
    {
        Preview(null);
        _stop?.Cancel();
        _stop = null;
    }

    // ----- 미리보기 (v3.9.1) -----
    // 판을 아직 못 찾은 동안 "지금 이렇게 보임" 에 그릴 작은 그림. 읽기와 따로 돌아서 훑는 데 몇 초가 걸려도 안 끊김
    // 원래: 한 번 훑을 때마다 한 장이라 몇 초에 한 번씩만 바뀌었음
    public static int PreviewPace { get; set; } = 66;       // 1초에 열다섯 장쯤 (밀리초)
    public const int PreviewWidth = 640;
    public event Action<Frame>? Previewed;
    private ScreenWindow? _previewed;
    private CancellationTokenSource? _previewStop;
    private Task _previewing = Task.CompletedTask;

    // null 이면 그만 (화면 쪽에서만 부름)
    public void Preview(ScreenWindow? w)
    {
        if (w?.Handle == _previewed?.Handle) return;
        _previewStop?.Cancel();
        _previewStop = null;
        _previewed = null;
        if (w == null || _stop == null) return;
        _previewed = w;
        _previewStop = new CancellationTokenSource();
        var (stop, before) = (_previewStop.Token, _previewing);
        _previewing = Task.Run(async () => { await before; await PreviewAsync(w, stop); });
    }

    private async Task PreviewAsync(ScreenWindow w, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var clock = Stopwatch.StartNew();
            Frame? small = null;
            try { small = Windows.Grab(w)?.Shrink(PreviewWidth); } catch (Exception) { }      // 창이 막 닫힘. 까닭은 읽는 쪽에서 알려 줌
            int took = (int)clock.ElapsedMilliseconds;
            if (small != null) await Dispatcher.UIThread.InvokeAsync(() => { if (!stop.IsCancellationRequested) Previewed?.Invoke(small); });
            // 느린 PC 에서도 절반은 쉼
            try { await Task.Delay(Math.Max(took, PreviewPace - took), stop); } catch (OperationCanceledException) { return; }
        }
    }

    // 볼 창을 사람이 고름
    public void Pick(ScreenWindow window)
    {
        lock (_reading)
        {
            _watcher.Reset();
            _window = window;
            _picked = true;
        }
    }

    // 못 읽을 때 처음부터 다시 (v3.13): 볼 창도, 찍는 방법도, 게임 화면 자리도, 이 국에서 읽은 것도 새로. 쉬는 중이어도 바로
    public void Refresh()
    {
        Refreshing = _again = true;
        if (_wake.CurrentCount == 0) _wake.Release();
    }
    public bool Refreshing { get; private set; }            // 누른 뒤로 아직 못 읽었음

    private async Task RunAsync(CancellationToken stop)
    {
        int lost = 0;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                var clock = Stopwatch.StartNew();
                Look? look;
                try { look = Once(ref lost); }
                catch (Exception) when (!stop.IsCancellationRequested) { look = new(null, new(WatchState.Lost), null); }
                if (look?.Seen.State == WatchState.Reading && !_again) Refreshing = false;
                if (look != null) Dispatcher.UIThread.Post(() => { if (!stop.IsCancellationRequested) Seen?.Invoke(look); });
                // 볼 창을 아직 못 정했으면 창마다 훑느라 몇 초씩 걸림 -> 걸린 만큼은 쉼. 정한 창에서 게임을 못 찾은 동안 쉬는 건 Watcher 가 함
                int took = (int)clock.ElapsedMilliseconds;
                int rest = _window == null ? Math.Max(took, Math.Min(Pace * 16, 1300)) : look is { Frame: null } ? Pace * 4 : Math.Max(took / 2, Pace - took);      // 창이 내려가 있음
                try { await _wake.WaitAsync(rest, stop); } catch (OperationCanceledException) { return; }
            }
        }
        finally
        {
            await _previewing;                              // 미리보기가 찍던 것까지 끝나야 다 놓아 줄 수 있음
            Windows.Rest();
        }
    }

    // 한 번 찍음. 그림이 그대로라 읽을 게 없으면 null (v3.13)
    private Look? Once(ref int lost)
    {
        lock (_reading)
        {
            var before = _window;
            if (_again)
            {
                _again = false;
                _watcher.Refresh();
                Windows.Rest();
                if (!_picked) _window = null;               // 공유 창을 따로 뗐거나 도로 붙였을 수 있음
            }
            if (_window is { } w)
            {
                if (Windows.Minimized(w)) return new(w, new(WatchState.Lost), null, Trouble.Minimized);
                var frame = Windows.Grab(w);
                var seen = frame == null ? new Watched(WatchState.Lost) : _watcher.Follow(frame);
                if (seen == null) return null;
                if (frame != null) Windows.Tell(w, frame, seen.State != WatchState.Lost);
                // 저절로 고른 창에서 게임이 사라졌으면 (공유를 껐다 켬) 다른 창도 찾아봄
                lost = seen.State == WatchState.Lost ? lost + 1 : 0;
                if (!_picked && (frame == null || lost >= 3)) _window = null;
                if (Frozen(w, frame)) return new(w, seen, frame, Trouble.Covered, _by);
                return new(w, seen, frame, frame == null && Windows.DiscordHidden ? Trouble.Closed : Trouble.None);
            }
            Look? best = null;
            foreach (var one in Windows.All().Where(x => x.Likely).OrderByDescending(x => x.Handle == before?.Handle))      // 보던 창부터
            {
                if (Windows.Minimized(one)) { best ??= new(one, new(WatchState.Lost), null, Trouble.Minimized); continue; }
                if (Windows.Grab(one) is not { } frame) continue;
                var seen = _watcher.Look(frame);
                Windows.Tell(one, frame, seen.State != WatchState.Lost);
                if (seen.State != WatchState.Lost)
                {
                    _window = one;
                    lost = 0;
                    return new(one, seen, frame);
                }
                if (best?.Frame == null) best = new(one, seen, frame, Frozen(one, frame) ? Trouble.Covered : Trouble.None, _by);
            }
            return best ?? new(null, new(WatchState.Lost), null, Windows.DiscordHidden ? Trouble.Closed : Trouble.None);
        }
    }

    // ----- 다 가려져서 멈춘 그림인지 -----
    // 다 가려졌다고 꼭 멈추는 건 아니고 (앱마다 다름), 안 움직인다고 꼭 가려진 것도 아님 -> 둘 다일 때만
    public static TimeSpan StillFor { get; set; } = TimeSpan.FromSeconds(4);
    private readonly Dictionary<nint, (long Print, DateTime Since)> _same = new();
    private string _by = "";

    private bool Frozen(ScreenWindow w, Frame? f)
    {
        if (f == null) { _same.Remove(w.Handle); return false; }
        long print = f.Width * 31L + f.Height;
        for (int i = 0; i + 8 <= f.Data.Length; i += 1016) print = print * 1099511628211 + BitConverter.ToInt64(f.Data, i);    // 254점마다 하나 (줄마다 다른 자리)
        if (!_same.TryGetValue(w.Handle, out var before) || before.Print != print)
        {
            _same[w.Handle] = (print, DateTime.Now);
            return false;
        }
        if (DateTime.Now - before.Since < StillFor || Windows.Over(w) is not { All: true } cover) return false;
        _by = cover.By;
        return true;
    }

    // 안내에 있는 단추를 눌렀을 때: 디스코드를 훈수 창 바로 뒤에 띄움
    public static void Bring(ScreenWindow? window, nint front) => Windows.Bring(window, front);

    // ================= 고치기 =================
    // 잘못 읽은 칸 (tile -1 = 패가 아님)
    public void Correct(Frame frame, Quad at, int tile)
    {
        lock (_reading) _watcher.Correct(frame, at, tile);
        Save();
    }

    // 지금까지 기억한 패 모양 수 (설정 화면). 지우면 screen.json 을 .bak 으로 밀어 둠
    public static int Remembered()
    {
        try
        {
            return File.Exists(FilePath) && JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) is { } saved ? saved.Tiles.Count : 0;
        }
        catch
        {
            return 0;
        }
    }

    public static void Forget()
    {
        try { if (File.Exists(FilePath)) File.Move(FilePath, FilePath + ".bak", overwrite: true); } catch { }
    }

    // 찍힌 그림을 파일로 (다르게 읽을 때 보여 주기용). 이 PC 의 사진 폴더에만 둠
    public static string PictureFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "KSH Mahjong");

    // note = 그때 어떻게 읽고 있었는지 (Describe). 그림 파일 안에 글로 같이 들어감 (v3.10)
    public static string? SavePicture(Frame frame, string? note = null)
    {
        try
        {
            Directory.CreateDirectory(PictureFolder);
            string path = Path.Combine(PictureFolder, $"작혼 {DateTime.Now:yyyy-MM-dd HHmmss}.png");
            File.WriteAllBytes(path, frame.Png(note));
            return path;
        }
        catch
        {
            return null;
        }
    }

    // 읽은 상태를 글로: 그림만 보고는 왜 막혔는지 모를 때가 있음 (가려진 곳, 앞 장면의 기억, 안에서 난 오류)
    public string Describe(Look look)
    {
        var (seen, frame) = (look.Seen, look.Frame);
        var lines = new List<string>
        {
            $"KSH Mahjong {typeof(Watch).Assembly.GetName().Version?.ToString(3)}",
            $"상태 {seen.State}{(seen.Covered ? " (가려짐)" : "")} {look.Why} {seen.Shot?.Problem}",
            $"그림 {frame?.Width}x{frame?.Height} 자리 {_watcher.Fit}",
            $"국 {_watcher.Follower.RoundName} ({_watcher.Follower.Rounds}번째) 오야 {_watcher.Follower.Dealer}",
        };
        if (seen.Shot is { } shot)
        {
            static string Row(IEnumerable<Seen> tiles) => string.Join(' ', tiles.Select(t => (t.Tile < 0 ? "?" : Tiles.Format(new[] { t.Tile })) + (t.Side ? "'" : "") + (t.Sure < 0.9 ? $"({t.Sure:F2})" : "")));
            lines.Add($"손패 {Row(shot.Hand)} + {(shot.Drawn is { } d ? Row(new[] { d }) : "-")} (또렷한 것 {shot.HandSeen}장)");
            for (int s = 0; s < 4; s++) lines.Add($"자리 {s}: 버림패 {Row(shot.Rivers[s])} | 운 패 {string.Join(" / ", shot.Melds[s].Select(m => $"{m.Meld.Name} {Row(m.Tiles)}"))}");
            lines.Add($"도라 {Row(shot.Dora)} 점수 {string.Join(' ', shot.Scores.Select(v => v?.ToString() ?? "?"))} 불 {shot.Turn}");
        }
        if (_watcher.Fault is { } fault) lines.Add("오류 " + fault);
        return string.Join('\n', lines);
    }

    // 그 칸을 똑바로 편 그림 (고칠 때 보여 줌)
    public (byte[] Bgr, int Width, int Height)? Picture(Frame frame, Quad at)
    {
        if (_watcher.Fit is not { } fit) return null;
        const int w = 108, h = 144;
        var v = new float[w * h * 3];
        frame.Cut(at, fit, w, h, v);
        return (v.Select(x => (byte)Math.Clamp(x, 0, 255)).ToArray(), w, h);
    }

    private sealed class Saved
    {
        public List<Lesson> Tiles { get; set; } = new();
    }
    private sealed record Lesson(int Tile, byte[] Patch);
    private static string FilePath => Path.Combine(Settings.FolderPath, "screen.json");

    private void Save()
    {
        Saved saved;
        lock (_reading)
            saved = new Saved { Tiles = _watcher.Eyes.Lessons.Select(t => new Lesson(t.Tile, t.Patch)).ToList() };
        Settings.WriteFile(FilePath, JsonSerializer.Serialize(saved));
    }
}
