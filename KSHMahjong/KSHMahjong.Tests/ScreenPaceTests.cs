using KshMahjong.Core.Screen;

namespace KSHMahjong.Tests;

// 언제 읽을지와 처음부터 다시 읽기 (v3.13, "조금 더 빨리 읽으면 좋겠음", "못읽으며 빠르게 리프레시해서")
//  바뀌면 바로 읽고, 그대로면 1/3초에 한 번만. 원래는 바뀌었든 아니든 1/3초에 한 번이라 훈수가 0.4초쯤 늦게 떴음
public class ScreenPaceTests
{
    private const double Grab = 0.08;                       // 화면을 찍는 간격 (Watch.Pace)
    private static readonly Painter Painter = new(id => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Tiles", id + ".png")));
    private static readonly Pt Dora = new(-0.87, -0.445);
    private static readonly Fit Place = new(700, 660, 372);
    private static Frame Draw(Shot s, Fit? fit = null) => Painter.Draw(s, Dora, 1320, 744, fit ?? Place);

    private static string Seen(Shot s) => string.Join(" ", s.Hand.Select(t => t.Tile)) + " +" + s.Drawn?.Tile
        + " | " + string.Join("/", s.Rivers.Select(r => string.Join(" ", r.Select(t => t.Tile + (t.Side ? "'" : "")))));

    // 내 차례 한 자리와 그 앞의 두 장면: 상가가 아직 안 버렸을 때, 상가가 버리고 내가 아직 안 뽑았을 때
    private static (Shot Before, Shot Put, Shot Mine) Scenes(int seed = 3, int turn = 7)
    {
        var mine = Painter.ShotOf(Painter.Scene(seed, r => r.RiverOf(0).Count == turn && r.RiverOf(3).Count == turn && !r.RiverOf(3)[^1].Riichi && r.View(0).Melds.All(m => m.Count == 0)), Dora);
        var (put, before) = (Without(mine, true, false), Without(mine, true, true));
        (put.Turn, before.Turn) = (3, 2);
        return (before, put, mine);
    }

    private static Shot Without(Shot t, bool drawn, bool last)
    {
        var c = new Shot { Dealer = t.Dealer, Turn = t.Turn, Drawn = drawn ? null : t.Drawn, Sticks = t.Sticks, Honba = t.Honba, RoundWind = t.RoundWind, RoundNumber = t.RoundNumber };
        c.Hand.AddRange(t.Hand);
        c.Dora.AddRange(t.Dora);
        for (int s = 0; s < 4; s++)
        {
            c.Scores[s] = t.Scores[s];
            c.Rivers[s].AddRange(last && s == 3 ? t.Rivers[s].SkipLast(1) : t.Rivers[s]);
        }
        return c;
    }

    // 가짜 시계로 이어서 보여 줌
    private sealed class Show
    {
        private double _now = 100;
        public Watcher Watcher { get; }
        public Show() => Watcher = new(new Eyes()) { Clock = () => _now };

        // 이만큼(초) 보여 주는 동안 읽은 것들과 그때 (0 = 이 그림이 나온 때)
        public List<(double At, Watched Seen)> For(double seconds, params Frame[] frames)
        {
            var all = new List<(double, Watched)>();
            for (int i = 0; i * Grab < seconds; i++, _now += Grab)
                if (Watcher.Follow(frames[i % frames.Length]) is { } seen) all.Add((i * Grab, seen));
            return all;
        }
    }

    private static double When(List<(double At, Watched Seen)> looks, Shot what)
        => looks.Where(l => l.Seen.State == WatchState.Reading && Seen(l.Seen.Shot!) == Seen(what)).Select(l => l.At).DefaultIfEmpty(99).First();

    [Fact]
    public void LooksAtOnceWhenTheBoardChanges()
    {
        var (before, put, mine) = Scenes();
        var show = new Show();
        var still = Draw(before);
        Assert.True(When(show.For(2, still), before) < 1);
        // 그대로인 동안: 1초에 세 번
        Assert.InRange(show.For(3, still).Count, 8, 10);
        // 영상이라 조금씩 흔들려도 같음
        Assert.InRange(show.For(3, Enumerable.Range(1, 5).Select(i => Grainy(still, i)).ToArray()).Count, 8, 10);
        // 바뀌면 찍은 그 자리에서 읽고, 또렷하면 한 번 더 보고 믿음
        foreach (var next in new[] { put, mine })
        {
            var looks = show.For(1, Draw(next));
            Assert.Equal(0, looks[0].At);
            Assert.True(When(looks, next) < 0.2, $"{When(looks, next)}초 걸림");
        }
        Assert.NotNull(show.For(0.4, Draw(mine))[^1].Seen.Spot);
    }

    private static Frame Grainy(Frame f, int seed)
    {
        var random = new Random(seed);
        var noisy = new Frame(f.Width, f.Height, (byte[])f.Data.Clone());
        for (int i = 0; i < noisy.Data.Length; i++) if (i % 4 != 3) noisy.Data[i] = (byte)Math.Clamp(noisy.Data[i] + random.Next(-4, 5), 0, 255);
        return noisy;
    }

    // 나간 패가 아직 날아가는 중이면 또렷하게 읽혀도 바로 안 믿음: 1/3초 안에 놓이면 틀린 판은 한 번도 안 나옴
    [Fact]
    public void WaitsForTheTileStillInTheAir()
    {
        var (before, put, mine) = Scenes();
        var show = new Show();
        show.For(2, Draw(before));
        // 내가 뽑은 패는 보이는데 상가가 버린 패가 안 보임
        var early = Without(mine, false, true);
        Assert.Equal(99, When(show.For(0.3, Draw(early)), early));
        Assert.True(When(show.For(1, Draw(mine)), mine) < 0.2);
        // 내 손에서 한 장이 나갔는데 버림패에 안 보임
        var gone = Without(mine, false, false);
        gone.Drawn = null;
        gone.Hand.Clear();
        gone.Hand.AddRange(mine.Hand.Skip(1).Append(mine.Drawn!).OrderBy(t => Tiles.SortKey(t.Tile)).Select((t, i) => t with { At = Place.View.Hand(i, false) }));
        Assert.Equal(99, When(show.For(0.3, Draw(gone)), gone));
        var landed = Without(gone, false, false);
        landed.Rivers[0].Add(mine.Hand[0] with { At = Place.View.River(0, 1, Camera.RiverStep(false), false) });
        Assert.True(When(show.For(1, Draw(landed)), landed) < 0.2);
        Assert.Equal(1, show.Watcher.Follower.Rounds);
    }

    // 마지막 버림패 위에서 까딱이는 화살표처럼 늘 움직이는 것 때문에 쉬지 않고 읽지 않음. 그래도 새 패는 바로 알아챔
    [Fact]
    public void GetsUsedToThingsThatAlwaysMove()
    {
        var (before, put, _) = Scenes();
        var show = new Show();
        Frame Marked(Shot s, int up)
        {
            var frame = Draw(s);
            var at = Place.At(s.Rivers[3][^1].At.Center);
            for (int y = 0; y < 12; y++)
                for (int x = 0; x < 12; x++) (frame.Data[(((int)at.Y - 34 - up + y) * frame.Width + (int)at.X - 6 + x) * 4], frame.Data[(((int)at.Y - 34 - up + y) * frame.Width + (int)at.X - 6 + x) * 4 + 1]) = (90, 225);
            return frame;
        }
        var moving = new[] { 0, 2, 5, 7, 5, 2 }.Select(up => Marked(before, up)).ToArray();
        show.For(3, moving);
        var looks = show.For(4, moving);
        Assert.All(looks, l => Assert.Equal(WatchState.Reading, l.Seen.State));
        Assert.True(looks.Count <= 18, $"4초에 {looks.Count}번 읽음 (찍은 건 50번)");
        Assert.True(When(show.For(1, Marked(put, 0), Marked(put, 5)), put) < 0.2);
    }

    // 울 수 있는 패를 딴 패로 읽었을 때 ("치퐁깡 기회에서 잘 못읽는 경우도 생기던데 ... 뭘 해야할지 안뜨더라")
    //  버린 사람에게 불이 켜진 채 멈춰 있으면 게임이 내 대답을 기다리는 것 -> 부를 수 있는 패로 다시 봄. 불이 넘어갔거나 또렷하게 읽혔으면 그대로
    [Fact]
    public void LooksAgainWhenTheGameWaitsForMyAnswer()
    {
        var (before, put, _) = Scenes();
        var hand = put.Hand.Select(t => t.Tile).ToList();
        int Same(int tile) => hand.Count(h => Tiles.Kind(h) == tile);
        // 내가 퐁할 수 있는 패와, 치도 퐁도 못 하는 패
        var pairs = Enumerable.Range(0, 34).Where(t => Same(t) == 2).ToList();
        var others = Enumerable.Range(27, 7).Where(t => Same(t) < 2 && t != Tiles.White).ToList();
        Shot Last(int tile, int turn)
        {
            var shot = Without(put, false, false);
            shot.Rivers[3][^1] = shot.Rivers[3][^1] with { Tile = tile };
            shot.Turn = turn;
            return shot;
        }
        // 두 그림을 섞어서, 딴 패로 읽히고 진짜 패는 그다음으로 그래 보이는 그림
        var at = put.Rivers[3][^1].At;
        (int Tile, int Wrong, double Share) Find()
        {
            foreach (int tile in pairs)
                foreach (int wrong in others)
                {
                    var (right, left) = (Draw(Last(tile, 3)), Draw(Last(wrong, 3)));
                    for (double share = 0.6; share > 0.1; share -= 0.02)
                    {
                        var odds = new Eyes().Odds(Mixed(right, left, share), Place, at);
                        var likely = Enumerable.Range(0, odds.Length).OrderByDescending(i => odds[i]).Take(2);
                        if (likely.SequenceEqual(new[] { wrong, tile }) && odds[tile] is > 0.1f and < 0.4f) return (tile, wrong, share);
                    }
                }
            throw new InvalidOperationException("그런 그림이 없음");
        }
        var (real, misread, much) = Find();
        Frame Unclear(int turn) => Mixed(Draw(Last(real, turn)), Draw(Last(misread, turn)), much);

        var (still, waiting) = (Draw(before), Unclear(3));
        var show = new Show();
        show.For(1, still);
        Assert.All(show.For(0.9, waiting), l => Assert.Null(l.Seen.Spot));
        var looks = show.For(1, waiting);
        Assert.Equal((3, real), (looks[^1].Seen.Spot!.Ask.From, looks[^1].Seen.Spot!.Ask.Tile));
        Assert.All(show.For(2, waiting), l => Assert.Equal(real, l.Seen.Spot!.Ask.Tile));
        // 불이 나에게 넘어옴: 아무도 못 부르는 패였음
        show = new Show();
        show.For(1, still);
        Assert.All(show.For(2, Unclear(0)), l => Assert.Null(l.Seen.Spot));
        Assert.Equal(misread, show.Watcher.Follower.River(3)[^1].Tile);
        // 또렷한 패: 다른 사람이 부를지 고르는 중
        show = new Show();
        show.For(1, still);
        Assert.All(show.For(2, Draw(Last(misread, 3))), l => Assert.Null(l.Seen.Spot));
        Assert.Equal(misread, show.Watcher.Follower.River(3)[^1].Tile);
    }

    private static Frame Mixed(Frame a, Frame b, double share)
    {
        var mixed = new Frame(a.Width, a.Height);
        for (int i = 0; i < mixed.Data.Length; i++) mixed.Data[i] = (byte)(a.Data[i] * share + b.Data[i] * (1 - share) + 0.5);
        return mixed;
    }

    // [다시 읽기]: 자리도 기억도 버리고 지금 보이는 대로. 같은 국이면 국 수는 그대로고, 그사이 다음 국이 됐으면 하나 늘어남
    [Fact]
    public void ReadsAgainFromScratch()
    {
        var (_, _, mine) = Scenes();
        var show = new Show();
        var frame = Draw(mine);
        show.For(2, frame);
        show.Watcher.Refresh();
        Assert.Null(show.Watcher.Fit);
        var looks = show.For(1.5, frame);
        Assert.Equal(0, looks[0].At);                       // 쉬는 때였어도 바로
        Assert.True(When(looks, mine) < 0.6, $"{When(looks, mine)}초 걸림");
        Assert.NotNull(looks[^1].Seen.Spot);
        Assert.Equal(1, show.Watcher.Follower.Rounds);
        // 공유 화면이 창 안에서 다른 데로 갔음
        var small = new Fit(560, 600, 330);
        show.Watcher.Refresh();
        Assert.True(When(show.For(1.5, Draw(mine, small)), mine) < 0.6);
        Assert.InRange(show.Watcher.Fit!.Value.Scale, 555, 565);
        Assert.Equal(1, show.Watcher.Follower.Rounds);
        // 다음 국
        var (_, _, next) = Scenes(40, 3);
        show.Watcher.Refresh();
        Assert.True(When(show.For(1.5, Draw(next)), next) < 0.6);
        Assert.Equal(2, show.Watcher.Follower.Rounds);
    }

    // 잘못 기억한 채로 굳었을 때 (버림패 하나를 딴 패로 오래 봐 옴)
    [Fact]
    public void ForgetsWhatItRememberedWrong()
    {
        var (_, _, mine) = Scenes();
        var wrong = Without(mine, false, false);
        wrong.Rivers[1][2] = wrong.Rivers[1][2] with { Tile = wrong.Rivers[1][2].Tile == 12 ? 25 : 12 };
        var show = new Show();
        show.For(4, Draw(wrong));
        var right = Draw(mine);
        show.For(0.2, right);
        show.Watcher.Refresh();
        Assert.True(When(show.For(1.5, right), mine) < 0.6);
    }

    // 이어진 시간을 세는 것: 1/3초마다 보면 예전의 횟수와 같고, 자주 봐도 시간만큼만 늘어남
    [Fact]
    public void CountsTimeNotLooks()
    {
        var slow = new Beat();
        var hits = new List<int>();
        for (int i = 1; i <= 12; i++)
        {
            slow.Go(1);
            Assert.Equal(i, slow.Now);
            if (slow.At(3) || slow.Every(5)) hits.Add(i);
        }
        Assert.Equal(new[] { 3, 5, 10 }, hits);
        var fast = new Beat();
        int third = 0, times = 0;
        for (int i = 1; i <= 40; i++)
        {
            fast.Go(0.25);
            if (!fast.At(3)) continue;
            (third, times) = (i, times + 1);
        }
        Assert.Equal((9, 1), (third, times));               // 처음이 1, 그 뒤로 여덟 번에 2
        fast.Stop();
        Assert.Equal(0, fast.Now);
        fast.Go(0.25);
        Assert.True(fast.At(1));
    }
}
