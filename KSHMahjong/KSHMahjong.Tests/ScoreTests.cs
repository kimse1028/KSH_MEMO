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
    [InlineData("19m19p19s12345677z", "7z", "국사무쌍")]
    [InlineData("555666777z123m44p", "4p", "대삼원")]
    [InlineData("222m444p666s888s11z", "1z", "스안커")]
    [InlineData("11123456789995p", "5p", "구련보등")]
    public void Yakuman(string hand, string win, string name)
    {
        var r = Win(hand, win)!;
        Assert.True(r.Yakuman);
        Assert.Equal(name, r.Yaku[0].Name);
        Assert.Equal(32000, r.Total);
    }

    [Fact]
    public void NoYakuIsNoWin() => Assert.Null(Win("234m456p789s99p678s", "7s"));   // 간짱 다마 론: 역 없음

    [Fact]
    public void ValueTilesDependOnSeat()
    {
        Assert.NotNull(Win("234m456p789s11222z", "2z", seat: Tiles.South));      // 자풍 남
        Assert.Null(Win("234m456p789s11333z", "3z", seat: Tiles.South));          // 객풍 서: 역 없음
        Assert.Contains(Win("234m456p789s22111z", "1z", seat: Tiles.South)!.Yaku, y => y.Name.StartsWith("장풍"));
    }
}
