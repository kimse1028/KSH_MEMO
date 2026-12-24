namespace KSHMahjong.Tests;

// "노릴 역": 났을 때 어떤 역이 붙어 있을지. 뻔한 손에서 뻔한 값이 나오는지, 무엇을 진하게 띄울지 고르는 규칙이 맞는지
public class OutlookTests
{
    // 아무도 리치 안 한 이른 순. 손패 13장(몸통을 내놓았으면 그만큼 적게) = 상대 차례
    private static GameView View(string hand, Meld? meld = null, bool riichi = false, string dora = "9s") => new()
    {
        Hand = Tiles.Parse(hand),
        Rivers = Enumerable.Range(0, 4).Select(_ => (IReadOnlyList<RiverTile>)Array.Empty<RiverTile>()).ToArray(),
        Melds = new[] { meld == null ? Array.Empty<Meld>() : new[] { meld }, Array.Empty<Meld>(), Array.Empty<Meld>(), (IReadOnlyList<Meld>)Array.Empty<Meld>() },
        DoraIndicators = Tiles.Parse(dora), Scores = new[] { 25000, 25000, 25000, 25000 }, RoundIndex = 0, LastRound = 7, WallLeft = 56, Turn = 4,
        Riichi = new[] { riichi, false, false, false },
    };

    private static Meld Pon(string tile) => new(MeldKind.Pon, Tiles.Parse(tile + tile + tile), Tiles.Parse(tile)[0], 2);

    [Fact]
    public void CalledDragonIsAlwaysThere()
    {
        var o = Coach.Look(View("234m567p3488s", Pon("7z")), runs: 300);
        Assert.True(o.Clear);
        Assert.InRange(o.WinRate, 0.3, 0.9);
        Assert.Equal(1, o.Rate("역패 중"));
        Assert.Equal(0, o.Rate("리치"));            // 울었으니 리치는 못 함
        Assert.Equal("역패 중", o.Aims[0]);
        Assert.Equal(new[] { "역패 중" }, o.Fixed);
        // 자풍도 장풍도 아닌 바람은 울어도 역이 아님
        Assert.Empty(Coach.Look(View("234m567p3488s", Pon("3z")), runs: 50).Fixed);
    }

    // 리치한 손을 "한 번도 안 남" 으로 세던 버그 (v3.7 ~ v3.9.2): 대기를 안 적어 둬서 끝까지 둬도 0% 였음
    [Fact]
    public void RiichiHandCanStillWin()
    {
        var o = Coach.Look(View("23m456p345678s44z", riichi: true), runs: 300);
        Assert.InRange(o.WinRate, 0.3, 0.9);
        Assert.Equal(1, o.Rate("리치"));
        Assert.Equal(new[] { "리치", "핑후" }, o.Aims);          // 자풍도 장풍도 아닌 머리 + 양면
        Assert.Equal(new[] { "리치" }, o.Fixed);                 // 핑후는 어느 패로 나든 붙지만, 표에 "확정" 은 걸어 놓은 리치만
    }

    [Fact]
    public void OneSuitHandAimsForTheFlush()
    {
        var o = Coach.Look(View("1235678m1155z9p2s"), runs: 600);
        Assert.Contains("혼일색", o.Aims);
        Assert.True(o.Rate("혼일색") > o.Rate("탕야오"));
    }

    [Fact]
    public void SimpleHandAimsForTanyao()
    {
        var o = Coach.Look(View("3467m24568p3467s"), runs: 600);
        Assert.Contains("탕야오", o.Aims);
        Assert.Equal(0, o.Rate("혼일색"));
    }

    // 아직 안 건 리치는 난 것마다 붙었어도 "확정" 이 아님. 리치를 고르면 그때부터 확정
    [Fact]
    public void RiichiIsNotFixedUntilItIsDeclared()
    {
        Assert.Empty(Coach.Look(View("23m456p345678s44z"), runs: 50).Fixed);
        var view = View("23m456p345678s44z9m");
        var acts = new[] { new Act(ActKind.Discard, view.Hand[^1]), new Act(ActKind.Riichi, view.Hand[^1]) };
        var advice = new Coach(view, new Ask(0, acts, -1, -1), 1).Solve(null, default, 1);
        Assert.Empty(advice.Of(acts[0])!.Outlook.Fixed);
        Assert.Equal(new[] { "리치" }, advice.Of(acts[1])!.Outlook.Fixed);
    }

    // 역패를 울면 그 자리에서 역이 정해짐
    [Fact]
    public void CallingADragonFixesTheYaku()
    {
        var view = View("234m567p3488s55z2p");
        int white = Tiles.Parse("5z")[0];
        var mine = view.Hand.Where(t => Tiles.Kind(t) == Tiles.White).ToArray();
        var acts = new[] { new Act(ActKind.Pass), new Act(ActKind.Pon, white, mine[0], mine[1]) };
        var advice = new Coach(view, new Ask(0, acts, white, 2), 1).Solve(null, default, 1);
        Assert.Empty(advice.Of(acts[0])!.Outlook.Fixed);
        Assert.Equal(new[] { "역패 백" }, advice.Of(acts[1])!.Outlook.Fixed);
    }

    [Fact]
    public void LookingNeedsThirteenTiles() => Assert.Throws<ArgumentException>(() => Coach.Look(View("3467m24568p34678s")));

