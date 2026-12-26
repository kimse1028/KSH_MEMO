using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace KshMahjong.Views;

// 울거나 깡한 몸통 하나. 울어 온 패는 눕히고, 누구에게서 왔는지로 자리가 갈림 (상가 = 왼쪽, 대면 = 가운데, 하가 = 오른쪽)
public sealed class MeldView : Control
{
    private const double Gap = 1;
    private readonly Meld _meld;
    private readonly double _w, _h;
    private readonly List<int> _row = new();              // 왼쪽부터 패 id. 눕힌 자리 = _turned
    private readonly int _turned = -1, _added = -1;
    private readonly Func<int, bool> _dora;

    public MeldView(Meld meld, double tileWidth, Func<int, bool> dora)
    {
        _meld = meld;
        _dora = dora;
        _w = tileWidth;
        _h = Math.Round(tileWidth * TileArt.Ratio);
        var own = meld.Tiles.ToList();
        if (meld.Type == MeldKind.AddedKan) { _added = own[^1]; own.RemoveAt(own.Count - 1); }
        if (meld.Called >= 0)
        {
            own.Remove(meld.Called);
            _row.AddRange(own.OrderBy(Tiles.SortKey));
            _turned = meld.From switch { 3 => 0, 2 => 1, _ => _row.Count };
            _row.Insert(_turned, meld.Called);
        }
        else _row.AddRange(own.OrderBy(Tiles.SortKey));
        Width = _row.Count * (_w + Gap) - Gap + (_turned >= 0 ? _h - _w : 0);
        Height = Math.Max(_h, _added >= 0 ? 2 * _w + Gap : 0);
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
        ToolTip.SetTip(this, meld.Name + " " + string.Join(" ", meld.Tiles.Select(Tiles.Name)));
        AttachedToVisualTree += (_, _) => Services.ThemeManager.Changed += InvalidateVisual;
        DetachedFromVisualTree += (_, _) => Services.ThemeManager.Changed -= InvalidateVisual;
    }

    public override void Render(DrawingContext dc)
    {
        double x = 0, bottom = Height;
        for (int i = 0; i < _row.Count; i++)
        {
            int id = _row[i];
            if (i == _turned)
            {
                TileArt.DrawTurned(dc, new Rect(x, bottom - _w, _h, _w), id, _dora(id));
                if (_added >= 0) TileArt.DrawTurned(dc, new Rect(x, bottom - 2 * _w - Gap, _h, _w), _added, _dora(_added));
                x += _h + Gap;
                continue;
            }
            var at = new Rect(x, bottom - _h, _w, _h);
            if (_meld.Type == MeldKind.ClosedKan && (i == 0 || i == 3)) TileArt.DrawBack(dc, at);
            else TileArt.Draw(dc, at, id, _dora(id));
            x += _w + Gap;
        }
    }
}

// 대국 판: 네 사람을 작혼 화면에 앉은 그대로 놓음 (v3.13). 나 = 아래, 하가 = 오른쪽, 대면 = 위, 상가 = 왼쪽
//  - 사람(자리 이름, 점수, 리치)은 그 사람이 버린 패 바로 바깥, 그 변의 한가운데
//  - 울어 온 몸통은 그 사람의 오른손 쪽 구석부터 둘씩 (진짜 탁자에서 몸통을 놓는 자리)
//  - 작혼 같이 보기에는 얼굴이 없음: 진짜 판에 있는 얼굴과 다른 캐릭터라서, 닮은 머리색을 보고 다른 사람으로 착각하게 됨
//  원래(v3.12): 사람이 네 구석에 있었음 (하가 = 오른쪽 위, 대면 = 왼쪽 위, 상가 = 왼쪽 아래, 나 = 오른쪽 아래)
//    -> 작혼에서는 오른쪽 위에 대면, 왼쪽 위에 상가가 보여서, 모서리마다 다른 사람이 있는 꼴이라 헷갈렸음. 리치한 사람은 얼굴 테두리 색뿐이었음
public sealed class MatchTable : Grid
{
    private sealed class Seat
    {
        public required RiverView River;
        public required StackPanel Melds;
        public required TextBlock Wind, Score, Call;
        public required Border Stick, Bubble, Riichi;
        public TextBlock? Name;                             // 캐릭터 이름과 얼굴 (앱 안 대국에만)
        public Border? Ring;
        public ImageBrush? Photo;
    }

