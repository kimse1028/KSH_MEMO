using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 대국 끝: 몇 위인지 크게 + 네 사람 점수 + 대국 전체에서 제일 아까운 선택
//  원래(v3.10): 설명 13, 단추 44 높이에 14 ~ 15, 순위와 머리글은 흐린 색
public sealed class MatchEnd : Grid
{
    public MatchEnd(Game game, IReadOnlyList<CharacterTheme> faces, Action<Game.Moment> look, Action again, Action home)
    {
        Margin = new Thickness(24, 0, 24, 40);
        ColumnDefinitions = new ColumnDefinitions("430,*");
        var match = game.Match;
        int rank = match.Rank(0) + 1;

        // ----- 왼쪽 -----
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 30) };
        left.Children.Add(Ui.Text(match.South ? "반장전" : "동풍전", Ui.Body, "AccentBrush", FontWeight.SemiBold));
        left.Children.Add(Ui.Big($"{rank}", "위"));
        left.Children.Add(Ui.Text(KshVoice.Say(rank == 1 ? "mahjong.match.first" : rank == 4 ? "mahjong.match.last" : "mahjong.match.mid"), Ui.Title3, "TextBrush", FontWeight.SemiBold).Wrap());
        if (game.Total > 0)
            left.Children.Add(Ui.Text($"{game.Total}번 중 {game.Good}번 추천대로 ({game.Good * 100.0 / game.Total:0}%)" + (game.Moments.Count >= 20 ? $". 고수라면 {Game.Expert(game.Moments) * 100 / game.Moments.Count:0}%쯤" : ""), Ui.Body, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)));
        left.Children.Add(Ui.Choices("한 판 더", again, "처음으로", home));
        Children.Add(left);

        // ----- 오른쪽 -----
        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40, 0, 0, 0) };
        foreach (int q in Enumerable.Range(0, 4).OrderBy(match.Rank))
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("34,62,*,Auto"), Margin = new Thickness(0, 6) };
            var face = new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), HorizontalAlignment = HorizontalAlignment.Left, Background = new ImageBrush(ThemePalette.Image(faces[q], "profile-144.png")) { Stretch = Stretch.UniformToFill } };
            var weight = q == 0 ? FontWeight.Bold : FontWeight.Normal;
            string brush = q == 0 ? "TextBrush" : "SecondaryBrush";
            Control[] cells =
            {
                Ui.Text($"{match.Rank(q) + 1}", Ui.Title3, q == 0 ? "AccentBrush" : "SecondaryBrush", FontWeight.Bold), face,
                Ui.Text(q == 0 ? "나" : faces[q].Name, Ui.Title3, brush, weight), Ui.Text(match.Scores[q].ToString("#,0"), Ui.Title3, brush, weight),
            };
            for (int i = 0; i < cells.Length; i++)
            {
                cells[i].VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(cells[i].At(0, i));
            }
            right.Children.Add(row);
        }
        var missed = game.Moments.Where(m => m.Miss).OrderByDescending(m => m.Far).Take(5).ToList();
        if (missed.Count > 0)
        {
            right.Children.Add(Ui.Text("제일 아까운 선택", Ui.Sub, "SecondaryBrush", FontWeight.SemiBold, new Thickness(0, 26, 0, 6)));
            foreach (var m in missed) right.Children.Add(RoundPanel.Miss(m, () => look(m), withRound: true));
        }
        Children.Add(right.At(0, 1));
    }
}
