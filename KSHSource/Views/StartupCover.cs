using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Threading;
using HinamizawaGit.Services;

namespace HinamizawaGit.Views;

// 시작 화면 (v0.6.1): 큰 창 안쪽 본문 자리를 덮는 로딩 화면. 저장소 탭까지 열리면 본문이 살짝 커지며 나타나고 이 화면은 흐려짐.
// 원래(v0.6.0): 따로 뜨는 작은 창(Splash.cs, 다른 스레드). 사용자 "로딩창이 떴다가 프로그램이 켜지기 전에 사라져야 하지 않나? 어색함.
//   아니면 프로그램 창을 로딩창으로 보여주고 애니메이션으로 넘어가던가" -> 창은 하나만, 본문 자리에서 넘어감
//  - 제목 줄(최소화/닫기)은 처음부터 그대로 씀. 탭 줄만 같이 나타남
//  - 지금 고른 테마를 따름 (기본 하뉴): 동그란 얼굴 + 둘레를 도는 강조색 고리 + 앱 이름. 1.2초 넘게 걸리면 "~ 여는 중" 이 흐리게 나옴
public sealed class StartupCover : Grid
{
    private readonly RotateTransform _spin;
    private readonly ScaleTransform _markScale = new(1, 1);
    private readonly TextBlock _status;
    private readonly DateTime _shownAt = DateTime.UtcNow;
    private bool _done;

    public bool IsDone => _done;

    public StartupCover()
    {
        this.SetResourceReference(BackgroundProperty, "BgBrush");

        const double ring = 128, stroke = 3, face = 102;
        double r = (ring - stroke) / 2, c = ring / 2;

        var track = new Ellipse { Width = ring - stroke, Height = ring - stroke, StrokeThickness = stroke, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        track.SetResourceReference(Shape.StrokeProperty, "GridLineBrush");

        // 고리: 위에서 시작해 105도, 끝은 둥글게
        double end = (-90 + 105) * Math.PI / 180;
        var figure = new PathFigure { StartPoint = new Point(c, c - r), IsClosed = false };
        figure.Segments!.Add(new ArcSegment { Point = new Point(c + r * Math.Cos(end), c + r * Math.Sin(end)), Size = new Size(r, r), SweepDirection = SweepDirection.Clockwise });
        _spin = new RotateTransform(0, c, c);
        var arc = new Path
        {
            Data = new PathGeometry { Figures = new PathFigures { figure } }, StrokeThickness = stroke, Width = ring, Height = ring,
            StrokeLineCap = PenLineCap.Round, RenderTransform = _spin,
        };
        arc.SetResourceReference(Shape.StrokeProperty, "AccentBrush");

        var image = new Image
        {
            Width = face, Height = face, Stretch = Stretch.UniformToFill,
            Clip = new EllipseGeometry(new Rect(0, 0, face, face)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        image.SetResourceReference(Image.SourceProperty, "MascotProfileImage");
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);

        var mark = new Grid { Width = ring, Height = ring, HorizontalAlignment = HorizontalAlignment.Center };
        mark.Children.Add(track);
        mark.Children.Add(image);
        mark.Children.Add(arc);

        var name = new TextBlock { Text = AppInfo.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 22, 0, 0) };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _status = new TextBlock { FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Opacity = 0, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 360 };
        _status.SetResourceReference(TextBlock.ForegroundProperty, "WaitingBrush");

        var stack = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 40),
            RenderTransformOrigin = new RelativePoint(0.5, 0.4, RelativeUnit.Relative), RenderTransform = _markScale,
        };
        stack.Children.Add(mark);
        stack.Children.Add(name);
        stack.Children.Add(_status);
        Children.Add(stack);

        Loaded += (_, _) =>
        {
            if (_done) return;
            _spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.15)) { Forever = true });
            // 오래 걸릴 때만 무엇을 하는지 보여줌 (빨리 끝나면 글자 없이 조용히 넘어감)
            var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            later.Tick += (_, _) =>
            {
                later.Stop();
                if (!_done) _status.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(300)));
            };
            later.Start();
        };
    }

    public void SetStatus(string text) => _status.Text = text;

    public string StatusForTest => _status.Text;

    // 준비 끝: 본문(reveal)은 98.5% 에서 100% 로 커지며 나타나고, 얼굴은 살짝 커지며 이 화면과 함께 흐려짐.
    // 너무 빨리 끝나도 번쩍이지 않게 처음 뜬 뒤 0.45초는 보여 줌
    public async Task FinishAsync(FrameworkElement content, params UIElement[] fadeIn)
    {
        if (_done) return;
        _done = true;
        var wait = TimeSpan.FromMilliseconds(450) - (DateTime.UtcNow - _shownAt);
        if (wait > TimeSpan.Zero) await Task.Delay(wait);

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(380);
        var done = new TaskCompletionSource();

        var scale = new ScaleTransform(0.985, 0.985);
        content.RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        content.RenderTransform = scale;
        content.Opacity = 0;
        content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1, duration) { EasingFunction = ease });
        foreach (var e in fadeIn) e.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });

        _markScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.06, duration) { EasingFunction = ease });
        _markScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.06, duration) { EasingFunction = ease });
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        fade.Completed += (_, _) =>
        {
            this.Visibility = Visibility.Collapsed;
            _spin.BeginAnimation(RotateTransform.AngleProperty, null);   // 안 보이는 고리를 계속 돌리지 않게
            // 애니메이션 값을 풀고 원래 값으로 (글자가 흐려지지 않게 변환도 뗌)
            content.BeginAnimation(OpacityProperty, null);
            content.Opacity = 1;
            content.RenderTransform = null;
            foreach (var e in fadeIn)
            {
                e.BeginAnimation(OpacityProperty, null);
                e.Opacity = 1;
            }
            done.TrySetResult();
        };
        this.BeginAnimation(OpacityProperty, fade);
        await done.Task;
    }
}
