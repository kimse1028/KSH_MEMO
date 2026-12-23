using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KshMahjong.Views;

// 잘못 읽은 패 고치기: 화면에서 잘라 온 그림 + 패 37장 중에서 고르기
public sealed class TilePicker : StackPanel
{
    private const double Tile = 38;
    private static readonly int[][] Rows =
    {
        new[] { 0, 1, 2, 3, 4, 5, 6, 7, 8, 34 }, new[] { 9, 10, 11, 12, 13, 14, 15, 16, 17, 35 },
        new[] { 18, 19, 20, 21, 22, 23, 24, 25, 26, 36 }, new[] { 27, 28, 29, 30, 31, 32, 33 },
    };

    public event Action<int>? Picked;           // -1 = 패가 아님
    public event Action? Cancelled;
    private readonly Dictionary<int, Border> _cells = new();

    // read: 지금 읽은 패 (-1 = 못 읽음)
    public TilePicker(IImage picture, int read)
    {
        var shot = new Border { Width = 72, Height = 96, CornerRadius = new CornerRadius(9), ClipToBounds = true, Child = new Image { Source = picture, Stretch = Stretch.Fill } };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, 0, 0) };
        text.Children.Add(Ui.Text("화면의 이 패는?", 24, "TextBrush", FontWeight.Bold));
        text.Children.Add(Ui.Text(read >= 0 ? $"지금은 {Tiles.Name(read)}. 고르면 이 모양을 기억함" : "못 읽었음. 고르면 이 모양을 기억함", 13.5, "SecondaryBrush", margin: new Thickness(0, 5, 0, 0)));
        Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { shot, text } });

        var grid = new StackPanel { Spacing = 6, Margin = new Thickness(-4, 24, 0, 0) };
        foreach (var row in Rows)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (int id in row)
            {
                var cell = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = new TileView(id, Tile), Margin = new Thickness(id >= 34 ? 8 : 0, 0, 0, 0) };
                if (id == read) cell.Res(Border.BackgroundProperty, "PressedBrush");
                cell.Clickable(() => Picked?.Invoke(id));
                _cells[id] = cell;
                line.Children.Add(cell);
            }
            grid.Children.Add(line);
        }
        Children.Add(grid);

        var none = new Button { Content = "패가 아님", FontSize = 13 }.Themed("TextButton");
        none.Click += (_, _) => Picked?.Invoke(-1);
        var keep = new Button { Content = "그대로 두기", FontSize = 13 }.Themed("TextButton");
        keep.Click += (_, _) => Cancelled?.Invoke();
        var foot = Ui.Row(6, keep, none);
        foot.Margin = new Thickness(-8, 14, 0, 0);
        Children.Add(foot);
    }

    public Control CellForTest(int tile) => _cells[tile];
}
