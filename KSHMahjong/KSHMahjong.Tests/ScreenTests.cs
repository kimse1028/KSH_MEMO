using KshMahjong.Core.Screen;

namespace KSHMahjong.Tests;

// 화면 읽기: 규칙 엔진으로 둔 판을 작혼 화면처럼 그리고(Painter), 다시 읽어서(Finder·Reader·Follower) 원래 판과 같은지
public class ScreenTests
{
    private static readonly Pt DoraAt = new(-0.87, -0.445);
    private static readonly Painter Painter = new(id => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Tiles", id + ".png")));
    private static Shot ShotOf(Round r, double tall = 0) => Painter.ShotOf(r, Dora(tall), tall);
    // 도라판은 화면 위 끝에 붙어 있어서 네모난 화면일수록 위로 (tall: 0 = 16:9 와 폰, 1 = 4:3)
    private static Pt Dora(double tall) => new(DoraAt.X + 0.01 * tall, DoraAt.Y - 0.155 * tall);

    private static string Seen(GameView v) => string.Join("/", v.Rivers.Select(r => string.Join(" ", r.Where(t => !t.Called).Select(t => t.Tile))))
        + " | 울려 나감 " + string.Join("/", v.Rivers.Select(r => string.Join(" ", r.Where(t => t.Called).Select(t => t.Tile))))
        + " | " + string.Join("/", v.Melds.Select(m => string.Join(" ", m.Select(x => $"{x.Type}{x.Kind}<{x.From}"))))
        + " | 손 " + string.Join(" ", v.Hand.Order()) + " | 도라 " + string.Join(" ", v.DoraIndicators) + " | 리치 " + string.Join(" ", v.Riichi)
        + $" | 남은 {v.WallLeft} 바람 {v.SeatWind} 뽑음 {v.Drawn} 순 {v.Turn} 국 {v.RoundIndex} 점수 {string.Join(",", v.Scores)} 봉 {v.Sticks}";

    // top = 다른 사람이 이 패를 이미 부른 세기 (론 3, 퐁·깡 2, 치 1). 앱 안의 대국은 그보다 약한 것을 나한테 안 묻지만, 화면으로는 남이 부르려는 걸 알 수 없음
    private static int Strength(ActKind k) => k switch { ActKind.Ron => 3, ActKind.Pon or ActKind.OpenKan => 2, ActKind.Chi => 1, _ => 0 };
    private static string Acts(Ask? a, int top = 0) => a == null ? "없음" : string.Join(", ", a.Acts.Where(x => x.Kind == ActKind.Pass || a.MyTurn || Strength(x.Kind) >= top).Select(x => x with { Tile = x.Kind == ActKind.ClosedKan ? Tiles.Kind(x.Tile) : x.Tile }).Select(x => x.ToString()).Order());

    // 화면을 띄엄띄엄 봐도 (내 차례 말고는 looks 비율만) 판과 고를 수 있는 것이 똑같은지
    [Theory]
    [InlineData(1.0)]
    [InlineData(0.3)]
    [InlineData(0.0)]
    public void FollowsWholeMatches(double looks)
    {
        var random = new Random(5);
        var follower = new Follower();
        int asks = 0, wrong = 0, answers = 0, known = 0;
        var notes = new List<string>();
        for (int seed = 0; seed < 25; seed++)
        {
            var match = new Match(seed, true);
            var bot = new Bot();
            follower.Reset();
            while (true)
            {
                var r = match.Current;
                (Spot Spot, Act Act)? last = null;
                // 내가 고른 것을 다음 화면에서 알아채는지
                void Answered()
                {
                    if (last is not { } l || follower.Answered(l.Spot) is not { } seen) return;
                    known++;
                    if (seen != l.Act && seen.Kind != ActKind.Pass) { wrong++; notes.Add($"{l.Act} 을 {seen} 로 봄"); }
                    last = null;
                }
                int top = 0;
                foreach (var step in r.Play())
                {
                    if (step is not Ask ask)
                    {
                        top = 0;
                        if (step is not Ended && random.NextDouble() < looks) { follower.Feed(ShotOf(r)); Answered(); }
                        continue;
                    }
                    if (ask.Seat != 0)
                    {
                        ask.Answer = bot.Choose(r.View(ask.Seat), ask);
                        top = Math.Max(top, Strength(ask.Answer.Value.Kind));
                        continue;
                    }
                    asks++;
                    var truth = r.View(0);
                    var spot = follower.Feed(ShotOf(r));
                    Answered();
                    string want = Seen(truth) + " :: " + Acts(ask), got = spot == null ? "못 알아챔" : Seen(spot.View) + " :: " + Acts(spot.Ask, top);
                    if (want != got && wrong++ < 6) notes.Add($"{seed} {ask.From}\n 진짜 {want}\n 읽음 {got}");
                    ask.Answer = bot.Choose(truth, ask);
                    if (spot != null && ask.Answer.Value.Kind is not (ActKind.Tsumo or ActKind.Ron or ActKind.NineKinds)) { last = (spot, ask.Answer.Value); answers++; }
                }
                if (!match.Next()) break;
            }
        }
        Assert.True(asks > 3000, $"물어본 자리 {asks}");
        if (looks >= 1) Assert.True(known > answers * 0.97, $"고른 것 {answers}개 중 {known}개 알아챔");
        // 띄엄띄엄 보면 버린 순서를 어림하는 곳이 있어 후리텐이 아주 가끔 다름
        Assert.True(wrong <= asks * (looks >= 1 ? 0 : 0.01), $"{asks}자리 중 {wrong}자리 다름\n" + string.Join("\n", notes));
    }

    private static string Seen(Shot s) => string.Join(" ", s.Hand.Select(t => t.Tile)) + " +" + s.Drawn?.Tile
        + " | " + string.Join("/", s.Rivers.Select(r => string.Join(" ", r.Select(t => t.Tile + (t.Side ? "'" : "")))))
        + " | " + string.Join("/", s.Melds.Select(m => string.Join(" ", m.Select(x => $"{x.Meld.Type}{x.Meld.Kind}<{x.Meld.From}({string.Join(",", x.Meld.Tiles.Order())})"))))
        + " | " + string.Join(" ", s.Dora.Select(t => t.Tile)) + $" | 오야 {s.Dealer} 차례 {s.Turn} 점수 {string.Join(",", s.Scores)} 봉 {s.Sticks} 본장 {s.Honba}";

    // 그림으로 그려서 진짜로 읽기: 칸 자리(Camera), 자르기(Frame), 신경망(tiles.bin), 몸통 나누기까지
    [Theory]
    [InlineData(0)]
    [InlineData(1)]                 // 아이패드 (v3.9.1)
    [InlineData(0.5)]
    public void ReadsPaintedBoards(double tall)
    {
        var bot = new Bot();
        int asks = 0, boards = 0, right = 0;
        var notes = new List<string>();
        var fit = new Fit(700, 660, 372 + 110 * tall, tall);
        for (int seed = 3; boards < 14; seed++)
        {
            var match = new Match(seed, false);
            do
            {
                var r = match.Current;
                foreach (var step in r.Play())
                {
                    if (step is not Ask ask) continue;
                    if (ask.Seat == 0 && asks++ % 6 == 5)
                    {
                        var truth = ShotOf(r, tall);
                        var got = new Reader(new Eyes()).Read(Painter.Draw(truth, Dora(tall), 1320, (int)(744 + 220 * tall), fit), fit);
                        boards++;
                        if (got.Ok && Seen(got) == Seen(truth)) right++;
                        else notes.Add($"{got.Problem}\n 진짜 {Seen(truth)}\n 읽음 {Seen(got)}");
                    }
                    ask.Answer = bot.Choose(r.View(ask.Seat), ask);
                }
            } while (match.Next());
        }
        Assert.True(right == boards, $"{boards}판 중 {right}판 맞음\n" + string.Join("\n", notes.Take(6)));
    }

    // 재 놓은 자리와 진짜 자리가 조금 달라도 (기기마다 카메라가 조금씩 다름) 버림패와 운 패를 스스로 맞춰서 같게 읽음 (v3.9.1)
    [Theory]
    [InlineData(0.006, 0, 0)]
    [InlineData(-0.004, 0.006, 0)]
    [InlineData(0.004, -0.006, 1)]
    public void AlignsItselfToTheTiles(double x, double y, double tall)
    {
        var fit = new Fit(700, 660, 372 + 110 * tall, tall);
        var truth = ShotOf(Middle(), tall);
        var moved = new Shot { Dealer = truth.Dealer, Turn = truth.Turn, Drawn = truth.Drawn, Sticks = truth.Sticks, Honba = truth.Honba };
        moved.Hand.AddRange(truth.Hand);
        moved.Dora.AddRange(truth.Dora);
        for (int s = 0; s < 4; s++)
        {
            moved.Scores[s] = truth.Scores[s];
            moved.Rivers[s].AddRange(truth.Rivers[s].Select(t => t with { At = t.At.Move(x, y) }));
            moved.Melds[s].AddRange(truth.Melds[s].Select(m => m with { Tiles = m.Tiles.Select(t => t with { At = t.At.Move(x, y) }).ToList() }));
        }
        var frame = Painter.Draw(moved, Dora(tall), 1320, (int)(744 + 220 * tall), fit);
        Assert.Equal(Seen(truth), Seen(new Reader(new Eyes()).Read(frame, fit)));
    }

    // 누운 패(리치)가 놓이는 자리: 진짜 게임 화면 한 장에서 앞면의 한가운데를 눈금자로 재 놓은 값과 견줌 (v3.13)
    //  Painter 도 Camera 를 보고 그려서, Camera 가 틀리면 그린 판으로 하는 점검은 틀린 채로 다 맞음 -> 여기서만 잡힘
    //  원래(v3.12): 바로 선 패들과 아래쪽을 맞춰 놓인다고 봤음 -> 누운 패를 4점쯤 밀려서 잘라 읽어서, 누가 리치하면 그때부터 그 줄이 안 읽혔음
    [Theory]
    [InlineData(0, 1, 4, 639.3, 317.2)]     // 나의 둘째 줄 다섯 번째
    [InlineData(1, 2, 0, 787.8, 249.2)]     // 하가의 셋째 줄 첫 번째
    public void LyingTilesAreWhereTheGameLeavesThem(int seat, int row, int index, double x, double y)
    {
        var fit = new Fit(545.17, 590.01, 267.67);
        var at = fit.At(fit.View.River(seat, row, index * Camera.RiverStep(false), true).Center);
        Assert.True(Math.Abs(at.X - x) < 2 && Math.Abs(at.Y - y) < 2, $"잰 자리 {x}, {y} / 계산한 자리 {at.X:F1}, {at.Y:F1}");
    }

    // 첫 국을 컴퓨터끼리 끝까지 둬 보고 그 판이 이런 국인지
    private static bool Ends(int seed, Func<Round, int, bool> so)
    {
        var r = new Match(seed, false).Current;
        var bot = new Bot();
        int asks = 0;
        foreach (var step in r.Play())
            if (step is Ask ask) { asks++; ask.Answer = bot.Choose(r.View(ask.Seat), ask); }
        return so(r, asks);
    }

    // 한 국을 이어서 읽어도 (맞춘 자리를 계속 씀) 한 장면도 안 틀림. 자리는 일부러 조금 틀리게 알려 줌.
    // 줄의 첫 패가 누운 패(리치)인 곳이 있는 국으로: 바로 선 다른 패로 잘못 맞추기 쉬움
    [Theory]
    [InlineData(11, 0)]
    [InlineData(5, 1)]
    public void StaysAlignedThroughARound(int seed, double tall)
    {
        while (!Ends(seed, (end, asks) => asks is > 40 and < 60 && Enumerable.Range(0, 4).Any(s => ShotOf(end).Rivers[s] is var line && line.FindIndex(t => t.Side) is >= 0 and var at && at % 6 == 0))) seed++;
        var fit = new Fit(760, 830, 424 + 80 * tall, tall);
        var guess = fit with { X = fit.X + 3, Y = fit.Y - 4 };
        var r = new Match(seed, false).Current;
        var bot = new Bot();
        var reader = new Reader(new Eyes());
        int frames = 0;
        var notes = new List<string>();
        foreach (var step in r.Play())
        {
            if (step is not Ask ask) continue;
            if (frames == 45) break;
            var truth = ShotOf(r, tall);
            var frame = Painter.Draw(truth, Dora(tall), 1600, (int)(900 + 130 * tall), fit);
            for (int i = 0; i < 3; i++) reader.Read(frame, guess);           // 첫 패를 찾기까지 두 장쯤 쉬기도 함
            var got = reader.Read(frame, guess);
            frames++;
            if (!got.Ok || Seen(got) != Seen(truth)) notes.Add($"{got.Problem}\n 진짜 {Seen(truth)}\n 읽음 {Seen(got)}");
            ask.Answer = bot.Choose(r.View(ask.Seat), ask);
        }
        Assert.True(frames > 30 && notes.Count == 0, $"{frames}장 중 {notes.Count}장 다름\n" + string.Join("\n", notes.Take(3)));
    }

    // 창 안 어디에 얼마만 하게 있어도 찾기. 게임이 아닌 화면은 못 찾아야 함
    [Theory]
    [InlineData(1320, 744, 700, 660, 372, 0)]
    [InlineData(1600, 900, 610, 790, 430, 0)]
    [InlineData(1920, 1080, 756, 1080, 531, 0)]
    [InlineData(1852, 1036, 671, 925, 528, 1)]                      // 아이패드를 공유한 디스코드 창 (v3.9.1)
    [InlineData(1600, 900, 700, 800, 450, 0.4)]                     // 16:10 에 가까운 태블릿
    [InlineData(1852, 1036, 671, 925, 528, 1, true)]
    [InlineData(1600, 900, 700, 800, 450, 0.4, true)]
    [InlineData(1600, 900, 610, 790, 430, 0, true)]
    [InlineData(1280, 720, 610, 700, 352, 0)]                       // 네모 한가운데에서 손패 한 장만큼 옆 (v3.10)
    [InlineData(1280, 720, 610, 580, 352, 0)]
    [InlineData(1280, 720, 610, 746, 352, 0)]
    public void FindsTheGameInsideTheWindow(int width, int height, double scale, double x, double y, double tall, bool buttons = false)
    {
        var r = Middle();
        var truth = ShotOf(r, tall);
        var frame = Painter.Draw(truth, Dora(tall), width, height, new Fit(scale, x, y, tall));
        // 디스코드 단추가 공유 화면 아래에 걸쳐 있어서 네모로는 못 찾을 때 -> 훑어서 찾음
        if (buttons)
        {
            Fit bottom = new(scale, x, y, tall);
            int row = (int)(y + bottom.View.Half * scale) - 4;
            for (int j = row; j < Math.Min(height, row + 34); j++)
                for (int i = (int)x - 120; i < x + 120; i++) frame.Data[(j * width + i) * 4 + 1] = (byte)(i / 9 % 2 == 0 ? 70 : 200);
        }
        var eyes = new Eyes();
        var found = Finder.Find(frame, eyes);
        Assert.NotNull(found);
        var fit = found.Value.Fit;
        Assert.InRange(fit.Scale / scale, 0.994, 1.006);
        // 비율은 0.1 이 틀려도 맨 위 버림패가 0.2% 쯤 어긋날 뿐이라, 단추에 가렸을 땐 넉넉히 봄 (읽은 것이 맞는지는 바로 아래에서 봄)
        Assert.InRange(Math.Abs(fit.Tall - tall), 0, buttons ? 0.13 : 0.06);
        Assert.InRange(fit.X, x - scale * 0.006, x + scale * 0.006);
        Assert.InRange(fit.Y, y - scale * 0.006, y + scale * 0.006);
        Assert.Equal(Seen(truth), Seen(new Reader(eyes).Read(frame, fit)));
    }

    [Fact]
    public void DoesNotFindAGameWhereThereIsNone()
    {
        var frame = new Frame(1280, 720);
        var random = new Random(4);
        for (int i = 0; i < 60; i++)
        {
            int x0 = random.Next(1200), y0 = random.Next(660), w = random.Next(20, 400), h = random.Next(10, 200);
            byte b = (byte)random.Next(256), g = (byte)random.Next(256), red = (byte)random.Next(256);
            for (int y = y0; y < Math.Min(720, y0 + h); y++)
                for (int x = x0; x < Math.Min(1280, x0 + w); x++) (frame.Data[(y * 1280 + x) * 4], frame.Data[(y * 1280 + x) * 4 + 1], frame.Data[(y * 1280 + x) * 4 + 2]) = (b, g, red);
        }
        Assert.Null(Finder.Find(frame, new Eyes()));
    }

    // 버림패가 몇 줄 쌓인 내 차례
    private static Round Middle() => Painter.Scene(3, r => r.RiverOf(0).Count == 7);

    // 잘못 읽은 패를 고쳐 주면 다음부터 그 모양은 그 패로 읽음
    [Fact]
    public void RemembersCorrections()
    {
        var truth = ShotOf(Middle());
        var fit = new Fit(700, 660, 372);
        var frame = Painter.Draw(truth, DoraAt, 1320, 744, fit);
        var eyes = new Eyes();
        var reader = new Reader(eyes);
        var first = reader.Read(frame, fit).Hand[0];
        int other = first.Tile == 30 ? 29 : 30;
        eyes.Teach(Eyes.Lesson(frame, fit, first.At, other));
        Assert.Equal(other, reader.Read(frame, fit).Hand[0].Tile);
        // 저장했다가 다시 열어도
        var again = new Eyes();
        foreach (var t in eyes.Lessons) again.Teach(new Eyes.Taught(t.Tile, (byte[])t.Patch.Clone()));
        Assert.Equal(other, new Reader(again).Read(frame, fit).Hand[0].Tile);
        // 다른 패는 그대로
        Assert.Equal(truth.Hand.Skip(1).Where(t => t.Tile != first.Tile).Select(t => t.Tile), new Reader(again).Read(frame, fit).Hand.Skip(1).Where(t => t.Tile != other).Select(t => t.Tile));
        again.Forget();
        Assert.Equal(first.Tile, new Reader(again).Read(frame, fit).Hand[0].Tile);
    }

    // 그림만 넣어서 처음부터 끝까지: 찾기 -> 두 번 확인 -> 내가 고를 자리
    // 이름표가 무엇이든, 아예 안 보이든 훈수가 나와야 함 (v3.9.2. 원래: 셋이 "AI(Easy)" 꼴로 똑같을 때만 나왔음)
    [Theory]
    [InlineData(0, "AI(Easy)", "AI(Easy)", "AI(Easy)")]
    [InlineData(0, "KIM", "LEO", "MAKO")]
    [InlineData(1, "AI(Easy)", "KIM", "AI(Easy)")]
    [InlineData(1)]
    public void HelpsWhateverTheNamesAre(double tall, params string[] names)
    {
        var r = Middle();
        var fit = new Fit(756, 1080, 531, tall);
        var frame = Painter.Draw(ShotOf(r, tall), Dora(tall), 1920, 1080, fit, names);
        var watcher = new Watcher(new Eyes());
        Assert.Equal(WatchState.Moving, watcher.Look(frame).State);          // 처음 본 장면은 한 번 더 봄
        var seen = watcher.Look(frame);
        for (int i = 0; i < 4 && seen.State != WatchState.Reading; i++) seen = watcher.Look(frame);
        Assert.Equal(WatchState.Reading, seen.State);
        Assert.Equal(r.View(0).Hand.Order(), seen.Spot!.View.Hand.Order());
        Assert.True(seen.Spot.Ask.MyTurn);
        // 게임이 아닌 화면으로 바뀌면 훈수도 멈춤
        Assert.Null(watcher.Look(new Frame(1920, 1080)).Spot);
    }

    // 오야를 못 읽으면 판을 못 만듦 -> 까닭을 말하고 기다림 (읽히면 이어짐)
    [Fact]
    public void WaitsForTheDealer()
    {
        var r = Middle();
        var fit = new Fit(756, 1080, 531);
        var truth = ShotOf(r);
        int dealer = truth.Dealer;
        truth.Dealer = -1;
        var hidden = Painter.Draw(truth, DoraAt, 1920, 1080, fit);
        var watcher = new Watcher(new Eyes());
        Watched seen = null!;
        for (int i = 0; i < 4; i++) seen = watcher.Look(hidden);
        Assert.Equal((WatchState.Moving, "오야를 못 읽음"), (seen.State, seen.Shot!.Problem));
        truth.Dealer = dealer;
        var clear = Painter.Draw(truth, DoraAt, 1920, 1080, fit);
        for (int i = 0; i < 3; i++) seen = watcher.Look(clear);
        Assert.Equal(WatchState.Reading, seen.State);
        Assert.NotNull(seen.Spot);
    }
}
