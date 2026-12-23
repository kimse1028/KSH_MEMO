namespace KSHMahjong.Tests;

// 대국 규칙: 짜 놓은 산으로 한 가지씩, 그리고 아무렇게나 두는 판 수천 개로 점수·패 수가 맞는지
public class RoundTests
{
    private static int Id(string t) => Tiles.Parse(t)[0];
    private static readonly int[] Even = { 25000, 25000, 25000, 25000 };

    // 네 사람 손패와 뽑는 차례를 정한 산 (나머지는 남은 패로 채움). dealer = 0
    private static int[] Wall(string[] hands, string draws, string dora = "", string rinshan = "")
    {
        var left = new List<int>();
        for (int k = 0; k < 34; k++) for (int i = 0; i < 4; i++) left.Add(i == 0 && Tiles.RedOf(k) is >= 0 and var r ? r : k);
        var wall = Enumerable.Repeat(-1, 136).ToArray();
        int Take(int id)
        {
            if (!left.Remove(id)) throw new ArgumentException("패가 모자람 " + Tiles.Name(id));
            return id;
        }
        void Put(int at, string text) { foreach (int id in Tiles.Parse(text)) wall[at++] = Take(id); }
        for (int p = 0; p < 4; p++) Put(p * 13, hands[p]);
        Put(52, draws);
        Put(122, rinshan);
        Put(126, dora);
        // 빈 자리는 정해진 난수로 섞어 채움
        var rest = left.ToArray();
        new Random(1).Shuffle(rest);
        int n = 0;
        for (int i = 0; i < 136; i++) if (wall[i] < 0) wall[i] = rest[n++];
        return wall;
    }

    // 답: 판을 보고 고름. 못 정하면 쯔모기리 / 넘기기
    private static (Round Round, List<Step> Steps) Run(int[] wall, Func<Round, Ask, Act?> pick, int[]? scores = null, int dealer = 0, int round = 0, int honba = 0, int sticks = 0)
    {
        var r = new Round(0, scores ?? Even, round, 7, dealer, honba, sticks, wall);
        var steps = new List<Step>();
        foreach (var s in r.Play())
        {
            steps.Add(s);
            if (s is Ask a) a.Answer = pick(r, a) ?? (a.MyTurn ? Default(r, a) : new Act(ActKind.Pass));
        }
        return (r, steps);
    }

    private static Act Default(Round r, Ask a)
    {
        var last = r.HandOf(a.Seat)[^1];
        return a.Acts.Contains(new Act(ActKind.Discard, last)) ? new Act(ActKind.Discard, last) : a.Acts.Last(x => x.Kind == ActKind.Discard);
    }

    // 아무 데도 안 걸리는 흩어진 손
    private const string Junk1 = "147m258p369s1234z", Junk2 = "258m147p258s1234z", Junk3 = "369m369p147s1234z";

    [Fact]
    public void DealerTsumoPaysThirds()
    {
        // 오야가 핑후 텐파이로 시작해 첫 뽑기에 나면 천화라, 둘째 순에 남
        var wall = Wall(new[] { "234m456p67s22p789s", Junk1, Junk2, Junk3 }.Select(h => h).ToArray(), "9m" + "5z5z6z" + "5s", dora: "9p");
        var (r, _) = Run(wall, (_, a) => a.Can(ActKind.Tsumo) ? a.Acts.First(x => x.Kind == ActKind.Tsumo) : null);
        var w = Assert.Single(r.Result!.Wins);
        Assert.Equal(EndKind.Tsumo, r.Result.Kind);
        Assert.Equal(new[] { "멘젠쯔모", "핑후" }, w.Result.Yaku.Select(y => y.Name).Order());
        Assert.Equal(new[] { 2100, -700, -700, -700 }, r.Result.Delta);     // 2판 20부 오야 쯔모 = 700 all
        Assert.True(r.Result.DealerStays);
    }

    [Fact]
    public void RiichiIppatsuRonTakesSticksAndHonba()
    {
        // 오야가 첫 순에 리치 (더블리치), 하가가 바로 쏨. 1본장 + 공탁 1
        var wall = Wall(new[] { "234m456p67s22p789s", "8s" + "147m258p36s1234z", Junk2, Junk3 }, "9m" + "5z", dora: "9p");
        var (r, _) = Run(wall, (g, a) =>
            a.Can(ActKind.Riichi) ? new Act(ActKind.Riichi, Id("9m")) :
            a.Can(ActKind.Ron) ? a.Acts.First(x => x.Kind == ActKind.Ron) :
            a.Seat == 1 && a.MyTurn ? new Act(ActKind.Discard, Id("8s")) : null, honba: 1, sticks: 1);
        var w = Assert.Single(r.Result!.Wins);
        Assert.Contains(w.Result.Yaku, y => y.Name == "더블리치");
        Assert.Contains(w.Result.Yaku, y => y.Name == "일발");
        Assert.Equal(-(w.Result.Total + 300), r.Result.Delta[1]);
        Assert.Equal(w.Result.Total + 300 + 1000, r.Result.Delta[0]);       // 자기 리치봉 -1000 + 돌려받음 1000 + 공탁 1000
        Assert.Equal(0, r.Sticks);
        Assert.Equal(1, r.Result.Loser);
    }

