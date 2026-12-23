using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using KshMahjong.Core.Screen;

namespace KshMahjong.Services;

// 창 캡처 점검 (KSHMahjong --capture-check <폴더>, Windows CI 용)
//  점검 모드(--snapshot)는 화면 없이 도는 것이라 Windows 창을 찍는 코드(DesktopWindows)는 한 번도 안 돎.
//  1) 그린 대국 화면을 진짜 창으로 하나 더 띄우고(--paint-window), 그 창을 세 가지 방법으로 찍어서 끝까지 읽어 봄
//  2) 디스코드와 같은 엔진(Chromium)인 브라우저에 움직이는 대국 화면을 띄우고(v3.8.1), 훈수 창 노릇을 하는 창(--cover-window)으로
//     가리고 · 다른 창으로 가리고 · 내리고 · 숨겨 보면서 그림이 계속 새로 오는지, 안 오면 까닭을 맞게 아는지 봄
internal static class CaptureCheck
{
    private const string Title = "점검용 그림 | Discord", Web = "점검용 웹 | Discord", Ours = "점검용 훈수 창", Other = "점검용 다른 창";
    private static readonly Pt DoraAt = new(-0.87, -0.445);

    // 버림패가 몇 줄 쌓인 내 차례. 늘 같은 판
    private static Round Scene(int river = 7)
    {
        var round = new Core.Match(3, false).Current;
        var bot = new Bot();
        foreach (var step in round.Play())
        {
            if (step is not Ask ask) continue;
            if (ask.Seat == 0 && ask.MyTurn && round.RiverOf(0).Count == river) break;
            ask.Answer = bot.Choose(round.View(ask.Seat), ask);
        }
        return round;
    }

    private static byte[] Picture(int river)
    {
        var painter = new Painter(id => AssetLoader.Open(new Uri($"avares://KSHMahjong/Assets/Tiles/{id}.png")));
        return painter.Draw(Painter.ShotOf(Scene(river), DoraAt), DoraAt, 1280, 720, new Fit(610, 700, 352), "AI(Easy)", "AI(Easy)", "AI(Easy)").Png();
    }

    public static Window PaintWindow() => new()
    {
        Title = Title, Width = 1280, Height = 720, Position = new(30, 30), WindowStartupLocation = WindowStartupLocation.Manual, Topmost = true,
        Content = new Image { Source = new Bitmap(new MemoryStream(Picture(7))), Stretch = Stretch.None },
    };

    // 다른 창을 덮는 창. 인자: 제목, thin(훈수 창처럼. 누르면 [이 창 뒤에 띄우기] 와 같은 일을 함) 또는 solid
    public static Window CoverWindow(string[] args)
    {
        var window = new Window
        {
            Title = args[0], Position = new(0, 0), WindowStartupLocation = WindowStartupLocation.Manual, WindowState = WindowState.Maximized,
            Background = args[1] == "thin" ? Brushes.SeaGreen : Brushes.SlateBlue,
            Content = new TextBlock { Text = args[0], FontSize = 60, Foreground = Brushes.White, Margin = new Thickness(80) },
        };
        if (args[1] != "thin") return window;
        nint Handle() => window.TryGetPlatformHandle()!.Handle;
        // 앱에서는 창이 떠 있는 채로 [작혼 같이 보기] 를 누름 -> 다 덮고 나서 조금 뒤에 켬
        window.Opened += async (_, _) => { await Task.Delay(1500); Desktop.Thin(Handle(), true); };
        window.PointerPressed += (_, _) => { if (Desktop.All().FirstOrDefault(w => w.Title.StartsWith(Web)) is { } web) Desktop.Bring(web, Handle()); };
        return window;
    }

    private static readonly List<Process> Started = new();
    private static readonly List<string> Lines = new();
    private static string _folder = "";
    private static readonly DesktopWindows Desktop = new();

