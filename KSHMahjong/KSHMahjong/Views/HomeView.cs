using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 첫 화면: [10문제 시작] 하나가 중심. 아래 세 칸은 한 종류만 풀고 싶을 때
public sealed class HomeView : Grid
{
    private readonly MainWindow _window;
    private readonly TextBlock _hello = Ui.Text("", 15, "SecondaryBrush", margin: new Thickness(1, 10, 0, 0));
    private readonly Button _match = new() { Height = 44, FontSize = 14, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Button _watch = new() { Content = "작혼 같이 보기", Height = 44, FontSize = 14, Margin = new Thickness(10, 0, 0, 0) };
    private readonly Button _review = new() { Height = 44, FontSize = 14, Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock _facts = Ui.Text("", 13, "MutedBrush");
    private readonly Dictionary<Mode, (TextBlock Level, TextBlock Rate, StackPanel Dots)> _cards = new();
    private DateTime _shownAt;

    public HomeView(MainWindow window)
    {
        _window = window;
        Margin = new Thickness(64, 0, 64, 30);
        RowDefinitions = new RowDefinitions("*,Auto,Auto");

        // ----- 머리 -----
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(Ui.Text("오늘의 순간판단", 40, "TextBrush", FontWeight.Bold));
        text.Children.Add(_hello);
        var start = new Button { Content = "10문제 시작", Height = 44, FontSize = 15, Padding = new Thickness(26, 0) }.Themed("PrimaryButton");
        ToolTip.SetTip(start, "패 효율 4 · 수비 3 · 밀기·접기 3 (Enter)");
        start.Click += (_, _) => _window.StartSet(null);
        _match.Themed("SecondaryButton");
        _match.Click += (_, _) => { if (Game.HasSaved) _window.ResumeMatch(); else _window.StartMatch(); };
        _watch.Themed("SecondaryButton");
        ToolTip.SetTip(_watch, "디스코드로 공유한 작혼 AI 방 화면을 읽어서, 내 차례마다 선택별 확률과 이유를 보여줌");
        _watch.Click += (_, _) => _window.StartWatch();
        _review.Themed("SecondaryButton");
        _review.Click += (_, _) => _window.StartReview();
        var buttons = Ui.Row(0, start, _match, _watch, _review);
        buttons.Margin = new Thickness(0, 28, 0, 0);
        text.Children.Add(buttons);
        head.Children.Add(text);
        // 캐릭터: 아래 카드 줄에 앉은 것처럼 바닥에 맞춤
        var sd = new Image { Width = 262, Height = 262, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 30, -2), IsHitTestVisible = false };
        sd.Res(Image.SourceProperty, "MascotSdImage");
        sd.Res(OpacityProperty, "SdOpacity");
        RenderOptions.SetBitmapInterpolationMode(sd, BitmapInterpolationMode.HighQuality);
        head.Children.Add(sd.At(0, 1));
        Children.Add(head.At(0));

        // ----- 종류 셋 -----
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,18,*,18,*") };
        int column = 0;
        foreach (var (mode, name, line) in Ui.Modes)
        {
            row.Children.Add(Card(mode, name, line).At(0, column));
            column += 2;
        }
        Children.Add(row.At(1));

        _facts.Margin = new Thickness(2, 22, 0, 0);
        _facts.HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(_facts.At(2));
    }

    private Control Card(Mode mode, string name, string line)
    {
        var level = Ui.Text("", 12, "SecondaryBrush");
        var rate = Ui.Text("", 12, "MutedBrush");
        rate.HorizontalAlignment = HorizontalAlignment.Right;
        var dots = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        for (int i = 0; i < ProblemMaker.Levels; i++) dots.Children.Add(new Border { Width = 14, Height = 4, CornerRadius = new CornerRadius(2) });
        _cards[mode] = (level, rate, dots);

        var stack = new StackPanel();
        stack.Children.Add(new Panel { Height = 74, Children = { Art(mode) } });
        stack.Children.Add(Ui.Text(name, 19, "TextBrush", FontWeight.Bold, new Thickness(0, 18, 0, 0)));
        stack.Children.Add(Ui.Text(line, 13, "SecondaryBrush", margin: new Thickness(0, 5, 0, 20)));
        var foot = new Panel();
        foot.Children.Add(Ui.Row(9, dots, level));
        foot.Children.Add(rate);
        stack.Children.Add(foot);

        var card = new Border { CornerRadius = new CornerRadius(16), Padding = new Thickness(24, 24, 24, 20), Child = stack };
        card.Res(Border.BackgroundProperty, "SurfaceBrush");
        card.Cursor = KshUi.Hand;
        // 올리면 살짝 떠오름 (색 대신 자리로)
        var up = new TranslateTransform();
        card.RenderTransform = up;
        void Lift(double to)
        {
            double from = up.Y;
            Tween.Run(card, card, "lift", 130, Tween.EaseOut, t => up.Y = from + (to - from) * t);
        }
        card.PointerEntered += (_, _) => Lift(-4);
        card.PointerExited += (_, _) => Lift(0);
        card.PointerPressed += (_, e) => e.Handled = true;
        card.PointerReleased += (_, e) =>
        {
            if (card.IsPointerOver && e.InitialPressMouseButton == Avalonia.Input.MouseButton.Left) _window.StartSet(mode);
        };
        ToolTip.SetTip(card, name + "만 10문제");
        ToolTip.SetShowDelay(card, 700);
        return card;
    }

    // 종류마다 작은 패 그림: 외톨이를 버리는 손 / 리치한 버림패 / 위험패와 안전패
    private static Control Art(Mode mode)
    {
        const double w = 38;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
        TileView Tile(string text, double up = 0, double left = 0)
        {
            var t = new TileView(Tiles.Parse(text)[0], w) { Margin = new Thickness(left, 0, 0, up), VerticalAlignment = VerticalAlignment.Bottom };
            ToolTip.SetTip(t, null);
            return t;
        }
        switch (mode)
        {
            case Mode.Attack:
                foreach (var t in new[] { "3p", "4p", "0p", "7s", "8s" }) row.Children.Add(Tile(t));
                row.Children.Add(Tile("3z", up: 14, left: 5));
                break;
            case Mode.Defense:
                foreach (var t in new[] { "9m", "2z", "8p" }) row.Children.Add(Tile(t));
                row.Children.Add(new LayoutTransformControl { LayoutTransform = new RotateTransform(-90), Child = Tile("4s"), VerticalAlignment = VerticalAlignment.Bottom });
                foreach (var t in new[] { "1m", "6z" }) row.Children.Add(Tile(t));
                break;
            default:
                row.Children.Add(Tile("6m", up: 14));
                foreach (var t in new[] { "3s", "4s", "5s", "7p" }) row.Children.Add(Tile(t, left: t == "3s" ? 5 : 0));
                row.Children.Add(Tile("7z", up: 0, left: 5));
                break;
        }
        return row;
    }

    public void Render()
    {
        _shownAt = DateTime.Now;
        var now = DateTimeOffset.Now;
        var progress = Records.Current;
        _hello.Text = KshVoice.Say("mahjong.hello");
        bool saved = Game.HasSaved;
        _match.Content = saved ? "대국 이어서 두기" : "컴퓨터와 대국";
        ToolTip.SetTip(_match, saved ? "두던 자리부터" : $"컴퓨터 셋과 {(Settings.Current.South ? "반장전" : "동풍전")}. 내 차례마다 선택별 확률과 이유를 보여줌");
        int due = progress.DueReviews(now).Count;
        _review.Content = $"틀린 문제 {due}개 다시";
        _review.IsVisible = due > 0;
        ToolTip.SetTip(_review, "틀린 문제는 10분, 1일, 3일, 7일 뒤에 다시 나옴. 네 번 이어서 맞히면 졸업");

        foreach (var (mode, card) in _cards)
        {
            int level = progress.LevelOf(mode);
            card.Level.Text = $"{level}단계";
            for (int i = 0; i < card.Dots.Children.Count; i++)
                ((Border)card.Dots.Children[i]).Res(Border.BackgroundProperty, i < level ? "AccentBrush" : "PressedBrush");
            var recent = Skills(mode).Where(progress.Skills.ContainsKey).SelectMany(s => progress.Skills[s].Recent).ToList();
            card.Rate.Text = recent.Count >= 5 ? $"최근 {recent.Average() * 100:0}% 맞힘" : "";
        }

        var facts = new List<string>();
        int streak = progress.Streak(now);
        if (streak >= 2) facts.Add($"{streak}일 연속");
        if (progress.Days.TryGetValue(now.ToString("yyyy-MM-dd"), out var today))
            facts.Add($"오늘 {today.Seen}문제 중 {today.Right}개 맞힘, 평균 {Ui.Seconds(today.Seconds / Math.Max(1, today.Seen))}");
        if (progress.Weakest() is { } weak) facts.Add($"제일 약한 것 {Explain.SkillName(weak)}");
        if (MatchLog.Line() is { } matches) facts.Add(matches);
        _facts.Text = string.Join("   ·   ", facts);
    }

    // 켜 둔 채로 시간이 지나면 다시 풀 오답이 생김
    public void RenderIfStale()
    {
        if (DateTime.Now - _shownAt > TimeSpan.FromMinutes(1)) Render();
    }

    private static Skill[] Skills(Mode mode) => mode switch
    {
        Mode.Attack => new[] { Skill.Loner, Skill.Accept, Skill.Shape, Skill.Value },
        Mode.Defense => new[] { Skill.Genbutsu, Skill.Suji, Skill.Honor, Skill.Wall },
        _ => new[] { Skill.Push, Skill.Fold },
    };

    public string FactsForTest => _facts.Text ?? "";
    public string MatchButtonForTest => _match.Content as string ?? "";
    public bool ReviewShownForTest => _review.IsVisible;
}
