using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 훈련 화면: 왼쪽 판, 오른쪽 질문(답을 고르면 그 자리에 정답과 이유), 아래 손패
//  답을 골라도 판과 손패 자리는 그대로 -> 이유를 읽으면서 판을 다시 볼 수 있음
public sealed class PlayView : Grid
{
    private readonly MainWindow _window;
    private readonly TableView _table = new();
    private readonly HandRow _hand = new();
    private readonly Panel _side = new();
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, Spacing = 7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _count = Ui.Text("", Ui.Sub, "SecondaryBrush");
    private readonly TextBlock _name = Ui.Text("", Ui.Sub, "TextBrush", FontWeight.SemiBold);
    private readonly TextBlock _waiting = Ui.Text("", Ui.Body, "SecondaryBrush");
    private readonly Grid _board = new();
    private readonly TimeRing _ring = new(104);
    private readonly TextBlock _seconds = Ui.Text("", 32, "TextBrush", FontWeight.SemiBold);
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly Stopwatch _watch = new();
    private readonly Button _next;

    private Session? _session;
    private Problem? _problem;
    private bool _asking;
    private int _limit;
    private Answer? _look;                       // 결과 화면에서 다시 보는 문제
    private int _turn;                           // 문제가 바뀌면 늦게 온 이유 글을 버리려고

    public Grid Bar { get; }                     // 창 제목 줄에 놓는 것 (MainWindow)

    public PlayView(MainWindow window)
    {
        _window = window;
        RowDefinitions = new RowDefinitions("*,Auto");
        Margin = new Thickness(40, 0, 40, 12);

        // ----- 제목 줄: 그만하기 · 이름 | 진행 점 · 3 / 10 -----
        Bar = Ui.Bar("나가기 (Esc) · 푼 문제는 저장됨", _window.LeavePlay, _name, _dots, _count);

        // ----- 가운데: 판 + 오른쪽 -----
        _board.ColumnDefinitions = new ColumnDefinitions("Auto,*");
        _table.VerticalAlignment = VerticalAlignment.Center;
        _table.HorizontalAlignment = HorizontalAlignment.Left;
        _board.Children.Add(_table);
        _side.Margin = new Thickness(48, 12, 0, 8);
        _board.Children.Add(_side.At(0, 1));
        Children.Add(_board);
        Children.Add(_hand.At(1));

        _waiting.HorizontalAlignment = HorizontalAlignment.Center;
        _waiting.VerticalAlignment = VerticalAlignment.Center;
        Children.Add(_waiting);

        _next = Ui.Push("", Next, primary: true, tip: "Space");      // 원래: 40 높이, 글자 14
        _next.MinWidth = 132;
        _next.HorizontalAlignment = HorizontalAlignment.Right;
        _next.VerticalAlignment = VerticalAlignment.Bottom;
        _seconds.HorizontalAlignment = HorizontalAlignment.Center;
        _seconds.VerticalAlignment = VerticalAlignment.Center;
        _hand.Discarded += tile => Choose(tile);
        _tick.Tick += (_, _) => Tick();
    }

    public Session? Session => _session;

