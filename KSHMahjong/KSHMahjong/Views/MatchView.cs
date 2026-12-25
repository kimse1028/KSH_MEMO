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
//  - 여기서는 판을 보고 직접 두니까 판이 왼쪽에 크게. 오른쪽 훈수는 작혼 같이 보기와 같은 것 (CoachSide, v3.11)
public sealed class MatchView : Grid
{
    // 컴퓨터가 두는 빠르기 (밀리초). 점검 모드에선 0
    public static double Pace { get; set; } = 1;
    public static int Stages { get; set; } = 3;             // 훈수를 얼마나 여러 번 둬 볼지 (Coach). 점검 모드에선 1
    private const int DiscardMs = 420, CallMs = 800, DrawMs = 380;
    internal const int Late = 250;                          // 추천이 이보다 늦으면 (밀리초) 물음을 먼저 보여 줌

    private readonly MainWindow _window;
    private readonly MatchTable _table = new(MatchTable.Large);
    private readonly HandRow _hand = new();
    private readonly StackPanel _melds = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 0, HandRow.Below) };
    private readonly CoachSide _side = new();   // 지금 할 일, 노릴 역, 비교와 이유 (v3.11)
    private readonly Aims _aims = new();
    private readonly StackPanel _actions = new() { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Dictionary<bool, RadioButton> _modes = new();
    private readonly Button _quiet;
    private readonly Grid _board = new();
    private readonly StackPanel _bottom;
    private readonly Panel _end = new() { IsVisible = false };
    private IReadOnlyList<int> _marks = Array.Empty<int>();     // 이유에 나온 패 (판에 테두리)

    public Grid Bar { get; }                    // 창 제목 줄에 놓는 것 (MainWindow)

    private Game? _game;
    private CharacterTheme[] _faces = Array.Empty<CharacterTheme>();
    private Game.Moment? _now;                  // 지금 고르는 자리
    private readonly List<Task> _thinking = new();
    private CancellationTokenSource _stop = new();
    private int _turn;                          // 바뀌면 앞서 돌던 흐름은 그만
    private bool _picking;                      // 리치할 패를 고르는 중
    private bool _noCalls;                      // 이번 국은 치·퐁·깡을 안 물음
    private bool _praised;                      // 고른 뒤 보기: 맞혔다는 말이 떠 있음 (다음 내 차례까지 둠)
    private bool _rendering;
    private Action? _space;                     // Space·Enter 로 누를 단추

    public MatchView(MainWindow window)
    {
        _window = window;
        RowDefinitions = new RowDefinitions("*,Auto");
        Margin = new Thickness(40, 0, 40, 12);

        // ----- 제목 줄: 나가기 · 이름 | 울기 안 묻기 · 훈수 보는 때 -----
        // 원래(v3.10): "이번 국은 묻지 않기" 가 치·퐁 단추 옆에 있어서 넘기기와 헷갈렸고, 켜면 위에 다른 단추가 생겼음 -> 늘 같은 자리에 하나
        _quiet = new Button { FontSize = Ui.Sub, Padding = new Thickness(8, 4) }.Themed("TextButton");
        ToolTip.SetTip(_quiet, "치·퐁·깡을 이 국이 끝날 때까지 안 물음. 론은 물음");
        _quiet.Click += (_, _) => Quiet(!_noCalls);
        Bar = Ui.Bar("나가기 (Esc) · 두던 자리는 저장됨", _window.LeaveMatch, Ui.Text("컴퓨터와 대국", Ui.Sub, "TextBrush", FontWeight.SemiBold), _quiet,
            Ui.Segments("coach", _modes, new[] { (false, "바로 보기", (string?)"내 차례마다 확률과 이유를 먼저 보여줌"), (true, "고른 뒤 보기", "먼저 고르고, 뚜렷하게 아쉬운 선택일 때만 멈춰서 알려줌") }, after =>
            {
                if (_rendering) return;
                Settings.Current.CoachAfter = after;
                Settings.Save();
                if (_now != null) ShowCoach();
            }));

        // ----- 가운데 -----
        _board.ColumnDefinitions = new ColumnDefinitions("Auto,*");
        _table.VerticalAlignment = VerticalAlignment.Center;
        _board.Children.Add(_table);
        _side.Margin = new Thickness(42, 12, 0, 8);
        _side.Marked += kinds => _table.Mark(_marks = kinds);
        _aims.Changed += () => _side.Strip.Show(_aims.Now);
        _board.Children.Add(_side.At(0, 1));
        Children.Add(_board);
        _bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _hand, _melds } };
        Children.Add(_bottom.At(1));
        SetRowSpan(_end, 2);
        Children.Add(_end);

        _hand.Discarded += tile => Pick(new Act(_picking ? ActKind.Riichi : ActKind.Discard, tile));
    }

    public Game? Game => _game;

    // ================= 시작 · 나가기 =================
    public void Start(Game game)
    {
        Stop();
        _game = game;
        _ = Task.Run(Coach.WarmUp);
        _stop = new CancellationTokenSource();
        _end.IsVisible = false;
        _board.IsVisible = _bottom.IsVisible = _quiet.IsVisible = true;
        NewRound();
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
        _side.Clear();
        _game = null;
    }

    private void NewRound()
    {
        _aims.Clear();
        _side.Clear();
        _side.Strip.Opacity = 1;
        _marks = Array.Empty<int>();
        _praised = false;
        Quiet(false);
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
        _quiet.Content = on ? "울기 안 묻는 중" : "울기 안 묻기";
        _quiet.Res(Button.ForegroundProperty, on ? "AccentBrush" : "SecondaryBrush");
        if (on && _now is { Ask: { MyTurn: false } ask } && !ask.Can(ActKind.Ron)) Pick(new Act(ActKind.Pass));     // 지금 묻고 있던 것도 넘김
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
            // 고수 상대는 한 번 고르는 데 0.02 ~ 0.03초라, 여럿이 잇달아 고르면 화면이 걸림 -> 뒤에서 셈
            var step = game.Strong ? await Task.Run(game.Advance) : game.Advance();
            if (turn != _turn) return;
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
        _table.Mark(_marks);
        if (view != null || game.Round.Result != null) return;
        // 상대 차례: 패가 놓일 때마다 노릴 역과 내 손이 어디까지 왔는지를 새로
        _aims.See(v);
        if (!_praised) _side.Head.Rest(v);
    }

    // ================= 내 차례 =================
    private void AskMe(Ask ask)
    {
        var game = _game!;
        var view = game.Round.View(0);
        var moment = new Game.Moment { View = view, Ask = ask, Coach = new Coach(view, ask, game.Match.Seed + game.Total * 31), Round = game.RoundName };
        _now = moment;
        _picking = _praised = false;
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
            // 추천은 바로, 나머지 숫자는 끝까지 둬 본 뒤에 (v3.12)
            var think = m.ThinkAsync(Stages, stop, () => { if (_now == m) ShowCoach(); });
            // 느린 PC 나 켜자마자라 추천이 늦으면 그동안 물음을 띄워 둠
            if (await Task.WhenAny(think, Task.Delay(Late, stop)) != think && _now == m && m.Advice == null) _side.Head.Question(Where(m), Question(m.Ask), "생각하는 중");
            await think;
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
        else if (_now == null && !_side.Covered && _game?.Moments.LastOrDefault() == m) _side.Compare(m, picked: true);      // 숫자가 차기 전에 골랐음
    }

    // 오른쪽: 지금 자리의 상태에 맞게 (계산 중 / 추천 / 혼자 고르기)
    private void ShowCoach()
    {
        if (_now is not { } m) return;
        bool after = Settings.Current.CoachAfter, ready = m.Advice != null;
        _side.Strip.Opacity = after ? 0 : 1;                // 혼자 고르는 동안엔 노릴 역도 안 보여 줌
        if (after)
        {
            _side.Head.Question(Where(m), Question(m.Ask), "먼저 골라 보기. 아쉬운 선택이면 멈춰서 알려줌");
            _side.Show(null);                               // 앞 선택의 비교 표도 답을 알려 주는 셈이라 치움
            _table.Mark(_marks = Array.Empty<int>());
        }
        // 추천이 나오기까지 0.02초쯤은 앞 화면 그대로. 원래(v3.11): 그사이(1초 안팎) "끝까지 둬 보는 중"
        else if (ready)
        {
            _side.Head.Advise(m, Where(m));
            _side.Compare(m, picked: false);
        }
        Notes(m, show: !after && ready);
        Buttons(m);
    }

    private string Where(Game.Moment m)
    {
        var v = m.View;
        if (m.Ask.MyTurn) return $"내 차례 · {v.Turn}순";
        return $"{Tiles.Particle(_faces[m.Ask.From].Name, "이", "가")} 버린 {Tiles.Name(m.Ask.Tile)}";
    }

    internal static string Question(Ask ask)
    {
        if (ask.Can(ActKind.Tsumo) || ask.Can(ActKind.Ron)) return "날까, 더 노릴까";
        if (ask.MyTurn) return ask.Can(ActKind.Riichi) ? "리치할까, 무엇을 버릴까" : "무엇을 버릴까";
        return "울까, 넘길까";
    }

    // 손패: 추천한 패를 들어 올리고 초록 줄. 누가 리치했으면 패마다 바로 쏘일 확률
    private void Notes(Game.Moment m, bool show, Act? mine = null)
    {
        if (m.Ask.MyTurn) _hand.Note(NoteOf(m, show, mine));
    }

    internal static Func<int, (string Text, string Brush, string? Line, bool Up)> NoteOf(Game.Moment m, bool show, Act? mine)
    {
        var a = m.Advice;
        bool threat = Enumerable.Range(1, 3).Any(q => m.View.Riichi[q]);
        return tile =>
        {
            if (!show || a == null) return ("", "SecondaryBrush", null, false);
            var best = a.Best.Act;
            bool good = best.IsDiscard && best.Tile == tile, bad = !good && mine is { IsDiscard: true } x && x.Tile == tile;
            double risk = !a.Done ? -1 : a.Choices.Where(c => c.Act.IsDiscard && c.Act.Tile == tile).Select(c => c.FirstRisk).DefaultIfEmpty(-1).First();
            string text = threat && risk >= 0 ? HandRow.Percent(risk) : "";
            return (text, risk >= 0.05 ? "HoldTextBrush" : risk < 0.005 ? "DoneTextBrush" : "SecondaryBrush", good ? "DoneBrush" : bad ? "HoldBrush" : null, good);
        };
    }

    // ================= 단추 =================
    private Button Add(string text, Action click, bool primary = false, string? tip = null, Control? tiles = null)
    {
        var b = Ui.Push(text, click, primary, tip);
        if (tiles != null) b.Content = Ui.Row(8, new TextBlock { Text = text }, tiles);
        _actions.Children.Add(b);
        return b;
    }

    private void Buttons(Game.Moment m)
    {
        _actions.Children.Clear();
        _space = null;
        var ask = m.Ask;
        var best = !Settings.Current.CoachAfter ? m.Advice?.Best.Act : null;
        foreach (var act in ask.Acts.Where(a => a.Kind is not (ActKind.Discard or ActKind.Riichi or ActKind.Pass)))
        {
            string text = act.Kind switch { ActKind.Tsumo => "쯔모", ActKind.Ron => "론", ActKind.Chi => "치", ActKind.Pon => "퐁", ActKind.NineKinds => "구종구패", _ => "깡" };
            // 치·퐁 방법이 여럿이면 내놓는 두 장을, 내 차례 깡이면 그 패를 같이 보여 줌
            Control? tiles = null;
            if (act.Kind == ActKind.Chi || act.Kind == ActKind.Pon && ask.Acts.Count(a => a.Kind == ActKind.Pon) > 1)
                tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 1, Children = { new TileView(act.A, 22), new TileView(act.B, 22) } };
            else if (act.Kind is ActKind.ClosedKan or ActKind.AddedKan) tiles = new TileView(act.Tile, 22);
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
        ShowActions();
    }

    // 단추 줄을 훈수 자리 맨 아래에 (없으면 비움)
    private void ShowActions() => _side.Below(_actions.Children.Count > 0 ? _actions : null);

    private void ClearActions()
    {
        _actions.Children.Clear();
        _space = null;
        ShowActions();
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
        ClearActions();
        if (Settings.Current.CoachAfter)
        {
            // 답을 맞춰 보고 나서 둠 (계산이 덜 끝났으면 기다림)
            if (m.Advice == null || m.Miss && !m.Ready)
            {
                _side.Head.Question(Where(m), CoachExplain.Did(act), "맞춰 보는 중");
                _now = null;
                await Task.WhenAll(_thinking);
                if (turn != _turn || !m.Ready) return;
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
        _side.Strip.Show(_aims.Now);
        _side.Strip.Opacity = 1;
        game.Moments.Add(m);
        ClearActions();
        if (m.Advice != null)
        {
            game.Count(m);
            if (Settings.Current.CoachAfter) Praise(m);
            _side.Compare(m, picked: true);
        }
        else _thinking.Add(CountLater(m, game, _thinking.LastOrDefault() ?? Task.CompletedTask));
        game.Answer(m.Act);
        _ = RunAsync();
    }

    // 계산이 끝나기 전에 골랐으면 끝난 뒤에 셈. 아직 상대 차례면 비교도 보여 줌
    private async Task CountLater(Game.Moment m, Game game, Task thinking)
    {
        await thinking;
        if (m.Advice == null) return;
        game.Count(m);
        if (_game == game && _now == null && !_side.Covered && game.Moments.LastOrDefault() == m) _side.Compare(m, picked: true);
    }

    // 고른 뒤 보기에서 괜찮은 선택: 한마디 하고 바로 이어 감 (다음 내 차례까지 떠 있음)
    //  원래(v3.10): 비교 표 없이 이 한마디만 있었음
    private void Praise(Game.Moment m)
    {
        _praised = true;
        _side.Head.Say(CoachExplain.Did(m.Act), m.Mine == m.Advice!.Best ? KshVoice.Say("mahjong.right") : m.Good ? KshVoice.Say("mahjong.good")
            : $"{Tiles.Particle(CoachExplain.Short(m.Advice.Best.Act), "이", "가")} 조금 더 나음", "", m.Good ? "DoneTextBrush" : "SecondaryBrush");
    }

    // 뚜렷하게 아쉬운 선택: 멈춰서 비교와 이유. 다시 고르거나 그대로 둠
    private void ShowMiss(Game.Moment m)
    {
        _now = null;
        ShowMoment(m, KshVoice.Say("mahjong.wrong"), "HoldTextBrush");
        Add("그대로 두기", () => { if (_game is { } g) Commit(m, g); });
        Add("다시 고르기", Again, primary: true, tip: "Space");
        ShowActions();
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

    // 고른 자리 하나를 펼침: 추천 크게, 고른 것과 비교
    private void ShowMoment(Game.Moment m, string where, string brush)
    {
        ClearActions();
        _side.Cover(null);
        Paint(m.Ask.From, m.View);
        _side.Head.Advise(m, where, brush);
        _side.Strip.Show(m.Advice!.Best.Outlook);           // 추천대로 두면 노릴 역
        _side.Strip.Opacity = 1;
        _side.Compare(m, picked: true);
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
        _table.Mark(_marks = Array.Empty<int>());
        Paint();
        var missed = game.Moments.Where(m => m.Round == game.RoundName && m.Miss).OrderByDescending(m => m.Far).Take(3).ToList();
        var panel = new RoundPanel(game.Round, r, _faces, missed);
        panel.Look += m => Look(m, () => ShowRound(game, r));
        _side.Cover(panel);
        ClearActions();
        Add("다음", Next, primary: true, tip: "Space");
        ShowActions();
        _space = Next;

        void Next()
        {
            ClearActions();
            NewRound();
            if (game.NextRound())
            {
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
        ShowMoment(m, $"{m.Round} · {m.View.Turn}순", "SecondaryBrush");
        Add("돌아가기", back, primary: true, tip: "Space");
        ShowActions();
        _space = back;
    }

    // ================= 대국 끝 =================
    private void ShowEnd(Game game, bool record = true)
    {
        int rank = game.Match.Rank(0) + 1;
        if (record) MatchLog.Add(new MatchRecord(DateTimeOffset.Now, game.Match.South, rank, game.Match.Scores[0], game.Good, game.Total));
        ClearActions();
        _board.IsVisible = _bottom.IsVisible = _quiet.IsVisible = false;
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
    public bool ReadyForTest => _now is { Ready: true };
    public HandRow HandForTest => _hand;
    public MatchTable TableForTest => _table;
    public CoachSide SideForTest => _side;
    public bool EndedForTest => _end.IsVisible;
    public bool SpaceForTest => _space != null;
    public void PickForTest(Act act) => Pick(act);
    public Button? ButtonForTest(string text) => _actions.Children.OfType<Button>().FirstOrDefault(b => b.Content as string == text);
}
