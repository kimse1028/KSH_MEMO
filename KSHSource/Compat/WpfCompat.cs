// v3.5 Mac 판: KSH Source(WPF) 코드를 Avalonia 로 옮기면서 자주 나오는 WPF 이름을 그대로 쓰게 해 주는 얇은 다리.
// 화면 만드는 코드(Views/*.cs)를 WPF 판과 거의 같은 모양으로 두려고 씀 -> 두 판을 나란히 놓고 고치기 쉬움.
// 여기 없는 것(이벤트 이름, XAML)은 각 파일에서 직접 Avalonia 식으로 바꿈
global using FrameworkElement = Avalonia.Controls.Control;
global using UIElement = Avalonia.Controls.Control;
global using DependencyObject = Avalonia.AvaloniaObject;
global using DropShadowEffect = Avalonia.Media.DropShadowDirectionEffect;
global using RoutedEventArgs = Avalonia.Interactivity.RoutedEventArgs;
global using static HinamizawaGit.Compat.Wpf;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace HinamizawaGit.Compat;

public enum Visibility { Visible, Hidden, Collapsed }

[Flags]
public enum ModifierKeys { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

public enum EasingMode { EaseOut, EaseIn, EaseInOut }

public interface IEasingFunction { double Ease(double t); }

public sealed class CubicEase : IEasingFunction
{
    public EasingMode EasingMode { get; set; } = EasingMode.EaseOut;
    public double Ease(double t) => EasingMode switch
    {
        EasingMode.EaseIn => t * t * t,
        EasingMode.EaseOut => 1 - Math.Pow(1 - t, 3),
        _ => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(-2 * t + 2, 3) / 2,
    };
}

public sealed class QuadraticEase : IEasingFunction
{
    public EasingMode EasingMode { get; set; } = EasingMode.EaseOut;
    public double Ease(double t) => EasingMode switch
    {
        EasingMode.EaseIn => t * t,
        EasingMode.EaseOut => 1 - (1 - t) * (1 - t),
        _ => t < 0.5 ? 2 * t * t : 1 - Math.Pow(-2 * t + 2, 2) / 2,
    };
}

public sealed class SineEase : IEasingFunction
{
    public EasingMode EasingMode { get; set; } = EasingMode.EaseOut;
    public double Ease(double t) => EasingMode switch
    {
        EasingMode.EaseIn => 1 - Math.Cos(t * Math.PI / 2),
        EasingMode.EaseOut => Math.Sin(t * Math.PI / 2),
        _ => -(Math.Cos(Math.PI * t) - 1) / 2,
    };
}

public sealed class BackEase : IEasingFunction
{
    public EasingMode EasingMode { get; set; } = EasingMode.EaseOut;
    public double Amplitude { get; set; } = 1;
    public double Ease(double t)
    {
        double In(double x) => x * x * x - x * Amplitude * Math.Sin(x * Math.PI);
        return EasingMode switch
        {
            EasingMode.EaseIn => In(t),
            EasingMode.EaseOut => 1 - In(1 - t),
            _ => t < 0.5 ? In(2 * t) / 2 : (1 - In(2 - 2 * t)) / 2 + 0.5,
        };
    }
}

// WPF DoubleAnimation 자리: From(없으면 지금 값) -> To, Duration, EasingFunction, BeginTime, Completed
public sealed class DoubleAnimation
{
    public double? From { get; set; }
    public double? To { get; set; }
    public TimeSpan Duration { get; set; }
    public TimeSpan? BeginTime { get; set; }
    public IEasingFunction? EasingFunction { get; set; }
    public bool AutoReverse { get; set; }
    public bool Forever { get; set; }
    public event EventHandler? Completed;

    public DoubleAnimation() { }
    public DoubleAnimation(double to, TimeSpan duration) { To = to; Duration = duration; }
    public DoubleAnimation(double from, double to, TimeSpan duration) { From = from; To = to; Duration = duration; }

