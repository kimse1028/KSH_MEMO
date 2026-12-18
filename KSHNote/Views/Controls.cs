using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace KSHNote.Views;

// 아이콘 하나 (Icons.axaml 의 모양을 칸 크기에 맞춰 그림). 색은 감싼 버튼의 글자색(Foreground)을 그대로 따라감
// WPF 판은 아이콘 글꼴(Segoe Fluent Icons) 글자라서 FontSize 로 크기를 정했음. 여기선 Width/Height (대략 WPF FontSize x 1.3)
public sealed class GlyphIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<GlyphIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<GlyphIcon>();

    // 모양이 그려진 칸 크기 (Fluent 아이콘 20, Clear 만 12)
    public static readonly StyledProperty<double> BoxProperty =
        AvaloniaProperty.Register<GlyphIcon, double>(nameof(Box), 20);

    static GlyphIcon()
    {
        AffectsRender<GlyphIcon>(DataProperty, ForegroundProperty, BoxProperty);
    }

    public GlyphIcon()
    {
        Width = 16;
        Height = 16;
        IsHitTestVisible = false;
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double Box
    {
        get => GetValue(BoxProperty);
        set => SetValue(BoxProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || Foreground is not { } brush || Box <= 0) return;
        double s = Math.Min(Bounds.Width, Bounds.Height) / Box;
        double ox = (Bounds.Width - Box * s) / 2, oy = (Bounds.Height - Box * s) / 2;
        using (context.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(ox, oy)))
            context.DrawGeometry(brush, null, data);
    }
}

// 상태 비교 (카드 Classes.progress / done / hold). ConverterParameter = 상태 이름 ("InProgress", "Done", "Hold")
// WPF 판의 DataTrigger Binding="{Binding Status}" Value="{x:Static m:TodoStatus.InProgress}" 자리
public sealed class StatusIs : Avalonia.Data.Converters.IValueConverter
{
    public static readonly StatusIs Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => value is StickyTodo.Models.TodoStatus status && parameter is string name
           && string.Equals(status.ToString(), name, StringComparison.Ordinal);

    public object? ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        => throw new NotSupportedException();
}
