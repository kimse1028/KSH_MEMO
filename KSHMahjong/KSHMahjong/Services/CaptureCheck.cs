using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using KshMahjong.Core.Screen;

namespace KshMahjong.Services;

// 창 캡처 점검 (KSHMahjong --capture-check <폴더>, Windows CI 용)
//  점검 모드(--snapshot)는 화면 없이 도는 것이라 Windows 창을 찍는 코드(DesktopWindows)는 한 번도 안 돎.
//  그래서 여기서는 그린 대국 화면을 진짜 창으로 하나 더 띄우고(--paint-window), 그 창을 두 가지 방법으로 찍어서 끝까지 읽어 봄
internal static class CaptureCheck
{
    private const string Title = "점검용 그림 | Discord";
    private static readonly Pt DoraAt = new(-0.87, -0.445);

    // 버림패가 몇 줄 쌓인 내 차례. 늘 같은 판
    private static Round Scene()
    {
        var round = new Core.Match(3, false).Current;
        var bot = new Bot();
        foreach (var step in round.Play())
        {
            if (step is not Ask ask) continue;
            if (ask.Seat == 0 && ask.MyTurn && round.RiverOf(0).Count == 7) break;
            ask.Answer = bot.Choose(round.View(ask.Seat), ask);
        }
        return round;
    }

    public static Window PaintWindow()
    {
        var painter = new Painter(id => AssetLoader.Open(new Uri($"avares://KSHMahjong/Assets/Tiles/{id}.png")));
        var frame = painter.Draw(Painter.ShotOf(Scene(), DoraAt), DoraAt, 1280, 720, new Fit(610, 700, 352), "AI(Easy)", "AI(Easy)", "AI(Easy)");
        return new Window
        {
            Title = Title, Width = 1280, Height = 720, Position = new(30, 30), WindowStartupLocation = WindowStartupLocation.Manual, Topmost = true,
            Content = new Image { Source = new Bitmap(new MemoryStream(frame.Png())), Stretch = Stretch.None },
        };
    }

    public static int Run(string folder)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        using var other = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--paint-window") { UseShellExecute = false })!;
        try
        {
            var desktop = new DesktopWindows();
            ScreenWindow? window = null;
            for (int i = 0; i < 80 && window == null; i++)
            {
                Thread.Sleep(250);
                window = desktop.All().FirstOrDefault(w => w.Title == Title);
            }
            if (window == null) throw new InvalidOperationException("띄운 창이 목록에 없음: " + string.Join(", ", desktop.All().Select(w => $"{w.Title}({w.App})")));
            if (!window.Likely || desktop.Minimized(window)) throw new InvalidOperationException("디스코드 창으로 안 봄");
            Thread.Sleep(2000);                             // 첫 그림이 나올 때까지

            var truth = Scene().View(0);
            var (printed, copied) = DesktopWindows.BothForTest(window.Handle);
            var lines = new List<string>();
            foreach (var (name, frame) in new[] { ("PrintWindow", printed), ("BitBlt", copied), ("Grab", desktop.Grab(window)) })
            {
                if (frame == null) throw new InvalidOperationException(name + ": 못 찍음");
                File.WriteAllBytes(Path.Combine(folder, $"capture-{name}.png"), frame.Png());
                var watcher = new Watcher(new Eyes());
                var clock = Stopwatch.StartNew();
                var seen = watcher.Look(frame);
                long first = clock.ElapsedMilliseconds;
                for (int i = 0; i < 4 && seen.State != WatchState.Reading; i++) seen = watcher.Look(frame);
                if (seen.State != WatchState.Reading) throw new InvalidOperationException($"{name}: {frame.Width}x{frame.Height} 에서 못 읽음 ({seen.State}, {seen.Shot?.Problem})");
                if (!seen.View!.Hand.Order().SequenceEqual(truth.Hand.Order()) || !seen.View.Scores.SequenceEqual(truth.Scores)) throw new InvalidOperationException($"{name}: 손패나 점수가 다름");
                clock.Restart();
                watcher.Look(frame);
                lines.Add($"{name} {frame.Width}x{frame.Height} 맞게 읽음 (찾기 {first}ms, 그 뒤 {clock.ElapsedMilliseconds}ms)");
            }
            File.WriteAllText(Path.Combine(folder, "capture-ok.txt"), string.Join(" | ", lines));
            return 0;
        }
        catch (Exception e)
        {
            File.WriteAllText(Path.Combine(folder, "capture-error.txt"), e.Message);
            return 1;
        }
        finally
        {
            try { other.Kill(); } catch { }
        }
    }
}