    [Fact]
    public void SwapCallingIsBanned()
    {
        // 하가가 3·4만으로 2만을 치: 2만과 5만은 바로 못 버림
        var wall = Wall(new[] { Junk1.Replace("147m", "247m"), "3455m" + "258p369s123z", Junk2, Junk3 }, "5z");
        IReadOnlyList<Act>? after = null;
        Run(wall, (g, a) =>
        {
            if (a.Seat == 0 && a.MyTurn && g.RiverOf(0).Count == 0) return new Act(ActKind.Discard, Id("2m"));
            if (a.Seat == 1 && !a.MyTurn && after == null) return a.Acts.First(x => x.Kind == ActKind.Chi && Tiles.Kind(x.A) == Id("3m"));
            if (a.Seat == 1 && a.MyTurn) after ??= a.Acts;
            return null;
        });
        Assert.NotNull(after);
        Assert.DoesNotContain(after, x => Tiles.Kind(x.Tile) == Id("5m"));
        Assert.All(after, x => Assert.Equal(ActKind.Discard, x.Kind));       // 운 바로 뒤엔 깡·쯔모 없음
    }

    [Fact]
    public void OwnDiscardMakesFuriten()
    {
        // 오야: 5·8삭 대기인데 8삭을 자기가 버림 -> 상대가 5삭을 버려도 론 못 함
        var wall = Wall(new[] { "234m456p67s22p789s", "0s" + "147m258p36s1234z", Junk2.Replace("258s", "25s") + "6z", Junk3 }, "8s" + "5z");
        bool offered = false;
        Run(wall, (g, a) =>
        {
            if (a.Seat == 0 && a.Can(ActKind.Ron)) offered = true;
            if (a.Seat == 0 && a.MyTurn && g.RiverOf(0).Count == 0) return new Act(ActKind.Discard, g.HandOf(0)[^1]);
            if (a.Seat == 1 && a.MyTurn && g.RiverOf(1).Count == 0) return new Act(ActKind.Discard, Id("0s"));
            return null;
        });
        Assert.False(offered);
    }

    [Fact]
    public void NineKindsAborts()
    {
        var wall = Wall(new[] { "19m19p19s1234z258m", Junk1, Junk2, Junk3 }, "5p");
        var (r, _) = Run(wall, (_, a) => a.Can(ActKind.NineKinds) ? new Act(ActKind.NineKinds) : null);
        Assert.Equal(EndKind.Abort, r.Result!.Kind);
        Assert.Equal("구종구패", r.Result.Reason);
        Assert.Equal(new int[4], r.Result.Delta);
    }

    [Fact]
    public void FourSameWindsAbort()
    {
        var wall = Wall(new[] { Junk1, Junk2, Junk3, "159m159p159s1234z" }, "5z5z6z6z");
        var (r, _) = Run(wall, (g, a) => a.MyTurn ? new Act(ActKind.Discard, Id("3z")) : null);
        Assert.Equal("사풍연타", r.Result!.Reason);
    }

    [Fact]
    public void ClosedKanShowsDoraAndDrawsFromDeadWall()
    {
        var wall = Wall(new[] { "1111z234m456p67s8p", Junk1.Replace("1234z", "234z") + "9m", Junk2.Replace("1234z", "234z") + "9p", Junk3.Replace("1234z", "234z") + "9s" }, "8p", dora: "3z4z", rinshan: "8s");
        var (r, steps) = Run(wall, (_, a) => a.Acts.FirstOrDefault(x => x.Kind == ActKind.Tsumo) is { Kind: ActKind.Tsumo } t ? t
            : a.Can(ActKind.ClosedKan) ? a.Acts.First(x => x.Kind == ActKind.ClosedKan) : null);
        Assert.Contains(steps, s => s is NewDora { Tile: var t } && t == Id("4z"));      // 도라 표시패 북 -> 동 4장이 도라
        var w = Assert.Single(r.Result!.Wins);
        Assert.Contains(w.Result.Yaku, y => y.Name == "영상개화");
        Assert.Equal(4, w.Result.Yaku.First(y => y.Name == "도라").Han);
        Assert.Contains(w.Result.Yaku, y => y.Name == "장풍 동");
        Assert.Contains(w.Result.Yaku, y => y.Name == "자풍 동");
    }

