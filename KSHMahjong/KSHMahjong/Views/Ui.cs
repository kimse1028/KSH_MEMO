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

    // 이유 한 줄: 굵은 결론 + 근거, 오른쪽에 관련된 패 (정답 화면, 대국 훈수)
    public static Control Reason(Reason r)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Text(r.Title, 14, "TextBrush", FontWeight.SemiBold).Wrap());
        if (r.Detail.Length > 0) text.Children.Add(Text(r.Detail, 12.5, "SecondaryBrush", margin: new Thickness(0, 2, 0, 0)).Wrap());
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        line.Children.Add(text);
        if (r.Tiles.Count > 0)
        {
            var tiles = new WrapPanel { MaxWidth = 26 * 6 + 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
            foreach (int id in r.Tiles.Take(12)) tiles.Children.Add(new TileView(id, 24) { Margin = new Thickness(0, 0, 2, 2) });
            line.Children.Add(tiles.At(0, 1));
        }
        return line;
    }

    public static string Seconds(double s) => $"{s:0.0}초";
}