    internal void RaiseCompleted() => Completed?.Invoke(this, EventArgs.Empty);
}

public static class Wpf
{
    // ---------- 보이기 (WPF Visibility) ----------
    // Hidden = 자리는 차지하고 안 보임 (Avalonia 엔 없어서 투명 + 안 눌리게)
    private static readonly AttachedProperty<bool> HiddenProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, bool>("WpfHidden");

    extension(Control c)
    {
        public Visibility Visibility
        {
            get => !c.IsVisible ? Visibility.Collapsed : c.GetValue(HiddenProperty) ? Visibility.Hidden : Visibility.Visible;
            set
            {
                bool hidden = value == Visibility.Hidden;
                if (hidden != c.GetValue(HiddenProperty))
                {
                    c.SetValue(HiddenProperty, hidden);
                    c.Opacity = hidden ? 0 : 1;
                    c.IsHitTestVisible = !hidden;
                }
                c.IsVisible = value != Visibility.Collapsed;
            }
        }

        // WPF FrameworkElement.ToolTip
        public object? ToolTip
        {
            get => Avalonia.Controls.ToolTip.GetTip(c);
            set => Avalonia.Controls.ToolTip.SetTip(c, value);
        }

        public double ActualWidth => c.Bounds.Width;
        public double ActualHeight => c.Bounds.Height;
        public bool IsMouseOver => c.IsPointerOver;
    }

    // WPF SetResourceReference: 테마를 바꾸면 따라 바뀌는 자원 묶기
    public static void SetResourceReference(this StyledElement el, AvaloniaProperty prop, string key)
        => el.Bind(prop, el.GetResourceObservable(key));

    // 자원에서 찾은 ControlTheme 을 입힘 (WPF Style="{StaticResource X}" 자리)
    public static T Styled<T>(this T el, string key) where T : StyledElement
    {
        el.Theme = KshUi.Theme(key);
        return el;
    }

    // ---------- 움직임 (WPF BeginAnimation) ----------
    // 같은 대상·속성에 새로 걸면 앞의 것은 멈춤. null 이면 멈추기만 함.
    // 점검 모드(창을 실제로 안 그림)에서는 바로 끝 값 (캡처가 움직이는 중간 모습이 되지 않게)
    public static bool InstantAnimations { get; set; }

    public static void BeginAnimation(this AvaloniaObject target, AvaloniaProperty prop, DoubleAnimation? anim)
    {
        var channel = prop.Name + "#" + prop.OwnerType.Name;
        Tween.Stop(target, channel);
        if (anim == null) return;
        double from = anim.From ?? Convert.ToDouble(target.GetValue(prop) ?? 0.0);
        double to = anim.To ?? from;
        var host = (target as Visual) ?? App.MainVisual;
        double ms = InstantAnimations || host == null ? 0 : anim.Duration.TotalMilliseconds;
        double delay = InstantAnimations ? 0 : anim.BeginTime?.TotalMilliseconds ?? 0;
        var ease = anim.EasingFunction;
        if (ms <= 0 && delay <= 0)
        {
            target.SetValue(prop, to);
            Dispatcher.UIThread.Post(anim.RaiseCompleted);
            return;
        }
        if (anim.From != null && delay > 0) target.SetValue(prop, from);
        // AutoReverse 는 WPF 처럼 갔다(Duration) 오기(Duration) = 두 배 시간
        double run = anim.AutoReverse ? ms * 2 : ms;
        double total = run + delay;
        Tween.Run(host!, target, channel, total, Tween.Linear, t =>
        {
            double now = t * total - delay;
            if (now < 0) return;
            double local = Math.Clamp(now / Math.Max(1, run), 0, 1);
            if (anim.AutoReverse) local = local <= 0.5 ? local * 2 : (1 - local) * 2;
            double k = ease?.Ease(local) ?? local;
            target.SetValue(prop, from + (to - from) * k);
        }, () =>
        {
            if (!anim.AutoReverse) target.SetValue(prop, to);
            anim.RaiseCompleted();
            if (anim.Forever) target.BeginAnimation(prop, anim);
        });
    }

