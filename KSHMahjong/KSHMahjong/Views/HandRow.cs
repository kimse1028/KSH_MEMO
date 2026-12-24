using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KshMahjong.Views;

// 내 손패 14장 (마지막 = 방금 뽑은 패, 조금 떨어뜨려 놓음). 누르거나 ←→ + Enter 로 버림
// 답을 고른 뒤에는 패마다 아래에 값을 적음 (받는 패 수 / 쏘일 확률 / 평균 점수). 자리는 안 움직임
public sealed class HandRow : StackPanel
{
    private const double TileWidth = 58, Lift = 16;         // 들어 올리는 높이 (원래 v3.10: 12)
    public const double Below = 32;                         // 패 밑에 줄과 글자가 놓이는 높이 (원래 v3.10: 26)

    private sealed class Cell : Panel
    {
        public required int Tile;
        public required TileView View;
        public required TextBlock Note;
        public required Border Dot;
        public readonly TranslateTransform Up = new();
        public double Rest;                         // 가만히 있을 때 높이 (추천한 패는 들려 있음)
    }

    private readonly List<Cell> _cells = new();
    // 패 밑 숫자가 무엇인지 (v3.11). 원래: 숫자만 있어서 "3.8%" 가 화료인지 쏘임인지 알 수 없었음
    //  첫 패 왼쪽에 걸쳐 놓음. 자리를 안 차지하므로 나타나도 패가 안 밀림
    private readonly TextBlock _legend = Ui.Text("", Ui.Sub, "SecondaryBrush");
    private int _cursor = -1;
    private bool _open;

    public event Action<int>? Discarded;
    public event Action<int>? TileTapped;           // 몇 번째 패를 눌렀는지 (화면 읽기: 버리는 게 아니라 잘못 읽은 패를 고침)

