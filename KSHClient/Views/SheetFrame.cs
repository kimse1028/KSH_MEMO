using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace KshClient.Views;

// 창 가운데 뜨는 대화상자 틀 (KSH Source 의 시트와 같은 모양): [아이콘] 제목 / 작은 설명 · 본문 · 오른쪽 아래 버튼들
public sealed class SheetFrame : Border
{
    public StackPanel Body { get; } = new();
    public string TitleText { get; }
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _subtitle;

    // Esc / 바깥 누르기로 닫아도 되는지 (작업 중 시트는 false)
    public bool Dismissible { get; set; } = true;

    public SheetFrame(string title, string? subtitle, double width, ImageSource? icon = null)
    {
        Width = width;
        CornerRadius = new CornerRadius(16);
        Padding = new Thickness(26, 22, 26, 22);
        SetResourceReference(BackgroundProperty, "SurfaceBrush");
        Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.22, Color = Colors.Black };

        var stack = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (icon != null)
        {
            var image = new Image { Source = icon, Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            head.Children.Add(image);
        }
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        titles.Children.Add(t);
        TitleText = title;
        _subtitle = new TextBlock { Text = subtitle ?? "", FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
        _subtitle.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        _subtitle.Visibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible;
        titles.Children.Add(_subtitle);
        head.Children.Add(titles);
        stack.Children.Add(head);
        stack.Children.Add(Body);
        _buttons.Margin = new Thickness(0, 22, 0, 0);
        stack.Children.Add(_buttons);
        Child = stack;
    }

    public string Subtitle
    {
        get => _subtitle.Text;
        set
        {
            _subtitle.Text = value;
            _subtitle.Visibility = string.IsNullOrEmpty(value) ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    public Button AddButton(string text, string style, Action click, bool isDefault = false)
    {
        var b = new Button { Content = text, MinWidth = 84, Margin = new Thickness(_buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0), IsDefault = isDefault };
        b.SetResourceReference(StyleProperty, style);
        b.Click += (_, _) => click();
        _buttons.Children.Add(b);
        return b;
    }

    public void ClearButtons() => _buttons.Children.Clear();

    public static TextBlock Section(string text, double top = 0)
    {
        var t = new TextBlock { Text = text, Margin = new Thickness(2, top, 0, 8) };
        t.SetResourceReference(StyleProperty, "SectionHeader");
        return t;
    }

    public static TextBlock Note(string text, double top = 0)
    {
        var t = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, top, 0, 0), TextWrapping = TextWrapping.Wrap };
        t.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryBrush");
        return t;
    }

    public static ToggleButton Switch(bool on)
    {
        var t = new ToggleButton { IsChecked = on, VerticalAlignment = VerticalAlignment.Center };
        t.SetResourceReference(StyleProperty, "Switch");
        return t;
    }

    // [제목 / 설명 ............ 스위치]. 줄 아무 데나 눌러도 켜고 끔
    public static Border SwitchRow(string title, string description, ToggleButton toggle, Action<bool>? changed = null)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var t = new TextBlock { Text = title, FontSize = 13 };
        t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var d = new TextBlock { Text = description, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap };
        d.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
        text.Children.Add(t);
        text.Children.Add(d);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(text);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);
        var row = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 12, 11), Child = grid, Cursor = Cursors.Hand, Margin = new Thickness(0, 0, 0, 6) };
        row.SetResourceReference(BackgroundProperty, "BgBrush");
        toggle.Click += (_, _) => changed?.Invoke(toggle.IsChecked == true);
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && IsInside(source, toggle)) return;
            toggle.IsChecked = toggle.IsChecked != true;
            changed?.Invoke(toggle.IsChecked == true);
        };
        return row;
    }

    private static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        for (var x = d; x != null; x = VisualTreeHelper.GetParent(x))
            if (x == parent) return true;
        return false;
    }
}
