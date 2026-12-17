using System.Globalization;

namespace KshUsage.Core;

// 화면에 보이는 시각·시간·금액 글자 (claude.ai 한국어 화면 말투에 맞춤: "오후 6:40", "3시간 44분")
public static class KoreanFormat
{
    private static readonly CultureInfo Ko = CultureInfo.GetCultureInfo("ko-KR");
    private static readonly string[] Days = { "일", "월", "화", "수", "목", "금", "토" };

    // 남은 시간: "2일 3시간", "3시간 44분", "12분", "1분 미만"
    public static string Span(TimeSpan span)
    {
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        // 분은 올림 (3시간 43분 20초 남음 -> 3시간 44분: claude.ai 와 같이 "그때까지"를 넉넉히)
        var minutes = (long)Math.Ceiling(span.TotalMinutes - 1e-9);
        if (minutes <= 0) return "1분 미만";
        long days = minutes / (24 * 60), hours = minutes / 60 % 24, mins = minutes % 60;
        if (days > 0) return hours > 0 ? $"{days}일 {hours}시간" : $"{days}일";
        if (hours > 0) return mins > 0 ? $"{hours}시간 {mins}분" : $"{hours}시간";
        return $"{mins}분";
    }

    // 시각: 오늘 "오후 6:40" / 내일 "내일 오전 2:00" / 일주일 안 "금 오전 2:00" / 그 뒤 "12월 24일 오전 2:00"
    public static string When(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone).Date;
        var clock = Clock(local);
        int days = (local.Date - today).Days;
        if (days == 0) return clock;
        if (days == 1) return "내일 " + clock;
        if (days == -1) return "어제 " + clock;
        if (days > 1 && days < 7) return $"{Days[(int)local.DayOfWeek]} {clock}";
        return $"{local.Month}월 {local.Day}일 {clock}";
    }

    // 날만: "오늘" / "내일" / 일주일 안 "금요일" / 그 뒤 "12월 24일" (claude.ai "내일 초기화될 때까지" 처럼)
    public static string Day(DateTimeOffset at, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(at, zone);
        int days = (local.Date - TimeZoneInfo.ConvertTime(now, zone).Date).Days;
        if (days <= 0) return "오늘";
        if (days == 1) return "내일";
        if (days < 7) return Days[(int)local.DayOfWeek] + "요일";
        return $"{local.Month}월 {local.Day}일";
    }

    public static string Clock(DateTimeOffset local)
        => (local.Hour < 12 ? "오전 " : "오후 ") + (local.Hour % 12 == 0 ? 12 : local.Hour % 12) + local.ToString(":mm", Ko);

    // 새로고침 간격: 30 -> "30초", 60 -> "1분", 90 -> "1분 30초", 600 -> "10분"
    public static string Every(int seconds)
    {
        if (seconds < 60) return $"{Math.Max(1, seconds)}초";
        int m = seconds / 60, s = seconds % 60;
        return s == 0 ? $"{m}분" : $"{m}분 {s}초";
    }

    // 마지막으로 읽은 때: "방금", "3분 전", "2시간 전", "어제"
    public static string Ago(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "방금";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}분 전";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}시간 전";
        return (int)span.TotalDays == 1 ? "어제" : $"{(int)span.TotalDays}일 전";
    }

    // 금액 (claude.ai 는 최소 단위로 줌: 1230 USD -> $12.30, 15000 KRW -> ₩15,000)
    public static string Money(long minor, string currency)
    {
        currency = currency.ToUpperInvariant();
        bool noCents = currency is "KRW" or "JPY";
        decimal value = noCents ? minor : minor / 100m;
        string number = value.ToString(noCents ? "#,0" : "#,0.00", CultureInfo.InvariantCulture);
        return currency switch
        {
            "USD" => "$" + number,
            "EUR" => "€" + number,
            "GBP" => "£" + number,
            "KRW" => "₩" + number,
            "JPY" => "¥" + number,
            _ => number + " " + currency,
        };
    }

    // 퍼센트: 0.4 -> "0%", 16.6 -> "17%" (claude.ai 와 같이 반올림), 100 넘으면 그대로
    public static string Percent(double percent) => $"{Math.Round(Math.Max(0, percent), MidpointRounding.AwayFromZero):0}%";
}
