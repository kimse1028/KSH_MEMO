using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 정답과 이유: 맞았는지 -> 정답과 다른 패 비교(막대) -> 왜 (2~3줄) -> 기억할 것 한 줄
//  원래(v3.10): 제목 20, 나머지 11 ~ 13
public sealed class AnswerPanel : StackPanel, IFits
{
    private const double LabelWidth = 134;
    private readonly StackPanel _reasons = new() { Spacing = 12, Margin = new Thickness(0, 16, 0, 0) };

    public AnswerPanel(Answer answer, Explanation why, int moved)
    {
        var p = answer.Problem;
        bool right = answer.Right;

        // ----- 맞았는지 -----
        string say = KshVoice.Say(answer.Chosen == null ? "mahjong.timeout"
            : answer.Chosen.Grade == Grade.Good ? "mahjong.good"
            : !right ? "mahjong.wrong"
            : answer.Seconds <= 3 ? "mahjong.fast" : "mahjong.right");
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        var mark = KshUi.Icon(right ? "\uE73E" : answer.Chosen == null ? "\uE823" : "\uE711", 20, right ? "DoneTextBrush" : "HoldTextBrush");
        mark.Margin = new Thickness(0, 2, 11, 0);
        head.Children.Add(mark);
        var verdict = Ui.Text(say, Ui.Title2, "TextBrush", FontWeight.Bold);
        verdict.TextTrimming = TextTrimming.CharacterEllipsis;
        head.Children.Add(verdict.At(0, 1));
        var small = Ui.Text(Explain.SkillName(p.Skill) + (answer.Chosen == null ? "" : " · " + Ui.Seconds(answer.Seconds)), Ui.Sub, "SecondaryBrush");
        small.VerticalAlignment = VerticalAlignment.Center;
        head.Children.Add(small.At(0, 2));
        Children.Add(head);
        if (moved != 0)
        {
            var level = Ui.Text(KshVoice.Say(moved > 0 ? "mahjong.levelUp" : "mahjong.levelDown", Ui.NameOf(p.Mode), Records.Current.LevelOf(p.Mode)), Ui.Sub, "AccentBrush", FontWeight.SemiBold, new Thickness(31, 2, 0, 0));
            Children.Add(level);
        }

        // ----- 비교 -----
        var table = new Grid { ColumnDefinitions = new ColumnDefinitions($"{LabelWidth},*,*"), Margin = new Thickness(0, 14, 0, 0) };
        table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        bool otherIsMine = answer.Chosen != null && !right && answer.Chosen.Tile == why.OtherTile;
        table.Children.Add(Header(p, p.Best.Tile, "정답", "DoneTextBrush").At(0, 1));
        table.Children.Add(Header(p, why.OtherTile, otherIsMine ? "고른 패" : "헷갈리기 쉬운 패", otherIsMine ? "HoldTextBrush" : "SecondaryBrush").At(0, 2));
        int row = 0;
        foreach (var r in why.Rows)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            row++;
            var label = Ui.Text(r.Label, Ui.Sub, "SecondaryBrush");
            label.VerticalAlignment = VerticalAlignment.Center;
            table.Children.Add(label.At(row));
            table.Children.Add(Bar(r.BestText, r.Best, r.BestWins).At(row, 1));
            table.Children.Add(Bar(r.OtherText, r.Other, !r.BestWins).At(row, 2));
        }
        Children.Add(table);

        // ----- 왜 -----
        foreach (var r in why.Reasons) _reasons.Children.Add(Ui.Reason(r));
        Children.Add(_reasons);

        // ----- 기억할 것 -----
        var lesson = Ui.Text(why.Lesson, Ui.Sub, "TextBrush").Wrap();
        var note = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(14, 9), Margin = new Thickness(0, 16, 0, 0), Child = lesson };
        note.Res(Border.BackgroundProperty, "AccentSoftBrush");
        Children.Add(note);
    }

    // 넘치면 뒤쪽 이유부터 뺌
    public void Ready(Size room)
    {
        while (_reasons.Children.Count > 1 && this.Tall(room.Width) > room.Height) _reasons.Children.RemoveAt(_reasons.Children.Count - 1);
    }

    private static Control Header(Problem p, int tile, string label, string brush)
    {
        var name = Ui.Text(Tiles.Name(tile), Ui.Body, "TextBrush", FontWeight.SemiBold);
        var small = Ui.Text(label, Ui.Sub, brush, FontWeight.SemiBold);
        var text = new StackPanel { Children = { small, name } };
        var row = Ui.Row(10, new TileView(tile, 34, p.View.DoraCount(tile) > 0), text);
        row.Margin = new Thickness(0, 0, 0, 6);
        return row;
    }

    // 값 + 얇은 막대. 이긴 쪽만 진하게
    private static Control Bar(string value, double part, bool wins)
    {
        const double full = 96;
        var text = Ui.Text(value, Ui.Body, wins ? "TextBrush" : "SecondaryBrush", wins ? FontWeight.SemiBold : FontWeight.Normal);
        text.Width = 72;
        var track = new Border { Width = full, Height = 5, CornerRadius = new CornerRadius(2.5) };
        track.Res(Border.BackgroundProperty, "HoverBrush");
        var fill = new Border { Width = Math.Max(part > 0 ? 5 : 0, full * Math.Clamp(part, 0, 1)), Height = 5, CornerRadius = new CornerRadius(2.5), HorizontalAlignment = HorizontalAlignment.Left };
        fill.Res(Border.BackgroundProperty, wins ? "DoneBrush" : "WaitingBrush");
        var bar = new Panel { Width = full, Children = { track, fill } };
        var row = Ui.Row(6, text, bar);
        row.Height = 27;
        return row;
    }
}
