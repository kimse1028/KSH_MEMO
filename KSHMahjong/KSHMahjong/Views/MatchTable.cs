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

// 대국 판: 훈련 판(TableView)과 같은 놓임새 + 사람(얼굴·점수), 울어 온 몸통, 도라 다섯 장까지
//  얼굴과 몸통은 그 사람의 오른손 쪽 구석 (진짜 탁자에서 몸통을 놓는 자리)
//  크기는 둘 (v3.11): 앱 안 대국은 여기서 두니까 크게, 작혼 같이 보기는 폰에 진짜 판이 있으니까 작게. 글자는 판 크기와 상관없이 읽히게
//  원래(v3.10): 늘 524, 이름 11, 점수 15, 바람 14, 남은 패 11
public sealed class MatchTable : Grid
{
    public const double Large = 508, Small = 448;

    private sealed class Seat
    {
        public required RiverView River;
        public required StackPanel Melds;
        public required TextBlock Wind, Name, Score, Call;
        public required Border Stick, Bubble;
        public required Border Ring;
        public required ImageBrush Photo;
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

    public MatchTable(double size = Large)
    {
        double k = size / 524;
        double plate = Math.Round(200 * k), side = (size - plate) / 2, riverTile = Math.Round(30 * k), faceSize = Math.Round(46 * k);
        _meldTile = Math.Round(21 * k);
        _doraTile = 32 * k;
        Width = Height = size;
        ColumnDefinitions = new ColumnDefinitions { new(side, GridUnitType.Pixel), new(plate, GridUnitType.Pixel), new(side, GridUnitType.Pixel) };
        RowDefinitions = new RowDefinitions { new(side, GridUnitType.Pixel), new(plate, GridUnitType.Pixel), new(side, GridUnitType.Pixel) };

        // 버림패는 가운데 판에 붙이고 바깥으로 쌓음
        double near = Math.Round(7 * k);
        (int Row, int Col, double Angle, HorizontalAlignment H, VerticalAlignment V, Thickness Gap)[] river =
        {
            (2, 1, 0, HorizontalAlignment.Center, VerticalAlignment.Top, new(0, near, 0, 0)),
            (1, 2, -90, HorizontalAlignment.Left, VerticalAlignment.Center, new(near, 0, 0, 0)),
            (0, 1, 180, HorizontalAlignment.Center, VerticalAlignment.Bottom, new(0, 0, 0, near)),
            (1, 0, 90, HorizontalAlignment.Right, VerticalAlignment.Center, new(0, 0, near, 0)),
        };
        // 얼굴과 몸통은 같은 구석 (그 사람의 오른손 쪽) -> 울어 온 몸통이 누구 것인지 얼굴로 바로 보임
        double strip = Math.Round(32 * k);  // 테두리를 따라 몸통이 놓이는 폭. 네 얼굴이 가운데에서 같은 거리에 오게 두 변 다 비움
        (int Row, int Col, Thickness Free)[] face = { (2, 2, new(0, 0, strip, strip)), (0, 2, new(0, strip, strip, 0)), (0, 0, new(strip, strip, 0, 0)), (2, 0, new(strip, 0, 0, strip)) };
        (HorizontalAlignment H, VerticalAlignment V)[] corner =
        {
            (HorizontalAlignment.Right, VerticalAlignment.Bottom), (HorizontalAlignment.Right, VerticalAlignment.Top),
            (HorizontalAlignment.Left, VerticalAlignment.Top), (HorizontalAlignment.Left, VerticalAlignment.Bottom),
        };

        var center = new Grid();
        for (int i = 0; i < 4; i++)
        {
            var r = river[i];
            var view = new RiverView(riverTile);
            int seat = i;
            view.PointerPressed += (_, e) =>
            {
                if (_tap && e.GetCurrentPoint(view).Properties.IsLeftButtonPressed && view.IndexAt(e.GetPosition(view)) is >= 0 and var at) RiverTapped?.Invoke(seat, at);
            };
            Children.Add(new LayoutTransformControl { LayoutTransform = new RotateTransform(r.Angle), Child = view, HorizontalAlignment = r.H, VerticalAlignment = r.V, Margin = r.Gap }.At(r.Row, r.Col));

            var melds = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var row = new LayoutTransformControl { LayoutTransform = new RotateTransform(r.Angle), Child = melds, HorizontalAlignment = corner[i].H, VerticalAlignment = corner[i].V };
            SetRowSpan(row, 3);
            SetColumnSpan(row, 3);
            Children.Add(row);

            // ----- 얼굴 · 이름 · 점수 -----
            var photo = new ImageBrush { Stretch = Stretch.UniformToFill };
            var ring = new Border { Width = faceSize + 8, Height = faceSize + 8, CornerRadius = new CornerRadius((faceSize + 8) / 2), BorderThickness = new Thickness(2.5), Child = new Border { Width = faceSize, Height = faceSize, CornerRadius = new CornerRadius(faceSize / 2), Background = photo, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            var name = Ui.Text("", Ui.Foot, "SecondaryBrush", margin: new Thickness(0, 1, 0, 0));
            var score = Ui.Text("", 16, "TextBrush", FontWeight.SemiBold);
            name.HorizontalAlignment = score.HorizontalAlignment = HorizontalAlignment.Center;
            var call = Ui.Text("", 15, "OnAccentBrush", FontWeight.Bold);
            var bubble = new Border { CornerRadius = new CornerRadius(15), Padding = new Thickness(15, 5, 15, 6), Child = call, Opacity = 0, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 12, 0, 0) };
            bubble.Res(Border.BackgroundProperty, "AccentBrush");
            var who = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Children = { ring, name, score } };
            var place = new Panel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = face[i].Free, Children = { who, bubble } };
            Children.Add(place.At(face[i].Row, face[i].Col));

            // ----- 가운데 판: 바람, 리치봉 -----
            bool upright = i is 1 or 3;
            var (h, v) = i switch { 0 => (HorizontalAlignment.Center, VerticalAlignment.Bottom), 1 => (HorizontalAlignment.Right, VerticalAlignment.Center), 2 => (HorizontalAlignment.Center, VerticalAlignment.Top), _ => (HorizontalAlignment.Left, VerticalAlignment.Center) };
            var wind = new TextBlock { FontSize = 16, HorizontalAlignment = h, VerticalAlignment = v, Margin = new Thickness(upright ? 19 : 0, upright ? 0 : 15) };
            double long_ = Math.Round(78 * k);
            var stick = new Border
            {
                Width = upright ? 6 : long_, Height = upright ? long_ : 6, CornerRadius = new CornerRadius(3), Background = Brushes.White,
                HorizontalAlignment = h, VerticalAlignment = v, Margin = new Thickness(7),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)), BorderThickness = new Thickness(0.8),
                Child = new Border { Width = 4, Height = 4, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.Parse("#D9483B")) },
            };
            center.Children.Add(wind);
            center.Children.Add(stick);
            _seats[i] = new Seat { River = view, Melds = melds, Wind = wind, Name = name, Score = score, Call = call, Bubble = bubble, Stick = stick, Ring = ring, Photo = photo };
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
        Children.Add(board.At(1, 1));
    }

    private static readonly string[] SeatNames = { "나", "하가", "대면", "상가" };

    // 패를 누를 수 있게
    public void Tappable()
    {
        _tap = true;
        foreach (var s in _seats) s.River.Cursor = KshUi.Hand;
    }

    // faces: 자리마다 캐릭터 (0 = 나 = 지금 테마). names = false 면 자리 이름만 (작혼 판을 볼 때)
    public void Seats(IReadOnlyList<CharacterTheme> faces, bool names = true)
    {
        for (int i = 0; i < 4; i++)
        {
            _seats[i].Photo.Source = ThemePalette.Image(faces[i], "profile-144.png");
            _seats[i].Name.Text = i == 0 ? "나" : names ? $"{SeatNames[i]} {faces[i].Name}" : SeatNames[i];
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
            s.Ring.Res(Border.BorderBrushProperty, riichi ? "HoldBrush" : "TransparentBrush");
            s.Score.Text = scores ? v.Scores[i].ToString("#,0") : "-";
            // 내 몸통은 손패 옆에 크게
            s.Melds.Children.Clear();
            if (i > 0)
                for (int k = v.Melds[i].Count - 1; k >= 0; k--)
                {
                    var meld = new MeldView(v.Melds[i][k], _meldTile, Dora) { VerticalAlignment = VerticalAlignment.Bottom };
                    int seat = i, at = k;
                    if (_tap) { meld.Cursor = KshUi.Hand; meld.PointerPressed += (_, _) => MeldTapped?.Invoke(seat, at); }
                    s.Melds.Children.Add(meld);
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

    // "퐁", "리치" 한마디: 얼굴 위에 잠깐
    public void Say(int seat, string text)
    {
        var s = _seats[seat];
        s.Call.Text = text;
        Tween.Run(this, s.Bubble, "say", 1000, Tween.Linear, t => s.Bubble.Opacity = t < 0.1 ? t * 10 : t > 0.8 ? (1 - t) * 5 : 1);
    }
}