    public static int Run(string folder)
    {
        _folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(_folder);
        try
        {
            App.Only = PaintWindow;                         // 창은 안 띄우고 패 그림만 쓸 수 있게
            Program.BuildAvaloniaApp().SetupWithoutStarting();
            Painted();
            Browser();
            File.WriteAllText(Path.Combine(_folder, "capture-ok.txt"), string.Join(" | ", Lines));
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(_folder, "capture-error.txt"), e.Message + "\n" + string.Join("\n", Lines) + "\n" + e);
            return 1;
        }
        finally
        {
            foreach (var p in Started) End(p);
        }
    }

    private static Process Launch(string exe, params string[] args)
    {
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var a in args) info.ArgumentList.Add(a);
        var p = Process.Start(info)!;
        Started.Add(p);
        return p;
    }

    private static void End(Process p)
    {
        try { if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(5000); } } catch { }
    }

    private static ScreenWindow Find(string title)
    {
        for (int i = 0; i < 100; i++)
        {
            Thread.Sleep(250);
            if (Desktop.All().FirstOrDefault(w => w.Title.StartsWith(title)) is { } found) return found;
        }
        throw new InvalidOperationException($"띄운 창({title})이 목록에 없음: " + string.Join(", ", Desktop.All().Select(w => $"{w.Title}({w.App})")));
    }

    private static void Keep(string name, Frame? frame)
    {
        if (frame != null) File.WriteAllBytes(Path.Combine(_folder, $"capture-{name}.png"), frame.Png());
    }

    private static void Must(bool ok, string why)
    {
        if (!ok) throw new InvalidOperationException(why);
    }

    // 찍은 그림을 끝까지 읽음. 버림패 수로 어느 장면인지 앎
    private static string Read(string name, Frame? frame, params int[] rivers)
    {
        if (frame == null) throw new InvalidOperationException(name + ": 못 찍음");
        var watcher = new Watcher(new Eyes());
        var clock = Stopwatch.StartNew();
        var seen = watcher.Look(frame);
        long first = clock.ElapsedMilliseconds;
        for (int i = 0; i < 4 && seen.State != WatchState.Reading; i++) seen = watcher.Look(frame);
        Must(seen.State == WatchState.Reading, $"{name}: {frame.Width}x{frame.Height} 에서 못 읽음 ({seen.State}, {seen.Shot?.Problem})");
        Must(rivers.Select(r => Scene(r).View(0)).Any(truth => seen.View!.Hand.Order().SequenceEqual(truth.Hand.Order()) && seen.View.Scores.SequenceEqual(truth.Scores)), $"{name}: 손패나 점수가 다름");
        clock.Restart();
        watcher.Look(frame);
        return $"{frame.Width}x{frame.Height} 맞게 읽음 (찾기 {first}ms, 그 뒤 {clock.ElapsedMilliseconds}ms)";
    }

    // ================= 1) 그린 창 =================
    private static void Painted()
    {
        var other = Launch(Environment.ProcessPath!, "--paint-window");
        var window = Find(Title);
        Must(window.Likely && !Desktop.Minimized(window), "디스코드 창으로 안 봄");
        Thread.Sleep(2000);                                 // 첫 그림이 나올 때까지
        var (printed, copied, captured) = DesktopWindows.AllForTest(window.Handle);
        foreach (var (name, frame) in new[] { ("PrintWindow", printed), ("BitBlt", copied), ("Capture", captured), ("Grab", Desktop.Grab(window)) })
        {
            Keep(name, frame);
            Lines.Add($"{name} {Read(name, frame, 7)}");
        }
        End(other);
    }

    // ================= 2) 브라우저 (디스코드와 같은 엔진) =================
    private static void Browser()
    {
        string? exe = new[]
        {
            Environment.ExpandEnvironmentVariables(@"%ProgramFiles%\Google\Chrome\Application\chrome.exe"),
            Environment.ExpandEnvironmentVariables(@"%ProgramFiles(x86)%\Microsoft\Edge\Application\msedge.exe"),
        }.FirstOrDefault(File.Exists);
        if (exe == null) { Lines.Add("브라우저가 없어서 가림 점검은 건너뜀"); return; }

        // 두 장면을 번갈아 보여 주는 페이지. 화면을 그릴 때마다 구석의 네모도 바뀜
        string temp = Directory.CreateTempSubdirectory("KSHMahjongCapture").FullName;
        File.WriteAllBytes(Path.Combine(temp, "a.png"), Picture(5));
        File.WriteAllBytes(Path.Combine(temp, "b.png"), Picture(7));
        File.WriteAllText(Path.Combine(temp, "page.html"), $$"""
            <!DOCTYPE html><meta charset="utf-8"><title>{{Web}}</title>
            <body style="margin:0;background:#313338;overflow:hidden"><canvas id="c" width="1280" height="720"></canvas>
            <script>
            const g = document.getElementById('c').getContext('2d'), shots = ['a.png', 'b.png'].map(s => { const i = new Image(); i.src = s; return i; });
            let n = 0;
            function draw() { n++; g.drawImage(shots[(n >> 5) & 1], 0, 0); g.fillStyle = `hsl(${n * 7 % 360} 80% 50%)`; g.fillRect(1264, 704, 16, 16); requestAnimationFrame(draw); }
            draw();
            </script>
            """);
        Launch(exe, "--app=file:///" + Path.Combine(temp, "page.html").Replace('\\', '/'), "--user-data-dir=" + Path.Combine(temp, "profile"), "--no-first-run", "--no-default-browser-check",
            "--window-position=40,40", "--window-size=1300,800");
        var web = Find(Web);
        Thread.Sleep(3000);
        Lines.Add($"{Path.GetFileName(exe)}: {Read("브라우저", Desktop.Grab(web), 5, 7)}");
        var (printed, _, captured) = DesktopWindows.AllForTest(web.Handle);
        Keep("web-print", printed);
        Keep("web-capture", captured);
        Must(Moving(web) > 1 && !Desktop.Over(web).Any, "안 가렸는데 그림이 안 바뀜: " + Desktop.Over(web));

        // 훈수 창이 앞에 있음: 다 덮어도 계속 새 그림이 와야 함
        var front = Launch(Environment.ProcessPath!, "--cover-window", Ours, "thin");
        var ours = Find(Ours);
        Thread.Sleep(4000);
        Keep("cover-screen", DesktopWindows.AllForTest(ours.Handle).Copied);
        var cover = Desktop.Over(web);
        int thin = Moving(web);
        Lines.Add($"훈수 창으로 덮음: 새 그림 {thin}장");
        Must(cover is { Any: true, All: false }, "훈수 창이 덮은 것을 잘못 앎: " + cover);
        Must(thin > 1, "훈수 창으로 덮으니 그림이 멈춤");
        var frame = Desktop.Grab(web);
        Keep("covered", frame);
        Lines.Add("덮은 채로 " + Read("훈수 창으로 덮음", frame, 5, 7));

        // 다른 창이 다 덮음: 멈추는 것이 맞고, 무엇이 덮었는지 알아야 함
        var blocker = Launch(Environment.ProcessPath!, "--cover-window", Other, "solid");
        Find(Other);
        Thread.Sleep(4000);
        cover = Desktop.Over(web);
        Lines.Add($"다른 창으로 덮음: 새 그림 {Moving(web)}장, {cover}");
        Must(cover.All && cover.By == Other, "다른 창이 다 덮은 것을 모름: " + cover);

        // 훈수 창을 다시 앞으로 불러도 다른 창이 사이에 있으면 그대로 멈춰 있음 -> [이 창 뒤에 띄우기] 를 누르면 다시 움직임
        End(front);
        Launch(Environment.ProcessPath!, "--cover-window", Ours, "thin");
        ours = Find(Ours);
        Thread.Sleep(3000);
        cover = Desktop.Over(web);
        Must(cover.All && cover.By == Other, "사이에 낀 창을 모름: " + cover);
        DesktopWindows.ClickForTest(ours.Handle);
        Thread.Sleep(3000);
        cover = Desktop.Over(web);
        int back = Moving(web);
        Lines.Add($"꺼낸 뒤: 새 그림 {back}장");
        Must(!cover.All && back > 1, "꺼냈는데 안 움직임: " + cover);

        // 내렸다가 띄움
        DesktopWindows.ShowForTest(web.Handle, 6);
        Thread.Sleep(2000);
        Must(Desktop.Minimized(web) && Desktop.Grab(web) == null, "내려간 것을 모름");
        DesktopWindows.ClickForTest(ours.Handle);
        Thread.Sleep(3000);
        back = Moving(web);
        Lines.Add($"내렸다 띄운 뒤: 새 그림 {back}장");
        Must(!Desktop.Minimized(web) && back > 1 && !Desktop.Over(web).All, "내렸다 띄웠는데 안 움직임: " + Desktop.Over(web));
        Read("내렸다 띄움", Desktop.Grab(web), 5, 7);

        // 숨음 (디스코드를 X 로 닫으면 이렇게 됨): 목록에서 빠지고 옛 그림을 안 줌
        DesktopWindows.ShowForTest(web.Handle, 0);
        Thread.Sleep(1000);
        Must(Desktop.Grab(web) == null && Desktop.All().All(w => w.Handle != web.Handle), "숨은 창을 찍음");
        Desktop.Rest();
        End(blocker);
    }

    // 3초 동안 서로 다른 그림이 몇 장 왔는지
    private static int Moving(ScreenWindow w)
    {
        var seen = new HashSet<long>();
        for (int i = 0; i < 10; i++)
        {
            if (Desktop.Grab(w) is { } f)
            {
                long print = 17;
                for (int k = 0; k + 8 <= f.Data.Length; k += 8) print = print * 1099511628211 + BitConverter.ToInt64(f.Data, k);
                seen.Add(print);
            }
            Thread.Sleep(300);
        }
        return seen.Count;
    }
}