    [Fact]
    public void AddedKanCanBeRobbed()
    {
        // 하가가 5만을 퐁하고 다음 차례에 네 번째 5만(적)을 뽑아 붙임 -> 대면이 창깡 (4·6만 간짱, 다른 역 없음)
        var wall = Wall(new[] { "517m258p369s1234z", "55m258p369s1234z6z", "46m123p123s789s77z", Junk3 }, "6z" + "5z5z5z" + "0m", dora: "9p");
        var (r, _) = Run(wall, (g, a) =>
        {
            if (a.Seat == 0 && a.MyTurn && g.RiverOf(0).Count == 0) return new Act(ActKind.Discard, Id("5m"));
            if (a.Can(ActKind.Pon)) return a.Seat == 1 ? a.Acts.First(x => x.Kind == ActKind.Pon) : null;
            if (a.Can(ActKind.AddedKan)) return a.Acts.First(x => x.Kind == ActKind.AddedKan);
            if (a.Can(ActKind.Ron)) return a.Acts.First(x => x.Kind == ActKind.Ron);
            return a.MyTurn && a.Seat == 1 ? new Act(ActKind.Discard, g.HandOf(1)[^1]) : null;
        });
        var w = Assert.Single(r.Result!.Wins);
        Assert.Equal(2, w.Seat);
        Assert.Equal(1, r.Result.Loser);
        Assert.Equal(new[] { "도라", "창깡" }, w.Result.Yaku.Select(y => y.Name).Order());    // 역은 창깡뿐, 적5만이 도라 1
    }

    // ---------- 아무렇게나 두기: 규칙 코드가 안 깨지고 점수·패 수가 늘 맞는지 ----------
    [Fact]
    public void RandomPlayKeepsEverythingConsistent()
    {
        var ends = new Dictionary<string, int>();
        var gate = new object();
        Parallel.For(0, 3000, seed =>
        {
            var rng = new Random(seed);
            int honba = rng.Next(3), sticks = rng.Next(3);
            var r = new Round(seed, Even, rng.Next(8), 7, rng.Next(4), honba, sticks);
            foreach (var s in r.Play())
            {
                if (s is not Ask a) { Count(r); continue; }
                // 날 수 있으면 남, 아니면 울기·리치·깡을 자주
                Act pick = a.Acts.FirstOrDefault(x => x.Kind is ActKind.Tsumo or ActKind.Ron);
                if (pick.Kind is not (ActKind.Tsumo or ActKind.Ron))
                {
                    var bold = a.Acts.Where(x => x.Kind is not (ActKind.Discard or ActKind.Pass or ActKind.NineKinds)).ToList();
                    pick = bold.Count > 0 && rng.Next(3) > 0 ? bold[rng.Next(bold.Count)] : a.Acts[rng.Next(a.Acts.Count)];
                }
                Assert.Contains(pick, a.Acts);
                Assert.Equal(pick, Act.From(pick.Code));
                a.Answer = pick;
                Count(r);
            }
            var end = r.Result!;
            Assert.Equal(100000 + sticks * 1000, r.Scores.Sum() + r.Sticks * 1000);
            lock (gate) ends[end.Reason] = ends.GetValueOrDefault(end.Reason) + 1;
        });
        Assert.True(ends.ContainsKey("쯔모") && ends.ContainsKey("론") && ends.ContainsKey("유국"), string.Join(", ", ends));

        // 손패 + 몸통 = 13장(차례면 14장), 같은 패가 네 장을 안 넘음
        static void Count(Round r)
        {
            var seen = new int[34];
            for (int p = 0; p < 4; p++)
            {
                int n = r.HandOf(p).Count + r.MeldsOf(p).Count * 3;
                Assert.InRange(n, 13, 14);
                foreach (int t in r.HandOf(p).Concat(r.MeldsOf(p).SelectMany(m => m.Tiles)).Concat(r.RiverOf(p).Where(t => !t.Called).Select(t => t.Tile))) seen[Tiles.Kind(t)]++;
            }
            foreach (int t in r.DoraIndicators) seen[Tiles.Kind(t)]++;
            Assert.All(seen, n => Assert.InRange(n, 0, 4));
        }
    }
}
