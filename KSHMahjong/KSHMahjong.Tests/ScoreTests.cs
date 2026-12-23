namespace KSHMahjong.Tests;

public class ScoreTests
{
    private static WinResult? Win(string hand, string win, bool tsumo = false, bool riichi = false, bool dealer = false, int dora = 0,
        int round = Tiles.East, int seat = Tiles.South)
        => Score.Evaluate(Tiles.Counts(Tiles.Parse(hand)), Tiles.Kind(Tiles.Parse(win)[0]),
            new Score.Context(dealer, round, dealer ? Tiles.East : seat, riichi, tsumo), dora);

    [Fact]
    public void PinfuTsumoIsTwentyFu()
    {
        var r = Win("234m456p23478s22p9s", "9s", tsumo: true)!;
        Assert.Equal((2, 20), (r.Han, r.Fu));
        Assert.Equal(1500, r.Total);   // 400/700
    }

    [Theory]
    [InlineData("234m456p234678s22p", "6s", true, 3, 30, 3900)]      // 리치 핑후 탕야오
    [InlineData("234m456p234678s22p", "7s", true, 2, 40, 2600)]      // 간짱: 리치 탕야오
    [InlineData("123m123p123789s55z", "1m", true, 6, 40, 12000)]     // 리치 찬타 삼색 ... 아래 테스트에서 따로
    public void RiichiRon(string hand, string win, bool riichi, int han, int fu, int total)
    {
        var r = Win(hand, win, riichi: riichi)!;
        if (hand.StartsWith("123m123p")) { Assert.Contains(r.Yaku, y => y.Name == "삼색동순"); Assert.Contains(r.Yaku, y => y.Name == "찬타"); return; }
        Assert.Equal((han, fu, total), (r.Han, r.Fu, r.Total));
    }

    [Theory]
    [InlineData(1, 30, false, false, 1000)]
    [InlineData(2, 30, false, false, 2000)]
    [InlineData(3, 30, false, false, 3900)]
    [InlineData(4, 30, false, false, 7700)]
    [InlineData(4, 40, false, false, 8000)]
    [InlineData(3, 60, false, false, 7700)]
    [InlineData(1, 30, true, false, 1500)]
    [InlineData(2, 30, true, false, 2900)]
    [InlineData(3, 30, true, false, 5800)]
    [InlineData(4, 30, true, false, 11600)]
    [InlineData(5, 30, true, false, 12000)]
    [InlineData(6, 30, false, false, 12000)]
    [InlineData(8, 30, false, false, 16000)]
    [InlineData(11, 30, false, false, 24000)]
    [InlineData(13, 30, false, false, 32000)]
    [InlineData(3, 25, false, false, 3200)]
    [InlineData(3, 30, false, true, 4000)]    // 1000/2000
    [InlineData(3, 30, true, true, 6000)]     // 2000 all
    [InlineData(5, 30, false, true, 8000)]
    public void PointTable(int han, int fu, bool dealer, bool tsumo, int total) => Assert.Equal(total, Score.Points(han, fu, dealer, tsumo));

    [Theory]
    [InlineData(1, 30, 300, 500)]
    [InlineData(1, 40, 400, 700)]
    [InlineData(2, 30, 500, 1000)]
    [InlineData(2, 70, 1200, 2300)]
    [InlineData(3, 60, 2000, 3900)]
    [InlineData(5, 30, 2000, 4000)]
    public void TsumoShares(int han, int fu, int child, int dealer)
    {
        int total = Score.Points(han, fu, false, true);
        Assert.Equal((child, dealer), (Score.TsumoShare(total, false, false), Score.TsumoShare(total, false, true)));
        Assert.Equal(total, child * 2 + dealer);
    }

    [Fact]
    public void PicksTheExpensiveReading()
    {
        // 량페코(3판)가 치또이쯔(2판)보다 비쌈
        var r = Win("112233m445566p77s", "1m")!;
        Assert.Contains(r.Yaku, y => y.Name == "량페코");
        Assert.DoesNotContain(r.Yaku, y => y.Name == "치또이쯔");
    }

    [Fact]
    public void SevenPairsAndHonors()
    {
        var r = Win("1133m2255p4488s77z", "7z", riichi: true, dora: 2)!;
        Assert.Equal((5, 25, 8000), (r.Han, r.Fu, r.Total));
    }

    [Theory]
    // 작혼은 스안커 단기·국사 13면·순정구련·대사희가 두 배 역만 (game8.jp/jantama/614720, 666319).
    // 3.6 까지는 전부 한 배(32,000)로 셌음 -> 아래 "13면", "단기", "순정" 줄이 그때 "국사무쌍" "스안커" "구련보등" 32,000 이었음
    [InlineData("19m19p19s12345677z", "1z", "국사무쌍", 32000)]
    [InlineData("19m19p19s12345677z", "7z", "국사무쌍 13면", 64000)]
    [InlineData("555666777z123m44p", "4p", "대삼원", 32000)]
    [InlineData("222m444p666s888s11z", "1z", "스안커 단기", 64000)]
    [InlineData("11123456789995p", "1p", "구련보등", 32000)]
    [InlineData("11123456789995p", "5p", "순정구련보등", 64000)]
    public void Yakuman(string hand, string win, string name, int total)
    {
        var r = Win(hand, win)!;
        Assert.True(r.Yakuman);
        Assert.Equal(name, r.Yaku[0].Name);
        Assert.Equal(total, r.Total);
    }