    private readonly Seat[] _seats = new Seat[4];
    private readonly double _meldTile, _doraTile;
    private readonly TextBlock _round = Ui.Text("", Ui.Body, "TextBrush", FontWeight.SemiBold);
    private readonly TextBlock _left = Ui.Text("", Ui.Foot, "SecondaryBrush");
    private readonly TextBlock _sticks = Ui.Text("", Ui.Foot, "SecondaryBrush");
    private readonly StackPanel _pot;                       // 판에 놓인 리치봉. 있을 때만
    // 패를 눌렀을 때 (화면 읽기에서 잘못 읽은 패 고치기): (자리, 버림패 몇 번째) / (자리, 몸통 몇 번째) / 도라 몇 번째
    public event Action<int, int>? RiverTapped, MeldTapped;
    public event Action<int>? DoraTapped;
    private bool _tap;
    private readonly StackPanel _dora = new() { Orientation = Orientation.Horizontal, Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center };

    // faces: 앱 안 대국 (얼굴과 이름이 있고, 여기서 두니까 조금 크게)
    //  원래(v3.12): 정사각형 508 / 448, 버림패 29 / 26
    public MatchTable(bool faces)
    {
        double tile = faces ? 27 : 25, high = Math.Round(tile * TileArt.Ratio), near = 6;
        double plate = 6 * tile + 5 + (high - tile) + 2, deep = near + 3 * high + 2 + 4;      // 가운데 판 / 버림패 세 줄의 깊이
        double side = faces ? 66 : 60, strip = faces ? 46 : 30;                               // 좌우·위아래로 사람이 놓이는 폭
        _meldTile = faces ? 20 : 19;
        _doraTile = faces ? 31 : 27;
        Width = plate + 2 * (deep + side);
        Height = plate + 2 * (deep + strip);
        static GridLength Px(double v) => new(v, GridUnitType.Pixel);
        ColumnDefinitions = new ColumnDefinitions { new(Px(side)), new(Px(deep)), new(Px(plate)), new(Px(deep)), new(Px(side)) };
        RowDefinitions = new RowDefinitions { new(Px(strip)), new(Px(deep)), new(Px(plate)), new(Px(deep)), new(Px(strip)) };

        // 버림패는 가운데 판에 붙이고 바깥으로 쌓음
        (int Row, int Col, double Angle, HorizontalAlignment H, VerticalAlignment V, Thickness Gap)[] river =
        {
            (3, 2, 0, HorizontalAlignment.Center, VerticalAlignment.Top, new(0, near, 0, 0)),
            (2, 3, -90, HorizontalAlignment.Left, VerticalAlignment.Center, new(near, 0, 0, 0)),
            (1, 2, 180, HorizontalAlignment.Center, VerticalAlignment.Bottom, new(0, 0, 0, near)),
            (2, 1, 90, HorizontalAlignment.Right, VerticalAlignment.Center, new(0, 0, near, 0)),
        };
        (HorizontalAlignment H, VerticalAlignment V)[] corner =
        {
            (HorizontalAlignment.Right, VerticalAlignment.Bottom), (HorizontalAlignment.Right, VerticalAlignment.Top),
            (HorizontalAlignment.Left, VerticalAlignment.Top), (HorizontalAlignment.Left, VerticalAlignment.Bottom),
        };

        var center = new Grid();
        for (int i = 0; i < 4; i++)
        {
            var r = river[i];
            var view = new RiverView(tile);
            int seat = i;
            view.PointerPressed += (_, e) =>
            {
                if (_tap && e.GetCurrentPoint(view).Properties.IsLeftButtonPressed && view.IndexAt(e.GetPosition(view)) is >= 0 and var at) RiverTapped?.Invoke(seat, at);
            };
            Children.Add(new LayoutTransformControl { LayoutTransform = new RotateTransform(r.Angle), Child = view, HorizontalAlignment = r.H, VerticalAlignment = r.V, Margin = r.Gap }.At(r.Row, r.Col));

            var melds = new StackPanel { Spacing = 4 };
            var place = new LayoutTransformControl { LayoutTransform = new RotateTransform(r.Angle), Child = melds, HorizontalAlignment = corner[i].H, VerticalAlignment = corner[i].V };
            SetRowSpan(place, 5);
            SetColumnSpan(place, 5);
            Children.Add(place);
            _seats[i] = Person(i, view, melds, faces);

            // ----- 가운데 판: 바람, 리치봉 -----
            bool upright = i is 1 or 3;
            var (h, v) = i switch { 0 => (HorizontalAlignment.Center, VerticalAlignment.Bottom), 1 => (HorizontalAlignment.Right, VerticalAlignment.Center), 2 => (HorizontalAlignment.Center, VerticalAlignment.Top), _ => (HorizontalAlignment.Left, VerticalAlignment.Center) };
            var (wind, stick) = (_seats[i].Wind, _seats[i].Stick);
            (wind.HorizontalAlignment, wind.VerticalAlignment, wind.Margin) = (h, v, new Thickness(upright ? 19 : 0, upright ? 0 : 15));
            (stick.HorizontalAlignment, stick.VerticalAlignment) = (h, v);
            double long_ = Math.Round(plate * 0.39);
            (stick.Width, stick.Height) = upright ? (6.0, long_) : (long_, 6.0);
            center.Children.Add(wind);
            center.Children.Add(stick);
        }
        _round.HorizontalAlignment = HorizontalAlignment.Center;
        // 원래(v3.10): "남은 패 52 · 리치봉 1" 한 글 -> 글자를 키우면 옆 바람과 겹쳐서 리치봉은 그림으로
        var little = new Border { Width = 20, Height = 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), BorderThickness = new Thickness(0.7), Child = new Border { Width = 2.4, Height = 2.4, CornerRadius = new CornerRadius(1.2), Background = new SolidColorBrush(Color.Parse("#D9483B")) } };
        _pot = Ui.Row(4, little, _sticks);
        _pot.HorizontalAlignment = HorizontalAlignment.Left;
        _pot.VerticalAlignment = VerticalAlignment.Center;
        _pot.Margin = new Thickness(9, 0, 0, 0);
        ToolTip.SetTip(_pot, "판에 놓인 리치봉. 나는 사람이 가져감");
        _left.HorizontalAlignment = HorizontalAlignment.Center;
        _left.Margin = new Thickness(0, 1, 0, 6);
        // 도라는 늘 한가운데, 리치봉은 그 오른쪽 빈자리에
        var doraLine = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Children = { _dora.At(0, 1), _pot.At(0, 2) } };
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _round, _left, doraLine } };
        center.Children.Add(middle);
        var board = new Border { CornerRadius = new CornerRadius(16), Child = center };
        board.Res(Border.BackgroundProperty, "SurfaceBrush");
        Children.Add(board.At(2, 2));
    }

    // 한 사람: 위아래는 가로 한 줄, 좌우는 세로로. 앞쪽 빈자리에 "퐁" 같은 한마디, 뒤쪽 빈자리에 "리치" -> 떠도 이름과 점수가 안 움직이고 안 가려짐
    private Seat Person(int i, RiverView river, StackPanel melds, bool faces)
    {
        bool tall = i is 1 or 3;
        var line = new StackPanel { Orientation = tall ? Orientation.Vertical : Orientation.Horizontal, Spacing = tall ? 0 : 8 };
        TextBlock? name = null;
        Border? ring = null;
        ImageBrush? photo = null;
        if (faces)
        {
            double size = tall ? 40 : 34;
            photo = new ImageBrush { Stretch = Stretch.UniformToFill };
            ring = new Border
            {
                Width = size + 8, Height = size + 8, CornerRadius = new CornerRadius((size + 8) / 2), BorderThickness = new Thickness(2.5),
                Child = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Background = photo, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            line.Children.Add(ring);
        }
        // 어느 쪽 사람인지가 먼저 (원래 v3.12: 13 크기 흐린 글자)
        line.Children.Add(Ui.Text(SeatNames[i], Ui.Sub, i == 0 ? "AccentBrush" : "TextBrush", FontWeight.SemiBold));
        if (faces && i > 0) line.Children.Add(name = Ui.Text("", Ui.Foot, "SecondaryBrush"));
        var score = Ui.Text("", 16, "TextBrush", FontWeight.SemiBold);
        line.Children.Add(score);
        foreach (var c in line.Children)
        {
            if (tall) c.HorizontalAlignment = HorizontalAlignment.Center;
            else c.VerticalAlignment = VerticalAlignment.Center;
        }

        var riichi = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 0, 8, 1), Opacity = 0, IsHitTestVisible = false, Child = Ui.Text("리치", Ui.Foot, "OnAccentBrush", FontWeight.Bold) };
        riichi.Res(Border.BackgroundProperty, "HoldBrush");
        riichi.HorizontalAlignment = tall ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        riichi.VerticalAlignment = tall ? VerticalAlignment.Top : VerticalAlignment.Center;
        riichi.Margin = tall ? new Thickness(0, 4, 0, 0) : new Thickness(10, 0, 0, 0);

        var call = Ui.Text("", 15, "OnAccentBrush", FontWeight.Bold);
        var bubble = new Border { CornerRadius = new CornerRadius(15), Padding = new Thickness(tall ? 12 : 15, 5, tall ? 12 : 15, 6), Child = call, Opacity = 0, IsHitTestVisible = false };
        bubble.Res(Border.BackgroundProperty, "AccentBrush");
        bubble.HorizontalAlignment = tall ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        bubble.VerticalAlignment = tall ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        bubble.Margin = tall ? new Thickness(0, 0, 0, 4) : new Thickness(0, 0, 10, 0);

        var place = tall
            ? new Grid { RowDefinitions = new RowDefinitions("*,Auto,*"), Children = { bubble, line.At(1), riichi.At(2) } }
            : new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,*"), Children = { bubble, line.At(0, 1), riichi.At(0, 2) } };
        if (tall) SetRowSpan(place, 5);
        else SetColumnSpan(place, 5);
        Children.Add(tall ? place.At(0, i == 1 ? 4 : 0) : place.At(i == 0 ? 4 : 0));

        var stick = new Border
        {
            CornerRadius = new CornerRadius(3), Background = Brushes.White, Margin = new Thickness(7),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)), BorderThickness = new Thickness(0.8),
            Child = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.Parse("#D9483B")) },
        };
        return new Seat { River = river, Melds = melds, Wind = new TextBlock { FontSize = 16 }, Score = score, Call = call, Bubble = bubble, Stick = stick, Riichi = riichi, Name = name, Ring = ring, Photo = photo };
    }

    private static readonly string[] SeatNames = { "나", "하가", "대면", "상가" };

    // 패를 누를 수 있게
    public void Tappable()
    {
        _tap = true;
        foreach (var s in _seats) s.River.Cursor = KshUi.Hand;
    }

    // faces: 자리마다 캐릭터 (0 = 나 = 지금 테마). 앱 안 대국에만
    public void Seats(IReadOnlyList<CharacterTheme> faces)
    {
        for (int i = 0; i < 4; i++)
        {
            if (_seats[i].Photo is { } photo) photo.Source = ThemePalette.Image(faces[i], "profile-144.png");
            if (_seats[i].Name is { } name) name.Text = faces[i].Name;
        }
    }

    // last: 지금 막 버린 자리 (그 패에 테두리), scores = false: 점수를 아직 모름 (작혼 화면에서 못 읽음)
    // rivers: 버림패를 따로 줌 (못 읽은 패 -1 까지, v3.10). 없으면 v 의 것
    public void Show(GameView v, int last = -1, bool scores = true, IReadOnlyList<IReadOnlyList<RiverTile>>? rivers = null)
    {
        bool Dora(int id) => id >= 0 && v.DoraCount(id) > 0;
        for (int i = 0; i < 4; i++)
        {
            var s = _seats[i];
            s.River.Set((rivers ?? v.Rivers)[i], Dora, i == last);
            bool riichi = v.Riichi[i], dealer = v.WindOf(i) == Tiles.East;
            s.Wind.Text = Tiles.Name(v.WindOf(i));
            s.Wind.FontWeight = dealer || i == 0 ? FontWeight.Bold : FontWeight.Normal;
            s.Wind.Res(TextBlock.ForegroundProperty, dealer ? "AccentBrush" : i == 0 ? "TextBrush" : "SecondaryBrush");
            s.Stick.Opacity = riichi ? 1 : 0;
            s.Riichi.Opacity = riichi ? 1 : 0;
            s.Ring?.Res(Border.BorderBrushProperty, riichi ? "HoldBrush" : "TransparentBrush");
            s.Score.Text = scores ? v.Scores[i].ToString("#,0") : "-";
            // 내 몸통은 손패 옆에 크게. 남의 것은 둘씩 한 줄 (바깥 줄, 오른손 쪽이 먼저 운 것).  원래(v3.12): 넷까지 한 줄
            s.Melds.Children.Clear();
            for (int first = i == 0 ? 0 : (v.Melds[i].Count - 1) / 2 * 2; i > 0 && first >= 0; first -= 2)
            {
                var two = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
                for (int k = Math.Min(first + 1, v.Melds[i].Count - 1); k >= first; k--)
                {
                    var meld = new MeldView(v.Melds[i][k], _meldTile, Dora) { VerticalAlignment = VerticalAlignment.Bottom };
                    int seat = i, at = k;
                    if (_tap) { meld.Cursor = KshUi.Hand; meld.PointerPressed += (_, _) => MeldTapped?.Invoke(seat, at); }
                    two.Children.Add(meld);
                }
                s.Melds.Children.Add(two);
            }
        }
        _round.Text = Match.RoundName(v.RoundIndex) + (v.Honba > 0 ? $" {v.Honba}본장" : "");
        _left.Text = $"남은 패 {v.WallLeft}";
        _sticks.Text = $"{v.Sticks}";
        _pot.IsVisible = v.Sticks > 0;
        _dora.Children.Clear();
        double size = Math.Round(_doraTile * v.DoraIndicators.Count switch { 1 => 1, 2 => 0.94, 3 => 0.84, _ => 0.75 });
        foreach (int id in v.DoraIndicators)
        {
            var tile = new TileView(id, size);
            ToolTip.SetTip(tile, $"도라 표시패 {Tiles.Name(id)} · 도라는 {Tiles.Name(Tiles.DoraFrom(id))}");
            int which = _dora.Children.Count;
            if (_tap) { tile.Cursor = KshUi.Hand; tile.PointerPressed += (_, _) => DoraTapped?.Invoke(which); }
            _dora.Children.Add(tile);
        }
    }

    // 이유에 나온 패에 테두리
    public void Mark(IEnumerable<int> kinds)
    {
        var list = kinds.ToList();
        foreach (var s in _seats) s.River.Mark(list);
    }

    public RiverView RiverForTest(int seat) => _seats[seat].River;

    // "퐁", "리치" 한마디: 그 사람 옆에 잠깐
    public void Say(int seat, string text)
    {
        var s = _seats[seat];
        s.Call.Text = text;
        Tween.Run(this, s.Bubble, "say", 1000, Tween.Linear, t => s.Bubble.Opacity = t < 0.1 ? t * 10 : t > 0.8 ? (1 - t) * 5 : 1);
    }
}
