using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 훈수 한 자리: 추천(크게) -> 다른 선택들과 화료·쏘임·점수 비교 -> 추천이 나은 이유
//  비교 줄을 누르면 그 선택보다 추천이 왜 나은지로 이유가 바뀜 ("왜 5만은 안 되지?")
public sealed class CoachPanel : StackPanel
{
    private readonly Game.Moment _moment;
    private readonly StackPanel _why = new() { Spacing = 11, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _title = Ui.Text("", 12, "MutedBrush", FontWeight.SemiBold, new Thickness(0, 18, 0, 0));
    private readonly Dictionary<Act, Border> _rows = new();
    private Choice? _other;

    // 이유에 나온 패 (판에 테두리)
    public event Action<IReadOnlyList<int>>? Marked;

    // mine: 이미 고른 것 (고른 뒤 보기, 다시 보기). null = 아직 안 고름
    // title: 표 머리글과 한 줄에 놓을 "내 차례 3순". lines: 몇 줄까지 (창이 낮으면 넷. 원래: 늘 다섯)
    public CoachPanel(Game.Moment moment, Act? mine = null, string? title = null, int lines = 4)
    {
        _moment = moment;
        var advice = moment.Advice!;
        var shown = advice.Choices.Take(lines).ToList();
        // 고른 것과 이유에서 견주는 것은 순서가 밀려도 보이게
        _other = CoachExplain.Rival(advice, mine);
        if (_other != null && !shown.Contains(_other)) shown[^1] = _other;

        var head = Columns(Empty(), Empty(), Head("화료", "이 국에서 내가 날 확률"), Head("쏘임", "이 국이 끝날 때까지 내가 쏘일 확률"),
            Head("났을 때", "났을 때 평균 점수"), Head("차이", "추천보다 평균 몇 점 모자라는지. 마지막 순위까지 점수로 바꿔서 셈"));
        if (title != null)
        {
            var where = Ui.Text(title, 13, "AccentBrush", FontWeight.SemiBold);
            Grid.SetColumnSpan(where, 2);
            head.Children.Add(where);
        }
        Children.Add(head);
        foreach (var choice in shown) Children.Add(Row(choice, advice, choice.Act == mine));
        Children.Add(_title);
        Children.Add(_why);
    }

    // 이벤트를 건 뒤에 부름
    public CoachPanel Ready()
    {
        Compare(_other);
        return this;
    }

    private static Control Empty() => new Panel();

    private static TextBlock Head(string text, string tip)
    {
        var t = Ui.Text(text, 11, "MutedBrush");
        t.HorizontalAlignment = HorizontalAlignment.Right;
        ToolTip.SetTip(t, tip);
        return t;
    }

    private static Grid Columns(params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("58,*,58,58,74,78") };
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(cells[i].At(0, i));
        }
        return g;
    }

    private Control Row(Choice c, Advice advice, bool mine)
    {
        bool best = c == advice.Best, good = advice.IsGood(c);
        double size = best ? 16 : 13;
        TextBlock Cell(string text, string? brush = null)
        {
            var t = Ui.Text(text, size, brush ?? (best ? "TextBrush" : "SecondaryBrush"), best ? FontWeight.SemiBold : FontWeight.Normal);
            t.HorizontalAlignment = HorizontalAlignment.Right;
            return t;
        }
        var name = Ui.Text(CoachExplain.Name(c.Act), best ? 20 : 13.5, best || mine ? "TextBrush" : "SecondaryBrush", best ? FontWeight.Bold : mine ? FontWeight.SemiBold : FontWeight.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        Control label = name;
        if (mine && !best)
        {
            var tag = Ui.Text("고른 것", 11, good ? "DoneTextBrush" : "HoldTextBrush", FontWeight.SemiBold);
            label = Ui.Row(8, name, tag);
        }
        var row = Columns(Icon(c.Act, best ? 38 : 24, _moment.View), label,
            Cell(HandRow.Percent(c.WinRate)), Cell(HandRow.Percent(c.DealInRate)),
            Cell(c.WinPoints > 0 && c.WinRate >= 0.005 ? c.WinPoints.ToString("#,0") : "-"),
            Cell(best ? "추천" : good ? "비슷함" : "−" + (Math.Round(c.Behind / 10) * 10).ToString("#,0"), best || good ? "DoneTextBrush" : mine ? "HoldTextBrush" : null));
        var line = new Border { Child = row, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, best ? 7 : 4), Margin = new Thickness(-8, best ? 4 : 0, -8, 0), MinHeight = best ? 64 : 0 };
        if (!best)
        {
            line.Clickable(() => Compare(c), hoverBrush: null);
            _rows[c.Act] = line;
        }
        return line;
    }

    // 선택을 나타내는 패: 버리는 패, 치는 내 손 두 장, 퐁·깡·론은 그 패
    public static Control Icon(Act a, double width, GameView view)
    {
        if (a.Kind is ActKind.Pass or ActKind.NineKinds) return new Panel();
        if (a.Kind == ActKind.Chi)
        {
            double w = Math.Round(width * 0.62);        // 두 장이 한 칸에
            return new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, HorizontalAlignment = HorizontalAlignment.Left, Children = { new TileView(a.A, w, view.DoraCount(a.A) > 0), new TileView(a.B, w, view.DoraCount(a.B) > 0) } };
        }
        int tile = a.Tile >= 0 ? a.Tile : view.Hand[^1];
        return new TileView(tile, width, view.DoraCount(tile) > 0) { HorizontalAlignment = HorizontalAlignment.Left };
    }

    private void Compare(Choice? other)
    {
        _other = other;
        foreach (var (act, row) in _rows)
        {
            bool on = other != null && act == other.Act;
            if (on) row.Res(Border.BackgroundProperty, "SurfaceBrush");
            else row.Res(Border.BackgroundProperty, "TransparentBrush");
        }
        string name = other == null ? "" : CoachExplain.Name(other.Act);
        _title.Text = other == null ? "" : _moment.Advice!.IsGood(other) ? Tiles.Particle(name, "과", "와") + " 견주면" : name + "보다 나은 이유";
        _why.Children.Clear();
        var reasons = CoachExplain.For(_moment.Coach, _moment.Advice!, other);
        foreach (var r in reasons) _why.Children.Add(Ui.Reason(r));
        Marked?.Invoke(reasons.SelectMany(r => r.Tiles).Select(Tiles.Kind).Distinct().ToArray());
    }

    public void CompareForTest(int index) => Compare(_moment.Advice!.Choices[index]);
}
