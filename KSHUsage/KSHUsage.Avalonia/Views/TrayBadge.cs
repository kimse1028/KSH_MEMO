using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace KshUsage.Views;

// 메뉴 막대(Mac) / 알림 영역(Windows) 숫자 아이콘 (WPF 판 Views/TrayBadge.cs 와 같은 그림)
// 원본 claude-usage-widget 처럼: 둥근 네모 + 흰 숫자. 평소 주간 파랑 / 세션 보라, 75% 부터 노랑, 90% 부터 빨강, 99% 넘으면 X
// Mac 메뉴 막대는 18pt 높이라 2배(36px)로 그려서 줌 (Retina 에서 또렷하게)
public static class TrayBadge
{
    public static readonly Color WeeklyColor = Color.FromRgb(0x3B, 0x82, 0xF6);    // 원본 주간 파랑 #3b82f6
    public static readonly Color SessionColor = Color.FromRgb(0x8B, 0x5C, 0xF6);   // 원본 세션 보라 #8b5cf6
    public static readonly Color WarnColor = Color.FromRgb(0xE3, 0xA3, 0x1F);      // KSH 작업중 노랑
    public static readonly Color DangerColor = Color.FromRgb(0xD9, 0x58, 0x4A);    // KSH 홀드 빨강

    public static Color ColorFor(double percent, bool session) => UsageMath.Level(percent) switch
    {
        UsageLevel.Danger => DangerColor,
        UsageLevel.Warn => WarnColor,
        _ => session ? SessionColor : WeeklyColor,
    };

    public static bool IsMaxed(double percent) => percent >= 99;

    public static string TextFor(double percent) => Math.Clamp(Math.Round(percent, MidpointRounding.AwayFromZero), 0, 100).ToString("0", CultureInfo.InvariantCulture);

    public static int IconSize => Platform.IsMac ? 36 : 32;

    public static Bitmap Render(double percent, bool session, int size)
    {
        var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var dc = bitmap.CreateDrawingContext(true))
        {
            var bg = new SolidColorBrush(ColorFor(percent, session));
            double radius = Math.Max(2, Math.Round(size * 0.22));
            dc.DrawRectangle(bg, null, new RoundedRect(new Rect(0, 0, size, size), radius));
            if (IsMaxed(percent))
            {
                var pen = new Pen(Brushes.White, Math.Max(1.5, size * 0.12), lineCap: PenLineCap.Round);
                double a = size * 0.3, b = size * 0.7;
                dc.DrawLine(pen, new Point(a, a), new Point(b, b));
                dc.DrawLine(pen, new Point(b, a), new Point(a, b));
            }
            else
            {
                DrawNumber(dc, TextFor(percent), size);
            }
        }
        return bitmap;
    }

    // 숫자를 칸 가운데에 (두 자리는 크게, 100 은 좁게). 숫자 높이(대략 글자 크기의 0.7)로 세로 가운데
    private static void DrawNumber(DrawingContext dc, string text, int size)
    {
        var typeface = new Typeface(Platform.UiFont, FontStyle.Normal, FontWeight.Bold);
        double em = size * (text.Length >= 3 ? 0.56 : 0.72);
        double room = size - Math.Max(1, size * 0.08);
        FormattedText Make(double e) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, e, Brushes.White);
        var ft = Make(em);
        if (ft.WidthIncludingTrailingWhitespace > room)
        {
            em *= room / ft.WidthIncludingTrailingWhitespace;
            ft = Make(em);
        }
        double cap = em * 0.71;
        double x = (size - ft.WidthIncludingTrailingWhitespace) / 2;
        double y = (size - cap) / 2 - (ft.Baseline - cap);
        dc.DrawText(ft, new Point(Math.Round(x), Math.Round(y)));
    }

    public static Avalonia.Controls.WindowIcon ToIcon(Bitmap bitmap)
    {
        var ms = new MemoryStream();
        bitmap.Save(ms);
        ms.Position = 0;
        return new Avalonia.Controls.WindowIcon(ms);
    }
}