    [Fact]
    public void AimsAreTheTopOneTheLikelyOnesAndTheFirstShape()
    {
        static Outlook Of(params (string Name, double Rate)[] yaku) => new(0.2, 200, yaku.Select(y => new YakuOdds(y.Name, y.Rate)).ToArray());

        Assert.Equal(new[] { "리치", "핑후", "탕야오" }, Of(("리치", 0.8), ("핑후", 0.6), ("탕야오", 0.55), ("이페코", 0.2)).Aims);
        // 리치만 많으면 모양으로 만드는 역 하나를 같이 (어떤 모양으로 모을지 알려 주는 것이 목적)
        Assert.Equal(new[] { "리치", "탕야오" }, Of(("리치", 0.8), ("탕야오", 0.3), ("핑후", 0.28)).Aims);
        Assert.Equal(new[] { "리치" }, Of(("리치", 0.8), ("탕야오", 0.2)).Aims);
        // 반 넘는 것이 없으면 제일 많은 것
        Assert.Equal(new[] { "역패 백" }, Of(("역패 백", 0.4), ("리치", 0.35)).Aims);
        // 몇 번 안 난 손은 비율을 못 믿으니 아무 말도 안 함
        Assert.Empty(new Outlook(0.01, Outlook.Enough - 1, new[] { new YakuOdds("리치", 1) }).Aims);
        Assert.Empty(Outlook.None.Aims);
    }

    [Fact]
    public void SameHandSeenAgainIsAveraged()
    {
        var before = new Outlook(0.2, 100, new[] { new YakuOdds("리치", 0.8), new YakuOdds("핑후", 0.4) });
        var now = (new Outlook(0.3, 100, new[] { new YakuOdds("리치", 0.6), new YakuOdds("탕야오", 0.2) }) with { Fixed = new[] { "리치" } }).Blend(before);
        Assert.Equal(0.25, now.WinRate, 9);
        Assert.Equal(new[] { "리치", "핑후", "탕야오" }, now.Yaku.Select(y => y.Name));
        Assert.Equal(new[] { 0.7, 0.2, 0.1 }, now.Yaku.Select(y => Math.Round(y.Rate, 9)));
        Assert.Equal(new[] { "리치" }, now.Fixed);
        // 앞에 본 것이 없으면 그대로
        Assert.Same(before, before.Blend(Outlook.None));
    }

    // 점수 계산이 붙이는 역 이름이 "노릴 역" 표에 다 있는지 (이름을 바꾸면 여기서 조용히 빠지지 않게)
    [Theory]
    [InlineData("234m456p23467s22p", "5s", "탕야오")]
    [InlineData("234m456p23478s22p", "9s", "핑후")]
    [InlineData("223344m456p78s99s", "9s", "이페코")]
    [InlineData("234m234p23478s99s", "6s", "삼색동순")]
    [InlineData("123456789m78s99p", "9s", "일기통관")]
    [InlineData("1122m3344p5566s7z", "7z", "치또이쯔")]
    [InlineData("123m789m12399m11z", "1z", "혼일색")]
    [InlineData("1123345678999m", "2m", "청일색")]
    [InlineData("123m789m12p999s44z", "3p", "찬타")]
    [InlineData("123m789m12p99s789s", "3p", "준찬타")]
    [InlineData("111m222p333s45s88p", "6s", "산안커")]
    [InlineData("223344m556677p8s", "8s", "량페코")]
    [InlineData("111m999m111p99s11z", "1z", "혼노두")]
    [InlineData("555z666z77z234m56p", "7p", "소삼원")]
    [InlineData("222m222p222s45s88p", "6s", "삼색동각")]
    [InlineData("234m456p23s22p555z", "4s", "역패 백")]
    [InlineData("234m456p23s22p666z", "4s", "역패 발")]
    [InlineData("234m456p23s22p777z", "4s", "역패 중")]
    [InlineData("234m456p23s22p111z", "4s", "역패 동")]         // 장풍
    [InlineData("234m456p23s22p222z", "4s", "역패 남")]         // 자풍
    [InlineData("19m19p19s1234567z", "1m", "국사무쌍")]
    [InlineData("111m333p555s777s8m", "8m", "스안커")]
    [InlineData("555z666z777z23m99p", "4m", "대삼원")]
    [InlineData("111z222z333z44z23m", "4m", "소사희")]
    [InlineData("111z222z333z444z5m", "5m", "대사희")]
    [InlineData("111z222z333z55z66z", "6z", "자일색")]
    [InlineData("222s333s444s66s88s", "8s", "녹일색")]
    [InlineData("111m999m111p99p11s", "1s", "청노두")]
    [InlineData("1112345678999m", "5m", "구련보등")]
    public void EveryYakuHasAName(string hand, string win, string yaku)
    {
        var c = Tiles.Counts(Tiles.Parse(hand));
        int k = Tiles.Kind(Tiles.Parse(win)[0]);
        c[k]++;
        var r = Score.Evaluate(c, k, new Score.Context(false, Tiles.East, Tiles.South, true, false), 0)!;
        var counts = new int[YakuBits.Count];
        YakuBits.Add(counts, YakuBits.Of(r));
        var o = YakuBits.Outlook(counts, 1, 1);
        Assert.Equal(1, o.Rate(yaku));
        if (!r.Yakuman) Assert.Equal(1, o.Rate("리치"));
    }
}
