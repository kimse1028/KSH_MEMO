using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace KshMahjong.Views;

// 판 (위에서 본 모습): 가운데 = 장·남은 패·도라 표시패, 네 변 = 자리 바람과 버림패
//  작혼처럼 옆 사람 버림패는 옆으로, 맞은편은 거꾸로 놓임 (실전에서 읽는 모양 그대로 눈에 익히려고)
public sealed class TableView : Grid
{
    private const double TileWidth = 30;
    private readonly RiverView[] _rivers = new RiverView[4];
    private readonly TextBlock[] _winds = new TextBlock[4];
    private readonly Border[] _sticks = new Border[4];
    private readonly TextBlock _round = new() { FontSize = Ui.Body, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center };      // 원래: 15
    private readonly TextBlock _left = new() { FontSize = Ui.Foot, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 7) };
    private readonly StackPanel _dora = new() { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };

    public TableView()
    {
        for (int i = 0; i < 4; i++) _rivers[i] = new RiverView(TileWidth);
        double inner = _rivers[0].Width, side = _rivers[0].Height + 8;
        ColumnDefinitions = new ColumnDefinitions { new(side, GridUnitType.Pixel), new(inner, GridUnitType.Pixel), new(side, GridUnitType.Pixel) };
        RowDefinitions = new RowDefinitions { new(side, GridUnitType.Pixel), new(inner, GridUnitType.Pixel), new(side, GridUnitType.Pixel) };
        Width = Height = inner + side * 2;

        // 자리: 0 나(아래) 1 하가(오른쪽) 2 대면(위) 3 상가(왼쪽)
        (int Row, int Col, double Angle, HorizontalAlignment H, VerticalAlignment V)[] seats =
        {
            (2, 1, 0, HorizontalAlignment.Center, VerticalAlignment.Bottom),
            (1, 2, -90, HorizontalAlignment.Right, VerticalAlignment.Center),
            (0, 1, 180, HorizontalAlignment.Center, VerticalAlignment.Top),
            (1, 0, 90, HorizontalAlignment.Left, VerticalAlignment.Center),
        };
        var center = new Grid();
        for (int i = 0; i < 4; i++)
        {
            var s = seats[i];
            var turned = new LayoutTransformControl { LayoutTransform = new RotateTransform(s.Angle), Child = _rivers[i], HorizontalAlignment = s.H, VerticalAlignment = s.V };
            SetRow(turned, s.Row);
            SetColumn(turned, s.Col);
            Children.Add(turned);

            // 자리 바람 (가운데 판의 그 사람 쪽 변, 글자는 늘 바로) + 바깥쪽에 리치 봉
            bool upright = i is 1 or 3;
            _winds[i] = new TextBlock { FontSize = 16, HorizontalAlignment = s.H, VerticalAlignment = s.V, Margin = new Thickness(upright ? 21 : 0, upright ? 0 : 18) };
            _sticks[i] = new Border
            {
                Width = upright ? 6 : 74, Height = upright ? 74 : 6, CornerRadius = new CornerRadius(3), Background = Brushes.White,
                HorizontalAlignment = s.H, VerticalAlignment = s.V, Margin = new Thickness(7),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)), BorderThickness = new Thickness(0.8),
                Child = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.Parse("#D9483B")) },
            };
            center.Children.Add(_winds[i]);
            center.Children.Add(_sticks[i]);
        }

        _round.Res(TextBlock.ForegroundProperty, "TextBrush");
        _left.Res(TextBlock.ForegroundProperty, "SecondaryBrush");
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(_round);
        middle.Children.Add(_left);
        middle.Children.Add(_dora);
        center.Children.Add(middle);

        var plate = new Border { CornerRadius = new CornerRadius(16), Child = center };
        plate.Res(Border.BackgroundProperty, "SurfaceBrush");
        SetRow(plate, 1);
        SetColumn(plate, 1);
        Children.Add(plate);
    }

    public void Show(HandView v)
    {
        bool Dora(int id) => v.DoraCount(id) > 0;
        for (int i = 0; i < 4; i++)
        {
            _rivers[i].Set(v.Rivers[i], Dora);
            bool riichi = v.RiichiIndex(i) >= 0;
            _winds[i].Text = Tiles.Name(v.WindOf(i));
            _winds[i].FontWeight = riichi || i == 0 ? FontWeight.Bold : FontWeight.Normal;
            _winds[i].Res(TextBlock.ForegroundProperty, riichi ? "HoldTextBrush" : i == 0 ? "TextBrush" : "SecondaryBrush");
            _sticks[i].Opacity = riichi ? 1 : 0;
        }
        _round.Text = Tiles.Name(v.RoundWind) + "장 " + v.Turn + "순";
        // 뽑을 수 있는 패 70장에서 버려진 만큼 + 내가 방금 뽑은 한 장
        _left.Text = $"남은 패 {Math.Max(0, 69 - v.Rivers.Sum(r => r.Count))}";
        _dora.Children.Clear();
        foreach (int id in v.DoraIndicators)
        {
            var tile = new TileView(id, 32);
            ToolTip.SetTip(tile, $"도라 표시패 {Tiles.Name(id)} · 도라는 {Tiles.Name(Tiles.DoraFrom(id))}");
            _dora.Children.Add(tile);
        }
    }

    public void Mark(IEnumerable<int> kinds, int seat = -1)
    {
        var list = kinds.ToList();
        for (int i = 0; i < 4; i++) _rivers[i].Mark(seat < 0 || seat == i ? list : Array.Empty<int>());
    }
}