    // 역만이 겹치면 더함: 자일색(1) + 대사희(2) + 스안커 단기(2) = 다섯 배
    [Fact]
    public void YakumanStack() => Assert.Equal(160000, Win("11122233344455z", "5z")!.Total);

    [Fact]
    public void NoYakuIsNoWin() => Assert.Null(Win("234m456p789s99p678s", "7s"));   // 간짱 다마 론: 역 없음

    [Fact]
    public void ValueTilesDependOnSeat()
    {
        Assert.NotNull(Win("234m456p789s11222z", "2z", seat: Tiles.South));      // 자풍 남
        Assert.Null(Win("234m456p789s11333z", "3z", seat: Tiles.South));          // 객풍 서: 역 없음
        Assert.Contains(Win("234m456p789s22111z", "1z", seat: Tiles.South)!.Yaku, y => y.Name.StartsWith("장풍"));
    }

    // ================= 울었을 때 (기댓값은 손으로 센 것) =================
    private static int K(string tile) => Tiles.Kind(Tiles.Parse(tile)[0]);
    private static MeldShape Chi(string first) => new(K(first), true, true, false);
    private static MeldShape Pon(string tile) => new(K(tile), false, true, false);
    private static MeldShape Kan(string tile, bool open) => new(K(tile), false, open, true);

    // 나는 남가, 동장
    private static WinResult? Open(string hand, string win, bool tsumo, params MeldShape[] melds)
        => Score.Evaluate(Tiles.Counts(Tiles.Parse(hand)), K(win), new Score.Context(false, Tiles.East, Tiles.South, false, tsumo), 0, melds);

    private static void Is(WinResult? r, int han, int fu, int total, params string[] yaku)
    {
        Assert.NotNull(r);
        Assert.Equal(yaku.Order(), r.Yaku.Select(y => y.Name).Order());
        Assert.Equal((han, fu, total), (r.Han, r.Fu, r.Total));
    }

    [Fact]
    public void OpenTanyaoIsThirtyFu() => Is(Open("234m456p678s22p", "8s", false, Chi("3s")), 1, 30, 1000, "탕야오");      // 부가 20 뿐이어도 30부

    [Fact]
    public void OpenHandNeedsYaku() => Assert.Null(Open("234m456p789s22p", "9s", false, Chi("3s")));

    [Fact]
    public void OpenValueTriplet() => Is(Open("234m456p789s22p", "9s", false, Pon("7z")), 1, 30, 1000, "역패 중");           // 20 + 명각 4 = 24 -> 30

    [Fact]
    public void OpenRunYakuLoseOneHan()
    {
        Is(Open("456m789m99p", "9m", false, Chi("1m"), Chi("2s")), 1, 30, 1000, "일기통관");                                 // 멘젠 2판 -> 1판
        Is(Open("234m234p55p", "4p", false, Chi("2s"), Chi("6s")), 2, 30, 2000, "삼색동순", "탕야오");
        Is(Open("123456m55z", "6m", false, Chi("7m"), Pon("4z")), 3, 30, 3900, "혼일색", "일기통관");                        // 혼일색 2 + 일기통관 1, 북은 객풍
        Is(Open("234567m55m", "7m", false, Chi("3m"), Chi("6m")), 6, 30, 12000, "청일색", "탕야오");                         // 청일색 5 + 탕야오 1
    }

    [Fact]
    public void NoClosedYakuWhenOpen()
    {
        // 멘젠쯔모·이페코·핑후는 울면 없음. 쯔모 2부 -> 22 -> 30부
        Is(Open("223344m678p55s", "8p", true, Chi("3s")), 1, 30, 1100, "탕야오");                                             // 300/500
    }

    [Fact]
    public void KansAddFu()
    {
        // 20 + 명깡(중장) 8 + 안깡(자패) 32 = 60부, 역패 백 1판: 60 << 3 = 480 x 4 = 1920 -> 2000
        Is(Open("234m56799p", "7p", false, Kan("5s", true), Kan("5z", false)), 1, 60, 2000, "역패 백");
        // 안깡만 있으면 멘젠: 리치 없이 멘젠쯔모. 20 + 2 + 안깡 32 = 54 -> 60부
        Is(Open("234m567p33456s", "4s", true, Kan("1z", false)), 2, 60, 4000, "멘젠쯔모", "장풍 동");                         // 1000/2000
    }

    [Fact]
    public void TripletsMeltDown()
    {
        Is(Open("333p444s22m", "4s", false, Pon("5p"), Pon("7s")), 3, 30, 3900, "또이또이", "탕야오");                         // 20 + 안커 4 + 론으로 된 커쯔 2 + 명각 2 x 2 = 30
    }
}
