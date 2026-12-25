using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 훈수의 아래쪽: 선택마다 화료·쏘임·점수·고수가 고를 확률 비교 -> 추천이 나은 이유. 추천 하나를 크게 보여 주는 건 Headline (v3.11)
//  셈이 끝나기 전(1초쯤)에는 고수 확률만 있음. 줄 순서는 그때 이미 정해져서 숫자가 차도 안 움직임 (v3.12)
//  비교 줄을 누르면 그 선택보다 추천이 왜 나은지로 이유가 바뀜 ("왜 5만은 안 되지?")
//  원래(v3.10): 추천도 이 표의 첫 줄(글자 20, 숫자 16)이었고, 나머지 줄 13, 머리글 11, 이유 셋까지
public sealed class CoachPanel : StackPanel, IFits
{
    private readonly Game.Moment _moment;
    private readonly StackPanel _why = new() { Spacing = 12, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _title = Ui.Text("", Ui.Sub, "SecondaryBrush", FontWeight.SemiBold, new Thickness(0, 18, 0, 0));
    private readonly Dictionary<Act, Border> _rows = new();
    private Choice? _other;                                 // 지금 이유에서 견주는 것
    private Choice? _picked;                                // 바탕을 칠해 둔 줄: 내가 고른 것이나 누른 것만
    private Size _room = new(double.PositiveInfinity, double.PositiveInfinity);

    // 이유에 나온 패 (판에 테두리)
    public event Action<IReadOnlyList<int>>? Marked;

    // title: 표 머리글과 한 줄에 놓을 말 ("다른 선택과 비교", "방금 7만 버림 · 추천대로")
    // mine: 이미 고른 것. null = 아직 안 고름
    public CoachPanel(Game.Moment moment, Control title, Act? mine = null, int lines = 4)
    {
        _moment = moment;
        var advice = moment.Advice!;
        var shown = advice.Choices.Take(lines).ToList();
        // 고른 것과 이유에서 견주는 것은 순서가 밀려도 보이게
        _other = CoachExplain.Rival(advice, mine);
        if (_other != null && !shown.Contains(_other)) shown[^1] = _other;
        if (_other != null && _other.Act == mine) _picked = _other;

        var head = Columns(new Panel(), new Panel(), Head("화료", "이 국에서 내가 날 확률"), Head("쏘임", "이 국이 끝날 때까지 내가 쏘일 확률"),
            Head("났을 때", "났을 때 평균 점수"), Head("고수", Headline.ExpertTip));     // 원래(v3.11): 차이 = 추천보다 평균 몇 점 모자라는지
        SetColumnSpan(title, 2);
        title.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(title);
        TitleForTest = title;
        head.Margin = new Thickness(0, 0, 0, 5);
        head.MinHeight = 24;
        Children.Add(head);
        foreach (var choice in shown) Children.Add(Row(choice, advice, choice.Act == mine));
        Children.Add(_title);
        Children.Add(_why);
    }

    private static void SetColumnSpan(Control c, int span) => Grid.SetColumnSpan(c, span);

    // 이벤트를 건 뒤에 부름. 넘치면 뒤쪽 이유부터 뺌
    public void Ready(Size room)
    {
        _room = room;
        Compare(_other);
    }

    private static TextBlock Head(string text, string tip)
    {
        var t = Ui.Text(text, Ui.Sub, "SecondaryBrush");
        t.HorizontalAlignment = HorizontalAlignment.Right;
        ToolTip.SetTip(t, tip);
        return t;
    }

    // 칸 너비는 비율로: 대국 화면(좁음)과 같이 보기(넓음)에서 같이 씀
    private static Grid Columns(params Control[] cells)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("44,1.9*,*,*,1.2*,1.2*") };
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
        TextBlock Cell(string text, string? brush = null)
        {
            var t = Ui.Text(text, Ui.Body, brush ?? (best ? "TextBrush" : "SecondaryBrush"), best ? FontWeight.SemiBold : FontWeight.Normal);
            t.HorizontalAlignment = HorizontalAlignment.Right;
            return t;
        }
        var name = Ui.Text(Label(c.Act, _moment.Ask), Ui.Body, best || mine ? "TextBrush" : "SecondaryBrush", best || mine ? FontWeight.SemiBold : FontWeight.Normal);
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        Control label = name;
        if (mine && !best) label = Ui.Row(8, name, Ui.Text("고른 것", Ui.Foot, good ? "DoneTextBrush" : "HoldTextBrush", FontWeight.SemiBold));
        bool ready = c.Runs > 0;
        var row = Columns(Icon(c.Act, 25, _moment.View), label,
            Cell(ready ? HandRow.Percent(c.WinRate) : ""), Cell(ready ? HandRow.Percent(c.DealInRate) : ""),
            Cell(!ready ? "" : c.WinPoints > 0 && c.WinRate >= 0.005 ? c.WinPoints.ToString("#,0") : "-"),
            // 원래(v3.11): "추천" · "비슷함" · "−1,120"
            Cell(advice.Choices.Count == 1 ? "" : Headline.Expert(c), best || good ? "DoneTextBrush" : mine ? "HoldTextBrush" : null));
        var line = new Border { Child = row, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 0), Margin = new Thickness(-10, 0), Height = 38 };
        if (!best)
        {
            line.Clickable(() => { _picked = c; Compare(c); }, hoverBrush: null);
            line.PointerEntered += (_, _) => Shade(c, line, over: true);
            line.PointerExited += (_, _) => Shade(c, line, over: false);
            ToolTip.SetTip(line, "누르면 이것보다 추천이 왜 나은지 보여 줌");
            ToolTip.SetShowDelay(line, 900);
            _rows[c.Act] = line;
        }
        return line;
    }

    // 원래(v3.10): 저절로 고른 비교 상대도 칠했음 -> 추천이 아닌 줄이 제일 눈에 띄어서 그걸 버리라는 말로 보였음
    private void Shade(Choice c, Border row, bool over) => row.Res(Border.BackgroundProperty, c == _picked ? "SurfaceBrush" : over ? "HoverBrush" : "TransparentBrush");

    // 표에 적는 이름. 리치할 수 있는 패를 그냥 버리는 것은 "7만 다마"
    internal static string Label(Act a, Ask ask) => IsDama(a, ask) ? CoachExplain.Short(a) + " 다마" : CoachExplain.Short(a);
    private static bool IsDama(Act a, Ask ask) => a.Kind == ActKind.Discard && ask.Acts.Contains(new Act(ActKind.Riichi, a.Tile));

    // 선택을 나타내는 패: 버리는 패, 치는 내 손 두 장, 퐁·깡·론은 그 패
    internal static Control Icon(Act a, double width, GameView view)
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
        var advice = _moment.Advice!;
        foreach (var (act, row) in _rows) Shade(advice.Of(act)!, row, over: false);
        if (other == null) _title.Text = "";
        else
        {
            var best = advice.Best.Act;
            var ask = _moment.Ask;
            string name = best.Kind == ActKind.Riichi && IsDama(other.Act, ask) && best.Tile == other.Act.Tile ? "다마" : IsDama(best, ask) && other.Act.Kind == ActKind.Riichi && best.Tile == other.Act.Tile ? "리치" : Label(other.Act, ask);
            _title.Text = advice.IsGood(other) ? Tiles.Particle(name, "과", "와") + " 견주면" : name + "보다 나은 이유";
        }
        _why.Children.Clear();
        if (!advice.Done) { _title.Text = ""; return; }     // 이유는 끝까지 둬 본 숫자까지 있어야 나옴
        var reasons = CoachExplain.For(_moment.Coach, advice, other);
        foreach (var r in reasons.Take(Most)) _why.Children.Add(Ui.Reason(r));
        // 놓일 자리를 넘으면 뒤에서부터 뺌. 하나는 남김
        if (!double.IsInfinity(_room.Height))
            while (_why.Children.Count > 1 && this.Tall(_room.Width) > _room.Height) _why.Children.RemoveAt(_why.Children.Count - 1);
        // 판에서 짚어 주는 건 판에 놓인 게 이유인 패만 (현물, 스지, 벽)
        Marked?.Invoke(reasons.Take(_why.Children.Count).Where(r => r.OnTable).SelectMany(r => r.Tiles).Select(Tiles.Kind).Distinct().ToArray());
    }

    private const int Most = 3;

    public Control TitleForTest { get; }
    public string WhyForTest => _title.Text ?? "";
    public IEnumerable<Control> RowsForTest => _rows.Values;
}