    // ---------- 스레드 ----------
    public static void BeginInvoke(this Dispatcher d, Action action) => d.Post(action);
    public static void BeginInvoke(this Dispatcher d, DispatcherPriority priority, Action action) => d.Post(action, priority);
    public static void BeginInvoke(this Dispatcher d, Action action, DispatcherPriority priority) => d.Post(action, priority);

    // ---------- 스크롤 ----------
    extension(ScrollViewer sv)
    {
        public double VerticalOffset => sv.Offset.Y;
        public double HorizontalOffset => sv.Offset.X;
        public double ViewportHeight => sv.Viewport.Height;
        public double ViewportWidth => sv.Viewport.Width;
        public double ExtentHeight => sv.Extent.Height;
        public double ExtentWidth => sv.Extent.Width;
        public double ScrollableHeight => Math.Max(0, sv.Extent.Height - sv.Viewport.Height);
    }

    public static void ScrollToVerticalOffset(this ScrollViewer sv, double y) => sv.Offset = new Vector(sv.Offset.X, Math.Max(0, y));
    public static void ScrollToHorizontalOffset(this ScrollViewer sv, double x) => sv.Offset = new Vector(Math.Max(0, x), sv.Offset.Y);
    public static void ScrollToTop(this ScrollViewer sv) => sv.ScrollToHome();

    // ---------- 글 칸 ----------
    extension(TextBox box)
    {
        public int SelectionLength
        {
            get => Math.Abs(box.SelectionEnd - box.SelectionStart);
            set => box.SelectionEnd = Math.Min(box.SelectionStart, box.SelectionEnd) + value;
        }

        public string SelectedTextCompat => box.SelectedText;
    }

    // WPF TextBox.LineCount / GetRectFromCharacterIndex / ExtentHeight (안쪽 TextPresenter 의 글자 배치로)
    private static Avalonia.Controls.Presenters.TextPresenter? Presenter(TextBox box)
        => box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault();

    extension(TextBox box)
    {
        public int LineCount => Presenter(box)?.TextLayout.TextLines.Count ?? -1;
        public double ExtentHeight => Presenter(box)?.TextLayout.Height ?? box.Bounds.Height;
    }

    // 글자 위치의 칸 (글상자 기준 좌표). 못 찾으면 빈 Rect
    public static Rect GetRectFromCharacterIndex(this TextBox box, int index)
    {
        if (Presenter(box) is not { } presenter) return default;
        var r = presenter.TextLayout.HitTestTextPosition(Math.Clamp(index, 0, (box.Text ?? "").Length));
        return presenter.TranslatePoint(r.Position, box) is { } at ? new Rect(at, r.Size) : default;
    }

    public static void Select(this TextBox box, int start, int length)
    {
        // CaretIndex 를 따로 넣으면 고른 것이 풀림 (Avalonia 는 SelectionEnd 가 곧 커서 자리)
        box.SelectionStart = start;
        box.SelectionEnd = start + length;
    }

    // ---------- 목록 ----------
    // WPF ItemsControl.ContainerFromElement(list, 누른 요소): 누른 요소가 들어 있는 줄
    extension(ItemsControl)
    {
        public static Control? ContainerFromElement(ItemsControl list, object? element)
        {
            for (var v = element as Visual; v != null && v != list; v = v.GetVisualParent())
                if (v is Control c && list.IndexFromContainer(c) >= 0) return c;
            return null;
        }
    }

    // WPF visual.TransformToAncestor(a).Transform(p)
    public static PointTransform TransformToAncestor(this Visual v, Visual ancestor) => new(v, ancestor);
    public static PointTransform TransformToVisual(this Visual v, Visual other) => new(v, other);

    public readonly record struct PointTransform(Visual From, Visual To)
    {
        public Point Transform(Point p) => From.TranslatePoint(p, To) ?? throw new InvalidOperationException("서로 이어진 요소가 아님");
    }

