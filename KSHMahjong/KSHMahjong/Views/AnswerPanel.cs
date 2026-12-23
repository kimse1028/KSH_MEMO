using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 정답과 이유: 맞았는지 -> 정답과 다른 패 비교(막대) -> 왜 (2~3줄) -> 기억할 것 한 줄
public sealed class AnswerPanel : StackPanel
{
    private const double LabelWidth = 116;

    public AnswerPanel(Answer answer, Explanation why, int moved)
    {
        var p = answer.Problem;
        bool right = answer.Right;
        Margin = new Thickness(0, 6, 0, 0);

        // ----- 맞았는지 -----
        string say = KshVoice.Say(answer.Chosen == null ? "mahjong.timeout"
            : answer.Chosen.Grade == Grade.Good ? "mahjong.good"
            : !right ? "mahjong.wrong"
            : answer.Seconds <= 3 ? "mahjong.fast" : "mahjong.right");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var mark = KshUi.Icon(right ? "\uE73E" : answer.Chosen == null ? "\uE823" : "\uE711", 18, right ? "DoneTextBrush" : "HoldTextBrush");
        mark.Margin = new Thickness(0, 2, 10, 0);
        head.Children.Add(mark);
        var verdict = Ui.Text(say, 20, "TextBrush", FontWeight.Bold);
        verdict.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(verdict.At(0, 1));
        var small = Ui.Text(Explain.SkillName(p.Skill) + (answer.Chosen == null ? "" : " · " + Ui.Seconds(answer.Seconds)), 12, "MutedBrush");
        small.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(small.At(0, 2));
        Children.Add(head);
        if (moved != 0)
        {
            var level = Ui.Text(KshVoice.Say(moved > 0 ? "mahjong.levelUp" : "mahjong.levelDown", Ui.NameOf(p.Mode), Records.Current.LevelOf(p.Mode)), 13, "AccentBrush", FontWeight.SemiBold, new Thickness(28, 4, 0, 0));
            Children.Add(level);
        }

        // ----- 비교 -----
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,*"), Margin = new Thickness(0, 16, 0, 0) };
        table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        bool otherIsMine = answer.Chosen != null && !right && answer.Chosen.Tile == why.OtherTile;
        table.Children.Add(Header(p, p.Best.Tile, "정답", "DoneTextBrush").At(0, 1));
        table.Children.Add(Header(p, why.OtherTile, otherIsMine ? "고른 패" : "헷갈리기 쉬운 패", otherIsMine ? "HoldTextBrush" : "MutedBrush").At(0, 2));
        int row = 0;
        foreach (var r in why.Rows)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            row++;
            var label = Ui.Text(r.Label, 12, "SecondaryBrush");
            label.VerticalAlignment = VerticalAlignment.Center;
            table.Children.Add(label.At(row));
            table.Children.Add(Bar(r.BestText, r.Best, r.BestWins).At(row, 1));
            table.Children.Add(Bar(r.OtherText, r.Other, !r.BestWins).At(row, 2));
        }
        Children.Add(table);

        // ----- 왜 -----
        var reasons = new StackPanel { Spacing = 11, Margin = new Thickness(0, 18, 0, 0) };
        foreach (var r in why.Reasons)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Ui.Text(r.Title, 14, "TextBrush", FontWeight.SemiBold).Wrap());
            if (r.Detail.Length > 0) text.Children.Add(Ui.Text(r.Detail, 12.5, "SecondaryBrush", margin: new Thickness(0, 2, 0, 0)).Wrap());
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            line.Children.Add(text);
            if (r.Tiles.Count > 0)
            {
                var tiles = new WrapPanel { MaxWidth = 26 * 6 + 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0) };
                foreach (int id in r.Tiles.Take(12)) tiles.Children.Add(new TileView(id, 24) { Margin = new Thickness(0, 0, 2, 2) });
                line.Children.Add(tiles.At(0, 1));
            }
            reasons.Children.Add(line);
        }
        Children.Add(reasons);

        // ----- 기억할 것 -----
        var lesson = Ui.Text(why.Lesson, 13, "TextBrush").Wrap();
        var note = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 10), Margin = new Thickness(0, 18, 0, 0), Child = lesson };
        note.Res(Border.BackgroundProperty, "AccentSoftBrush");
        Children.Add(note);
    }

    private static Control Header(Problem p, int tile, string label, string brush)
    {
        var name = Ui.Text(Tiles.Name(tile), 15, "TextBrush", FontWeight.SemiBold);
        var small = Ui.Text(label, 11, brush, FontWeight.SemiBold);
        var text = new StackPanel { Children = { small, name } };
        var row = Ui.Row(10, new TileView(tile, 34, p.View.DoraCount(tile) > 0), text);
        row.Margin = new Thickness(0, 0, 0, 8);
        return row;
    }

    // 값 + 얇은 막대. 이긴 쪽만 진하게
    private static Control Bar(string value, double part, bool wins)
    {
        const double full = 96;
        var text = Ui.Text(value, 13, wins ? "TextBrush" : "SecondaryBrush", wins ? FontWeight.SemiBold : FontWeight.Normal);
        text.Width = 62;
        var track = new Border { Width = full, Height = 5, CornerRadius = new CornerRadius(2.5) };
        track.Res(Border.BackgroundProperty, "HoverBrush");
        var fill = new Border { Width = Math.Max(part > 0 ? 5 : 0, full * Math.Clamp(part, 0, 1)), Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left };
        fill.Res(Border.BackgroundProperty, wins ? "DoneBrush" : "WaitingBrush");
        var bar = new Panel { Width = full, Children = { track, fill } };
        var row = Ui.Row(6, text, bar);
        row.Height = 23;
        return row;
    }
}
