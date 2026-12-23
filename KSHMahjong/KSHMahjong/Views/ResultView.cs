using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 한 묶음 결과: 몇 개 맞혔는지 크게 + 틀린 문제 목록 (누르면 정답 화면으로)
public sealed class ResultView : Grid
{
    private readonly MainWindow _window;
    private Session? _session;

    public ResultView(MainWindow window)
    {
        _window = window;
        Margin = new Thickness(64, 0, 64, 40);
        ColumnDefinitions = new ColumnDefinitions("400,*");
    }

    public void Show(Session session)
    {
        _session = session;
        Children.Clear();
        var answers = session.Answers;
        int right = answers.Count(a => a.Right);
        double share = answers.Count == 0 ? 0 : (double)right / answers.Count;

        // ----- 왼쪽: 점수 -----
        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 30) };
        left.Children.Add(Ui.Text(session.IsReview ? "틀린 문제 다시 풀기" : session.Only is { } only ? Ui.NameOf(only) : "오늘의 순간판단", 14, "AccentBrush", FontWeight.SemiBold));
        var score = Ui.Row(12, Ui.Text($"{right}", 92, "TextBrush", FontWeight.Bold), Ui.Text($"/ {answers.Count}", 30, "MutedBrush"));
        score.Children[1].VerticalAlignment = VerticalAlignment.Bottom;
        ((Control)score.Children[1]).Margin = new Thickness(0, 0, 0, 20);
        left.Children.Add(score);
        string say = KshVoice.Say(session.IsReview && share >= 0.8 ? "mahjong.done.review"
            : share >= 0.8 ? "mahjong.done.high" : share >= 0.5 ? "mahjong.done.mid" : "mahjong.done.low");
        left.Children.Add(Ui.Text(say, 16, "TextBrush", FontWeight.SemiBold).Wrap());
        if (answers.Count > 0)
            left.Children.Add(Ui.Text($"한 문제에 평균 {Ui.Seconds(answers.Average(a => a.Seconds))}", 13, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)));
        var again = new Button { Content = "10문제 더", Height = 44, FontSize = 15, Padding = new Thickness(26, 0) }.Themed("PrimaryButton");
        again.Click += (_, _) => _window.StartSet(session.Only);
        var home = new Button { Content = "처음으로", Height = 44, FontSize = 14, Margin = new Thickness(10, 0, 0, 0) }.Themed("SecondaryButton");
        home.Click += (_, _) => _window.ShowHome();
        var buttons = Ui.Row(0, again, home);
        buttons.Margin = new Thickness(0, 30, 0, 0);
        left.Children.Add(buttons);
        Children.Add(left);

        // ----- 오른쪽: 틀린 문제 -----
        var wrong = answers.Where(a => !a.Right).ToList();
        var list = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        if (wrong.Count == 0)
        {
            var sd = new Image { Width = 340, Height = 340, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
            sd.Res(Image.SourceProperty, "MascotSdImage");
            RenderOptions.SetBitmapInterpolationMode(sd, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            list.Children.Add(sd);
        }
        else
        {
            list.Children.Add(Ui.Text("틀린 문제", 13, "MutedBrush", FontWeight.SemiBold, new Thickness(18, 0, 0, 8)));
            foreach (var a in wrong) list.Children.Add(Line(a));
        }
        Children.Add(new ScrollViewer { Content = list, VerticalContentAlignment = VerticalAlignment.Center, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled }.At(0, 1));
    }

    // [고른 패] > [정답]  스지 보기 / 기억할 것 ...... >
    private Control Line(Answer a)
    {
        Control mine = a.Chosen != null ? new TileView(a.Chosen.Tile, 30) { Opacity = 0.75 } : Empty();
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 12, 0) };
        text.Children.Add(Ui.Text(Explain.SkillName(a.Problem.Skill), 14, "TextBrush", FontWeight.SemiBold));
        var lesson = Ui.Text(Explain.Lesson(a.Problem.Skill), 12, "SecondaryBrush", margin: new Thickness(0, 2, 0, 0));
        lesson.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(lesson);
        var line = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        line.Children.Add(Ui.Row(9, mine, KshUi.Icon("\uE72A", 12, "WaitingBrush"), new TileView(a.Problem.Best.Tile, 30)));
        line.Children.Add(text.At(0, 1));
        line.Children.Add(KshUi.Icon("\uE76C", 11).At(0, 2));
        return new Border { Child = line, CornerRadius = new CornerRadius(12), Padding = new Thickness(18, 9, 14, 9) }.Clickable(() => _window.Look(a));
    }

    // 시간 안에 못 고른 자리
    private static Control Empty()
    {
        var box = new Border { Width = 30, Height = 40, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1.2), Child = new Panel { Children = { KshUi.Icon("\uE823", 13, "WaitingBrush") } } };
        ((Panel)box.Child!).Children[0].HorizontalAlignment = HorizontalAlignment.Center;
        box.Res(Border.BorderBrushProperty, "LineBrush");
        return box;
    }

    public bool OnKey(Avalonia.Input.Key key)
    {
        if (key is not (Avalonia.Input.Key.Enter or Avalonia.Input.Key.Space) || _session == null) return false;
        _window.StartSet(_session.Only);
        return true;
    }
}
