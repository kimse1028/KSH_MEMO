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
//  - 놓임새 (v3.11): 눈이 먼저 가는 왼쪽 위부터 훈수, 판은 오른쪽에 작게 (진짜 판은 태블릿에 있음), 손패는 아래.
//    상태와 가끔 쓰는 단추는 창 제목 줄에. 원래(v3.10): 왼쪽에 큰 판, 오른쪽에 훈수, 그 위에 상태 줄이 따로
//  - 못 읽으면 [다시 읽기] 나 F5 (v3.13): 화면 자리부터 다시 찾아서 처음부터 읽음
public sealed class WatchView : Grid
{
    public static int Stages { get; set; } = 3;             // 훈수를 얼마나 여러 번 둬 볼지. 점검 모드에선 1

    private readonly MainWindow _window;
    private readonly MatchTable _table = new(faces: false);
    private readonly HandRow _hand = new();
    private readonly StackPanel _melds = new() { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(26, 0, 0, HandRow.Below) };
    private readonly CoachSide _side = new();               // 지금 할 일, 노릴 역, 비교와 이유 (v3.11)
    private readonly Aims _aims = new();
    private readonly Grid _board = new() { IsVisible = false };
    private readonly StackPanel _bottom;
    private readonly Panel _wait = new();                   // 아직 판이 없을 때 가운데 안내
    private readonly Border _dot = new() { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 8, 0) };
    private readonly RotateTransform _turn = new();
    private readonly Button _again;                         // [다시 읽기]
    private readonly TextBlock _status = Ui.Text("", Ui.Sub, "SecondaryBrush");
    private readonly Button _bring = Small("꺼내기", "디스코드를 이 창 바로 뒤에 띄움. 이 창은 가려도 됨"), _tell = Small("화면 저장", "못 읽고 있는 화면을 그림 파일로 저장 (까닭을 찾을 때 보여 주기용)");
    private readonly Dictionary<bool, RadioButton> _south = new();
    private readonly Button _keep = new Button { Content = "\uE91B", FontSize = 15, Width = 32, Height = 32, IsVisible = false }.Themed("IconButton");
    private bool _rendering;

    private static Button Small(string text, string tip)
    {
        var b = new Button { Content = text, FontSize = Ui.Sub, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), Padding = new Thickness(8, 4) }.Themed("TextButton").Press();
        ToolTip.SetTip(b, tip);
        return b;
    }

    public Grid Bar { get; }                                // 창 제목 줄에 놓는 것 (MainWindow)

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
    private Game.Moment? _looked;                           // 그때 보고 있는 자리
    private bool _askTile;                                  // 못 읽은 패를 묻는 줄이 떠 있음
    private bool _ended;                                    // 국 정리를 보여 주는 중
    private string _below = "";                             // 아래 한 줄에 무엇이 있는지
    private IReadOnlyList<int> _marks = Array.Empty<int>(); // 이유에 나온 패 (판에 테두리)
    private bool _fixing;
    private Action? _leave;                                 // 고치던 것을 그만둠
    private DateTime _movingSince = DateTime.MaxValue;      // 언제부터 판을 못 읽고 있는지
    private DateTime _coveredSince = DateTime.MaxValue;     // 언제부터 판이 통째로 안 보이는지 (결과 화면)
    private CancellationTokenSource _stop = new();          // 지금 자리의 셈. 다음 내 차례가 오면 그만둠
    private CancellationTokenSource _end = new();           // 이 화면을 나갈 때

    public WatchView(MainWindow window)
    {
        _window = window;
        RowDefinitions = new RowDefinitions("*,Auto");
        Margin = new Thickness(40, 0, 40, 12);

        // ----- 제목 줄: 나가기 · 이름 · 다시 읽기 · 상태 | 화면 저장 · 판 길이 -----
        _bring.Click += (_, _) => Bring();
        _tell.Click += (_, _) => Keep();
        ToolTip.SetTip(_keep, "찍힌 화면을 그림 파일로 저장 (다르게 읽을 때 보여 주기용)");
        _keep.Click += (_, _) => Keep();
        _status.TextTrimming = TextTrimming.CharacterEllipsis;      // 창이 아주 좁을 때만
        // [다시 읽기] 는 못 읽는다고 적히는 자리(상태) 바로 앞에. 늘 있고 자리도 크기도 그대로라 안 찾아도 됨. 못 읽는 동안에만 색이 들어옴 (Status)
        var arrow = new TextBlock { Text = "\uE72C", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = RelativePoint.Center, RenderTransform = _turn };
        arrow.Res(TextBlock.FontFamilyProperty, "IconFont");
        _again = new Button { Content = Ui.Row(7, arrow, new KeepWords { Text = "다시 읽기" }), FontSize = Ui.Sub, Height = 30, Padding = new Thickness(11, 0), Margin = new Thickness(14, 0, 0, 0) }.Themed("TextButton").Press();
        ToolTip.SetTip(_again, "화면을 처음부터 다시 찾아서 읽음 (F5)");
        _again.Click += (_, _) => Reread();
        // 높이를 정해 둠: 옆에 단추(꺼내기, 화면 저장)가 나올 때 이름이 아래위로 움직이지 않게
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,*,Auto,Auto"), HorizontalAlignment = HorizontalAlignment.Left, Height = 32 };
        var name = Ui.Text("작혼 같이 보기", Ui.Sub, "TextBrush", FontWeight.SemiBold);
        Control[] parts = { name, _again, _dot, _status, _bring, _tell };
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i].VerticalAlignment = VerticalAlignment.Center;
            title.Children.Add(parts[i].At(0, i));
        }
        const string tip = "작혼 방을 만들 때 고른 길이. 마지막 국이 언제인지에 따라 훈수가 달라짐";
        Bar = Ui.Bar("나가기 (Esc)", _window.LeaveWatch, title, _keep, Ui.Segments("watchLength", _south, new[] { (false, "동풍전", (string?)tip), (true, "반장전", tip) }, south =>
        {
            if (_rendering) return;
            Settings.Current.South = south;
            Settings.Save();
            if (_watch != null) _watch.Follower.South = south;
            _key = "";                                      // 지금 자리도 다시 계산
        }));
        // 창이 좁으면 이름을 빼고 그 자리를 상태에 줌 (못 읽는 까닭이 잘리지 않게)
        Bar.SizeChanged += (_, e) => name.IsVisible = e.NewSize.Width > 1000;

        // ----- 가운데 -----
        _board.ColumnDefinitions = new ColumnDefinitions("*,Auto");
        _side.Margin = new Thickness(0, 12, 0, 8);
        _side.Marked += kinds => _table.Mark(_marks = kinds);
        _aims.Changed += () => { if (!_back) _side.Strip.Show(_aims.Now); };
        _board.Children.Add(_side);
        _table.Margin = new Thickness(44, 0, 0, 0);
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
        _board.Children.Add(_table.At(0, 1));
        Children.Add(_board);
        _bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, IsVisible = false, Children = { _hand, _melds } };
        Children.Add(_bottom.At(1));
        SetRowSpan(_wait, 2);
        Children.Add(_wait);
    }

    // ================= 시작 · 나가기 =================
    public void Start()
    {
        Stop();
        _stop = new CancellationTokenSource();
        _end = new CancellationTokenSource();
        _good = _total = 0;
        _round = -1;
        _key = _waiting = "";
        _moments.Clear();
        _past = Array.Empty<Game.Moment>();
        _ = Task.Run(Coach.WarmUp);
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
        _end.Cancel();
        _looked = null;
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
        _rereadAt = DateTime.MinValue;
        _leave = null;
        _fixing = _ended = false;
        _below = "";
        _marks = Array.Empty<int>();
        _aims.Clear();
        _side.Clear();
    }

    public void Render()
    {
        _rendering = true;
        foreach (var (south, radio) in _south) radio.IsChecked = south == Settings.Current.South;
        _rendering = false;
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
        bool slow = late > TimeSpan.FromSeconds(2);
        // 가려진 것도 아닌데 오래 못 읽으면 저장 단추를 까닭 옆에 (v3.10)
        _tell.IsVisible = !stuck && _board.IsVisible && !look.Seen.Covered && look.Frame != null && late > TellAfter;
        var (text, brush) = look.Seen.State switch
        {
            _ when stuck => ($"{Short(look.Window!.Name)} 화면이 멈춤. {Covering(look.By)}에 다 가려져 있음", "HoldBrush"),
            _ when Rereading => Again,
            WatchState.Lost when !_board.IsVisible => ("", "TransparentBrush"),
            // 원래(v3.9.2): 까닭이 뭐든 "기다리는 중"
            WatchState.Lost or WatchState.Moving when slow => (Reason(look.Seen), "WaitingBrush"),
            _ => ("읽는 중", "DoneBrush"),                      // 원래(v3.10): "#마작 | Discord에서 읽는 중"
        };
        Say(text, brush);
        // 창은 보이는데 못 읽고 있을 때만 눌러 보라고 색을 냄. 결과 화면이 판을 덮은 것이면 기다리면 됨
        Urge(slow && !stuck && !Rereading && look.Frame != null && !(_board.IsVisible && look.Seen.Covered));
    }

    private void Say(string text, string brush)
    {
        _status.Text = text;
        _dot.Res(Border.BackgroundProperty, brush);
    }

    private void Urge(bool on)
    {
        _again.Res(Button.ForegroundProperty, on ? "AccentBrush" : "SecondaryBrush");
        _again.Res(Button.BackgroundProperty, on ? "AccentSoftBrush" : "TransparentBrush");
    }

    // 원래(v3.12): 까닭 뒤에 ". 다시 읽는 중" 을 붙였음 -> 바로 옆에 [다시 읽기] 가 생겨서 까닭만
    private static string Reason(Watched seen)
        => seen.Covered ? "판이 안 보임. 다시 보이면 저절로 이어짐" : seen.Shot?.Problem ?? "패가 움직이는 중";

    // ================= 다시 읽기 (v3.13) =================
    private DateTime _rereadAt = DateTime.MinValue;         // 누른 때
    private bool _turning;
    private static readonly TimeSpan RereadFor = TimeSpan.FromSeconds(6);           // 이만큼 해도 못 읽으면 까닭을 도로 보여 줌
    private bool Rereading => _watch is { Refreshing: true } && DateTime.Now - _rereadAt < RereadFor;
    private (string, string) Again => (_board.IsVisible ? "다시 읽는 중" : "다시 찾는 중", "WaitingBrush");

    // 화면 자리부터 다시 찾아서 처음부터 읽음. 보이던 판과 훈수, 이번 국에서 고른 것, 고쳐 준 패 모양은 그대로 두고 새로 읽히면 바뀜
    private void Reread()
    {
        if (_watch == null) return;
        if (_waiting == "windows") { ShowWindows(); return; }                   // 창을 고르는 중이면 목록을 새로
        _leave?.Invoke();                                                       // 고치던 패는 그대로 두고
        if (_back) Now();
        if (_askTile) { _askTile = false; Foot(); }
        _movingSince = _coveredSince = DateTime.MaxValue;
        _tell.IsVisible = false;
        _key = "";                                                              // 같은 자리여도 훈수를 다시 셈
        _rereadAt = DateTime.Now;
        _watch.Refresh();
        var (text, brush) = Again;
        Say(text, brush);
        Urge(false);
        Turn();
    }

    // 다 읽을 때까지 화살표가 돎. 바로 읽혀도 한 바퀴는 돌아서 눌린 걸 알 수 있음
    private void Turn()
    {
        if (_turning) return;
        _turning = true;
        Tween.Run(this, _turn, "turn", 700, Tween.Linear, t => _turn.Angle = 360 * t, () =>
        {
            _turning = false;
            if (Rereading && IsEffectivelyVisible) Turn();
        });
    }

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
            _marks = Array.Empty<int>();
            _aims.Clear();
            if (!_back)
            {
                _side.Clear();
                _ended = false;
                _below = "";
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
        if (changed || asked || _ended) ShowCoach();
    }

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
        // 손패와 판을 새로 그렸으니 훈수 표시도 다시 붙임 (원래 v3.10: 내 차례에 판이 바뀌어 읽히면 초록 줄이 사라졌음)
        _table.Mark(_marks);
        if (live && _now is { Advice: not null } m) Notes(m, null, same: true);
    }

    private async Task ThinkAsync(Game.Moment m, CancellationToken stop)
    {
        try
        {
            // 추천은 바로, 나머지 숫자는 끝까지 둬 본 뒤에 (v3.12). 원래(v3.11): 다 셀 때까지(1초 안팎) 아무것도 안 나왔음
            var think = m.ThinkAsync(Stages, stop, () => { if (_now == m) ShowCoach(); });
            if (await Task.WhenAny(think, Task.Delay(MatchView.Late, stop)) != think && _now == m && m.Advice == null && !_back && !_fixing) _side.Head.Question(Where(m), MatchView.Question(m.Ask), "생각하는 중");
            await think;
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
        if (_now == m || _now == null && _moments.LastOrDefault() == m) ShowCoach();        // 숫자가 차기 전에 골랐어도 비교 표는 채움
    }

    // 지금 자리에 맞게 훈수를 고침. 몇 번을 불러도 같음 (바뀐 것만 새로 그림)
    //  원래(v3.10): 상대 차례에도 지난 추천이 그대로 떠 있어서, 지금 버리라는 말로 보였음
    private void ShowCoach()
    {
        if (_fixing || _back) return;
        if (_ended) { _side.Show(null); _ended = false; }
        _side.Strip.IsVisible = true;
        if (_now is { } m)
        {
            // 추천이 나오기까지 0.02초쯤은 앞 화면 그대로 (번쩍이지 않게). 원래(v3.11): 1초 안팎 "끝까지 둬 보는 중"
            if (m.Advice == null)
            {
                if (m.Failed) _side.Head.Question(Where(m), MatchView.Question(m.Ask), "읽은 패가 이상함. 다르게 보이는 패를 눌러서 고침");
            }
            else
            {
                _side.Head.Advise(m, Where(m));
                _side.Compare(m, picked: false);
                Notes(m, null);
            }
        }
        else
        {
            if (_shown is { } s) _side.Head.Rest(s.View);
            if (_moments.LastOrDefault() is { } last) _side.Compare(last, picked: true, () => LookBack(last));
        }
        Foot();
    }

    // 아래 한 줄: 할 일이 있거나 지나치면 아까운 것만. 잘 되고 있으면 비워 둠
    //  원래(v3.10): 늘 마지막 선택과 "N번 중 M번 추천대로" 가 있었음 -> 마지막 선택은 비교 표 머리에, 횟수는 국이 끝났을 때
    private void Foot()
    {
        var missed = _now != null && _moments.LastOrDefault() is { Miss: true } last ? last : null;
        string what = _askTile ? "ask" : _back ? _now != null ? "back-now" : "back" : missed != null ? $"missed {_moments.Count}"
            : _moments.Count > 0 ? "" : _past.Count > 0 ? $"past {_round}" : _total == 0 ? "hint" : "";
        if (what == _below) return;
        _below = what;
        if (_askTile) return;                               // AskTile 이 놓음
        if (_back)
        {
            var back = Ui.Push(_now != null ? "내 차례가 옴 · 지금 판으로" : "지금 판으로", Now, primary: _now != null, tip: "Space");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            _side.Below(back);
        }
        else if (missed != null) _side.Below(Before("앞 선택", CoachSide.Said(missed), "누르면 그때 판으로 돌아가서 봄", () => LookBack(missed)));
        else if (what.StartsWith("past")) _side.Below(Past());
        else if (what == "hint") _side.Below(Ui.Text("패가 다르게 보이면 그 패를 눌러서 고침", Ui.Sub, "SecondaryBrush"));
        else _side.Below(null);
    }

    private static string Where(Game.Moment m)
        => m.Ask.MyTurn ? $"내 차례 · {m.View.Turn}순" : $"{(m.Ask.From switch { 1 => "하가", 2 => "대면", _ => "상가" })}가 버린 {Tiles.Name(m.Ask.Tile)}";

    private void Notes(Game.Moment m, Act? mine, bool same = false)
    {
        if (m.Ask.MyTurn) _hand.Note(MatchView.NoteOf(m, m.Advice != null, mine), same);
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
        ShowCoach();
    }

    // 눌러서 지나간 자리로: 판과 손패도 그때 것으로. [지금 판으로] 를 누를 때까지 그대로 있음
    private void LookBack(Game.Moment m)
    {
        if (_fixing) return;
        _back = true;
        _ended = false;
        Paint(m.View, m.Ask.From);
        _side.Head.Advise(m, $"{m.Round} · {(m.Ask.MyTurn ? $"{m.View.Turn}순" : Where(m))}", "SecondaryBrush");
        _side.Strip.IsVisible = true;
        _side.Strip.Show(m.Advice!.Best.Outlook);           // 그때 추천대로 두면 노릴 역
        _side.Compare(m, picked: true);
        Notes(m, m.Act);
        Foot();
        _looked = m;
        if (!m.Ready) _ = FillAsync(m);
    }

    // 숫자가 다 차기 전에 다음 차례가 와서 그만뒀던 자리는 다시 볼 때 마저 셈
    private async Task FillAsync(Game.Moment m)
    {
        try { await m.ThinkAsync(Stages, _end.Token); }
        catch (Exception) { return; }
        if (_back && _looked == m) LookBack(m);
    }

    private void Now()
    {
        _back = false;
        _looked = null;
        _side.Strip.Show(_aims.Now);
        if (_shown is { } s) Paint(s.View, _now?.Ask.From ?? -1, live: true);
        ShowCoach();
    }

    public bool OnKey(Key key)
    {
        if (key == Key.F5) { Reread(); return true; }
        if (!_back || key is not (Key.Space or Key.Enter)) return false;
        Now();
        return true;
    }

    // 판이 통째로 안 보이는 동안 (국이 끝난 화면, 다음 국 기다리기)
    private void ShowRoundEnd()
    {
        if (_back || _moments.Count == 0 || _ended) return;
        if (_now != null && _now.Ask.MyTurn && _shown is { } s && _now.View.Hand.Count == s.View.Hand.Count && DateTime.Now - _coveredSince < TimeSpan.FromSeconds(6)) return;
        Summary(_moments, _moments[0].Round + " · 지금까지");      // 정말 끝난 건지는 모름 (폰에서 다른 앱을 켰을 수도 있음)
        _below = "";
        _side.Below(null);
    }

    private void Summary(IReadOnlyList<Game.Moment> moments, string title)
    {
        _ended = true;
        var missed = moments.Where(m => m.Miss).OrderByDescending(m => m.Far).Take(5).ToList();
        // 고수가 같은 자리들을 뒀다면 몇 번일지까지 (v3.12): 몇 번이면 잘한 건지 알 수 있게
        string pro = moments.Count >= 5 ? $"고수라면 {Game.Expert(moments):0}번쯤. " : "";
        _side.Head.Say(title, $"{moments.Count}번 중 {moments.Count(m => m.Good)}번 추천대로", pro + (missed.Count == 0 ? "아까운 선택 없음" : $"아까운 선택 {moments.Count(m => m.Miss)}번. 누르면 그때 판으로"));
        _side.Strip.IsVisible = false;
        var list = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var m in missed) list.Children.Add(RoundPanel.Miss(m, () => LookBack(m)));
        _side.Show(list);
    }

    // 앞 국 정리 한 줄 (v3.10). 결과 화면을 금방 넘겨서 못 봤어도 여기서 펼쳐 봄
    private Control Past()
    {
        int missed = _past.Count(m => m.Miss);
        return Before(_past[0].Round, $"{_past.Count}번 중 {_past.Count(m => m.Good)}번 추천대로" + (missed > 0 ? $" · 아까운 선택 {missed}" : ""), "누르면 앞 국에서 아까웠던 선택을 봄", () =>
        {
            if (_fixing || _past.Count == 0) return;
            _back = true;
            Summary(_past, _past[0].Round);
            Foot();
        });
    }

    // 지나간 것 한 줄: 언제 · 어땠는지 >
    private static Control Before(string when, string what, string tip, Action look)
    {
        var line = Ui.Row(9, Ui.Text(when, Ui.Sub, "SecondaryBrush"), Ui.Text(what, Ui.Sub, "TextBrush", FontWeight.SemiBold), KshUi.Icon("\uE76C", 10, "SecondaryBrush"));
        var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 8), Margin = new Thickness(-10, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = line };
        ToolTip.SetTip(row, tip);
        return row.Clickable(look);
    }

    // ================= 잘못 읽은 패 고치기 =================
    private void AskTile(Frame frame, Quad at)
    {
        if (_askTile || _back) return;
        _askTile = true;
        Foot();
        var line = Ui.Row(9, KshUi.Icon("\uE946", 15, "AccentBrush"), Ui.Text("못 읽은 패가 하나 있음. 눌러서 알려 주기", Ui.Sub, "TextBrush", FontWeight.SemiBold));
        var row = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 8), Margin = new Thickness(-10, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = line };
        _side.Below(row.Clickable(() => Fix(at, -1, frame)));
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
        _side.Cover(picker);
        _side.Below(null);
        _below = "";

        _leave = Done;

        void Done()
        {
            _leave = null;
            _fixing = false;
            _side.Cover(null);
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
            "minimized" => ("디스코드가 내려가 있음", "내려가 있는 동안은 디스코드가 화면을 안 그림.\n이 창 뒤에 가려져 있는 건 괜찮음"),
            "closed" => ("디스코드 창이 닫혀 있음", "X 로 닫으면 소리만 남고 화면이 없어짐.\n이 창 뒤에 가려져 있는 건 괜찮음"),
            "covered" => ("디스코드가 다 가려져 있음", $"{Covering(_look?.By ?? "")}에 다 가려져서 디스코드가 그리기를 멈춤.\n이 창은 가려도 괜찮음"),
            "small" => ("작혼 화면을 찾는 중", "디스코드 창은 찾았음. 공유 화면을 눌러서 크게 띄우면 이어짐"),
            "found" => ("작혼 화면을 찾았음", "패를 읽는 중"),
            _ => ("작혼 화면을 찾는 중", "켜 두면 저절로 이어짐"),
        };
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 660, Margin = new Thickness(0, 0, 0, 40) };
        void Middle(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; stack.Children.Add(c); }
        TextBlock Center(TextBlock t) { t.TextAlignment = TextAlignment.Center; return t.Wrap(); }
        Middle(Center(Ui.Text(title, Ui.Large, "TextBrush", FontWeight.Bold)));
        Middle(Center(Ui.Text(line, Ui.Body, "SecondaryBrush", margin: new Thickness(0, 12, 0, 0))));
        if (what == "seek")
        {
            var steps = new StackPanel { Spacing = 16, Margin = new Thickness(0, 36, 0, 0) };
            foreach (var (n, text) in new[] { ("1", "폰·태블릿: 작혼 친선전에서 방을 만들고 AI를 셋 넣음"), ("2", "폰·태블릿: 디스코드 음성 채널에서 화면 공유를 켬"), ("3", "PC: 디스코드에서 그 화면을 눌러 크게 띄움") })
            {
                var number = Ui.Text(n, Ui.Title3, "AccentBrush", FontWeight.Bold);
                number.Width = 26;
                steps.Children.Add(Ui.Row(6, number, Ui.Text(text, Ui.Title3)));
            }
            Middle(steps);
            Middle(Ui.Text("디스코드는 이 창에 가려져도 됨. 내리거나 닫지만 않으면 됨", Ui.Sub, "SecondaryBrush", margin: new Thickness(0, 32, 0, 0)));
        }
        if (what is "minimized" or "closed" or "covered")
        {
            var bring = Ui.Push(what == "closed" ? "디스코드 열기" : "이 창 뒤에 띄우기", Bring, primary: true);
            bring.Margin = new Thickness(0, 30, 0, 0);
            Middle(bring);
        }
        if (picture && _look?.Frame is { } frame)
        {
            _preview = new Image { Width = 420, Stretch = Stretch.Uniform };
            Preview(frame.Shrink(Watch.PreviewWidth));
            Middle(new Border { CornerRadius = new CornerRadius(12), ClipToBounds = true, Margin = new Thickness(0, 30, 0, 0), Child = _preview });
            Middle(Ui.Text("지금 이렇게 보임", Ui.Sub, "SecondaryBrush", margin: new Thickness(0, 10, 0, 0)));
        }
        if (what is "seek" or "small" or "minimized" or "closed" or "covered")
        {
            var other = new Button { Content = "창 직접 고르기", FontSize = Ui.Sub, Padding = new Thickness(10, 6), Margin = new Thickness(0, 24, 0, 0) }.Themed("TextButton");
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
        var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Width = 600, Margin = new Thickness(0, 0, 0, 40) };
        stack.Children.Add(Ui.Text("어느 창에 작혼이 보임?", Ui.Large, "TextBrush", FontWeight.Bold, new Thickness(0, 0, 0, 18)));
        var all = Watch.Windows.All();
        foreach (var w in all.Take(9))
        {
            var name = Ui.Text(w.Title, Ui.Body);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            var app = Ui.Text(w.App, Ui.Sub, "SecondaryBrush", margin: new Thickness(14, 0, 0, 0));
            app.VerticalAlignment = VerticalAlignment.Center;
            var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { name, app.At(0, 1) } };
            stack.Children.Add(new Border { Child = line, CornerRadius = new CornerRadius(10), Padding = new Thickness(12, 9), Margin = new Thickness(-12, 0) }.Clickable(() => { _watch?.Pick(w); ShowWait("found"); }));
        }
        if (all.Count == 0) stack.Children.Add(Ui.Text(OperatingSystem.IsWindows() ? "떠 있는 창이 없음" : "Windows 에서만 됨", Ui.Body, "SecondaryBrush"));
        var back = new Button { Content = "저절로 찾기", FontSize = Ui.Sub, Padding = new Thickness(10, 6), Margin = new Thickness(-10, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left }.Themed("TextButton");
        back.Click += (_, _) => { _waiting = ""; ShowWait("seek"); };
        stack.Children.Add(back);
        _wait.Children.Clear();
        _wait.Children.Add(stack);
    }

    // ---------- 점검 모드 ----------
    public Game.Moment? NowForTest => _now;
    public Spot? SpotForTest => _spot;
    public bool ReadyForTest => _now is { Ready: true };
    public string WaitingForTest => _wait.IsVisible ? _waiting : "";
    public GameView? ViewForTest => _shown?.View;
    public bool FixingForTest => _fixing;
    public bool AtEndForTest => _ended;
    public int GoodForTest => _good;
    public int TotalForTest => _total;
    public HandRow HandForTest => _hand;
    public MatchTable TableForTest => _table;
    public CoachSide SideForTest => _side;
    public Button KeepForTest => _keep;
    public Button TellForTest => _tell;
    public Button AgainForTest => _again;
    public bool RereadingForTest => Rereading || _turning;
    public string StatusForTest => _status.Text ?? "";
    public int PreviewsForTest { get; private set; }
}
