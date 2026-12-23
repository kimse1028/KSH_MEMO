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
    private const double TileWidth = 58, Lift = 12;

    private sealed class Cell : Panel
    {
        public required int Tile;
        public required TileView View;
        public required TextBlock Note;
        public required Border Dot;
        public readonly TranslateTransform Up = new();
    }

    private readonly List<Cell> _cells = new();
    private int _cursor = -1;
    private bool _open;

    public event Action<int>? Discarded;

    public HandRow()
    {
        Orientation = Orientation.Horizontal;
        HorizontalAlignment = HorizontalAlignment.Center;
        Spacing = 3;
    }

    public void Set(HandView v)
    {
        Children.Clear();
        _cells.Clear();
        _cursor = -1;
        _open = true;
        var hand = v.Hand.Take(13).OrderBy(Tiles.SortKey).Append(v.Hand[13]).ToList();
        for (int i = 0; i < hand.Count; i++)
        {
            int tile = hand[i];
            var view = new TileView(tile, TileWidth, v.DoraCount(tile) > 0) { VerticalAlignment = VerticalAlignment.Top };
            ToolTip.SetTip(view, null);
            var note = new TextBlock { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Opacity = 0 };
            var dot = new Border { Height = 3, Width = 26, CornerRadius = new CornerRadius(1.5), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 18), Opacity = 0 };
            var cell = new Cell { Tile = tile, View = view, Note = note, Dot = dot, Width = TileWidth, Height = view.Height + Lift + 26, Background = Brushes.Transparent, Cursor = KshUi.Hand };
            view.Margin = new Thickness(0, Lift, 0, 0);
            view.RenderTransform = cell.Up;
            cell.Children.Add(view);
            cell.Children.Add(dot);
            cell.Children.Add(note);
            if (i == 13) cell.Margin = new Thickness(16, 0, 0, 0);
            int at = i;
            cell.PointerEntered += (_, _) => { if (_open) Point(at); };
            cell.PointerExited += (_, _) => { if (_open && _cursor == at) Point(-1); };
            cell.PointerPressed += (_, e) =>
            {
                if (!_open || !e.GetCurrentPoint(cell).Properties.IsLeftButtonPressed) return;
                e.Handled = true;
                Discard(at);
            };
            _cells.Add(cell);
            Children.Add(cell);
        }
    }

    private void Point(int index)
    {
        _cursor = index;
        for (int i = 0; i < _cells.Count; i++) Raise(_cells[i], i == index ? -Lift + 2 : 0, 90);
    }

    private void Raise(Cell c, double y, double ms)
    {
        double from = c.Up.Y;
        if (Math.Abs(from - y) < 0.01) return;
        Tween.Run(this, c, "up", ms, Tween.EaseOut, t => c.Up.Y = from + (y - from) * t);
    }

    private void Discard(int index)
    {
        if (!_open) return;
        _open = false;
        Discarded?.Invoke(_cells[index].Tile);
    }

    public bool OnKey(Key key)
    {
        if (!_open || _cells.Count == 0) return false;
        switch (key)
        {
            case Key.Left: Point(_cursor <= 0 ? _cells.Count - 1 : _cursor - 1); return true;
            case Key.Right: Point((_cursor + 1) % _cells.Count); return true;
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
            string color = best || o.Grade == Grade.Good ? "DoneTextBrush" : mine ? "HoldTextBrush" : "MutedBrush";
            c.Note.Res(TextBlock.ForegroundProperty, color);
            c.Note.FontWeight = best || mine ? FontWeight.Bold : FontWeight.Normal;
            c.Dot.Opacity = best || mine ? 1 : 0;
            c.Dot.Res(Border.BackgroundProperty, best || o.Grade == Grade.Good ? "DoneBrush" : "HoldBrush");
            Raise(c, best ? -Lift + 2 : 0, 160);
            c.View.Opacity = best || mine || chosen == null && best ? 1 : 0.62;
        }
    }

    // 패 밑에 적는 값
    public static string Caption(Problem p, Option o) => p.Mode switch
    {
        Mode.Attack => o.Hand is { } h && h.Shanten == p.Shanten ? $"{h.AcceptTiles}장" : "멀어짐",
        Mode.Defense => o.Risk <= 0 ? "안전" : Percent(o.Risk),
        _ => Score(Math.Max(o.Push?.Points ?? double.MinValue, o.Fold?.Points ?? double.MinValue)),
    };

    public static string Percent(double v) => v < 0.0005 ? "0%" : v < 0.0995 ? $"{v * 100:0.0}%" : $"{v * 100:0}%";
    private static string Score(double v) => v <= -1e9 ? "" : (v > 0 ? "+" : "") + (Math.Round(v / 10) * 10).ToString("#,0");

    public int CellCount => _cells.Count;
    public int CellIndexForTest(int tile) => _cells.FindIndex(c => c.Tile == tile);
    public Control CellForTest(int tile) => _cells.First(c => c.Tile == tile);
    public IEnumerable<string> NotesForTest => _cells.Select(c => c.Note.Text ?? "");
}
