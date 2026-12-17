using KshUsage.Core;

namespace KshUsage.Tests;

public class KoreanFormatTests
{
    private static readonly TimeZoneInfo Seoul = TimeZoneInfo.CreateCustomTimeZone("KST", TimeSpan.FromHours(9), "KST", "KST");
    private static readonly DateTimeOffset Now = new(2026, 12, 17, 14, 56, 0, TimeSpan.FromHours(9));   // 목요일

    [Theory]
    [InlineData(0, "1분 미만")]
    [InlineData(20, "1분")]
    [InlineData(60, "1분")]
    [InlineData(61, "2분")]
    [InlineData(3600, "1시간")]
    [InlineData(13440, "3시간 44분")]
    [InlineData(13400, "3시간 44분")]
    [InlineData(39840, "11시간 4분")]
    [InlineData(86400, "1일")]
    [InlineData(183600, "2일 3시간")]
    public void Spans(int seconds, string text) => Assert.Equal(text, KoreanFormat.Span(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(30, "30초")]
    [InlineData(60, "1분")]
    [InlineData(90, "1분 30초")]
    [InlineData(300, "5분")]
    [InlineData(600, "10분")]
    public void Refresh_intervals(int seconds, string text) => Assert.Equal(text, KoreanFormat.Every(seconds));

    [Fact]
    public void Times_relative_to_today()
    {
        Assert.Equal("오후 6:40", KoreanFormat.When(new DateTimeOffset(2026, 12, 17, 18, 40, 0, TimeSpan.FromHours(9)), Now, Seoul));
        Assert.Equal("내일 오전 2:00", KoreanFormat.When(new DateTimeOffset(2026, 12, 18, 2, 0, 0, TimeSpan.FromHours(9)), Now, Seoul));
        Assert.Equal("월 오후 12:05", KoreanFormat.When(new DateTimeOffset(2026, 12, 21, 12, 5, 0, TimeSpan.FromHours(9)), Now, Seoul));
        Assert.Equal("12월 24일 오전 12:00", KoreanFormat.When(new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.FromHours(9)), Now, Seoul));
        Assert.Equal("어제 오후 11:59", KoreanFormat.When(new DateTimeOffset(2026, 12, 16, 23, 59, 0, TimeSpan.FromHours(9)), Now, Seoul));
        // UTC 로 와도 내 시간대로
        Assert.Equal("오후 6:40", KoreanFormat.When(new DateTimeOffset(2026, 12, 17, 9, 40, 0, TimeSpan.Zero), Now, Seoul));
    }

    [Theory]
    [InlineData(10, "방금")]
    [InlineData(150, "2분 전")]
    [InlineData(7200, "2시간 전")]
    [InlineData(90000, "어제")]
    [InlineData(260000, "3일 전")]
    public void Ago(int seconds, string text) => Assert.Equal(text, KoreanFormat.Ago(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(1230, "USD", "$12.30")]
    [InlineData(0, "usd", "$0.00")]
    [InlineData(123456, "GBP", "£1,234.56")]
    [InlineData(15000, "KRW", "₩15,000")]
    [InlineData(999, "CHF", "9.99 CHF")]
    public void Money(long minor, string currency, string text) => Assert.Equal(text, KoreanFormat.Money(minor, currency));

    [Theory]
    [InlineData(0.4, "0%")]
    [InlineData(16.5, "17%")]
    [InlineData(69, "69%")]
    [InlineData(104.2, "104%")]
    [InlineData(-3, "0%")]
    public void Percent(double value, string text) => Assert.Equal(text, KoreanFormat.Percent(value));
}
