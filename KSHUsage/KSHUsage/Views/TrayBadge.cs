using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace KshUsage.Views;

// 알림 영역 숫자 아이콘 (v3.1.1, 사용자 "기존에 일간/주간 이렇게 작업표시줄에 두 개가 떠있던 것처럼")
// 원본 claude-usage-widget 처럼: 둥근 네모 + 흰 숫자. 평소 주간 파랑 / 세션 보라, 75% 부터 노랑, 90% 부터 빨강, 99% 넘으면 X
// 원본은 20x20 비트맵 글꼴을 그려 Windows 가 줄였는데(배율 100% 면 흐림), 여기선 알림 영역 크기(16/20/24/32px) 그대로 글자를 그림
public static class TrayBadge
{
    public static readonly Color WeeklyColor = Color.FromRgb(0x3B, 0x82, 0xF6);    // 원본 주간 파랑 #3b82f6
    public static readonly Color SessionColor = Color.FromRgb(0x8B, 0x5C, 0xF6);   // 원본 세션 보라 #8b5cf6
    public static readonly Color WarnColor = Color.FromRgb(0xE3, 0xA3, 0x1F);      // KSH 작업중 노랑 (원본 #f59e0b)
    public static readonly Color DangerColor = Color.FromRgb(0xD9, 0x58, 0x4A);    // KSH 홀드 빨강 (원본 #ef4444)

    public static Color ColorFor(double percent, bool session) => UsageMath.Level(percent) switch
    {
        UsageLevel.Danger => DangerColor,
        UsageLevel.Warn => WarnColor,
        _ => session ? SessionColor : WeeklyColor,
    };

    // 99% 넘으면 숫자 대신 X (원본과 같음: 다 썼다는 뜻)
    public static bool IsMaxed(double percent) => percent >= 99;

    public static string TextFor(double percent) => Math.Clamp(Math.Round(percent, MidpointRounding.AwayFromZero), 0, 100).ToString("0", CultureInfo.InvariantCulture);

    public static BitmapSource Render(double percent, bool session, int size)
    {
        var visual = new DrawingVisual();
        TextOptions.SetTextRenderingMode(visual, TextRenderingMode.Grayscale);
        using (var dc = visual.RenderOpen())
        {
            var bg = new SolidColorBrush(ColorFor(percent, session));
            double radius = Math.Max(2, Math.Round(size * 0.22));
            dc.DrawRoundedRectangle(bg, null, new Rect(0, 0, size, size), radius, radius);
            if (IsMaxed(percent))
            {
                var pen = new Pen(Brushes.White, Math.Max(1.5, size * 0.12)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                double a = size * 0.3, b = size * 0.7;
                dc.DrawLine(pen, new Point(a, a), new Point(b, b));
                dc.DrawLine(pen, new Point(b, a), new Point(a, b));
            }
            else
            {
                DrawNumber(dc, TextFor(percent), size);
            }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // 숫자를 칸 가운데에 (두 자리는 크게, 100 은 좁게). 숫자 높이(캡 높이)로 세로 가운데 맞춤
    private static void DrawNumber(DrawingContext dc, string text, int size)
    {
        var family = new FontFamily("Segoe UI");
        var typeface = new Typeface(family, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        double em = size * (text.Length >= 3 ? 0.56 : 0.72);
        double room = size - Math.Max(1, size * 0.08);
        FormattedText Make(double e) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, e, Brushes.White,
            null, TextFormattingMode.Display, 1.0);
        var ft = Make(em);
        if (ft.WidthIncludingTrailingWhitespace > room)
        {
            em *= room / ft.WidthIncludingTrailingWhitespace;
            ft = Make(em);
        }
        double cap = typeface.TryGetGlyphTypeface(out var glyphs) ? glyphs.CapsHeight * em : em * 0.7;
        double x = (size - ft.WidthIncludingTrailingWhitespace) / 2;
        double top = ft.Baseline - cap;                    // 글자 상자 위에서 숫자 윗면까지
        double y = (size - cap) / 2 - top;
        dc.DrawText(ft, new Point(Math.Round(x), Math.Round(y)));
    }

    // 알림 영역용 System.Drawing.Icon (32비트 BMP 한 장짜리 ICO 를 메모리에서 만듦)
    public static System.Drawing.Icon ToIcon(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int w = bgra.PixelWidth, h = bgra.PixelHeight, stride = w * 4;
        var pixels = new byte[stride * h];
        bgra.CopyPixels(pixels, stride, 0);

        int maskStride = (w + 31) / 32 * 4;
        int imageSize = 40 + pixels.Length + maskStride * h;
        using var ms = new MemoryStream();
        using (var bw = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            // ICONDIR
            bw.Write((ushort)0); bw.Write((ushort)1); bw.Write((ushort)1);
            // ICONDIRENTRY
            bw.Write((byte)(w >= 256 ? 0 : w)); bw.Write((byte)(h >= 256 ? 0 : h));
            bw.Write((byte)0); bw.Write((byte)0);
            bw.Write((ushort)1); bw.Write((ushort)32);
            bw.Write(imageSize); bw.Write(22);
            // BITMAPINFOHEADER (높이는 그림 + 마스크라서 두 배)
            bw.Write(40); bw.Write(w); bw.Write(h * 2);
            bw.Write((ushort)1); bw.Write((ushort)32);
            bw.Write(0); bw.Write(pixels.Length + maskStride * h);
            bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            // 픽셀은 아래 줄부터
            for (int row = h - 1; row >= 0; row--) bw.Write(pixels, row * stride, stride);
            // AND 마스크: 전부 0 (투명도는 알파로)
            bw.Write(new byte[maskStride * h]);
        }
        ms.Position = 0;
        return new System.Drawing.Icon(ms, w, h);
    }
}