    // ================= 문제 묶음 =================
    public async Task StartAsync(Session session)
    {
        Stop();
        _session = session;
        _look = null;
        _name.Text = Ui.NameOf(session);
        _dots.Children.Clear();
        for (int i = 0; i < session.Count; i++)
        {
            var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5) };
            _dots.Children.Add(dot);
        }
        await ShowAsync();
    }

    public void Stop()
    {
        _turn++;
        _tick.Stop();
        _watch.Reset();
        _asking = false;
        _session?.Dispose();
        _session = null;
    }

    private void PaintDots()
    {
        for (int i = 0; i < _dots.Children.Count; i++)
        {
            var dot = (Border)_dots.Children[i];
            var answers = _session!.Answers;
            dot.Res(Border.BackgroundProperty, i < answers.Count ? answers[i].Right ? "DoneBrush" : "HoldBrush" : i == _session.Index ? "AccentBrush" : "LineBrush");
        }
        _count.Text = $"{_session!.Index + 1} / {_session.Count}";
    }

    private async Task ShowAsync()
    {
        if (_session is not { } session) return;
        int turn = ++_turn;
        PaintDots();
        Problem? p;
        if (!session.IsReady)
        {
            _board.IsVisible = _hand.IsVisible = false;
            _waiting.Text = KshVoice.Say("mahjong.preparing");
            _waiting.IsVisible = true;
        }
        try
        {
            p = await session.CurrentAsync();
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch
        {
            p = null;
        }
        if (turn != _turn) return;
        if (p == null)
        {
            // 만들지 못한 문제는 건너뜀 (저장해 둔 오답이 더는 문제가 안 되는 경우). 그런 오답은 목록에서도 뺌 (v3.12)
            //  원래(v3.11): 건너뛰기만 해서 첫 화면의 "틀린 문제 n개 다시" 에 계속 남았음
            if (session.Stale is { } old && Records.Current.Reviews.Remove(old)) Records.Save();
            if (session.Next()) await ShowAsync();
            else if (session.Answers.Count == 0) _window.ShowHome();
            else _window.ShowResult(session);
            return;
        }
        _waiting.IsVisible = false;
        _board.IsVisible = _hand.IsVisible = true;
        Ask(p);
    }

    // ================= 질문 =================
    private void Ask(Problem p)
    {
        _problem = p;
        _limit = Settings.Current.Seconds;
        _table.Show(p.View);
        _hand.Set(p.View);
        ShowQuestion(p);
        _asking = true;
        _watch.Restart();
        _tick.Start();
        Tick();
    }

    private void ShowQuestion(Problem p)
    {
        var (question, detail) = p.Mode switch
        {
            Mode.Attack => ("무엇을 버릴까", "제일 많은 점수가 기대되는 패"),
            Mode.Defense => ("제일 안전한 패는", ""),
            _ => ("밀까, 접을까", "버릴 패로 대답"),
        };
        if (p.ThreatSeat > 0)
        {
            int turn = p.View.RiichiIndex(p.ThreatSeat) + 1;
            detail = $"{Explain.SeatName(p.ThreatSeat)} {turn}순째 리치" + (detail.Length > 0 ? " · " + detail : "");
        }
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 24) };
        // 훈수 화면의 물음(Headline)과 같은 크기. 원래(v3.10): 13, 34, 15
        stack.Children.Add(Ui.Text($"{Ui.NameOf(p.Mode)} {p.Level}단계", Ui.Sub, "AccentBrush", FontWeight.SemiBold));
        stack.Children.Add(Ui.Text(question, Ui.Hero, "TextBrush", FontWeight.Bold, new Thickness(-1, 0, 0, 0)));
        stack.Children.Add(Ui.Text(detail, Ui.Body, "SecondaryBrush", margin: new Thickness(0, 6, 0, 34)));
        var clock = new Panel { Width = 104, Height = 104, HorizontalAlignment = HorizontalAlignment.Left };
        (_ring.Parent as Panel)?.Children.Remove(_ring);
        (_seconds.Parent as Panel)?.Children.Remove(_seconds);
        clock.Children.Add(_ring);
        clock.Children.Add(_seconds);
        clock.IsVisible = _limit > 0;
        stack.Children.Add(clock);
        _side.Children.Clear();
        _side.Children.Add(stack);
        // 고르는 법은 묶음의 첫 문제에서만. 원래(v3.10): 문제마다, 글자 12 에 흐린 색
        if (_session is not { Index: 0 }) return;
        var hint = Ui.Text("패를 누르거나, ← → 로 고르고 Enter", Ui.Sub, "SecondaryBrush");
        hint.VerticalAlignment = VerticalAlignment.Bottom;
        hint.Margin = new Thickness(0, 0, 0, 10);
        _side.Children.Add(hint);
    }

    private void Tick()
    {
        if (!_asking || _limit <= 0) return;
        double left = Math.Max(0, _limit - _watch.Elapsed.TotalSeconds);
        _ring.Set(left / _limit, left <= 3);
        _seconds.Text = Math.Ceiling(left).ToString("0");
        _seconds.Res(TextBlock.ForegroundProperty, left <= 3 ? "HoldTextBrush" : "TextBrush");
        if (left <= 0) Choose(null);
    }

    // ================= 답 =================
    private void Choose(int? tile)
    {
        if (!_asking || _problem is not { } p || _session is not { } session) return;
        _asking = false;
        _tick.Stop();
        double seconds = _limit > 0 ? Math.Min(_limit, _watch.Elapsed.TotalSeconds) : _watch.Elapsed.TotalSeconds;
        var answer = new Answer(p, tile is { } t ? p.OptionOf(t) : null, seconds);
        session.Answers.Add(answer);
        int moved = Records.Current.Add(p, answer.Right, seconds, DateTimeOffset.Now, session.IsReview);
        Records.Save();
        PaintDots();
        _next.Content = session.Index + 1 < session.Count ? "다음" : "결과 보기";
        _ = RevealAsync(answer, moved);
    }

    // 결과 화면에서 고른 문제 다시 보기
    public void Look(Answer answer)
    {
        Stop();
        _look = answer;
        _problem = answer.Problem;
        _name.Text = "틀린 문제";
        _dots.Children.Clear();
        _count.Text = "";
        _waiting.IsVisible = false;
        _board.IsVisible = _hand.IsVisible = true;
        _table.Show(answer.Problem.View);
        _hand.Set(answer.Problem.View);
        _next.Content = "결과로";
        _ = RevealAsync(answer, 0);
    }

    private async Task RevealAsync(Answer answer, int moved)
    {
        int turn = _turn;
        var p = answer.Problem;
        _hand.Reveal(p, answer.Chosen);
        var chosen = answer.Chosen ?? p.Best;
        var why = await Task.Run(() => Explain.For(p, chosen));      // 노리는 역을 다시 굴려 보느라 0.1초쯤 걸릴 수 있음
        if (turn != _turn) return;

        // 원래(v3.10): 받는 패와 정답 패까지 다 짚었음 -> 판에 놓인 게 이유인 패만 (Reason.OnTable)
        _table.Mark(why.Reasons.Where(r => r.OnTable).SelectMany(r => r.Tiles).Select(Tiles.Kind).Distinct());

        _side.Children.Clear();
        var panel = new AnswerPanel(answer, why, moved);
        _side.Children.Add(panel);
        _side.Children.Add(_next);
        UpdateLayout();
        panel.Ready(new Size(_side.Bounds.Width, _side.Bounds.Height - _next.Height - 14));
        Tween.Run(_side, panel, "in", 180, Tween.EaseOut, t => panel.Opacity = t);
    }

    private async void Next()
    {
        if (_asking) return;
        if (_look != null) { _window.BackToResult(); return; }
        if (_session is not { } session) return;
        if (session.Next()) await ShowAsync();
        else _window.ShowResult(session);
    }

    public bool OnKey(Key key)
    {
        if (_asking) return _hand.OnKey(key);
        if (key is Key.Space or Key.Enter && _next.IsEffectivelyVisible) { Next(); return true; }
        return false;
    }

    // ---------- 점검 모드 ----------
    public Problem? ProblemForTest => _problem;
    public bool AskingForTest => _asking;
    public void ChooseForTest(int? tile) => Choose(tile);
    public void NextForTest() => Next();
    public HandRow HandForTest => _hand;
    public Button NextButtonForTest => _next;
    // 시계를 멈추고 원하는 만큼 흐른 것처럼 (캡처가 늘 같게)
    public void FreezeForTest(double elapsed)
    {
        _tick.Stop();
        double left = Math.Max(0, _limit - elapsed);
        _ring.Set(left / Math.Max(1, _limit), left <= 3);
        _seconds.Text = Math.Ceiling(left).ToString("0");
        _seconds.Res(TextBlock.ForegroundProperty, left <= 3 ? "HoldTextBrush" : "TextBrush");
    }
}
