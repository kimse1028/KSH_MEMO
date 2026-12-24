using KshMahjong.Core.Screen;

namespace KSHMahjong.Tests;

// 화면이 잠깐씩 가려지거나 한두 칸을 못 읽어도 이어서 읽는지 (v3.9.3, "잘 하다가 갑자기 중간에 화면 못 읽음")
//  원래는 버림패 한 칸만 못 읽어도 판을 통째로 버렸고, 메뉴나 결과 화면이 덮이면 새 국으로 셌고, 잘못 맞춘 칸은 끝까지 그대로였음
public class ScreenGapTests
{
    private static readonly Painter Painter = new(id => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Tiles", id + ".png")));
    private static Pt Dora(double tall) => new(-0.87 + 0.01 * tall, -0.445 - 0.155 * tall);
    private static Shot ShotOf(Round r, double tall = 0) => Painter.ShotOf(r, Dora(tall), tall);

    private static string Seen(GameView v) => string.Join("/", v.Rivers.Select(r => string.Join(" ", r.Where(t => !t.Called).Select(t => t.Tile))))
        + " | 울려 나감 " + string.Join("/", v.Rivers.Select(r => string.Join(" ", r.Where(t => t.Called).Select(t => t.Tile).Order())))
        + " | " + string.Join("/", v.Melds.Select(m => string.Join(" ", m.Select(x => $"{x.Type}{x.Kind}<{x.From}"))))
        + " | 손 " + string.Join(" ", v.Hand.Order()) + " | 도라 " + string.Join(" ", v.DoraIndicators) + " | 리치 " + string.Join(" ", v.Riichi)
        + $" | 남은 {v.WallLeft} 바람 {v.SeatWind} 순 {v.Turn} 국 {v.RoundIndex}";

    private static Shot Copy(Shot t)
    {
        var c = new Shot { Dealer = t.Dealer, Turn = t.Turn, Drawn = t.Drawn, Sticks = t.Sticks, Honba = t.Honba, RoundWind = t.RoundWind, RoundNumber = t.RoundNumber };
        c.Hand.AddRange(t.Hand);
        c.Dora.AddRange(t.Dora);
        for (int s = 0; s < 4; s++)
        {
            c.Scores[s] = t.Scores[s];
            c.Rivers[s].AddRange(t.Rivers[s]);
            c.Melds[s].AddRange(t.Melds[s]);
            (c.Ends[s], c.Blurred[s]) = (t.Ends[s], t.Blurred[s]);
        }
        return c;
    }

    // 읽은 장면을 일부러 망가뜨림: 손가락, 못 읽은 칸, 잘못 읽은 칸, 메뉴, 결과 화면
    private static void Spoil(Shot shot, Random random, int how)
    {
        var tiles = shot.Rivers.SelectMany((r, s) => r.Select((_, i) => (s, i))).ToArray();
        if (how == 0)
        {
            int i = random.Next(shot.Hand.Count);
            shot.Hand[i] = shot.Hand[i] with { Tile = -1, Sure = 0 };
            shot.HandSeen = shot.Hand.Count - 1;
        }
        else if (how is 1 or 2 && tiles.Length > 0)
        {
            var (s, i) = tiles[random.Next(tiles.Length)];
            shot.Rivers[s][i] = shot.Rivers[s][i] with { Tile = how == 1 ? -1 : random.Next(37), Sure = 0.6 };
        }
        else if (how == 3)
        {
            for (int s = 0; s < 4; s++)
            {
                int left = random.Next(shot.Rivers[s].Count + 1);
                shot.Rivers[s].RemoveRange(left, shot.Rivers[s].Count - left);
                if (s > 0) shot.Melds[s].Clear();
                (shot.Ends[s], shot.Blurred[s]) = (0.3, true);
            }
        }
        else if (how == 4)
        {
            shot.Hand.Clear();
            shot.Dora.Clear();
            for (int s = 0; s < 4; s++) { shot.Rivers[s].Clear(); shot.Melds[s].Clear(); }
            shot.HandSeen = 0;
            shot.Problem = "손패가 안 보임";
        }
    }

    [Fact]
    public void RemembersTheBoardThroughGaps()
    {
        int asks = 0, wrong = 0, blocked = 0;
        var notes = new List<string>();
        for (int seed = 0; seed < 24; seed++)
        {
            var random = new Random(seed);
            var match = new Match(seed, true);
            var bot = new Bot();
            var steady = new Steady();
            var follower = new Follower();
            int rounds = 0;
            string before = "";
            do
            {
                rounds++;
                var r = match.Current;
                foreach (var step in r.Play())
                {
                    if (step is not Ask ask) continue;
                    var truth = ShotOf(r);
                    // 내 차례엔 여러 번 보고, 끝의 넉 장은 깨끗함. 남의 차례는 금방 지나감
                    int looks = ask.Seat == 0 ? random.Next(4, 10) : random.Next(1, 4), how = random.Next(10);
                    for (int i = 0; i < looks; i++)
                    {
                        var raw = Copy(truth);
                        if (how < 5 && (ask.Seat != 0 || i < looks - 4)) Spoil(raw, random, how);
                        var shot = steady.Merge(raw);
                        bool still = shot.Ok && shot.Key == before;
                        before = shot.Ok ? shot.Key : "";
                        if (!still) continue;
                        steady.Confirm(shot);
                        follower.Feed(shot);
                    }
                    if (ask.Seat == 0)
                    {
                        asks++;
                        if (before == "") blocked++;
                        string want = Seen(r.View(0)), got = follower.View is { } v ? Seen(v) : "없음";
                        if (want != got && wrong++ < 5) notes.Add($"{seed} {rounds}번째 국 ({how})\n 진짜 {want}\n 읽음 {got}");
                    }
                    ask.Answer = bot.Choose(r.View(ask.Seat), ask);
                }
            } while (match.Next());
            Assert.True(rounds == follower.Rounds, $"판 {seed}: {rounds}국을 {follower.Rounds}국으로 셈");
        }
        // 다른 것: 가려진 사이에 리치 선언패가 울려 나가면 다음 패를 버릴 때까지 리치인 줄 모름
        Assert.True(asks > 3000 && blocked == 0 && wrong <= asks * 0.003, $"{asks}자리 중 막힘 {blocked}, 다름 {wrong}\n" + string.Join("\n", notes));
    }

    // 메뉴에 가려진 사이에 버렸거나 버리자마자 울려 나간 패를 아직 손에 든 것으로 보지 않음
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void KnowsWhatIDiscardedBehindAMenu(bool called)
    {
        var mine = ShotOf(Until(11, r => r.RiverOf(0).Count == 4));
        int put = mine.Drawn!.Tile;
        var after = Copy(mine);
        (after.Drawn, after.Turn) = (null, 0);
        var steady = new Steady();
        Shot See(Shot raw)
        {
            var shot = steady.Merge(Copy(raw));
            Assert.True(shot.Ok, shot.Problem);
            return shot;
        }
        void Twice(Shot raw)
        {
            string first = See(raw).Key;
            var again = See(raw);
            if (again.Key == first) steady.Confirm(again);
        }
        Twice(mine);
        if (called)
        {
            // 상가가 내 버림패를 퐁
            var pon = new Meld(MeldKind.Pon, new[] { put, put, put }, put, 1);
            after.Melds[3].Add(new(pon, pon.Tiles.Select(t => new Seen(t, 1, default)).ToArray()));
        }
        else
        {
            after.Rivers[0].Add(new(put, 1, default));
            See(after);
            var hidden = Copy(after);
            hidden.Rivers[0].RemoveRange(1, hidden.Rivers[0].Count - 1);
            hidden.Ends[0] = 0.3;
            Twice(hidden);
        }
        See(after);
        var seen = See(after);
        Assert.Null(seen.Drawn);
        Assert.Equal(after.Key, seen.Key);
    }

    // ================= 그림으로 =================
    private static string Seen(Shot s) => string.Join(" ", s.Hand.Select(t => t.Tile)) + " +" + s.Drawn?.Tile
        + " | " + string.Join("/", s.Rivers.Select(r => string.Join(" ", r.Select(t => t.Tile + (t.Side ? "'" : "")))))
        + " | " + string.Join("/", s.Melds.Select(m => string.Join(" ", m.Select(x => $"{x.Meld.Type}{x.Meld.Kind}<{x.Meld.From}"))))
        + " | " + string.Join(" ", s.Dora.Select(t => t.Tile));

    // stop 이 참이 되는 내 차례까지 둔 판
    private static Round Until(int seed, Func<Round, bool> stop)
    {
        var r = new Match(seed, false).Current;
        var bot = new Bot();
        foreach (var step in r.Play())
        {
            if (step is not Ask ask) continue;
            if (ask.Seat == 0 && ask.MyTurn && stop(r)) return r;
            ask.Answer = bot.Choose(r.View(ask.Seat), ask);
        }
        throw new InvalidOperationException($"판 {seed} 에 그런 자리가 없음");
    }

    // 화면 위에 네모를 덮음 (게임 좌표). dark = 0~1 로 비침
    private static Frame Cover(Frame f, Fit fit, double x, double y, double w, double h, byte shade, double solid = 1)
    {
        var c = new Frame(f.Width, f.Height, (byte[])f.Data.Clone());
        Pt a = fit.At(new(x, y)), b = fit.At(new(x + w, y + h));
        for (int j = Math.Max(0, (int)a.Y); j < Math.Min(f.Height, (int)b.Y); j++)
            for (int i = Math.Max(0, (int)a.X); i < Math.Min(f.Width, (int)b.X); i++)
                for (int k = 0, p = (j * f.Width + i) * 4; k < 3; k++) c.Data[p + k] = (byte)(c.Data[p + k] * (1 - solid) + shade * solid);
        return c;
    }

    // 패 한 장에 색을 입힘 (작혼은 누른 패와 같은 패를 파랗게, 뽑자마자 버린 패를 어둡게 함)
    private static void Tint(Frame f, Fit fit, Quad q, double blue, double green, double red)
    {
        var p = new[] { fit.At(q.A), fit.At(q.B), fit.At(q.C), fit.At(q.D) };
        for (int y = (int)p.Min(v => v.Y); y <= p.Max(v => v.Y); y++)
            for (int x = (int)p.Min(v => v.X); x <= p.Max(v => v.X); x++)
            {
                var turns = Enumerable.Range(0, 4).Select(i => (p[(i + 1) % 4].X - p[i].X) * (y - p[i].Y) - (p[(i + 1) % 4].Y - p[i].Y) * (x - p[i].X)).ToArray();
                if (turns.Any(t => t > 0) && turns.Any(t => t < 0)) continue;
                int at = (y * f.Width + x) * 4;
                (f.Data[at], f.Data[at + 1], f.Data[at + 2]) = ((byte)(f.Data[at] * blue), (byte)(f.Data[at + 1] * green), (byte)(f.Data[at + 2] * red));
            }
    }

    // 백은 무늬가 없어서 색이 입혀지면 "패가 없음" 으로 읽혔고, 그 한 칸 때문에 훈수가 통째로 끊겼음
    [Theory]
    [InlineData(0.976, 0.827, 0.615)]           // 같은 패 강조 (파랑)
    [InlineData(0.5, 0.5, 0.5)]                 // 쯔모기리 (어둡게)
    [InlineData(0.6, 0.92, 1)]
    public void ReadsTintedTiles(double blue, double green, double red)
    {
        var fit = new Fit(700, 660, 482, 1);
        int whites = 0;
        foreach (int seed in new[] { 1, 3, 5, 8 })
        {
            var truth = ShotOf(Until(seed, r => r.RiverOf(0).Count >= 8), 1);
            whites += truth.Rivers.Sum(r => r.Count(t => t.Tile == Tiles.White));
            var frame = Painter.Draw(truth, Dora(1), 1320, 964, fit);
            foreach (var t in truth.Rivers.SelectMany(r => r)) Tint(frame, fit, t.At, blue, green, red);
            var got = new Reader(new Eyes()).Read(frame, fit);
            Assert.True(got.Ok, got.Problem);
            Assert.Equal(Seen(truth), Seen(got));
        }
        Assert.True(whites >= 3, $"백 {whites}장");
    }

    // 못 읽은 버림패 한 칸은 "모름" 으로 두고 나머지는 그대로 읽음
    [Fact]
    public void OneHiddenTileDoesNotStopTheRest()
    {
        var fit = new Fit(700, 660, 372);
        var truth = ShotOf(Until(3, r => r.RiverOf(0).Count == 9));
        var hidden = truth.Rivers[0][2].At;
        var frame = Painter.Draw(truth, Dora(0), 1320, 744, fit);
        double wide = (hidden.C.X - hidden.A.X) / 4, high = (hidden.C.Y - hidden.A.Y) / 4;
        for (int i = 0; i < 16; i++) frame = Cover(frame, fit, hidden.A.X + i % 4 * wide, hidden.A.Y + i / 4 * high, wide, high, (byte)((i + i / 4) % 2 == 0 ? 30 : 210));
        var got = new Reader(new Eyes()).Read(frame, fit);
        Assert.True(got.Ok, got.Problem);
        Assert.Equal(-1, got.Rivers[0][2].Tile);
        truth.Rivers[0][2] = truth.Rivers[0][2] with { Tile = -1 };
        Assert.Equal(Seen(truth), Seen(got));
    }

    // 메뉴가 판을 덮어도, 어두운 결과 화면이 떠도 국 수는 그대로고, 돌아오면 바로 이어짐. 진짜 새 국은 새 국으로
    [Fact]
    public void MenusAndResultScreensAreNotNewRounds()
    {
        var fit = new Fit(560, 760, 540, 1);
        var here = Until(3, r => r.RiverOf(0).Count == 9);
        var truth = ShotOf(here, 1);
        var board = Painter.Draw(truth, Dora(1), 1520, 1080, fit);
        var menu = Cover(board, fit, -0.5, -0.4, 1, 0.65, 50);
        var result = Cover(Cover(board, fit, -1, -1, 2, 2, 14), fit, -0.6, -0.4, 1.2, 0.8, 44);
        var watcher = new Watcher(new Eyes());

        Watched Until3(Frame f) { Watched w = null!; for (int i = 0; i < 3; i++) w = watcher.Look(f); return w; }
        for (int i = 0; i < 3; i++) watcher.Look(board);
        var before = Until3(board);
        Assert.Equal(WatchState.Reading, before.State);
        string want = Seen(here.View(0));
        Assert.Equal(want, Seen(before.View!));

        // 메뉴: 손패는 보이니 훈수가 이어짐. 가려진 버림패는 아까 본 그대로
        for (int i = 0; i < 8; i++)
        {
            var seen = watcher.Look(menu);
            Assert.Equal(WatchState.Reading, seen.State);
            Assert.Equal(want, Seen(seen.View!));
        }
        // 결과 화면: 멈추지만 판이 통째로 가려졌다고 알려 줌
        Watched dark = null!;
        for (int i = 0; i < 16; i++) dark = watcher.Look(result);
        Assert.NotEqual(WatchState.Reading, dark.State);
        Assert.True(dark.Covered);
        // 덜 어두워서 손패가 비쳐 보여도 새 국으로 세지 않음
        var dim = Cover(Cover(board, fit, -1, -1, 2, 2, 14, 0.7), fit, -0.6, -0.4, 1.2, 0.8, 44);
        for (int i = 0; i < 10; i++) watcher.Look(dim);
        var back = Until3(board);
        Assert.Equal((WatchState.Reading, 1), (back.State, watcher.Follower.Rounds));
        Assert.Equal(want, Seen(back.View!));

        var next = Until(4, r => r.RiverOf(0).Count == 1);
        var dealt = Until3(Painter.Draw(ShotOf(next, 1), Dora(1), 1520, 1080, fit));
        for (int i = 0; i < 3 && dealt.State != WatchState.Reading; i++) dealt = watcher.Look(Painter.Draw(ShotOf(next, 1), Dora(1), 1520, 1080, fit));
        Assert.Equal((WatchState.Reading, 2), (dealt.State, watcher.Follower.Rounds));
        Assert.Equal(next.View(0).Hand.Order(), dealt.View!.Hand.Order());
    }

    // 줄의 첫 패가 날아오는 중에 찍히면 칸을 엉뚱한 데로 맞춤 -> 놓인 다음에 스스로 다시 맞춤
    //  원래(v3.9.2): 패가 석 장 될 때까지 다시 안 봤고, 석 장으로 잘못 맞으면 앱을 다시 켤 때까지 그대로였음
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AimsAgainAfterATileInFlight(int seat)
    {
        var fit = new Fit(700, 660, 482, 1);
        var truth = ShotOf(Until(6, r => r.RiverOf(0).Count == 1), 1);
        Assert.NotEmpty(truth.Rivers[seat]);
        var flying = Copy(truth);
        flying.Rivers[seat].RemoveRange(1, flying.Rivers[seat].Count - 1);
        flying.Rivers[seat][0] = flying.Rivers[seat][0] with { At = flying.Rivers[seat][0].At.Move(0.013, -0.011) };
        var reader = new Reader(new Eyes());
        var before = Painter.Draw(flying, Dora(1), 1320, 964, fit);
        for (int i = 0; i < 4; i++) reader.Read(before, fit);
        var after = Painter.Draw(truth, Dora(1), 1320, 964, fit);
        Shot got = null!;
        for (int i = 0; i < 7; i++) got = reader.Read(after, fit);
        Assert.Equal(Seen(truth), Seen(got));
    }

    // 디스코드 안에서 공유 화면 자리가 바뀜 (채팅 칸을 열거나 크게 보기를 누름). 창 크기는 그대로
    [Fact]
    public void FollowsTheScreenInsideTheWindow()
    {
        var here = Until(3, r => r.RiverOf(0).Count == 9);
        Fit big = new(560, 760, 540, 1), small = new(420, 480, 500, 1);
        var watcher = new Watcher(new Eyes());
        foreach (var fit in new[] { big, small, big })
        {
            var frame = Painter.Draw(ShotOf(here, 1), Dora(1), 1520, 1120, fit);
            Watched seen = null!;
            for (int i = 0; i < 8; i++) seen = watcher.Look(frame);
            Assert.Equal((WatchState.Reading, 1), (seen.State, watcher.Follower.Rounds));
            Assert.Equal(Seen(here.View(0)), Seen(seen.View!));
        }
    }

    // 한 장뿐이던 버림패가 사라짐 (잘못 봤거나 울려 나감). 원래(v3.9.2): 예외가 나서 다음 패가 놓일 때까지 "못 찾음" 이었음
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SurvivesTheOnlyTileVanishing(bool counted)
    {
        var r = new Match(6, false).Current;
        var bot = new Bot();
        Shot? shot = null;
        foreach (var step in r.Play())
        {
            if (step is not Ask ask) continue;
            int from = Enumerable.Range(1, 3).FirstOrDefault(s => r.RiverOf(s).Count == 1, -1);
            if (from > 0 && r.RiverOf(0).Count == 0 && ask.Seat != 0) { shot = ShotOf(r); break; }
            ask.Answer = bot.Choose(r.View(ask.Seat), ask);
        }
        var follower = new Follower();
        if (counted) shot!.Round = 1;
        follower.Feed(shot!);
        var gone = Copy(shot!);
        gone.Round = shot!.Round;
        foreach (var river in gone.Rivers) river.Clear();
        Assert.Null(Record.Exception(() => follower.Feed(gone)));
        Assert.Null(Record.Exception(() => follower.Feed(shot)));
        Assert.Equal(1, follower.Rounds);
    }

    // 밋밋한 빈칸을 한 번 가르쳤다고 다른 빈칸까지 그 패로 읽히면 안 됨
    [Fact]
    public void TeachingAPlainPatchDoesNotSpread()
    {
        var fit = new Fit(700, 660, 372);
        var truth = ShotOf(Until(3, r => r.RiverOf(0).Count == 3));
        var frame = Painter.Draw(truth, Dora(0), 1320, 744, fit);
        var eyes = new Eyes();
        eyes.Teach(Eyes.Lesson(frame, fit, fit.View.River(1, 2, 0, false), Tiles.White));
        var got = new Reader(eyes).Read(frame, fit);
        Assert.Equal(Seen(truth), Seen(got));
    }

    // 눌러서 고친 버림패는 이 국 내내 그대로 (무늬가 없는 칸이라 모양으로는 못 외워도)
    [Fact]
    public void KeepsWhatThePersonSaid()
    {
        var fit = new Fit(700, 660, 372);
        var truth = ShotOf(Until(3, r => r.RiverOf(0).Count == 9));
        var frame = Painter.Draw(truth, Dora(0), 1320, 744, fit);
        var watcher = new Watcher(new Eyes());
        Watched seen = null!;
        for (int i = 0; i < 5; i++) seen = watcher.Look(frame);
        Assert.Equal(WatchState.Reading, seen.State);
        var tile = seen.Shot!.Rivers[0][1];
        int other = tile.Tile == 12 ? 13 : 12;
        watcher.Correct(frame, tile.At, other);
        for (int i = 0; i < 12; i++) seen = watcher.Look(frame);
        Assert.Equal((WatchState.Reading, other), (seen.State, seen.Shot!.Rivers[0][1].Tile));
        Assert.Equal(other, watcher.Follower.River(0)[1].Tile);
        Assert.Equal(1, watcher.Follower.Rounds);
    }

    // 카메라가 재 놓은 것과 1% 쯤 다른 기기: 손패와 도라는 화면에, 버림패와 운 패는 판에 따로 맞춤
    //  원래(v3.9.2): 판의 선에 맞추면 손패가 어긋나서 "못 찾음" 이거나, 멀리 놓인 셋째 운 패를 놓쳤음
    [Theory]
    [InlineData(16, 0.004, 0.3, -0.2)]
    [InlineData(201, -0.005, 0.4, -0.4)]
    [InlineData(60, -0.004, -0.3, 0.2)]
    public void ReadsATableSeenFromAnotherAngle(int seed, double turn, double y, double z)
    {
        double odd = Camera.Odd(1, turn, y, z);
        var here = Until(seed, r => r.View(0).Melds.Skip(1).Any(m => m.Count == 3));
        var truth = Painter.ShotOf(here, Dora(1), odd);
        var frame = Painter.Draw(truth, Dora(1), 1192, 894, Fit.Fill(0, 0, 1192, 894) with { Tall = odd });
        var watcher = new Watcher(new Eyes());
        Watched seen = null!;
        for (int i = 0; i < 8; i++) seen = watcher.Look(frame);
        Assert.Equal(WatchState.Reading, seen.State);
        Assert.Equal(Seen(truth), Seen(seen.Shot!));
    }

    // 손가락에 반쯤 가린 손패를 어림으로 읽지 않음: 처음 보는 손패면 치울 때까지 기다리고, 아는 손패면 그대로 이어짐
    [Fact]
    public void WaitsForAHalfHiddenTile()
    {
        var fit = new Fit(760, 830, 424);
        var truth = ShotOf(Until(11, _ => true));
        var open = Painter.Draw(truth, Dora(0), 1600, 900, fit);
        foreach (var (i, part) in new[] { (0, 0.45), (8, 0.8), (13, 0.45), (13, 0.8) })
        {
            var at = fit.View.Hand(i, i == 13);
            double wide = (at.B.X - at.A.X) * part;
            var hidden = Cover(open, fit, at.Center.X - wide / 2, at.A.Y + 0.03, wide, 0.2, 150);
            var watcher = new Watcher(new Eyes());
            Watched seen = null!;
            for (int k = 0; k < 4; k++)
            {
                seen = watcher.Look(hidden);
                if (seen.State == WatchState.Reading && part < 0.5) Assert.Equal(Seen(truth), Seen(seen.Shot!));
            }
            // 가려진 채로 처음 찾으면 자리가 조금 어긋나기도 함 -> 치우고 3초 안에 바로잡힘
            for (int k = 0; k < (part < 0.5 ? 3 : 9); k++) seen = watcher.Look(open);
            Assert.Equal((WatchState.Reading, Seen(truth)), (seen.State, Seen(seen.Shot!)));
            for (int k = 0; k < 3; k++) seen = watcher.Look(hidden);
            Assert.Equal((WatchState.Reading, Seen(truth)), (seen.State, Seen(seen.Shot!)));
            Assert.Equal(1, watcher.Follower.Rounds);
        }
    }

    // 저장한 그림 안에 읽은 상태가 글로 들어감
    [Fact]
    public void PicturesCarryANote()
    {
        var frame = new Frame(20, 10);
        var plain = frame.Png();
        var noted = frame.Png("손패 1m 2m ? | 도라 5z");
        Assert.True(noted.Length > plain.Length);
        Assert.True(noted.AsSpan().IndexOf(System.Text.Encoding.UTF8.GetBytes("손패 1m 2m ? | 도라 5z")) > 0);
        Assert.Equal(plain[^12..], noted[^12..]);
    }
}