    public HandRow()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        Spacing = 3;
    }

    public void Set(HandView v) => Set(v, drawn: true, open: true);

    // drawn: 마지막 패가 방금 뽑은 패인지, open: 지금 버릴 차례인지 (대국에선 남의 차례에도 손패가 보임)
    // sorted: 종류 순으로 다시 늘어놓을지. 작혼 화면을 읽을 땐 화면에 놓인 순서 그대로
    public void Set(HandView v, bool drawn, bool open, bool sorted = true)
    {
        Children.Clear();
        _cells.Clear();
        _cursor = -1;
        _open = open;
        _allowed = null;
        var hand = !sorted ? v.Hand.ToList() : drawn ? v.Hand.SkipLast(1).OrderBy(Tiles.SortKey).Append(v.Hand[^1]).ToList() : v.Hand.OrderBy(Tiles.SortKey).ToList();
        for (int i = 0; i < hand.Count; i++)
        {
            int tile = hand[i];
            var view = new TileView(tile, TileWidth, v.DoraCount(tile) > 0) { VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(view, null);
            // 원래(v3.10): 글자 11, 줄 26x3
            var note = new TextBlock { FontSize = Ui.Sub, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0 };
            var dot = new Border { Height = 5, Width = 44, CornerRadius = new CornerRadius(2.5), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, view.Height + Lift + 4, 0, 0), Opacity = 0 };
            var cell = new Cell { Tile = tile, View = view, Note = note, Dot = dot, Width = TileWidth, Height = view.Height + Lift + Below, Background = Brushes.Transparent, Cursor = open || TileTapped != null ? KshUi.Hand : Cursor.Default };
            view.Margin = new Thickness(0, Lift, 0, 0);
            view.RenderTransform = cell.Up;
            cell.Children.Add(view);
            cell.Children.Add(dot);
            cell.Children.Add(note);
            if (drawn && i == hand.Count - 1) cell.Margin = new Thickness(16, 0, 0, 0);
            int at = i;
            cell.PointerEntered += (_, _) => { if (_open && Can(at)) Point(at); };
            cell.PointerExited += (_, _) => { if (_open && _cursor == at) Point(-1); };
            cell.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) return;
                TileTapped?.Invoke(at);
                if (!_open) return;
                e.Handled = true;
                Discard(at);
            };
            _cells.Add(cell);
            Children.Add(cell);
        }
        _legend.Text = "";
        if (_cells.Count == 0) return;
        (_legend.Parent as Canvas)?.Children.Remove(_legend);
        Canvas.SetRight(_legend, 12);
        Canvas.SetBottom(_legend, 0);
        _cells[0].Children.Add(new Canvas { Width = 0, Height = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom, Children = { _legend } });
    }

    // 버릴 수 있는 패만 (쿠이카에, 리치 선언패 고르기). null = 전부
    private Func<int, bool>? _allowed;

    public void Allow(Func<int, bool>? allowed)
    {
        _allowed = allowed;
        for (int i = 0; i < _cells.Count; i++)
        {
            _cells[i].View.Opacity = Can(i) ? 1 : 0.4;
            _cells[i].Cursor = _open && Can(i) ? KshUi.Hand : Cursor.Default;
        }
        Point(-1);
    }

    private bool Can(int index) => _allowed == null || _allowed(_cells[index].Tile);

    // 패 밑에 글자와 줄 (대국 훈수). up = 들어 올릴 패 (추천한 패. v3.11: 줄 색만으로는 멀리서 안 보였음)
    // same = 방금 전과 같은 표시를 새로 그린 손패에 다시 붙임 (움직임 없이)
    public void Note(Func<int, (string Text, string Brush, string? Line, bool Up)> note, bool same = false)
    {
        var marked = new HashSet<int>();                    // 같은 패가 두 장이면 하나만
        foreach (var c in Enumerable.Reverse(_cells))       // 방금 뽑은 패부터 (그대로 버리는 게 자연스러움)
        {
            var (text, brush, line, up) = note(c.Tile);
            if (line != null && !marked.Add(c.Tile)) (line, up) = (null, false);
            c.Note.Text = text;
            c.Note.Opacity = 1;
            c.Note.Res(TextBlock.ForegroundProperty, brush);
            c.Note.FontWeight = line != null ? FontWeight.Bold : FontWeight.SemiBold;
            c.Dot.Opacity = line == null ? 0 : 1;
            if (line != null) c.Dot.Res(Border.BackgroundProperty, line);
            c.Rest = up ? -Lift + 2 : 0;
            if (same) c.Up.Y = c.Rest;
            else Raise(c, c.Rest, 160);
        }
        _legend.Text = _cells.Any(c => c.Note.Text is { Length: > 0 }) ? "쏘일 확률" : "";
    }

    private void Point(int index)
    {
        _cursor = index;
        for (int i = 0; i < _cells.Count; i++) Raise(_cells[i], i != index ? _cells[i].Rest : _cells[i].Rest < 0 ? -Lift : -Lift + 4, 90);
    }

    private void Raise(Cell c, double y, double ms)
    {
        double from = c.Up.Y;
        if (Math.Abs(from - y) < 0.01) return;
        Tween.Run(this, c, "up", ms, Tween.EaseOut, t => c.Up.Y = from + (y - from) * t);
    }

    private void Discard(int index)
    {
        if (!_open || !Can(index)) return;
        _open = false;
        Discarded?.Invoke(_cells[index].Tile);
    }

    public bool OnKey(Key key)
    {
        if (!_open || _cells.Count == 0) return false;
        switch (key)
        {
            case Key.Left or Key.Right:
                int at = _cursor;
                for (int n = 0; n < _cells.Count; n++)
                {
                    at = key == Key.Left ? at <= 0 ? _cells.Count - 1 : at - 1 : (at + 1) % _cells.Count;
                    if (Can(at)) { Point(at); break; }
                }
                return true;
            case Key.Enter or Key.Space:
                if (_cursor >= 0) Discard(_cursor);
                return true;
        }
        return false;
    }

    // 답 보여주기: 정답은 들어 올리고 초록 줄, 틀리게 고른 패는 빨간 줄
    public void Reveal(Problem p, Option? chosen)
    {
        _open = false;
        foreach (var c in _cells)
        {
            var o = p.OptionOf(c.Tile);
            bool best = o == p.Best, mine = o == chosen;
            c.Cursor = Cursor.Default;
            c.Note.Text = Caption(p, o);
            c.Note.Opacity = 1;
            string color = best || o.Grade == Grade.Good ? "DoneTextBrush" : mine ? "HoldTextBrush" : "SecondaryBrush";     // 원래: MutedBrush
            c.Note.Res(TextBlock.ForegroundProperty, color);
            c.Note.FontWeight = best || mine ? FontWeight.Bold : FontWeight.Normal;
            c.Dot.Opacity = best || mine ? 1 : 0;
            c.Dot.Res(Border.BackgroundProperty, best || o.Grade == Grade.Good ? "DoneBrush" : "HoldBrush");
            c.Rest = best ? -Lift + 2 : 0;
            Raise(c, c.Rest, 160);
            c.View.Opacity = best || mine || chosen == null && best ? 1 : 0.62;
        }
        _legend.Text = p.Mode switch { Mode.Attack => "받는 패", Mode.Defense => "쏘일 확률", _ => "평균 점수" };
    }

    // 패 밑에 적는 값
    public static string Caption(Problem p, Option o) => p.Mode switch
    {
        Mode.Attack => o.Hand is { } h && h.Shanten == p.Shanten ? $"{h.AcceptTiles}장" : "멀어짐",
        Mode.Defense => o.Risk <= 0 ? "안전" : Percent(o.Risk),
        _ => Score(Math.Max(o.Push?.Points ?? double.MinValue, o.Fold?.Points ?? double.MinValue)),
    };

    public static string Percent(double v) => v < 0.0005 ? "0%" : v < 0.0995 ? $"{v * 100:0.0}%" : $"{v * 100:0}%";
    private static string Score(double v) => v <= -1e9 ? "" : (v > 0 ? "+" : "") + (Math.Round(v / 10) * 10).ToString("#,0").Replace('-', '−');

    public int CellCount => _cells.Count;
    public int CellIndexForTest(int tile) => _cells.FindIndex(c => c.Tile == tile);
    public Control CellForTest(int tile) => _cells.First(c => c.Tile == tile);
    public int RaisedForTest => _cells.Find(c => c.Rest < 0)?.Tile ?? -1;       // 들려 있는 패 (추천)
    public IEnumerable<string> NotesForTest => _cells.Select(c => c.Note.Text ?? "");
    public string LegendForTest => _legend.Text ?? "";
}
