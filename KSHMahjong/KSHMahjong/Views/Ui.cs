using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KshMahjong.Views;

// 화면 코드에서 자주 쓰는 글자 만들기
internal static class Ui
{
    public static readonly (Mode Mode, string Name, string Line)[] Modes =
    {
        (Mode.Attack, "패 효율", "제일 빨리, 제일 비싸게 나는 버림패"),
        (Mode.Defense, "수비", "리치 앞에서 제일 안전한 패"),
        (Mode.Judge, "밀기·접기", "지금 밀 손인지 접을 손인지"),
    };

    public static string NameOf(Mode mode) => Modes.First(m => m.Mode == mode).Name;

    public static TextBlock Text(string text, double size, string brush = "TextBrush", FontWeight weight = FontWeight.Normal, Thickness margin = default)
    {
        var t = new TextBlock { Text = text, FontSize = size, FontWeight = weight, Margin = margin };
        t.Res(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static TextBlock Wrap(this TextBlock t)
    {
        t.TextWrapping = TextWrapping.Wrap;
        return t;
    }

    public static StackPanel Row(double spacing, params Control[] children)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = spacing };
        foreach (var c in children)
        {
            c.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(c);
        }
        return row;
    }

    public static T At<T>(this T child, int row = 0, int column = 0) where T : Control
    {
        Grid.SetRow(child, row);
        Grid.SetColumn(child, column);
        return child;
    }

    public static string Seconds(double s) => $"{s:0.0}초";
}
