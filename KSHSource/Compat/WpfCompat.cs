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
        Tween.Run(host!, target, channel, ms + delay, t =>
        {
            double total = ms + delay;
            double local = total <= 0 ? 1 : Math.Clamp((t * total - delay) / Math.Max(1, ms), 0, 1);
            if (t * total < delay) return;
            double k = ease?.Ease(local) ?? local;
            if (anim.AutoReverse) k = k <= 0.5 ? k * 2 : (1 - k) * 2;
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

    public static void Select(this TextBox box, int start, int length)
    {
        box.SelectionStart = start;
        box.SelectionEnd = start + length;
        box.CaretIndex = start + length;
    }

    // ---------- 글자 ----------
    public static string PlainText(this TextBlock tb)
        => !string.IsNullOrEmpty(tb.Text) ? tb.Text : string.Concat(tb.Inlines?.Select(InlineText) ?? []);

    private static string InlineText(Inline inline) => inline switch
    {
        Run r => r.Text ?? "",
        Span s => string.Concat(s.Inlines.Select(InlineText)),
        LineBreak => "\n",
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
        var cb = App.MainTopLevel?.Clipboard;
        if (cb == null) return;
        _ = cb.SetTextAsync(text);
        LastSetForTest = text;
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
    public static void SetPlacement(Control c, PlacementMode mode) => ToolTip.SetPlacement(c, mode);
}

// WPF PasswordBox 자리: 글자를 • 로 가린 글 칸
public class PasswordBox : TextBox
{
    protected override Type StyleKeyOverride => typeof(TextBox);

    public PasswordBox()
    {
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
