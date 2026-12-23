namespace KSHMahjong.Tests;

public class DangerTests
{
    private static IReadOnlyList<RiverTile> R(string s, int riichi = -1) => Tiles.Parse(s).Select((t, i) => new RiverTile(t, i == riichi)).ToArray();

    private static HandView Table(string hand, string threat, int riichiAt, string right = "", string left = "", string mine = "") => new()
    {
        Hand = Tiles.Parse(hand), Turn = 9, SeatWind = Tiles.South, DoraIndicators = Tiles.Parse("3z"),
        Rivers = new[] { R(mine), R(right), R(threat, riichiAt), R(left) },
    };

    [Fact]
    public void OrderOfDanger()
    {
        // 대면이 4만을 버리고 리치: 4만 현물, 1만 스지, 북은 2장 보임
        var v = Table("1457m258p369s1144z", "9p1z4m8s2z", 4, right: "4z9m", left: "9p");
        var m = new DangerMap(v, 2);
        int K(string s) => Tiles.Parse(s)[0];
        Assert.Equal(0, m.Rate(K("4m")));
        Assert.True(m.Rate(K("4z")) < m.Rate(K("1m")) + 0.01);
        Assert.True(m.Rate(K("1m")) < m.Rate(K("9s")));       // 스지 < 무스지 끝패
        Assert.True(m.Rate(K("9s")) < m.Rate(K("5p")));       // 끝패 < 가운데
        Assert.Equal(DangerMap.Suji.Full, m.SujiOf(K("7m")));
        Assert.Equal(DangerMap.Suji.None, m.SujiOf(K("5p")));
    }

    [Fact]
    public void TilesPassedAfterRiichiAreSafe()
    {
        // 나 남, 하가 서, 대면 북, 상가 동(오야). 대면이 3번째에 리치 -> 그 순에 뒤에 버리는 사람은 없음, 다음 순부터 안전
        var v = Table("123456789m12345p", "1z2z3z", 2, right: "9s9s8s7s", left: "1s1s6s5p", mine: "4z4z4z9p");
        var safe = DangerMap.SafeTiles(v, 2);
        Assert.Contains(Tiles.Parse("7s")[0], safe);          // 리치 다음 순
        Assert.Contains(Tiles.Parse("5p")[0], safe);
        Assert.Contains(Tiles.Parse("9p")[0], safe);
        Assert.DoesNotContain(Tiles.Parse("8s")[0], safe);    // 같은 순이지만 리치보다 먼저
        Assert.DoesNotContain(Tiles.Parse("6s")[0], safe);
    }

    [Fact]
    public void WallBlocksTheRunWaits()
    {
        // 8삭 네 장이 다 보이면 9삭은 양면으로 안 걸림
        var v = Table("8889s123m456p1122z", "1z2z3z", 2, right: "8s");
        var m = new DangerMap(v, 2);
        int nine = Tiles.Parse("9s")[0];
        Assert.True(m.Walled(nine));
        Assert.True(m.Rate(nine) < 0.02);
    }

    // 연습 판 2천 판에서 "이 패가 정말 상대 대기였는지" 와 계산을 맞춤.
    // 그리고 상위권 실전 통계(책 "수치화 공방 판단"에 실린 값)의 크기: 무스지 456 은 5~8줄 지나갔을 때 10~15%, 무스지 28 은 9~12줄에 10~15%
    [Fact]
    public void RatesMatchPlayedGames()
    {
        var sum = new Dictionary<string, (double Model, int Hit, int N)>();
        var gate = new object();
        Parallel.For(0, 2000, seed =>
        {
            var game = new SelfPlay(seed);
            var local = new List<(string, double, bool)>();
            game.OnDiscard = (p, view, _, _) =>
            {
                for (int i = 1; i < 4; i++)
                {
                    if (view.RiichiIndex(i) < 0) continue;
                    var m = new DangerMap(view, i);
                    ulong waits = game.WaitsOf((p + i) % 4);
                    foreach (int k in view.Hand.Select(Tiles.Kind).Distinct())
                        local.Add((Class(m, k), m.Rate(k), (waits >> k & 1) != 0));
                }
            };
            game.Play();
            lock (gate)
                foreach (var (c, r, hit) in local) { var x = sum.GetValueOrDefault(c); sum[c] = (x.Model + r, x.Hit + (hit ? 1 : 0), x.N + 1); }
        });
        double Model(string c) => sum[c].Model / sum[c].N;
        double Real(string c) => (double)sum[c].Hit / sum[c].N;
        Assert.Equal(0, sum["현물"].Hit);
        foreach (var c in sum.Keys.Where(c => sum[c].N > 5000)) Assert.True(Math.Abs(Model(c) - Real(c)) < 0.025, $"{c}: 계산 {Model(c):P1} 연습 판 {Real(c):P1}");
        Assert.True(Model("무스지456") > Model("무스지37") && Model("무스지37") > Model("무스지28") && Model("무스지28") > Model("무스지19"));
        Assert.True(Model("스지19") < Model("스지28") && Model("스지28") < Model("무스지28"));
        Assert.InRange(Model("무스지456"), 0.10, 0.15);
    }

    private static string Class(DangerMap m, int k)
    {
        if (m.IsSafe(k)) return "현물";
        if (Tiles.IsHonor(k)) return "자패" + m.Unseen(k);
        string t = Tiles.Number(k) switch { 1 or 9 => "19", 2 or 8 => "28", 3 or 7 => "37", _ => "456" };
        return (m.SujiOf(k) switch { DangerMap.Suji.Full => "스지", DangerMap.Suji.Half => "반스지", _ => "무스지" }) + t;
    }
}
