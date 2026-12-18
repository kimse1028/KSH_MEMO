using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace KSHNote.Services;

// 짧은 움직임 (패널 밀려 나오기, 달 넘김, 카드 끌기 ...). WPF 판의 DoubleAnimation + CubicEase 자리.
// 화면 새로 그릴 때마다(RequestAnimationFrame) 값을 바꿈. 창이 없으면(숨김) 바로 끝 값
public static class Tween
{
    public static double EaseOut(double t) => 1 - Math.Pow(1 - t, 3);                // CubicEase EaseOut
    public static double EaseIn(double t) => t * t;                                   // QuadraticEase EaseIn
    public static double Linear(double t) => t;

    // BackEase EaseOut (Amplitude 0.5): 살짝 넘쳤다가 돌아옴 (상태 버튼 누른 느낌)
    public static double BackOut(double t)
    {
        const double a = 0.5;
        double u = 1 - t;
        return 1 - (u * u * u - u * a * Math.Sin(u * Math.PI));
    }

    // 같은 대상에 새 움직임을 걸면 앞의 것은 멈춤 (WPF BeginAnimation 과 같게)
    private static readonly Dictionary<(object Target, string Channel), int> Running = new();
    private static int _nextId;

    public static void Run(Visual host, object target, string channel, double ms, Func<double, double> ease,
                           Action<double> apply, Action? done = null, double delayMs = 0)
    {
        int id = ++_nextId;
        Running[(target, channel)] = id;
        var top = TopLevel.GetTopLevel(host);
        if (top == null || ms <= 0 || !host.IsEffectivelyVisible)
        {
            apply(1);
            Finish();
            return;
        }

        apply(0);
        TimeSpan? start = null;
        void Frame(TimeSpan now)
        {
            if (!Running.TryGetValue((target, channel), out var current) || current != id) return;   // 새 움직임에 밀림
            start ??= now;
            double t = Math.Clamp(((now - start.Value).TotalMilliseconds - delayMs) / ms, 0, 1);
            apply(ease(t));
            if (t >= 1) Finish();
            else top.RequestAnimationFrame(Frame);
        }
        top.RequestAnimationFrame(Frame);

        void Finish()
        {
            if (Running.TryGetValue((target, channel), out var current) && current == id) Running.Remove((target, channel));
            done?.Invoke();
        }
    }

    // 진행 중인 움직임 멈춤 (값은 지금 그대로)
    public static void Stop(object target, string channel) => Running.Remove((target, channel));

    public static double Lerp(double from, double to, double t) => from + (to - from) * t;

    // 정해진 시간 뒤 한 번 (WPF DispatcherTimer 한 번짜리 자리)
    public static DispatcherTimer After(double ms, Action action)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        timer.Start();
        return timer;
    }
}
