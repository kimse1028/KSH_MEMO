using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 시작 화면 (v0.6, 사용자 "처음 켤 때 가운데 로딩창. 하뉴 톤앤매너, 그림과 로딩 서클").
//  - 지금 고른 캐릭터 테마를 따름 (기본 하뉴): 동그란 얼굴 + 둘레를 도는 강조색 고리 + 앱 이름/버전. 글자는 그것만 (조용하게)
//  - 큰 창을 만들고 저장소를 여는 동안 UI 스레드가 바빠도 고리가 멈추지 않게 따로 스레드에서 띄움
//  - 저장소 탭까지 열리면 닫힘. 너무 빨리 끝나도 번쩍이지 않게 0.7초는 보여 주고 흐리게 사라짐. 무슨 일이 있어도 12초면 닫힘
public static class Splash
{
    // 다른 스레드로 넘길 색/그림 (전부 얼린 것이라 스레드를 넘어가도 됨)
    public sealed record Palette(Brush Surface, Brush Line, Brush Text, Brush Muted, Brush Accent, Brush Track, ImageSource? Face);

    public static Palette FromResources()
    {
        var res = Application.Current.Resources;
        Brush B(string key) => res[key] is Brush b ? (b.IsFrozen || !b.CanFreeze ? b : b.GetAsFrozen() as Brush ?? b) : Brushes.Gray;
        var face = res["MascotProfileImage"] as ImageSource;
        if (face is { IsFrozen: false, CanFreeze: true }) face = (ImageSource)face.GetAsFrozen();
        return new Palette(B("SurfaceBrush"), B("LineBrush"), B("TextBrush"), B("MutedBrush"), B("AccentBrush"), B("GridLineBrush"), face);
    }

    private static readonly object Gate = new();
    private static Dispatcher? _dispatcher;
    private static Window? _window;
    private static bool _closeRequested;
    private static DateTime _shownAt;
    private static volatile bool _open;

    public static bool IsOpenForTest => _open;

    public static void Show(Rect? around)
    {
        var palette = FromResources();
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var w = CreateWindow(palette, around);
            w.Closed += (_, _) =>
            {
                _open = false;
                Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            };
            w.Show();
            _open = true;
            bool closeNow;
            lock (Gate)
            {
                _window = w;
                _dispatcher = w.Dispatcher;
                _shownAt = DateTime.UtcNow;
                closeNow = _closeRequested;
            }
            try { ready.Set(); } catch (ObjectDisposedException) { }
            if (closeNow) FadeOut(w, TimeSpan.Zero);
            var safety = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            safety.Tick += (_, _) => { safety.Stop(); FadeOut(w, TimeSpan.Zero); };
            safety.Start();
            Dispatcher.Run();
        })
        { IsBackground = true, Name = "Splash" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait(800);   // 시작 화면이 먼저 뜨게 잠깐만 기다림 (늦어도 앱은 그대로 진행)
    }

    // 저장소까지 다 열리면 부름
    public static void Close()
    {
        Window? w;
        DateTime shown;
        lock (Gate)
        {
            _closeRequested = true;
            w = _window;
            shown = _shownAt;
            _window = null;
            _dispatcher = null;
        }
        if (w == null) return;   // 아직 안 떴으면 뜨자마자 닫힘 (_closeRequested)
        var wait = TimeSpan.FromMilliseconds(700) - (DateTime.UtcNow - shown);
        w.Dispatcher.BeginInvoke(() => FadeOut(w, wait < TimeSpan.Zero ? TimeSpan.Zero : wait));
    }

    private static void FadeOut(Window w, TimeSpan delay)
    {
        if (!w.IsLoaded) return;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220))
        {
            BeginTime = delay,
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn },
        };
        fade.Completed += (_, _) => w.Close();
        w.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private const double CardWidth = 260, CardHeight = 248, Shadow = 28;

    private static Window CreateWindow(Palette p, Rect? around)
    {
        var card = BuildCard(p, animate: true);
        var w = new Window
        {
            Title = AppInfo.Name,
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Topmost = true, ShowActivated = false,
            Width = CardWidth + Shadow * 2, Height = CardHeight + Shadow * 2,
            Content = card, Opacity = 0,
        };
        if (around is { } r)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = r.Left + (r.Width - w.Width) / 2;
            w.Top = r.Top + (r.Height - w.Height) / 2;
        }
        else w.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        // 살짝 커지며 나타남
        var scale = new ScaleTransform(0.96, 0.96);
        card.RenderTransformOrigin = new Point(0.5, 0.5);
        card.RenderTransform = scale;
        w.Loaded += (_, _) =>
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            w.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        };
        return w;
    }

    // 카드: 동그란 얼굴 + 도는 고리 + 이름 + 버전. animate=false 는 점검 모드 캡처용 (고리를 한 자리에 멈춰 그림)
    public static FrameworkElement BuildCard(Palette p, bool animate)
    {
        const double ring = 116, stroke = 3, face = 92;
        double r = (ring - stroke) / 2, c = ring / 2;

        var track = new Ellipse { Width = ring - stroke, Height = ring - stroke, Stroke = p.Track, StrokeThickness = stroke, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

        // 고리: 위에서 시작해 105도만큼, 끝은 둥글게
        double end = (-90 + 105) * Math.PI / 180;
        var figure = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        figure.Segments.Add(new ArcSegment(new Point(c + r * Math.Cos(end), c + r * Math.Sin(end)), new Size(r, r), 0, false, SweepDirection.Clockwise, true));
        var rotate = new RotateTransform(animate ? 0 : 35, c, c);
        var arc = new Path
        {
            Data = new PathGeometry(new[] { figure }), Stroke = p.Accent, StrokeThickness = stroke,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Width = ring, Height = ring, RenderTransform = rotate,
        };
        if (animate)
            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.15)) { RepeatBehavior = RepeatBehavior.Forever });

        var image = new Image
        {
            Source = p.Face, Width = face, Height = face, Stretch = Stretch.UniformToFill,
            Clip = new EllipseGeometry(new Point(face / 2, face / 2), face / 2, face / 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);

        var mark = new Grid { Width = ring, Height = ring, HorizontalAlignment = HorizontalAlignment.Center };
        mark.Children.Add(track);
        mark.Children.Add(image);
        mark.Children.Add(arc);

        var font = new FontFamily("Segoe UI Variable Display, Segoe UI, Malgun Gothic");
        var name = new TextBlock { Text = AppInfo.Name, FontFamily = font, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = p.Text, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 0) };
        var version = new TextBlock { Text = "v" + AppInfo.Version, FontFamily = font, FontSize = 11.5, Foreground = p.Muted, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 3, 0, 0) };

        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(mark);
        stack.Children.Add(name);
        stack.Children.Add(version);

        var cardBorder = new Border
        {
            Width = CardWidth, Height = CardHeight, CornerRadius = new CornerRadius(22),
            Background = p.Surface, BorderBrush = p.Line, BorderThickness = new Thickness(1), Child = stack,
            Effect = new DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Direction = 270, Opacity = 0.22, Color = Colors.Black },
        };
        return new Grid { Width = CardWidth + Shadow * 2, Height = CardHeight + Shadow * 2, Children = { cardBorder } };
    }
}
