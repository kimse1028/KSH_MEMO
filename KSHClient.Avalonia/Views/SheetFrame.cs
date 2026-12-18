using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace KshClient.Views;

// 창 가운데 뜨는 대화상자 틀 (WPF 판 Views/SheetFrame.cs 와 같은 모양): [아이콘] 제목 / 작은 설명 · 본문 · 오른쪽 아래 버튼들
// 그림자는 뒤에 깐 빈 판(ShadowLayer)이 그림 (Avalonia 는 그림자 있는 Border 가 안쪽 내용을 못 그리는 경우가 있어서 따로)
public sealed class SheetFrame : Panel
{
    public StackPanel Body { get; } = new();
    public string TitleText { get; }
    private readonly StackPanel _buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _subtitle;
    private readonly Border _shadow;

    // Esc / 바깥 누르기로 닫아도 되는지 (작업 중 시트는 false)
    public bool Dismissible { get; set; } = true;

    public SheetFrame(string title, string? subtitle, double width, IImage? icon = null)
    {
        Width = width;
        _shadow = new Border { CornerRadius = new CornerRadius(16) }.Res(Border.BackgroundProperty, "SurfaceBrush");
        Children.Add(_shadow);
        UpdateShadow();

        var card = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(26, 22, 26, 22) }.Res(Border.BackgroundProperty, "SurfaceBrush");
        var stack = new StackPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (icon != null)
        {
            var image = new Image { Source = icon, Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            head.Children.Add(image);
        }
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var t = new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }.Res(TextBlock.ForegroundProperty, "TextBrush");
        titles.Children.Add(t);
        TitleText = title;
        _subtitle = new TextBlock { Text = subtitle ?? "", FontSize = 12, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap }
            .Res(TextBlock.ForegroundProperty, "MutedBrush");
        _subtitle.IsVisible = !string.IsNullOrEmpty(subtitle);
        titles.Children.Add(_subtitle);
        head.Children.Add(titles);
        stack.Children.Add(head);
        stack.Children.Add(Body);
        _buttons.Margin = new Thickness(0, 22, 0, 0);
        stack.Children.Add(_buttons);
        card.Child = stack;
        Children.Add(card);
    }

    // 다크 모드면 그림자를 진하게 (WPF 판 DropShadowEffect Opacity 0.22)
    public void UpdateShadow()
        => _shadow.BoxShadow = BoxShadows.Parse(Services.ThemeManager.IsDark ? "0 6 30 0 #66000000" : "0 6 30 0 #38000000");

    public string Subtitle
    {
        get => _subtitle.Text ?? "";
        set
        {
            _subtitle.Text = value;
            _subtitle.IsVisible = !string.IsNullOrEmpty(value);
        }
    }

    public Button AddButton(string text, string style, Action click, bool isDefault = false)
    {
        var b = new Button { Content = text, MinWidth = 84, Margin = new Thickness(_buttons.Children.Count == 0 ? 0 : 8, 0, 0, 0), IsDefault = isDefault }.Themed(style);
        b.Click += (_, _) => click();
        _buttons.Children.Add(b);
        return b;
    }

    public IEnumerable<Button> ButtonsForTest => _buttons.Children.OfType<Button>();

    public void ClearButtons() => _buttons.Children.Clear();

    public static TextBlock Section(string text, double top = 0)
        => new TextBlock { Text = text, Margin = new Thickness(2, top, 0, 8) }.Themed("SectionHeader");

    public static TextBlock Note(string text, double top = 0)
        => new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, top, 0, 0), TextWrapping = TextWrapping.Wrap }
            .Res(TextBlock.ForegroundProperty, "SecondaryBrush");

    public static ToggleButton Switch(bool on)
        => new ToggleButton { IsChecked = on, VerticalAlignment = VerticalAlignment.Center }.Themed("Switch");

    // [제목 / 설명 ............ 스위치]. 줄 아무 데나 눌러도 켜고 끔. Detail = 설명 글 (말투가 바뀌면 고쳐 씀)
    public sealed class Row : Border
    {
        public TextBlock Detail { get; init; } = null!;
    }

    public static Row SwitchRow(string title, string description, ToggleButton toggle, Action<bool>? changed = null)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
        var t = new TextBlock { Text = title, FontSize = 13 }.Res(TextBlock.ForegroundProperty, "TextBrush");
        var d = new TextBlock { Text = description, FontSize = 11, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap }
            .Res(TextBlock.ForegroundProperty, "MutedBrush");
        text.Children.Add(t);
        text.Children.Add(d);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        grid.Children.Add(text);
        Grid.SetColumn(toggle, 1);
        grid.Children.Add(toggle);
        var row = new Row
        {
            CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 11, 12, 11), Child = grid,
            Cursor = KshUi.Hand, Margin = new Thickness(0, 0, 0, 6), Detail = d,
        }.Res(Border.BackgroundProperty, "BgBrush");
        toggle.Click += (_, _) => changed?.Invoke(toggle.IsChecked == true);
        row.PointerReleased += (_, e) =>
        {
            if (e.InitialPressMouseButton != Avalonia.Input.MouseButton.Left || !row.IsPointerOver) return;
            if (e.Source is Visual v && (v == toggle || v.FindAncestorOfType<ToggleButton>() == toggle)) return;
            toggle.IsChecked = toggle.IsChecked != true;
            changed?.Invoke(toggle.IsChecked == true);
        };
        return row;
    }
}
