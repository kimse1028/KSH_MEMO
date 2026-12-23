using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 대국 끝: 몇 위인지 크게 + 네 사람 점수 + 대국 전체에서 제일 아까운 선택
public sealed class MatchEnd : Grid
{
    public MatchEnd(Game game, IReadOnlyList<CharacterTheme> faces, Action<Game.Moment> look, Action again, Action home)
    {
        Margin = new Thickness(20, 0, 20, 40);
        ColumnDefinitions = new ColumnDefinitions("400,*");
        var match = game.Match;
        int rank = match.Rank(0) + 1;

        // ----- 왼쪽 -----
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 30) };
        left.Children.Add(Ui.Text(match.South ? "반장전" : "동풍전", 14, "AccentBrush", FontWeight.SemiBold));
        var place = Ui.Row(10, Ui.Text($"{rank}", 92, "TextBrush", FontWeight.Bold), Ui.Text("위", 30, "MutedBrush"));
        place.Children[1].VerticalAlignment = VerticalAlignment.Bottom;
        ((Control)place.Children[1]).Margin = new Thickness(0, 0, 0, 20);
        left.Children.Add(place);
        left.Children.Add(Ui.Text(KshVoice.Say(rank == 1 ? "mahjong.match.first" : rank == 4 ? "mahjong.match.last" : "mahjong.match.mid"), 16, "TextBrush", FontWeight.SemiBold).Wrap());
        if (game.Total > 0)
            left.Children.Add(Ui.Text($"훈수와 같은 선택 {game.Good * 100.0 / game.Total:0}% ({game.Total}번 중 {game.Good}번)", 13, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)));
        var more = new Button { Content = "한 판 더", Height = 44, FontSize = 15, Padding = new Thickness(26, 0) }.Themed("PrimaryButton");
        more.Click += (_, _) => again();
        var back = new Button { Content = "처음으로", Height = 44, FontSize = 14, Margin = new Thickness(10, 0, 0, 0) }.Themed("SecondaryButton");
        back.Click += (_, _) => home();
        var buttons = Ui.Row(0, more, back);
        buttons.Margin = new Thickness(0, 30, 0, 0);
        left.Children.Add(buttons);
        Children.Add(left);

        // ----- 오른쪽 -----
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(70, 0, 0, 0) };
        foreach (int q in Enumerable.Range(0, 4).OrderBy(match.Rank))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("34,58,*,Auto"), Margin = new Thickness(0, 6) };
            var face = new Border { Width = 42, Height = 42, CornerRadius = new CornerRadius(21), HorizontalAlignment = HorizontalAlignment.Left, Background = new ImageBrush(ThemePalette.Image(faces[q], "profile-144.png")) { Stretch = Stretch.UniformToFill } };
            Control[] cells =
            {
                Ui.Text($"{match.Rank(q) + 1}", 16, q == 0 ? "AccentBrush" : "MutedBrush", FontWeight.Bold), face,
                Ui.Text(q == 0 ? "나" : faces[q].Name, 16, q == 0 ? "TextBrush" : "SecondaryBrush", q == 0 ? FontWeight.Bold : FontWeight.Normal),
                Ui.Text(match.Scores[q].ToString("#,0"), 18, q == 0 ? "TextBrush" : "SecondaryBrush", q == 0 ? FontWeight.Bold : FontWeight.Normal),
            };
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i].VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(cells[i].At(0, i));
            }
            right.Children.Add(row);
        }
        var missed = game.Moments.Where(m => m.Miss).OrderByDescending(m => m.Mine!.Behind).Take(5).ToList();
        if (missed.Count > 0)
        {
            right.Children.Add(Ui.Text("제일 아까운 선택", 12, "MutedBrush", FontWeight.SemiBold, new Thickness(0, 26, 0, 6)));
            foreach (var m in missed) right.Children.Add(RoundPanel.Miss(m, () => look(m), withRound: true));
        }
        Children.Add(right.At(0, 1));
    }
}