    // ---------- 글자 ----------
    public static string PlainText(this TextBlock tb)
        => !string.IsNullOrEmpty(tb.Text) ? tb.Text : string.Concat(tb.Inlines?.Select(InlineText) ?? []);

    private static string InlineText(Inline inline) => inline switch
    {
        Run r => r.Text ?? "",
        Span s => string.Concat(s.Inlines.Select(InlineText)),
        LineBreak => "\n",
        Hyperlink h => h.PlainText,
        _ => "",
    };
}

// WPF FontWeights / Cursors / Colors 이름
public static class FontWeights
{
    public static readonly FontWeight Normal = FontWeight.Normal;
    public static readonly FontWeight Medium = FontWeight.Medium;
    public static readonly FontWeight SemiBold = FontWeight.SemiBold;
    public static readonly FontWeight Bold = FontWeight.Bold;
    public static readonly FontWeight Light = FontWeight.Light;
}

// WPF MenuItem.InputGestureText / IsCheckable (글자 -> Avalonia KeyGesture, ToggleType)
public static class MenuCompat
{
    extension(MenuItem mi)
    {
        public string InputGestureText
        {
            get => mi.InputGesture?.ToString() ?? "";
            set
            {
                if (string.IsNullOrWhiteSpace(value)) { mi.InputGesture = null; return; }
                var g = value.Replace("Ctrl+", Platform.IsMac ? "Meta+" : "Ctrl+").Replace("Del", "Delete").Replace("Deletete", "Delete")
                             .Replace("←", "Left").Replace("→", "Right").Replace("↑", "Up").Replace("↓", "Down");
                try { mi.InputGesture = KeyGesture.Parse(g); }
                catch { mi.InputGesture = null; }
            }
        }

        public bool IsCheckable
        {
            get => mi.ToggleType != MenuItemToggleType.None;
            set => mi.ToggleType = value ? MenuItemToggleType.CheckBox : MenuItemToggleType.None;
        }
    }
}

// WPF Hyperlink (글 속 링크). Avalonia 엔 누를 수 있는 Inline 이 없어서 글 속에 작은 TextBlock 을 넣음
// (한 덩어리라 링크 가운데서 줄이 안 바뀜. 긴 주소는 그 안에서 줄바꿈)
public sealed class Hyperlink : InlineUIContainer
{
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 640, Background = Brushes.Transparent };

    public Hyperlink()
    {
        Child = _text;
        BaselineAlignment = BaselineAlignment.TextBottom;
        _text.Bind(TextBlock.ForegroundProperty, this.GetObservable(ForegroundProperty));
        _text.Bind(TextBlock.FontSizeProperty, this.GetObservable(FontSizeProperty));
        _text.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton == MouseButton.Left) Click?.Invoke(this, new RoutedEventArgs());
        };
    }

    public Hyperlink(Inline first) : this() => _text.Inlines!.Add(first);

    public InlineCollection Inlines => _text.Inlines!;
    public new TextDecorationCollection? TextDecorations { get => _text.TextDecorations; set => _text.TextDecorations = value; }
    public Cursor? Cursor { get => _text.Cursor; set => _text.Cursor = value; }
    public object? ToolTip { get => Avalonia.Controls.ToolTip.GetTip(_text); set => Avalonia.Controls.ToolTip.SetTip(_text, value); }
    public string PlainText => _text.PlainText();

    public event EventHandler<PointerEventArgs>? PointerEntered { add => _text.PointerEntered += value; remove => _text.PointerEntered -= value; }
    public event EventHandler<PointerEventArgs>? PointerExited { add => _text.PointerExited += value; remove => _text.PointerExited -= value; }
    public event EventHandler<RoutedEventArgs>? Click;
}

public static class FontStyles
{
    public static readonly FontStyle Normal = FontStyle.Normal;
    public static readonly FontStyle Italic = FontStyle.Italic;
}

