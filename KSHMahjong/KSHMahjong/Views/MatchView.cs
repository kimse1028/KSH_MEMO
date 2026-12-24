using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 컴퓨터 셋과 두는 대국: 왼쪽 판, 오른쪽 훈수, 아래 손패
//  - 바로 보기: 내 차례마다 선택별 확률과 이유가 먼저 나옴
//  - 고른 뒤 보기: 먼저 혼자 고르고, 뚜렷하게 아쉬운 선택일 때만 멈춰서 이유를 보여 줌 (다시 고를 수 있음)
//  - 국이 끝나면 아까운 선택 셋까지 다시 볼 수 있음
public sealed class MatchView : Grid
{
    // 컴퓨터가 두는 빠르기 (밀리초). 점검 모드에선 0
    public static double Pace { get; set; } = 1;
    public static int Stages { get; set; } = 3;             // 훈수를 얼마나 여러 번 둬 볼지 (Coach). 점검 모드에선 1
    private const int DiscardMs = 420, CallMs = 800, DrawMs = 380;

    private readonly MainWindow _window;
    private readonly MatchTable _table = new();
    private readonly HandRow _hand = new();
    private readonly StackPanel _melds = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 0, 26) };
    private readonly Panel _side = new();
    private readonly YakuStrip _strip = new();  // 노릴 역 (v3.10)
    private readonly Aims _aims = new();
    private readonly Panel _content = new();
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Dictionary<bool, RadioButton> _modes = new();
    private readonly Button _quiet;
    private readonly Grid _board = new();
    private readonly StackPanel _bottom;
    private readonly Panel _end = new() { IsVisible = false };

    private Game? _game;
    private CharacterTheme[] _faces = Array.Empty<CharacterTheme>();
    private Game.Moment? _now;                  // 지금 고르는 자리
    private readonly List<Task> _thinking = new();
    private CancellationTokenSource _stop = new();
    private int _turn;                          // 바뀌면 앞서 돌던 흐름은 그만
    private bool _picking;                      // 리치할 패를 고르는 중
    private bool _noCalls;                      // 이번 국은 치·퐁·깡을 안 물음
    private bool _rendering;
    private Action? _space;                     // Space·Enter 로 누를 단추

    public MatchView(MainWindow window)
    {
        _window = window;
        RowDefinitions = new RowDefinitions("44,*,Auto");
        Margin = new Thickness(44, 0, 44, 18);

        // ----- 위: 나가기 · 훈수 보는 때 -----
        var top = new Grid();
        var leave = new Button { Content = "\uE72B", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-8, 0, 0, 0), FontSize = 14, Width = 32, Height = 32 }.Themed("IconButton");
        ToolTip.SetTip(leave, "나가기 (Esc) · 두던 자리는 저장됨");
        leave.Click += (_, _) => _window.LeaveMatch();
        var modes = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (bool after in new[] { false, true })
        {
            var radio = new RadioButton { Content = after ? "고른 뒤 보기" : "바로 보기", GroupName = "coach" }.Themed("Segment");
            ToolTip.SetTip(radio, after ? "먼저 고르고, 뚜렷하게 아쉬운 선택일 때만 멈춰서 알려줌" : "내 차례마다 확률과 이유를 먼저 보여줌");
            radio.IsCheckedChanged += (_, _) =>
            {
                if (_rendering || radio.IsChecked != true) return;
                Settings.Current.CoachAfter = after;
                Settings.Save();
                if (_now != null) ShowCoach();
            };
            _modes[after] = radio;
            modes.Children.Add(radio);
        }
        var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = modes, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        box.Res(Border.BackgroundProperty, "HoverBrush");
        _quiet = new Button { Content = "이번 국은 울기 안 묻는 중", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 214, 0), IsVisible = false }.Themed("TextButton");
        ToolTip.SetTip(_quiet, "누르면 다시 물음");
        _quiet.Click += (_, _) => Quiet(false);
        top.Children.Add(leave);
        top.Children.Add(_quiet);
        top.Children.Add(box);
        Children.Add(top.At(0));

        // ----- 가운데 -----
        _board.ColumnDefinitions = new ColumnDefinitions("Auto,*");
        _table.VerticalAlignment = VerticalAlignment.Center;
        _board.Children.Add(_table);
        _side.Margin = new Thickness(46, 8, 0, 4);
        var side = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        side.Children.Add(_strip);
        side.Children.Add(_content.At(1));
        _side.Children.Add(side);
        _side.Children.Add(_actions);
        _aims.Changed += () => _strip.Show(_aims.Now);
        _board.Children.Add(_side.At(0, 1));
        Children.Add(_board.At(1));
        _bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _hand, _melds } };
        Children.Add(_bottom.At(2));
        SetRowSpan(_end, 2);
        Children.Add(_end.At(1));

        _hand.Discarded += tile => Pick(new Act(_picking ? ActKind.Riichi : ActKind.Discard, tile));
    }

    public Game? Game => _game;

    // ================= 시작 · 나가기 =================
    public void Start(Game game)
    {
        Stop();
        _game = game;
        _stop = new CancellationTokenSource();
        _end.IsVisible = false;
        _board.IsVisible = _bottom.IsVisible = true;
        _content.Children.Clear();
        _strip.IsVisible = true;
        _strip.Opacity = 1;
        Quiet(false);
        Render();
        Paint();
        _ = RunAsync();
    }

    public void Stop()
    {
        _turn++;
        _stop.Cancel();
        _thinking.Clear();
        _now = null;
        _space = null;
        _actions.Children.Clear();
        _aims.Clear();
        _strip.Clear();
        _game = null;
    }

    // 테마·설정이 바뀌었을 때
    public void Render()
    {
        _rendering = true;
        foreach (var (after, radio) in _modes) radio.IsChecked = after == Settings.Current.CoachAfter;
        _rendering = false;
        if (_game == null) return;
        _faces = new[] { ThemeManager.Current }.Concat(_game.Rivals.Select(k => ThemePalette.TryFind(k) ?? ThemePalette.All[0])).ToArray();
        _table.Seats(_faces);
    }

    private void Quiet(bool on)
    {
        _noCalls = on;
        _quiet.IsVisible = on;
    }

    // ================= 흐름 =================
    private static Task Wait(int ms) => ms * Pace < 1 ? Task.CompletedTask : Task.Delay((int)(ms * Pace));

    // 내가 고를 때까지, 또는 국이 끝날 때까지
    private async Task RunAsync()
    {
        if (_game is not { } game) return;
        int turn = ++_turn;
        while (true)
        {
            var step = game.Advance();
            switch (step)
            {
                case Ask ask:
                    if (_noCalls && !ask.MyTurn && !ask.Can(ActKind.Ron))
                    {
                        game.Answer(new Act(ActKind.Pass));
                        continue;
                    }
                    AskMe(ask);
                    return;
                case Discarded d:
                    Paint(d.Seat);
                    if (d.Riichi) _table.Say(d.Seat, "리치");
                    await Wait(d.Riichi ? CallMs : DiscardMs);
                    break;
                case CalledMeld c:
                    Paint();
                    _table.Say(c.Seat, c.Meld.Name);
                    await Wait(CallMs);
                    break;
                case Drew { Seat: 0 }:
                    Paint();
                    if (game.Round.InRiichi(0)) await Wait(DrawMs);         // 리치 중엔 뽑은 패가 뭔지 보고 버려지게
                    break;
                case NewDora:
                    Paint();
                    break;
                case Ended e:
                    Paint();
                    foreach (var w in e.Result.Wins) _table.Say(w.Seat, w.From < 0 ? "쯔모" : "론");
                    await Wait(CallMs);
                    if (turn == _turn) await FinishRoundAsync(e.Result);
                    return;
                case null:
                    if (game.Round.Result is { } over) await FinishRoundAsync(over);
                    return;
            }
            if (turn != _turn) return;
        }
    }

    private void Paint(int last = -1, GameView? view = null, bool open = false)
    {
        if (_game is not { } game) return;
        var v = view ?? game.Round.View(0);
        _table.Show(v, last);
        _hand.Set(v, v.Drawn, open);
        _melds.Children.Clear();
        foreach (var m in v.Melds[0].Reverse()) _melds.Children.Add(new MeldView(m, 42, id => v.DoraCount(id) > 0) { VerticalAlignment = VerticalAlignment.Bottom });
        _melds.IsVisible = _melds.Children.Count > 0;
        if (view == null && game.Round.Result == null) _aims.See(v);        // 상대 차례: 패가 놓일 때마다 노릴 역을 새로
    }

    // ================= 내 차례 =================
    private void AskMe(Ask ask)
    {
        var game = _game!;
        var view = game.Round.View(0);
        var moment = new Game.Moment { View = view, Ask = ask, Coach = new Coach(view, ask, game.Match.Seed + game.Total * 31), Round = game.RoundName };
        _now = moment;
        _picking = false;
        Paint(ask.From, view, open: ask.MyTurn);
        if (ask.MyTurn) _hand.Allow(t => ask.Acts.Contains(new Act(ActKind.Discard, t)));
        _aims.Pause();
        ShowCoach();
        var stop = _stop.Token;
        _thinking.RemoveAll(t => t.IsCompleted);
        _thinking.Add(ThinkAsync(moment, stop));
    }

    private async Task ThinkAsync(Game.Moment m, CancellationToken stop)
    {
        try
        {
            m.Advice = await Task.Run(() => m.Coach.Solve(cancel: stop, stages: Stages), stop);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (stop.IsCancellationRequested) return;
        if (_now == m)
        {
            _aims.Take(m);
            ShowCoach();
        }
    }

    // 오른쪽: 지금 자리의 상태에 맞게 (계산 중 / 추천 / 혼자 고르기)
    private void ShowCoach()
    {
        if (_now is not { } m) return;
        _content.Children.Clear();
        bool after = Settings.Current.CoachAfter, ready = m.Advice != null;
        _strip.Opacity = after ? 0 : 1;                     // 혼자 고르는 동안엔 노릴 역도 안 보여 줌
        var stack = new StackPanel();
        if (after || !ready)
        {
            stack.Children.Add(Ui.Text(Where(m), 13, "AccentBrush", FontWeight.SemiBold));
            stack.Children.Add(Ui.Text(Question(m.Ask), 30, "TextBrush", FontWeight.Bold, new Thickness(-1, 6, 0, 0)));
            stack.Children.Add(Ui.Text(after ? "먼저 골라 보기. 뚜렷하게 아쉬우면 멈춰서 알려줌" : "끝까지 여러 번 둬 보는 중", 14, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)));
            _table.Mark(Array.Empty<int>());
        }
        else stack.Children.Add(Panel(m, null, Where(m)));      // 원래(v3.9.2): "내 차례 3순" 이 표 머리글보다 한 줄 위에 따로 있었음
        _content.Children.Add(stack);
        Notes(m, show: !after && ready);
        Buttons(m);
    }

    private CoachPanel Panel(Game.Moment m, Act? mine, string? title = null)
    {
        var panel = new CoachPanel(m, mine, title, LinesFor(_board.Bounds.Height)) { Margin = new Thickness(0, title == null ? 8 : 0, 0, 0) };
        panel.Marked += kinds => _table.Mark(kinds);
        return panel.Ready();
    }

    // 선택을 몇 줄까지 보여 줄지: 창을 키우면 다섯, 처음 크기면 넷 (노릴 역이 한 줄 생겨서). 원래(v3.9.2): 늘 다섯
    internal static int LinesFor(double height) => height >= 580 ? 5 : 4;

    private string Where(Game.Moment m)
    {
        var v = m.View;
        if (m.Ask.MyTurn) return $"내 차례 · {v.Turn}순";
        int from = m.Ask.From;
        return $"{(from == 0 ? "나" : _faces[from].Name)}의 {Tiles.Name(m.Ask.Tile)}";
    }

    internal static string Question(Ask ask)
    {
        if (ask.Can(ActKind.Tsumo) || ask.Can(ActKind.Ron)) return "날까, 더 노릴까";
        if (ask.MyTurn) return ask.Can(ActKind.Riichi) ? "리치할까, 무엇을 버릴까" : "무엇을 버릴까";
        return "울까, 넘길까";
    }

    // 손패 밑: 추천에 초록 줄. 누가 리치했으면 패마다 바로 쏘일 확률
    private void Notes(Game.Moment m, bool show, Act? mine = null)
    {
        if (m.Ask.MyTurn) _hand.Note(NoteOf(m, show, mine));
    }

    internal static Func<int, (string Text, string Brush, string? Line)> NoteOf(Game.Moment m, bool show, Act? mine)
    {
        var a = m.Advice;
        bool threat = Enumerable.Range(1, 3).Any(q => m.View.Riichi[q]);
        return tile =>
        {
            if (!show || a == null) return ("", "MutedBrush", null);
            var best = a.Best.Act;
            bool good = best.IsDiscard && best.Tile == tile, bad = !good && mine is { IsDiscard: true } x && x.Tile == tile;
            double risk = a.Choices.Where(c => c.Act.IsDiscard && c.Act.Tile == tile).Select(c => c.FirstRisk).DefaultIfEmpty(-1).First();
            string text = threat && risk >= 0 ? HandRow.Percent(risk) : "";
            return (text, risk >= 0.05 ? "HoldTextBrush" : risk < 0.005 ? "DoneTextBrush" : "MutedBrush", good ? "DoneBrush" : bad ? "HoldBrush" : null);
        };
    }

    // ================= 단추 =================
    private Button Add(string text, Action click, bool primary = false, string? tip = null, Control? tiles = null)
    {
        object content = text;
        if (tiles != null) content = Ui.Row(8, new TextBlock { Text = text }, tiles);
        var b = new Button { Content = content, Height = 42, MinWidth = 84, FontSize = 14.5, Padding = new Thickness(18, 0) }.Themed(primary ? "PrimaryButton" : "SecondaryButton");
        if (tip != null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        _actions.Children.Add(b);
        return b;
    }

    private void Buttons(Game.Moment m)
    {
        _actions.Children.Clear();
        _space = null;
        var ask = m.Ask;
        var best = !Settings.Current.CoachAfter ? m.Advice?.Best.Act : null;
        if (!ask.MyTurn && !ask.Can(ActKind.Ron))
        {
            var never = new Button { Content = "이번 국은 묻지 않기", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }.Themed("TextButton");
            ToolTip.SetTip(never, "치·퐁·깡을 이 국이 끝날 때까지 안 물음. 론은 물음");
            never.Click += (_, _) => { Quiet(true); Pick(new Act(ActKind.Pass)); };
            _actions.Children.Add(never);
        }
        foreach (var act in ask.Acts.Where(a => a.Kind is not (ActKind.Discard or ActKind.Riichi or ActKind.Pass)))
        {
            string text = act.Kind switch { ActKind.Tsumo => "쯔모", ActKind.Ron => "론", ActKind.Chi => "치", ActKind.Pon => "퐁", ActKind.NineKinds => "구종구패", _ => "깡" };
            // 치·퐁 방법이 여럿이면 내놓는 두 장을, 내 차례 깡이면 그 패를 같이 보여 줌
            Control? tiles = null;
            if (act.Kind == ActKind.Chi || act.Kind == ActKind.Pon && ask.Acts.Count(a => a.Kind == ActKind.Pon) > 1)
                tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Children = { new TileView(act.A, 19), new TileView(act.B, 19) } };
            else if (act.Kind is ActKind.ClosedKan or ActKind.AddedKan) tiles = new TileView(act.Tile, 19);
            Add(text, () => Pick(act), best == act, tiles: tiles);
        }
        if (ask.Can(ActKind.Riichi))
        {
            if (_picking) Add("리치 취소", () => Picking(false));
            else Add("리치", () => Picking(true), best?.Kind == ActKind.Riichi, "버릴 패를 고르면 리치");
        }
        if (ask.Can(ActKind.Pass))
        {
            Add("넘기기", () => Pick(new Act(ActKind.Pass)), best?.Kind == ActKind.Pass, "Space");
            _space = () => Pick(new Act(ActKind.Pass));
        }
    }

    // 리치: 텐파이가 되는 패만 누를 수 있게. 하나뿐이면 바로
    private void Picking(bool on)
    {
        if (_now is not { } m) return;
        var riichi = m.Ask.Acts.Where(a => a.Kind == ActKind.Riichi).ToList();
        if (on && riichi.Count == 1) { Pick(riichi[0]); return; }
        _picking = on;
        _hand.Allow(t => m.Ask.Acts.Contains(new Act(on ? ActKind.Riichi : ActKind.Discard, t)));
        Buttons(m);
    }

    // ================= 고름 =================
    private async void Pick(Act act)
    {
        if (_now is not { } m || _game is not { } game || !m.Ask.Acts.Contains(act)) return;
        int turn = _turn;
        m.Act = act;
        _actions.Children.Clear();
        _space = null;
        if (Settings.Current.CoachAfter)
        {
            // 답을 맞춰 보고 나서 둠 (계산이 덜 끝났으면 기다림)
            if (m.Advice == null)
            {
                Say("맞춰 보는 중", "MutedBrush");
                _now = null;
                await Task.WhenAll(_thinking);
                if (turn != _turn || m.Advice == null) return;
                _now = m;
            }
            if (m.Miss)
            {
                ShowMiss(m);
                return;
            }
        }
        Commit(m, game);
    }

    private void Commit(Game.Moment m, Game game)
    {
        _now = null;
        _strip.Show(_aims.Now);
        _strip.Opacity = 1;
        game.Moments.Add(m);
        _actions.Children.Clear();
        _space = null;
        if (m.Advice != null)
        {
            game.Count(m);
            if (Settings.Current.CoachAfter) Verdict(m);
        }
        else _thinking.Add(CountLater(m, game, _thinking.LastOrDefault() ?? Task.CompletedTask));
        game.Answer(m.Act);
        _ = RunAsync();
    }

    // 계산이 끝나기 전에 골랐으면 끝난 뒤에 셈
    private static async Task CountLater(Game.Moment m, Game game, Task thinking)
    {
        await thinking;
        if (m.Advice != null) game.Count(m);
    }

    private void Say(string text, string brush)
    {
        _content.Children.Clear();
        _content.Children.Add(Ui.Text(text, 14, brush, margin: new Thickness(0, 4, 0, 0)));
    }

    // 고른 뒤 보기에서 괜찮은 선택: 한 줄만 남기고 바로 이어 감
    private void Verdict(Game.Moment m)
    {
        var stack = new StackPanel { Children = { Ui.Text(Where(m), 13, "MutedBrush") } };
        bool same = m.Mine == m.Advice!.Best;
        var line = Ui.Row(9, KshUi.Icon(m.Good ? "\uE73E" : "\uE72A", 15, m.Good ? "DoneTextBrush" : "MutedBrush"),
            Ui.Text(same ? KshVoice.Say("mahjong.right") : m.Good ? KshVoice.Say("mahjong.good") : $"{CoachExplain.Name(m.Advice.Best.Act)} 쪽이 조금 더 나음", 18, "TextBrush", FontWeight.SemiBold));
        line.Margin = new Thickness(0, 8, 0, 0);
        stack.Children.Add(line);
        _content.Children.Clear();
        _content.Children.Add(stack);
        _table.Mark(Array.Empty<int>());
    }

    // 뚜렷하게 아쉬운 선택: 멈춰서 비교와 이유. 다시 고르거나 그대로 둠
    private void ShowMiss(Game.Moment m)
    {
        _now = null;
        ShowMoment(m, KshVoice.Say("mahjong.wrong"));
        Add("그대로 두기", () => { if (_game is { } g) Commit(m, g); });
        Add("다시 고르기", Again, primary: true, tip: "Space");
        _space = Again;

        void Again()
        {
            _now = m;
            Paint(m.Ask.From, m.View, open: m.Ask.MyTurn);
            if (m.Ask.MyTurn) _hand.Allow(t => m.Ask.Acts.Contains(new Act(ActKind.Discard, t)));
            _picking = false;
            ShowCoach();
        }
    }

    private void ShowMoment(Game.Moment m, string title)
    {
        Paint(m.Ask.From, m.View);
        _actions.Children.Clear();
        _space = null;
        var head = Ui.Row(10, KshUi.Icon("\uE711", 16, "HoldTextBrush"), Ui.Text(title, 18, "TextBrush", FontWeight.Bold));
        _content.Children.Clear();
        _content.Children.Add(new StackPanel { Children = { head, Panel(m, m.Act) } });
        _strip.Show(m.Advice!.Best.Outlook);                // 추천대로 두면 노릴 역
        _strip.IsVisible = true;
        _strip.Opacity = 1;
        Notes(m, show: true, m.Act);
    }

    // ================= 국 끝 =================
    private async Task FinishRoundAsync(RoundResult r)
    {
        if (_game is not { } game) return;
        int turn = _turn;
        _now = null;
        await Task.WhenAll(_thinking);                 // 마지막 선택들의 계산이 아직이면
        if (turn != _turn) return;
        ShowRound(game, r);
    }

    private void ShowRound(Game game, RoundResult r)
    {
        Paint();
        var missed = game.Moments.Where(m => m.Round == game.RoundName && m.Miss).OrderByDescending(m => m.Mine!.Behind).Take(3).ToList();
        var panel = new RoundPanel(game.Round, r, _faces, missed);
        panel.Look += m => Look(m, () => ShowRound(game, r));
        _strip.IsVisible = false;
        _content.Children.Clear();
        _content.Children.Add(panel);
        _actions.Children.Clear();
        Add("다음", Next, primary: true, tip: "Space");
        _space = Next;

        void Next()
        {
            _actions.Children.Clear();
            _space = null;
            _content.Children.Clear();
            Quiet(false);
            if (game.NextRound())
            {
                _aims.Clear();
                _strip.Clear();
                _strip.IsVisible = true;
                Paint();
                _ = RunAsync();
            }
            else ShowEnd(game);
        }
    }

    // 아까운 선택 하나를 그 자리로 돌아가서 봄
    private void Look(Game.Moment m, Action back)
    {
        _end.IsVisible = false;
        _board.IsVisible = _bottom.IsVisible = true;
        ShowMoment(m, $"{m.Round} {m.View.Turn}순");
        Add("돌아가기", back, primary: true, tip: "Space");
        _space = back;
    }

    // ================= 대국 끝 =================
    private void ShowEnd(Game game, bool record = true)
    {
        int rank = game.Match.Rank(0) + 1;
        if (record) MatchLog.Add(new MatchRecord(DateTimeOffset.Now, game.Match.South, rank, game.Match.Scores[0], game.Good, game.Total));
        _content.Children.Clear();
        _actions.Children.Clear();
        _board.IsVisible = _bottom.IsVisible = false;
        _end.Children.Clear();
        _end.Children.Add(new MatchEnd(game, _faces, m => Look(m, () => ShowEnd(game, record: false)), _window.StartMatch, _window.LeaveMatch));
        _end.IsVisible = true;
        _space = _window.StartMatch;
    }

    public bool OnKey(Key key)
    {
        if (key is Key.Space or Key.Enter && _space is { } press) { press(); return true; }
        return _now is { Ask.MyTurn: true } && _hand.OnKey(key);
    }

    // ---------- 점검 모드 ----------
    public Game.Moment? NowForTest => _now;
    public bool ReadyForTest => _now?.Advice != null;
    public HandRow HandForTest => _hand;
    public MatchTable TableForTest => _table;
    public YakuStrip StripForTest => _strip;
    public bool EndedForTest => _end.IsVisible;
    public bool SpaceForTest => _space != null;
    public void PickForTest(Act act) => Pick(act);
    public Button? ButtonForTest(string text) => _actions.Children.OfType<Button>().FirstOrDefault(b => b.Content as string == text);
}
