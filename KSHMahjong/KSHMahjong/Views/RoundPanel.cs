using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 국이 끝난 자리: 누가 어떻게 났는지 -> 손패와 역 -> 네 사람 점수 -> 이 국에서 아까운 선택 (누르면 그 자리로)
public sealed class RoundPanel : StackPanel
{
    public event Action<Game.Moment>? Look;

    public RoundPanel(Round round, RoundResult r, IReadOnlyList<CharacterTheme> faces, IReadOnlyList<Game.Moment> missed)
    {
        string Who(int seat) => seat == 0 ? "나" : faces[seat].Name;
        bool Dora(int id) => Tiles.IsRed(id) || r.Dora.Any(d => Tiles.DoraFrom(d) == Tiles.Kind(id)) || r.Ura.Any(d => Tiles.DoraFrom(d) == Tiles.Kind(id));

        if (r.Wins.Count > 0)
            foreach (var w in r.Wins)
            {
                var res = w.Result;
                string how = w.From < 0 ? "쯔모" : "론";
                string size = res.Limit.Length > 0 ? res.Limit : $"{res.Han}판 {res.Fu}부";
                string by = w.From < 0 ? "" : w.Seat == 0 ? $" · {Who(w.From)}에게서" : w.From == 0 ? " · 내가 쏘임" : $" · {Who(w.From)}에게서";
                var title = Ui.Text($"{Who(w.Seat)} {how}  {res.Total:#,0}점", r.Wins.Count > 1 ? 19 : 24, "TextBrush", FontWeight.Bold);
                var head = new StackPanel { Margin = new Thickness(0, Children.Count == 0 ? 0 : 14, 0, 0), Children = { title, Ui.Text(size + by, 13, w.From == 0 ? "HoldTextBrush" : "SecondaryBrush", margin: new Thickness(0, 3, 0, 0)) } };
                Children.Add(head);
                Children.Add(Hand(w.Hand, w.Tile, w.Melds, Dora, r.Wins.Count > 1 ? 21 : 25));
                Children.Add(Ui.Text(string.Join("   ", res.Yaku.Select(y => res.Yakuman ? y.Name : $"{y.Name} {y.Han}")), 13, "TextBrush", margin: new Thickness(0, 9, 0, 0)).Wrap());
            }
        else
        {
            Children.Add(Ui.Text(r.Kind == EndKind.Draw ? r.Reason.Length > 0 ? r.Reason : "유국" : r.Reason, 24, "TextBrush", FontWeight.Bold));
            var ready = Enumerable.Range(0, 4).Where(q => r.Tenpai[q]).ToArray();
            string line = r.Kind == EndKind.Abort ? "이 국은 무효. 같은 오야로 다시" : ready.Length == 0 ? "아무도 텐파이가 아님" : "텐파이 " + string.Join(", ", ready.Select(Who));
            Children.Add(Ui.Text(line, 13, "SecondaryBrush", margin: new Thickness(0, 3, 0, 0)));
            if (r.Kind == EndKind.Draw)
                foreach (int q in ready.Where(q => q != 0))
                {
                    var row = Ui.Row(12, Label(Who(q)), Hand(round.HandOf(q), -1, round.MeldsOf(q), Dora, 20));
                    ((Control)row.Children[1]).Margin = default;
                    row.Margin = new Thickness(0, 10, 0, 0);
                    Children.Add(row);
                }
        }

        // ----- 점수 -----
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions("34,*,90,84"), Margin = new Thickness(0, 18, 0, 0) };
        var order = Enumerable.Range(0, 4).OrderByDescending(q => round.Scores[q]).ToArray();
        for (int i = 0; i < 4; i++)
        {
            int q = order[i];
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var face = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 3), Background = new ImageBrush(ThemePalette.Image(faces[q], "profile-144.png")) { Stretch = Stretch.UniformToFill } };
            table.Children.Add(face.At(i));
            table.Children.Add(Cell(Who(q), q == 0 ? "TextBrush" : "SecondaryBrush", q == 0, HorizontalAlignment.Left).At(i, 1));
            table.Children.Add(Cell(round.Scores[q].ToString("#,0"), q == 0 ? "TextBrush" : "SecondaryBrush", q == 0).At(i, 2));
            int d = r.Delta[q];
            table.Children.Add(Cell(d == 0 ? "" : (d > 0 ? "+" : "−") + Math.Abs(d).ToString("#,0"), d > 0 ? "DoneTextBrush" : "HoldTextBrush", false).At(i, 3));
        }
        Children.Add(table);

        // ----- 아까운 선택 -----
        if (missed.Count > 0)
        {
            Children.Add(Ui.Text("이 국에서 아까운 선택", 12, "MutedBrush", FontWeight.SemiBold, new Thickness(0, 16, 0, 4)));
            foreach (var m in missed) Children.Add(Miss(m, () => Look?.Invoke(m)));
        }
    }

    private static TextBlock Label(string text)
    {
        var t = Ui.Text(text, 12, "SecondaryBrush");
        t.Width = 44;
        return t;
    }

    private static TextBlock Cell(string text, string brush, bool bold, HorizontalAlignment h = HorizontalAlignment.Right)
    {
        var t = Ui.Text(text, 13.5, brush, bold ? FontWeight.SemiBold : FontWeight.Normal);
        t.HorizontalAlignment = h;
        t.VerticalAlignment = VerticalAlignment.Center;
        return t;
    }

    // 손패 + 난 패(떨어뜨려 놓음) + 몸통
    private static Control Hand(IReadOnlyList<int> hand, int win, IReadOnlyList<Meld> melds, Func<int, bool> dora, double width)
    {
        var rest = hand.ToList();
        if (win >= 0 && rest.Count % 3 == 2) rest.Remove(win);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        foreach (int id in rest.OrderBy(Tiles.SortKey)) row.Children.Add(new TileView(id, width, dora(id)));
        if (win >= 0) row.Children.Add(new TileView(win, width, dora(win)) { Margin = new Thickness(8, 0, 0, 0) });
        foreach (var m in melds) row.Children.Add(new MeldView(m, width - 2, dora) { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom });
        return row;
    }

    // [고른 것] > [추천]  동1국 5순   −430  >
    public static Control Miss(Game.Moment m, Action look, bool withRound = false)
    {
        var advice = m.Advice!;
        var text = Ui.Text($"{CoachExplain.Name(m.Act)} 말고 {CoachExplain.Name(advice.Best.Act)}", 13.5);
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        var when = Ui.Text((withRound ? m.Round + " " : "") + $"{m.View.Turn}순", 12, "MutedBrush");
        var lost = Ui.Text("−" + (Math.Round(m.Mine!.Behind / 10) * 10).ToString("#,0"), 13, "HoldTextBrush", FontWeight.SemiBold);
        lost.HorizontalAlignment = HorizontalAlignment.Right;
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions(withRound ? "96,*,66,22" : "42,*,66,22") };
        Control[] cells = { when, text, lost, KshUi.Icon("\uE76C", 10) };
        cells[3].HorizontalAlignment = HorizontalAlignment.Right;
        for (int i = 0; i < cells.Length; i++)
        {
            cells[i].VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(cells[i].At(0, i));
        }
        return new Border { Child = line, CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 7), Margin = new Thickness(-8, 0) }.Clickable(look);
    }
}
