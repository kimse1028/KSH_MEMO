using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 국이 끝난 자리: 누가 어떻게 났는지 -> 손패와 역 -> 네 사람 점수 -> 이 국에서 아까운 선택 (누르면 그 자리로)
//  글자는 훈수 자리와 같은 크기 (v3.11). 원래(v3.10): 제목 24, 나머지 12 ~ 13.5
public sealed class RoundPanel : StackPanel, IFits
{
    public event Action<Game.Moment>? Look;

    private readonly List<Control> _missed = new();         // 머리글 + 아까운 선택들

    public RoundPanel(Round round, RoundResult r, IReadOnlyList<CharacterTheme> faces, IReadOnlyList<Game.Moment> missed)
    {
        string Who(int seat) => seat == 0 ? "나" : faces[seat].Name;
        bool Dora(int id) => Tiles.IsRed(id) || r.Dora.Any(d => Tiles.DoraFrom(d) == Tiles.Kind(id)) || r.Ura.Any(d => Tiles.DoraFrom(d) == Tiles.Kind(id));
        bool two = r.Wins.Count > 1;                        // 둘이 한꺼번에 난 자리는 자리가 모자라서 조금 작게

        if (r.Wins.Count > 0)
            foreach (var w in r.Wins)
            {
                var res = w.Result;
                string how = w.From < 0 ? "쯔모" : "론";
                string size = res.Limit.Length > 0 ? res.Limit : $"{res.Han}판 {res.Fu}부";
                string by = w.From < 0 ? "" : w.Seat == 0 ? $" · {Who(w.From)}에게서" : w.From == 0 ? " · 내가 쏘임" : $" · {Who(w.From)}에게서";
                var title = Ui.Text($"{Who(w.Seat)} {how}  {res.Total:#,0}점", two ? Ui.Title2 : Ui.Title, "TextBrush", FontWeight.Bold);
                var head = new StackPanel { Margin = new Thickness(0, Children.Count == 0 ? 0 : 16, 0, 0), Children = { title, Ui.Text(size + by, Ui.Body, w.From == 0 ? "HoldTextBrush" : "SecondaryBrush", margin: new Thickness(0, 2, 0, 0)) } };
                Children.Add(head);
                Children.Add(Hand(w.Hand, w.Tile, w.Melds, Dora, two ? 25 : 28));
                Children.Add(Ui.Text(string.Join("\u00A0· ", res.Yaku.Select(y => res.Yakuman ? y.Name : $"{y.Name} {y.Han}")), Ui.Body, "TextBrush", margin: new Thickness(0, two ? 8 : 12, 0, 0)).Wrap());
            }
        else
        {
            Children.Add(Ui.Text(r.Kind == EndKind.Draw ? r.Reason.Length > 0 ? r.Reason : "유국" : r.Reason, Ui.Title, "TextBrush", FontWeight.Bold));
            var ready = Enumerable.Range(0, 4).Where(q => r.Tenpai[q]).ToArray();
            string line = r.Kind == EndKind.Abort ? "이 국은 무효. 같은 오야로 다시" : ready.Length == 0 ? "아무도 텐파이가 아님" : "텐파이 " + string.Join(", ", ready.Select(Who));
            Children.Add(Ui.Text(line, Ui.Body, "SecondaryBrush", margin: new Thickness(0, 2, 0, 0)));
            if (r.Kind == EndKind.Draw)
                foreach (int q in ready.Where(q => q != 0))
                {
                    var name = Ui.Text(Who(q), Ui.Sub, "SecondaryBrush");
                    name.VerticalAlignment = VerticalAlignment.Center;
                    var hand = Hand(round.HandOf(q), -1, round.MeldsOf(q), Dora, 23);
                    hand.Margin = default;
                    Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("60,*"), Margin = new Thickness(0, 10, 0, 0), Children = { name, hand.At(0, 1) } });
                }
        }

        // ----- 점수 -----
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("42,*,100,96"), Margin = new Thickness(0, 20, 0, 0) };
        var order = Enumerable.Range(0, 4).OrderByDescending(q => round.Scores[q]).ToArray();
        for (int i = 0; i < 4; i++)
        {
            int q = order[i];
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var face = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(15), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3), Background = new ImageBrush(ThemePalette.Image(faces[q], "profile-144.png")) { Stretch = Stretch.UniformToFill } };
            table.Children.Add(face.At(i));
            table.Children.Add(Cell(Who(q), q == 0 ? "TextBrush" : "SecondaryBrush", q == 0, HorizontalAlignment.Left).At(i, 1));
            table.Children.Add(Cell(round.Scores[q].ToString("#,0"), q == 0 ? "TextBrush" : "SecondaryBrush", q == 0).At(i, 2));
            int d = r.Delta[q];
            table.Children.Add(Cell(d == 0 ? "" : (d > 0 ? "+" : "−") + Math.Abs(d).ToString("#,0"), d > 0 ? "DoneTextBrush" : "HoldTextBrush", q == 0).At(i, 3));
        }
        Children.Add(table);

        // ----- 아까운 선택 -----
        if (missed.Count == 0) return;
        _missed.Add(Ui.Text("이 국에서 아까운 선택", Ui.Sub, "SecondaryBrush", FontWeight.SemiBold, new Thickness(0, 18, 0, 4)));
        foreach (var m in missed) _missed.Add(Miss(m, () => Look?.Invoke(m)));
        foreach (var c in _missed) Children.Add(c);
    }

    // 놓일 자리를 넘으면 아까운 선택을 뒤에서부터 뺌 (다 둔 뒤 대국 결과에 다시 나옴)
    public void Ready(Size room)
    {
        foreach (var c in _missed) c.IsVisible = true;
        for (int i = _missed.Count - 1; i > 0 && this.Tall(room.Width) > room.Height; i--)
        {
            _missed[i].IsVisible = false;
            if (i == 1) _missed[0].IsVisible = false;
        }
    }

    private static TextBlock Cell(string text, string brush, bool bold, HorizontalAlignment h = HorizontalAlignment.Right)
    {
        var t = Ui.Text(text, Ui.Body, brush, bold ? FontWeight.SemiBold : FontWeight.Normal);
        t.HorizontalAlignment = h;
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    // 손패 + 난 패(떨어뜨려 놓음) + 몸통. 깡이 여럿이라 길면 그때만 줄임
    private static Control Hand(IReadOnlyList<int> hand, int win, IReadOnlyList<Meld> melds, Func<int, bool> dora, double width)
    {
        var rest = hand.ToList();
        if (win >= 0 && rest.Count % 3 == 2) rest.Remove(win);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1 };
        foreach (int id in rest.OrderBy(Tiles.SortKey)) row.Children.Add(new TileView(id, width, dora(id)));
        if (win >= 0) row.Children.Add(new TileView(win, width, dora(win)) { Margin = new Thickness(8, 0, 0, 0) });
        foreach (var m in melds) row.Children.Add(new MeldView(m, width - 2, dora) { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom });
        return new Viewbox { Child = row, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 12, 0, 0) };
    }

    // 5순   [8통] 8통  →  [6삭] 6삭   고수 3%  >
    //  원래(v3.11): 맨 끝이 "−1,120" (추천보다 모자란 평균 점수)
    //  원래(v3.10): "8통 버리기 말고 6삭 버리기" 글만 (13.5)
    public static Control Miss(Game.Moment m, Action look, bool withRound = false)
    {
        Control Pick(Act a, string brush, FontWeight weight)
        {
            var name = Ui.Text(CoachExplain.Label(a, m.Ask), Ui.Body, brush, weight);
            return a.Kind is ActKind.Pass or ActKind.NineKinds ? name : Ui.Row(8, CoachPanel.Icon(a, 24, m.View), name);
        }
        var change = Ui.Row(12, Pick(m.Act, "SecondaryBrush", FontWeight.Normal), KshUi.Icon("\uE72A", 13, "SecondaryBrush"), Pick(m.Advice!.Best.Act, "TextBrush", FontWeight.SemiBold));
        var when = Ui.Text((withRound ? m.Round + " " : "") + $"{m.View.Turn}순", Ui.Sub, "SecondaryBrush");
        var lost = Ui.Text("고수 " + Headline.Expert(m.Mine!), Ui.Body, "HoldTextBrush", FontWeight.SemiBold);
        lost.HorizontalAlignment = HorizontalAlignment.Right;
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions(withRound ? "110,*,80,24" : "54,*,80,24") };
        // 둘 다 이름이 길면("리치 말고 적5만 -> 리치하고 3만") 자르지 않고 조금 줄임 (v3.13)
        Control[] cells = { when, new Viewbox { Child = change, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly }, lost, KshUi.Icon("\uE76C", 11, "SecondaryBrush") };
        cells[1].HorizontalAlignment = HorizontalAlignment.Left;
        cells[3].HorizontalAlignment = HorizontalAlignment.Right;
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(cells[i].At(0, i));
        }
        ToolTip.SetTip(line, "누르면 그때 판으로 돌아가서 봄");
        return new Border { Child = line, CornerRadius = new CornerRadius(10), Height = 44, Padding = new Thickness(10, 0), Margin = new Thickness(-10, 0) }.Clickable(look);
    }
}