public static class Cursors
{
    public static readonly Cursor Hand = new(StandardCursorType.Hand);
    public static readonly Cursor Arrow = new(StandardCursorType.Arrow);
    public static readonly Cursor IBeam = new(StandardCursorType.Ibeam);
    public static readonly Cursor SizeWE = new(StandardCursorType.SizeWestEast);
    public static readonly Cursor SizeNS = new(StandardCursorType.SizeNorthSouth);
    public static readonly Cursor Wait = new(StandardCursorType.Wait);
    public static readonly Cursor No = new(StandardCursorType.No);
}

// WPF Keyboard: 지금 눌린 보조 키 (창이 받은 마지막 키·마우스 입력으로 앎). Mac 은 ⌘ 를 Ctrl 로 봄
public static class Keyboard
{
    public static ModifierKeys Modifiers { get; private set; }

    public static void Track(KeyModifiers m)
    {
        var r = ModifierKeys.None;
        if (m.HasFlag(KeyModifiers.Shift)) r |= ModifierKeys.Shift;
        if (m.HasFlag(KeyModifiers.Alt)) r |= ModifierKeys.Alt;
        if (m.HasFlag(Platform.Command)) r |= ModifierKeys.Control;
        if (!Platform.IsMac && m.HasFlag(KeyModifiers.Meta)) r |= ModifierKeys.Windows;
        Modifiers = r;
    }

    // 점검 모드: 보조 키를 누른 척
    public static void SetForTest(ModifierKeys m) => Modifiers = m;

    public static IInputElement? FocusedElement => App.MainTopLevel?.FocusManager?.GetFocusedElement();

    public static void Focus(IInputElement? el) => el?.Focus();
}

// WPF Clipboard (비동기라 쓰기는 던져 두고, 읽기는 Task)
public static class Clipboard
{
    public static void SetText(string text)
    {
        LastSetForTest = text;
        var cb = App.MainTopLevel?.Clipboard;
        if (cb == null) return;
        _ = cb.SetTextAsync(text);
    }

    public static string? LastSetForTest { get; private set; }

    public static async Task<string?> GetTextAsync()
    {
        var cb = App.MainTopLevel?.Clipboard;
        return cb == null ? null : await cb.TryGetTextAsync();
    }
}

// WPF VisualTreeHelper
public static class VisualTreeHelper
{
    public static DependencyObject? GetParent(DependencyObject d) => (d as Visual)?.GetVisualParent();
    public static int GetChildrenCount(DependencyObject d) => (d as Visual)?.GetVisualChildren().Count() ?? 0;
    public static DependencyObject GetChild(DependencyObject d, int i) => ((Visual)d).GetVisualChildren().ElementAt(i);
}

// WPF ToolTipService (보이기까지 기다리는 시간)
public static class ToolTipService
{
    public static void SetInitialShowDelay(Control c, int ms) => ToolTip.SetShowDelay(c, ms);
    public static void SetShowDuration(Control c, int ms) { }
    public static void SetBetweenShowDelay(Control c, int ms) => ToolTip.SetBetweenShowDelay(c, ms);
    public static void SetShowOnDisabled(Control c, bool on) => ToolTip.SetShowOnDisabled(c, on);
    public static void SetPlacement(Control c, PlacementMode mode) => ToolTip.SetPlacement(c, mode);
}

// WPF PasswordBox 자리: 글자를 • 로 가린 글 칸
public class PasswordBox : TextBox
{
    protected override Type StyleKeyOverride => typeof(TextBox);

    public PasswordBox()
    {
        Text = "";
        PasswordChar = '•';
        RevealPassword = false;
    }

    public string Password
    {
        get => Text ?? "";
        set => Text = value;
    }

    public event EventHandler<RoutedEventArgs>? PasswordChanged
    {
        add => _passwordChanged += value;
        remove => _passwordChanged -= value;
    }

    private EventHandler<RoutedEventArgs>? _passwordChanged;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty) _passwordChanged?.Invoke(this, new RoutedEventArgs());
    }
}

