using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using KshMahjong.Core.Screen;
using KshMahjong.Services;

namespace KshMahjong.Views;

// 작혼 같이 보기: 디스코드로 공유한 작혼 AI 방 화면을 읽어서, 내 차례마다 대국 화면(MatchView)과 같은 훈수를 보여 줌
//  - 두는 건 폰에서. 여기서는 보기만 함 (게임에 아무것도 안 보냄)
//  - 폰에서 고르고 나면 훈수와 견줘서 한 줄로 알려 주고, 뚜렷하게 아쉬우면 이유까지 펼침
//  - 패를 잘못 읽었으면 그 패를 눌러 고침. 모양을 기억해서 다음부터 맞게 읽음
public sealed class WatchView : Grid
{
    public static int Stages { get; set; } = 3;             // 훈수를 얼마나 여러 번 둬 볼지. 점검 모드에선 1

    private readonly MainWindow _window;
    private readonly MatchTable _table = new();
    private readonly HandRow _hand = new();
    private readonly StackPanel _melds = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 0, 26) };
    private readonly YakuStrip _strip = new();              // 노릴 역 (v3.10)
    private readonly Aims _aims = new();
    private readonly Panel _content = new();
    private readonly Panel _foot = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly Grid _board = new() { IsVisible = false };
    private readonly StackPanel _bottom;
    private readonly Panel _wait = new();                   // 아직 판이 없을 때 가운데 안내
    private readonly Border _dot = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5) };
    private readonly TextBlock _status = Ui.Text("", 12.5, "SecondaryBrush");
    private readonly StackPanel _statusLine;
    private readonly Button _bring = new Button { FontSize = 12.5, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 3) }.Themed("TextButton");
    private readonly Button _tell = new Button { FontSize = 12.5, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 3) }.Themed("TextButton");
    private readonly Dictionary<bool, RadioButton> _south = new();
    private readonly Button _keep = new Button { Content = "\uE91B", FontSize = 15, Width = 32, Height = 32, IsVisible = false }.Themed("IconButton");
    private bool _rendering;

    private Watch? _watch;
    private Watch.Look? _look;                              // 마지막으로 본 것
    private (Frame Frame, Shot Shot, GameView View)? _shown; // 지금 판에 그려 둔 것 (고칠 때 씀)
    private Game.Moment? _now;                              // 지금 고르는 자리
    private Spot? _spot;
    private string _key = "", _waiting = "";
    private readonly List<Game.Moment> _moments = new();    // 이번 국에서 고른 것들
    private IReadOnlyList<Game.Moment> _past = Array.Empty<Game.Moment>();     // 앞 국에서 고른 것들. 이번 국에서 처음 고를 때까지 아래에 한 줄로 남김
    private int _round = -1, _good, _total;
    private bool _back;                                     // 지나간 자리를 눌러서 다시 보는 중 (새 차례가 와도 저절로 안 넘어감)
    private bool _askTile;                                  // 못 읽은 패를 묻는 줄이 떠 있음
    private bool _fixing;
    private DateTime _movingSince = DateTime.MaxValue;      // 언제부터 판을 못 읽고 있는지
    private DateTime _coveredSince = DateTime.MaxValue;     // 언제부터 판이 통째로 안 보이는지 (결과 화면)
    private CancellationTokenSource _stop = new();

    public WatchView(MainWindow window)
    {
        _window = window;
        RowDefinitions = new RowDefinitions("44,*,Auto");
        Margin = new Thickness(44, 0, 44, 18);

        // ----- 위: 나가기 · 상태 · 판 길이 -----
        var top = new Grid();
        var leave = new Button { Content = "\uE72B", HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-8, 0, 0, 0), FontSize = 14, Width = 32, Height = 32 }.Themed("IconButton");
        ToolTip.SetTip(leave, "나가기 (Esc)");
        leave.Click += (_, _) => _window.LeaveWatch();
        _bring.Content = "꺼내기";
        ToolTip.SetTip(_bring, "디스코드를 이 창 바로 뒤에 띄움. 이 창은 가려도 됨");
        _bring.Click += (_, _) => Bring();
        _tell.Content = "화면 저장";
        ToolTip.SetTip(_tell, "못 읽고 있는 화면을 그림 파일로 저장 (까닭을 찾을 때 보여 주기용)");
        _tell.Click += (_, _) => Keep();
        _statusLine = Ui.Row(8, _dot, _status, _bring, _tell);
        _statusLine.Margin = new Thickness(38, 0, 0, 0);
        _statusLine.VerticalAlignment = VerticalAlignment.Center;
        var lengths = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (bool south in new[] { false, true })
        {
            var radio = new RadioButton { Content = south ? "반장전" : "동풍전", GroupName = "watchLength" }.Themed("Segment");
            ToolTip.SetTip(radio, "작혼 방을 만들 때 고른 길이. 마지막 국이 언제인지에 따라 훈수가 달라짐");
            radio.IsCheckedChanged += (_, _) =>
            {
                if (_rendering || radio.IsChecked != true) return;
                Settings.Current.South = south;
                Settings.Save();
                if (_watch != null) _watch.Follower.South = south;
                _key = "";                                  // 지금 자리도 다시 계산
            };
            _south[south] = radio;
            lengths.Children.Add(radio);
        }
        var box = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(2), Child = lengths };
        box.Res(Border.BackgroundProperty, "HoverBrush");
        top.Children.Add(leave);
        top.Children.Add(_statusLine);
        ToolTip.SetTip(_keep, "찍힌 화면을 그림 파일로 저장 (다르게 읽을 때 보여 주기용)");
        _keep.Click += (_, _) => Keep();
        var right = Ui.Row(10, _keep, box);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        right.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(right);
        Children.Add(top.At(0));

        // ----- 가운데 -----
        _board.ColumnDefinitions = new ColumnDefinitions("Auto,*");
        _table.VerticalAlignment = VerticalAlignment.Center;
        _table.Tappable();
        _table.RiverTapped += (seat, i) => { if (_shown is { } s && i < s.Shot.Rivers[seat].Count) Fix(s.Shot.Rivers[seat][i].At, s.Shot.Rivers[seat][i].Tile); };
        _table.MeldTapped += (seat, i) => { if (_shown is { } s && i < s.Shot.Melds[seat].Count) Fix(s.Shot.Melds[seat][i].Tiles.MinBy(t => t.Sure)!); };
        _table.DoraTapped += i => { if (_shown is { } s && i < s.Shot.Dora.Count) Fix(s.Shot.Dora[i]); };
        _hand.TileTapped += i =>
        {
            if (_shown is not { } s) return;
            if (i < s.Shot.Hand.Count) Fix(s.Shot.Hand[i]);
            else if (s.Shot.Drawn is { } d) Fix(d);
        };
        _board.Children.Add(_table);
        var side = new Grid { Margin = new Thickness(46, 8, 0, 4), RowDefinitions = new RowDefinitions("Auto,*") };
        side.Children.Add(_strip);
        side.Children.Add(new Panel { Children = { _content, _foot } }.At(1));
        _aims.Changed += () => { if (!_back) _strip.Show(_aims.Now); };
        _board.Children.Add(side.At(0, 1));
        Children.Add(_board.At(1));
        _bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false, Children = { _hand, _melds } };
        Children.Add(_bottom.At(2));
        SetRowSpan(_wait, 2);
        Children.Add(_wait.At(1));
    }

    // ================= 시작 · 나가기 =================
    public void Start()
    {
        Stop();
        _stop = new CancellationTokenSource();
        _good = _total = 0;
        _round = -1;
        _key = _waiting = "";
        _moments.Clear();
        _past = Array.Empty<Game.Moment>();
        _watch = new Watch();
        _watch.Follower.South = Settings.Current.South;
        _watch.Seen += OnSeen;
        _watch.Previewed += Preview;
        Render();
        ShowWait("seek");
        Watch.Windows.Thin(Ours, true);
        _watch.Start();
    }

    // 이 창의 Windows 번호 (점검 모드에선 0)
    private nint Ours => TopLevel.GetTopLevel(_window)?.TryGetPlatformHandle()?.Handle ?? 0;

    // 디스코드를 이 창 바로 뒤에. 내려가 있거나 닫혀 있으면 도로 띄움
    private void Bring() => Watch.Bring(_look?.Why == Watch.Trouble.Closed ? null : _look?.Window, Ours);

    public void Stop()
    {
        _stop.Cancel();
        Watch.Windows.Thin(Ours, false);
        if (_watch != null) { _watch.Seen -= OnSeen; _watch.Previewed -= Preview; _watch.Stop(); }
        _watch = null;
        _now = null;
        _back = _askTile = false;
        _spot = null;
        _shown = null;
        _look = null;
        _keep.IsVisible = _tell.IsVisible = false;
        _movingSince = _coveredSince = DateTime.MaxValue;
        _fixing = false;
        _aims.Clear();
        _strip.Clear();
    }

    public void Render()
    {
        _rendering = true;
        foreach (var (south, radio) in _south) radio.IsChecked = south == Settings.Current.South;
        _rendering = false;
        var others = ThemePalette.All.Where(t => t.Key != ThemeManager.Current.Key).Take(3);
        _table.Seats(new[] { ThemeManager.Current }.Concat(others).ToArray(), names: false);
        if (_waiting != "") { var again = _waiting; _waiting = ""; ShowWait(again); }
    }

    // ================= 읽은 것이 올 때마다 =================
    private void OnSeen(Watch.Look look)
    {
        _look = look;
        Watch.Windows.Thin(Ours, true);                                         // 이 창이 덮어도 디스코드가 계속 그리게 (이미 돼 있으면 아무 일 없음)
        _keep.IsVisible = look.Frame != null;
        var state = look.Seen.State;
        if (state == WatchState.Reading) _movingSince = DateTime.MaxValue;
        else if (_movingSince == DateTime.MaxValue) _movingSince = DateTime.Now;
        if (!look.Seen.Covered) _coveredSince = DateTime.MaxValue;
        else if (_coveredSince == DateTime.MaxValue) _coveredSince = DateTime.Now;
        Status(look);
        if (_fixing) return;                                                    // 패를 고르는 동안엔 화면을 안 바꿈

        switch (state)
        {
            case WatchState.Reading:
                ShowBoard(look.Frame!, look.Seen.Shot!, look.Seen.View!, look.Seen.Spot);
                break;
            case WatchState.Moving:
                // 못 읽는 동안에도 훈수는 그대로 둠. 까닭은 위에 한 줄로 (Status)
                //  원래(v3.9.2): 한 칸만 2초 못 읽어도 국이 끝난 줄 알고 "N번 중 M번 훈수와 같음" 으로 바꿔서, 한창 두는 중에 훈수가 사라졌음
                if (!_board.IsVisible) { if (_waiting is "seek" or "small" or "") ShowWait("found"); break; }
                if (DateTime.Now - _coveredSince > CoveredFor) ShowRoundEnd();
                // 못 읽은 손패가 한자리에 그대로면 무슨 패인지 물어봄 (누를 때만 열림)
                if (DateTime.Now - _movingSince > TimeSpan.FromSeconds(3) && look.Seen.Shot?.Blank is { } blank) AskTile(look.Frame!, blank);
                break;
            case WatchState.Lost:
                if (_waiting == "windows") break;
                // 국 사이에는 결과 화면이 판을 다 덮음 -> 읽던 판과 아까운 선택을 그대로 두고 기다림
                if (_board.IsVisible && look.Window != null && look.Why is (Watch.Trouble.None or Watch.Trouble.Covered) && DateTime.Now - _movingSince < Patience)
                {
                    if (DateTime.Now - _coveredSince > CoveredFor) ShowRoundEnd();
                    break;
                }
                ShowWait(look.Why switch { Watch.Trouble.Minimized => "minimized", Watch.Trouble.Closed => "closed", Watch.Trouble.Covered => "covered", _ => look.Frame != null ? "small" : "seek" });
                break;
        }
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(90), CoveredFor = TimeSpan.FromSeconds(2);
    public static TimeSpan TellAfter { get; set; } = TimeSpan.FromSeconds(8);       // 얼마나 못 읽으면 [화면 저장] 을 보여 줄지

    private void Status(Watch.Look look)
    {
        // 판이 떠 있는데 디스코드가 멈춤: 읽던 판은 그대로 두고 위에 한 줄로
        bool stuck = _board.IsVisible && look.Why == Watch.Trouble.Covered;
        _bring.IsVisible = stuck;
        var late = DateTime.Now - _movingSince;                                 // 읽는 중이면 0 보다 작음
        // 가려진 것도 아닌데 오래 못 읽으면 저장 단추를 까닭 옆에 (v3.10)
        _tell.IsVisible = !stuck && _board.IsVisible && !look.Seen.Covered && look.Frame != null && late > TellAfter;
        var (text, brush) = look.Seen.State switch
        {
            _ when stuck => ($"{Short(look.Window!.Name)} 화면이 멈춤. {Covering(look.By)}에 다 가려져 있음", "HoldBrush"),
            WatchState.Lost when !_board.IsVisible => ("", "TransparentBrush"),
            // 원래(v3.9.2): 까닭이 뭐든 "기다리는 중"
            WatchState.Lost or WatchState.Moving when late > TimeSpan.FromSeconds(2) => (Reason(look.Seen), "WaitingBrush"),
            _ => ($"{look.Window?.Name}에서 읽는 중", "DoneBrush"),
        };
        _status.Text = text;
        _dot.Res(Border.BackgroundProperty, brush);
    }

    private static string Reason(Watched seen)
        => seen.Covered ? "판이 안 보임. 다시 보이면 저절로 이어짐" : seen.Shot?.Problem is { } why ? why + ". 다시 읽는 중" : "패가 움직이는 중";

    private static string Short(string name) => name.Length > 24 ? name[..23] + "…" : name;
    // 창 제목은 보통 "문서 - 프로그램" 이라 프로그램 이름만
    private static string Covering(string by) => by.Split(" - ")[^1].Trim() is { Length: > 0 } app ? $"{Short(app)} 창" : "다른 창";

    // 지금 찍힌 창을 그대로 저장하고 그 폴더를 엶
    private void Keep()
    {
        if (_look is not { Frame: { } frame } look) return;
        var path = Watch.SavePicture(frame, _watch?.Describe(look));
        ToolTip.SetTip(_keep, path == null ? "저장하지 못함" : "저장함: " + path);
        if (path == null || App.SnapshotDir != null || !OperatingSystem.IsWindows()) return;
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }

    // ================= 판 =================
    private void ShowBoard(Frame frame, Shot shot, GameView view, Spot? spot)
    {
        _wait.IsVisible = false;
        _waiting = "";
        _watch!.Preview(null);
        _board.IsVisible = _bottom.IsVisible = true;
        if (_askTile) { _askTile = false; Foot(); }
        if (_watch!.Follower.Rounds != _round)
        {
            _round = _watch.Follower.Rounds;
            if (_moments.Count > 0) _past = _moments.ToArray();
            _moments.Clear();
            _now = null;
            _spot = null;
            _key = "";
            _aims.Clear();
            if (!_back)
            {
                _content.Children.Clear();
                _foot.Children.Clear();
                _strip.Clear();
            }
        }
        // 폰에서 무엇을 골랐는지
        if (_now is { } m && _spot is { } was && _watch.Follower.Answered(was) is { } act) Judge(m, act);

        bool changed = _shown is not { } s || s.Shot.Key != shot.Key, asked = spot != null && spot.Key != _key;
        _shown = (frame, shot, view);
        if (asked)
        {
            _key = spot!.Key;
            _spot = spot;
            _now = new Game.Moment { View = spot.View, Ask = spot.Ask, Coach = new Coach(spot.View, spot.Ask, spot.Key.Aggregate(17, (h, c) => h * 31 + c)), Round = spot.Round };
            _stop.Cancel();
            _stop = new CancellationTokenSource();
            _aims.Pause();
            _ = ThinkAsync(_now, _stop.Token);
        }
        else if (_now == null) _aims.See(view);             // 상대 차례: 버림패가 놓일 때마다 노릴 역을 새로
        if (_back)
        {
            if (asked) Foot();                              // "내 차례가 옴"
            return;
        }
        if (changed || asked) Paint(view, spot?.Ask.From ?? -1, live: true);
        if (asked) ShowCoach();
        else if (_content.Children.Count == 0 || AtEnd)
        {
            if (_now != null) ShowCoach();
            else Idle();
        }
    }

    private bool AtEnd => _content.Children.FirstOrDefault() is StackPanel { Tag: "end" };

    // live = 지금 판. 못 읽은 버림패도 "?" 로 그려서 눌러 고칠 수 있게 (훈수에 넣는 판에는 읽은 것만 있음)
    private void Paint(GameView v, int last, bool live = false)
    {
        _table.Show(v, last, _watch?.Follower.ScoresKnown ?? true, live && _watch is { } watch ? Enumerable.Range(0, 4).Select(s => watch.Follower.River(s).ToArray()).ToArray() : null);
        _hand.Set(v, v.Hand.Count % 3 == 2, open: false, sorted: false);
        _melds.Children.Clear();
        for (int i = v.Melds[0].Count - 1; i >= 0; i--)
        {
            int at = i;
            var meld = new MeldView(v.Melds[0][i], 42, id => v.DoraCount(id) > 0) { VerticalAlignment = VerticalAlignment.Bottom, Cursor = KshUi.Hand };
            meld.PointerPressed += (_, _) => { if (_shown is { } s && at < s.Shot.Melds[0].Count) Fix(s.Shot.Melds[0][at].Tiles.MinBy(t => t.Sure)!); };
            _melds.Children.Add(meld);
        }
        _melds.IsVisible = _melds.Children.Count > 0;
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
        catch (Exception)
        {
            // 잘못 읽은 패가 섞여 있을 수 없는 판. 원래(v3.9.2): "둬 보는 중" 에서 안 넘어갔음
            m.Failed = true;
        }
        if (stop.IsCancellationRequested) return;
        if (_now == m && !m.Failed) _aims.Take(m);
        if (_now == m && !_fixing && !_back) ShowCoach();
    }

    private void Idle()
    {
        _strip.IsVisible = true;
        _content.Children.Clear();
        _content.Children.Add(new StackPanel
        {
            Children =
            {
                Ui.Text("상대 차례", 13, "MutedBrush", FontWeight.SemiBold),
                Ui.Text("내 차례가 오면 선택별 확률과 이유가 나옴", 14, "SecondaryBrush", margin: new Thickness(0, 8, 0, 0)),
            },
        });
        Foot();
    }

    // 아래 한 줄: 지난 자리를 보는 중이면 돌아가기, 아니면 방금 고른 것, 처음이면 패 고치는 법
    private void Foot()
    {
        _foot.Children.Clear();
        if (_back)
        {
            var back = new Button { Content = _now != null ? "내 차례가 옴 · 지금 판으로" : "지금 판으로", Height = 38, FontSize = 13.5, Padding = new Thickness(16, 0), HorizontalAlignment = HorizontalAlignment.Right }.Themed(_now != null ? "PrimaryButton" : "SecondaryButton");
            ToolTip.SetTip(back, "Space");
            back.Click += (_, _) => Now();
            _foot.Children.Add(back);
        }
        else if (_moments.LastOrDefault() is { } last) _foot.Children.Add(Verdict(last));
        else if (_past.Count > 0) _foot.Children.Add(Past());
        else if (_total == 0) _foot.Children.Add(Ui.Text("패가 다르게 보이면 그 패를 눌러서 고침", 12.5, "MutedBrush"));
    }

    private void ShowCoach()
    {
        if (_now is not { } m) return;
        _content.Children.Clear();
        bool ready = m.Advice != null;
        _strip.IsVisible = true;
        var stack = new StackPanel();
        // 원래(v3.9.2): "내 차례 3순" 이 표 머리글보다 한 줄 위에 따로 있었음
        if (ready) stack.Children.Add(Panel(m, null, Where(m)));
        else
        {
            stack.Children.Add(Ui.Text(Where(m), 13, "AccentBrush", FontWeight.SemiBold));
            stack.Children.Add(Ui.Text(MatchView.Question(m.Ask), 30, "TextBrush", FontWeight.Bold, new Thickness(-1, 6, 0, 0)));
            stack.Children.Add(Ui.Text(m.Failed ? "잘못 읽은 패가 있어서 셈을 못 함. 다르게 보이는 패를 눌러서 고침" : "끝까지 여러 번 둬 보는 중", 14, "SecondaryBrush", margin: new Thickness(0, 6, 0, 0)));
            _table.Mark(Array.Empty<int>());
        }
        _content.Children.Add(stack);
        Notes(m, null);
        Foot();
    }

    private CoachPanel Panel(Game.Moment m, Act? mine, string? title = null)
    {
        var panel = new CoachPanel(m, mine, title, MatchView.LinesFor(_board.Bounds.Height)) { Margin = new Thickness(0, title == null ? 8 : 0, 0, 0) };
        panel.Marked += kinds => _table.Mark(kinds);
        return panel.Ready();
    }

    private static string Where(Game.Moment m)
        => m.Ask.MyTurn ? $"{m.Round} · 내 차례 {m.View.Turn}순" : $"{m.Round} · {(m.Ask.From switch { 1 => "하가", 2 => "대면", _ => "상가" })}의 {Tiles.Name(m.Ask.Tile)}";

    private void Notes(Game.Moment m, Act? mine)
    {
        if (!m.Ask.MyTurn) return;
        _hand.Note(MatchView.NoteOf(m, m.Advice != null, mine));
    }

    // ================= 폰에서 고른 뒤 =================
    private async void Judge(Game.Moment m, Act act)
    {
        m.Act = act;
        _now = null;
        _spot = null;
        int round = _round;
        // 계산이 끝나기 전에 뒀으면 기다림 (다음 내 차례가 먼저 오면 그만둠)
        var stop = _stop.Token;
        for (int i = 0; i < 80 && m.Advice == null && !stop.IsCancellationRequested; i++) await Task.Delay(50);
        if (m.Advice == null || m.Mine == null || round != _round || _watch == null) return;
        _moments.Add(m);
        _total++;
        if (m.Good) _good++;
        if (_back || _fixing) return;
        if (_now == null && m.Miss) Look(m);
        Foot();
    }

    // 방금 고른 것과 훈수 한 줄. 누르면 그 자리를 다시 봄
    private Control Verdict(Game.Moment m)
    {
        bool same = m.Mine == m.Advice!.Best;
        // 원래: "훈수와 같음", "훈수와 비슷함" -> 앞에 나온 훈수와 똑같은 훈수라는 말로 읽혔음 (2026-12-23 사용자)
        string text = same ? $"{CoachExplain.Name(m.Act)} · 추천대로" : m.Good ? $"{CoachExplain.Name(m.Act)} · 추천과 거의 같음" : $"{CoachExplain.Name(m.Act)} 말고 {CoachExplain.Name(m.Advice.Best.Act)}";
        var line = Ui.Row(9, KshUi.Icon(m.Good ? "\uE73E" : "\uE72A", 13, m.Good ? "DoneTextBrush" : m.Miss ? "HoldTextBrush" : "MutedBrush"), Ui.Text(text, 13.5, "TextBrush"));
        line.HorizontalAlignment = HorizontalAlignment.Left;
        var count = Ui.Text($"{_total}번 중 {_good}번 추천대로", 12, "MutedBrush");
        count.HorizontalAlignment = HorizontalAlignment.Right;
        count.VerticalAlignment = VerticalAlignment.Center;
        var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7), Margin = new Thickness(-10, 0), Child = new Panel { Children = { line, count } } };
        ToolTip.SetTip(row, "누르면 그 자리로 돌아가서 이유를 봄");
        return row.Clickable(() => LookBack(m));
    }

    // 고른 것과 추천을 견줌
    private void Look(Game.Moment m)
    {
        _content.Children.Clear();
        var head = Ui.Row(10, KshUi.Icon(m.Good ? "\uE73E" : "\uE711", 16, m.Good ? "DoneTextBrush" : "HoldTextBrush"), Ui.Text(m.Miss ? KshVoice.Say("mahjong.wrong") : Where(m), 18, "TextBrush", FontWeight.Bold));
        _content.Children.Add(new StackPanel { Children = { head, Panel(m, m.Act) } });
        _strip.IsVisible = true;
    }

    // 눌러서 지나간 자리로: 판과 손패도 그때 것으로. [지금 판으로] 를 누를 때까지 그대로 있음
    private void LookBack(Game.Moment m)
    {
        if (_fixing) return;
        _back = true;
        Paint(m.View, m.Ask.From);
        Look(m);
        _strip.Show(m.Advice!.Best.Outlook);                // 그때 추천대로 두면 노릴 역
        Notes(m, m.Act);
        Foot();
    }

    private void Now()
    {
        _back = false;
        _strip.Show(_aims.Now);
        _strip.IsVisible = true;
        if (_shown is { } s) Paint(s.View, _now?.Ask.From ?? -1, live: true);
        if (_now != null) ShowCoach();
        else Idle();
    }

    public bool OnKey(Key key)
    {
        if (!_back || key is not (Key.Space or Key.Enter)) return false;
        Now();
        return true;
    }

    // 판이 통째로 안 보이는 동안 (국이 끝난 화면, 다음 국 기다리기)
    private void ShowRoundEnd()
    {
        if (_back || _moments.Count == 0 || AtEnd) return;
        if (_now != null && _now.Ask.MyTurn && _shown is { } s && _now.View.Hand.Count == s.View.Hand.Count && DateTime.Now - _coveredSince < TimeSpan.FromSeconds(6)) return;
        Summary(_moments, _moments[0].Round + " · 지금까지");      // 정말 끝난 건지는 모름 (폰에서 다른 앱을 켰을 수도 있음)
        _foot.Children.Clear();                             // 같은 숫자를 두 번 안 보여 줌
    }

    private void Summary(IReadOnlyList<Game.Moment> moments, string title)
    {
        var stack = new StackPanel { Tag = "end" };
        stack.Children.Add(Ui.Text(title, 13, "MutedBrush", FontWeight.SemiBold));
        stack.Children.Add(Ui.Text($"{moments.Count}번 중 {moments.Count(m => m.Good)}번 추천대로", 24, "TextBrush", FontWeight.Bold, new Thickness(0, 6, 0, 0)));
        var missed = moments.Where(m => m.Miss).OrderByDescending(m => m.Mine!.Behind).Take(4).ToList();
        if (missed.Count > 0) stack.Children.Add(Ui.Text("이 국에서 아까운 선택", 12, "MutedBrush", FontWeight.SemiBold, new Thickness(0, 22, 0, 4)));
        foreach (var m in missed) stack.Children.Add(RoundPanel.Miss(m, () => LookBack(m)));
        _content.Children.Clear();
        _content.Children.Add(stack);
        _strip.IsVisible = false;
    }

    // 앞 국 정리 한 줄 (v3.10). 결과 화면을 금방 넘겨서 못 봤어도 여기서 펼쳐 봄
    private Control Past()
    {
        int missed = _past.Count(m => m.Miss);
        var line = Ui.Row(9, Ui.Text(_past[0].Round, 13.5, "TextBrush", FontWeight.SemiBold), Ui.Text($"{_past.Count}번 중 {_past.Count(m => m.Good)}번 추천대로" + (missed > 0 ? $" · 아까운 선택 {missed}" : ""), 13.5, "SecondaryBrush"));
        line.HorizontalAlignment = HorizontalAlignment.Left;
        var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7), Margin = new Thickness(-10, 0), Child = line };
        ToolTip.SetTip(row, "누르면 앞 국에서 아까웠던 선택을 봄");
        return row.Clickable(() =>
        {
            if (_fixing || _past.Count == 0) return;
            _back = true;
            Summary(_past, _past[0].Round);
            Foot();
        });
    }

    // ================= 잘못 읽은 패 고치기 =================
    private void AskTile(Frame frame, Quad at)
    {
        if (_askTile || _back) return;
        _askTile = true;
        var line = Ui.Row(9, KshUi.Icon("\uE946", 13, "AccentBrush"), Ui.Text("못 읽은 패가 하나 있음. 눌러서 알려 주기", 13.5));
        line.HorizontalAlignment = HorizontalAlignment.Left;
        var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 7), Margin = new Thickness(-10, 0), Child = line };
        _foot.Children.Clear();
        _foot.Children.Add(row.Clickable(() => Fix(at, -1, frame)));
    }

    private void Fix(Seen seen) => Fix(seen.At, seen.Tile);

    private void Fix(Quad at, int read, Frame? from = null)
    {
        // 화면에서 못 읽고 손패로 알아낸 몸통은 자리가 없음 (v3.10)
        if (at == default || _watch is not { } watch || _back || (from ?? _shown?.Frame) is not { } frame || watch.Picture(frame, at) is not { } cut) return;
        _fixing = true;
        _askTile = false;
        var picker = new TilePicker(Bitmap(cut.Bgr, cut.Width, cut.Height), read);
        picker.Picked += tile =>
        {
            if (tile != read || read < 0) watch.Correct(frame, at, tile);     // 못 읽은 칸은 "패가 아님" 도 알려 준 것
            Done();
        };
        picker.Cancelled += Done;
        _content.Children.Clear();
        _content.Children.Add(picker);
        _foot.Children.Clear();

        void Done()
        {
            _fixing = false;
            _movingSince = _coveredSince = DateTime.MaxValue;
            _key = "";                                      // 다음에 읽은 것으로 다시
            Now();
        }
    }

    private static Bitmap Bitmap(byte[] bgr, int w, int h)
    {
        var bitmap = new WriteableBitmap(new PixelSize(w, h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var fb = bitmap.Lock();
        var row = new byte[w * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int p = (y * w + x) * 3;
                (row[x * 4], row[x * 4 + 1], row[x * 4 + 2], row[x * 4 + 3]) = (bgr[p], bgr[p + 1], bgr[p + 2], 255);
            }
            System.Runtime.InteropServices.Marshal.Copy(row, 0, fb.Address + y * fb.RowBytes, row.Length);
        }
        return bitmap;
    }

    // 찍힌 창을 작게 (Watch 가 1초에 열다섯 번쯤 줌). 그림 셋을 돌려 씀: 화면에 그리는 중인 것은 안 건드리게
    // 원래(Small): 훑기가 끝날 때마다 새로 만들어서 몇 초에 한 번 바뀌었음
    private readonly WriteableBitmap?[] _prints = new WriteableBitmap?[3];
    private int _print;
    private void Preview(Frame small)
    {
        if (_preview == null) return;
        PreviewsForTest++;
        _print = (_print + 1) % _prints.Length;
        var size = new PixelSize(small.Width, small.Height);
        if (_prints[_print] is not { } bitmap || bitmap.PixelSize != size) _prints[_print] = bitmap = new WriteableBitmap(size, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var fb = bitmap.Lock())
            for (int y = 0; y < size.Height; y++) System.Runtime.InteropServices.Marshal.Copy(small.Data, y * size.Width * 4, fb.Address + y * fb.RowBytes, size.Width * 4);
        _preview.Source = bitmap;
    }

    // ================= 아직 판이 없을 때 =================
    private void ShowWait(string what)
    {
        _board.IsVisible = _bottom.IsVisible = false;
        _wait.IsVisible = true;
        bool picture = what is "small";
        if (what == _waiting && !picture) return;
        bool same = what == _waiting;
        _waiting = what;
        _watch?.Preview(picture ? _look?.Window : null);
        // 원래: 여기서 미리보기를 한 장 바꿔 그렸음 (이제 Watch.Previewed 가 올 때마다)
        if (same && _preview != null) return;
        _preview = null;

        var (title, line) = what switch
        {
            // 원래: "창을 띄워 두어야 읽을 수 있음. 다른 창에 다 가려지지 않게 옆에 둠"
            "minimized" => ("디스코드가 내려가 있음", "내려가 있는 동안은 디스코드가 화면을 안 그림. 이 창 뒤에 가려져 있는 건 괜찮음"),
            "closed" => ("디스코드 창이 닫혀 있음", "X 로 닫으면 소리만 남고 화면이 없어짐. 이 창 뒤에 가려져 있는 건 괜찮음"),
            "covered" => ("디스코드가 다 가려져 있음", $"{Covering(_look?.By ?? "")}에 다 가려져서 디스코드가 그리기를 멈춤. 이 창은 가려도 괜찮음"),
            "small" => ("작혼 화면을 찾는 중", "디스코드 창은 찾았음. 공유 화면을 눌러서 크게 띄우면 이어짐"),
            "found" => ("작혼 화면을 찾았음", "패를 읽는 중"),
            _ => ("작혼 화면을 찾는 중", "켜 두면 저절로 이어짐"),
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 560, Margin = new Thickness(0, 0, 0, 40) };
        void Middle(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; stack.Children.Add(c); }
        TextBlock Center(TextBlock t) { t.TextAlignment = TextAlignment.Center; return t.Wrap(); }
        Middle(Center(Ui.Text(title, 32, "TextBrush", FontWeight.Bold)));
        Middle(Center(Ui.Text(line, 14.5, "SecondaryBrush", margin: new Thickness(0, 12, 0, 0))));
        if (what == "seek")
        {
            var steps = new StackPanel { Spacing = 14, Margin = new Thickness(0, 34, 0, 0) };
            foreach (var (n, text) in new[] { ("1", "폰: 작혼 친선전에서 방을 만들고 AI 를 셋 넣음"), ("2", "폰: 디스코드 음성 채널에서 화면 공유를 켬"), ("3", "PC: 디스코드에서 그 화면을 눌러 크게 띄움") })
            {
                var number = Ui.Text(n, 14, "AccentBrush", FontWeight.Bold);
                number.Width = 22;
                steps.Children.Add(Ui.Row(6, number, Ui.Text(text, 15)));
            }
            Middle(steps);
            Middle(Ui.Text("디스코드는 이 창에 가려져도 됨. 내리거나 닫지만 않으면 됨", 12.5, "MutedBrush", margin: new Thickness(0, 26, 0, 0)));
        }
        if (what is "minimized" or "closed" or "covered")
        {
            var bring = new Button { Content = what == "closed" ? "디스코드 열기" : "이 창 뒤에 띄우기", Height = 42, FontSize = 14.5, Padding = new Thickness(22, 0), Margin = new Thickness(0, 28, 0, 0) }.Themed("PrimaryButton");
            bring.Click += (_, _) => Bring();
            Middle(bring);
        }
        if (picture && _look?.Frame is { } frame)
        {
            _preview = new Image { Width = 320, Stretch = Stretch.Uniform };
            Preview(frame.Shrink(Watch.PreviewWidth));
            Middle(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 30, 0, 0), Child = _preview });
            Middle(Ui.Text("지금 이렇게 보임", 12, "MutedBrush", margin: new Thickness(0, 8, 0, 0)));
        }
        if (what is "seek" or "small" or "minimized" or "closed" or "covered")
        {
            var other = new Button { Content = "창 직접 고르기", FontSize = 13, Margin = new Thickness(0, 26, 0, 0) }.Themed("TextButton");
            other.Click += (_, _) => ShowWindows();
            Middle(other);
        }
        _wait.Children.Clear();
        _wait.Children.Add(stack);
    }

    private Image? _preview;

    // 창 목록에서 직접
    private void ShowWindows()
    {
        _waiting = "windows";
        _watch?.Preview(null);
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 460, Margin = new Thickness(0, 0, 0, 40) };
        stack.Children.Add(Ui.Text("어느 창에 작혼이 보임?", 26, "TextBrush", FontWeight.Bold, new Thickness(0, 0, 0, 16)));
        var all = Watch.Windows.All();
        foreach (var w in all.Take(9))
        {
            var name = Ui.Text(w.Title, 14.5);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var app = Ui.Text(w.App, 12, "MutedBrush", margin: new Thickness(14, 0, 0, 0));
            app.VerticalAlignment = VerticalAlignment.Center;
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { name, app.At(0, 1) } };
            stack.Children.Add(new Border { Child = line, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9), Margin = new Thickness(-12, 0) }.Clickable(() => { _watch?.Pick(w); ShowWait("found"); }));
        }
        if (all.Count == 0) stack.Children.Add(Ui.Text(OperatingSystem.IsWindows() ? "떠 있는 창이 없음" : "Windows 에서만 됨", 14, "SecondaryBrush"));
        var back = new Button { Content = "저절로 찾기", FontSize = 13, Margin = new Thickness(-8, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }.Themed("TextButton");
        back.Click += (_, _) => { _waiting = ""; ShowWait("seek"); };
        stack.Children.Add(back);
        _wait.Children.Clear();
        _wait.Children.Add(stack);
    }

    // ---------- 점검 모드 ----------
    public Game.Moment? NowForTest => _now;
    public Spot? SpotForTest => _spot;
    public bool ReadyForTest => _now?.Advice != null;
    public string WaitingForTest => _wait.IsVisible ? _waiting : "";
    public GameView? ViewForTest => _shown?.View;
    public bool FixingForTest => _fixing;
    public bool AtEndForTest => AtEnd;
    public int GoodForTest => _good;
    public int TotalForTest => _total;
    public HandRow HandForTest => _hand;
    public MatchTable TableForTest => _table;
    public Panel ContentForTest => _content;
    public Panel FootForTest => _foot;
    public YakuStrip StripForTest => _strip;
    public Button KeepForTest => _keep;
    public Button TellForTest => _tell;
    public string StatusForTest => _status.Text ?? "";
    public int PreviewsForTest { get; private set; }
}
