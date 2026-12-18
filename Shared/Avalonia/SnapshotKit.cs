using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.VisualTree;

namespace Ksh.Ui;

// 점검(스냅샷) 모드 공용 도구 (Avalonia 판, 3.5. KSH Note 3.4 의 Snapshot.cs 에서 꺼냄)
//  - 화면 없이(헤드리스) 그려서 PNG 로 저장 (CI 의 Linux·Mac 러너에서도 같은 그림)
//  - 글자가 말없이 잘리거나 창 밖으로 나간 요소를 layout.txt 에 기록 (CI 로그 경고)
//  - 실패하면 error.txt + 종료 코드 1, 성공하면 ok.txt + 0
public static class SnapshotKit
{
    public static string Dir { get; set; } = "";
    private static readonly StringBuilder Layout = new();

    public static AppBuilder Headless<TApp>() where TApp : Application, new()
        => AppBuilder.Configure<TApp>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .LogToTrace();

    // 애니메이션과 레이아웃이 끝날 때까지. 화면 없이 돌 땐 화면 새로 그리기를 직접 돌려야 움직임이 진행됨
    public static async Task Settle(int frames = 30)
    {
        for (int i = 0; i < frames; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(16);
        }
    }

    // 창을 2배 해상도 PNG로 (창 둘레 투명한 곳은 바탕화면 느낌 회색 위에)
    public static void Save(TopLevel w, string name)
    {
        CheckLayout(w, Path.GetFileNameWithoutExtension(name));
        var size = w.Bounds.Size;
        var pixels = new PixelSize(Math.Max(1, (int)Math.Ceiling(size.Width * 2)), Math.Max(1, (int)Math.Ceiling(size.Height * 2)));
        using var shot = new RenderTargetBitmap(pixels, new Vector(192, 192));
        shot.Render(w);

        // 그리기 대신 픽셀을 직접 섞음 (RenderTargetBitmap 끼리 DrawImage 하면 192dpi 에서 배율이 두 번 먹어 확대됐음)
        using var final = new WriteableBitmap(pixels, new Vector(192, 192), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = final.Lock())
        {
            // 형식 바꿔 가며 복사 (Mac 의 Skia 는 RGBA 순서라 그냥 복사하면 빨강·파랑이 뒤바뀜)
            shot.CopyPixels(fb);
            var buf = new byte[fb.RowBytes * pixels.Height];
            System.Runtime.InteropServices.Marshal.Copy(fb.Address, buf, 0, buf.Length);
            const byte bgB = 0x5C, bgG = 0x52, bgR = 0x4B;
            for (int i = 0; i + 3 < buf.Length; i += 4)
            {
                int inv = 255 - buf[i + 3];
                buf[i] = (byte)(buf[i] + bgB * inv / 255);
                buf[i + 1] = (byte)(buf[i + 1] + bgG * inv / 255);
                buf[i + 2] = (byte)(buf[i + 2] + bgR * inv / 255);
                buf[i + 3] = 255;
            }
            System.Runtime.InteropServices.Marshal.Copy(buf, 0, fb.Address, buf.Length);
        }
        final.Save(Path.Combine(Dir, name), PngBitmapEncoderOptions.Default);
    }

    // 아이콘 글꼴이 실제로 읽히고 자주 쓰는 자리 번호가 다 있는지 (없으면 단추가 네모 칸으로 보임)
    public static void CheckIconFont()
    {
        var family = Application.Current!.Resources.TryGetResource("IconFont", null, out var f) ? f as FontFamily : null;
        Check(family != null, "IconFont 자원이 없음");
        if (family == null) return;
        var found = FontManager.Current.TryGetGlyphTypeface(new Typeface(family), out var glyphs);
        Check(found && glyphs!.FamilyName == "KSH Icons", $"아이콘 글꼴을 못 읽음 ({(found ? glyphs!.FamilyName : "없음")})");
        if (!found || glyphs!.FamilyName != "KSH Icons") return;
        foreach (var code in new[] { 0xE713, 0xE72C, 0xE8BB, 0xE710, 0xE72B, 0xE921 })
            Check(glyphs.CharacterToGlyphMap.ContainsGlyph(code), $"아이콘 글꼴에 U+{code:X4} 없음");
    }

    public static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static void Done(params string[] lines)
    {
        File.WriteAllText(Path.Combine(Dir, "layout.txt"), Layout.ToString());
        File.WriteAllText(Path.Combine(Dir, "ok.txt"), string.Join("\n", lines.Prepend("ok")) + "\n");
        Exit(0);
    }

    public static void Fail(Exception ex)
    {
        try
        {
            if (Dir.Length > 0)
            {
                File.WriteAllText(Path.Combine(Dir, "error.txt"), ex.ToString());
                File.WriteAllText(Path.Combine(Dir, "layout.txt"), Layout.ToString());
            }
        }
        catch { }
        Exit(1);
    }

    public static void Exit(int code)
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown(code);
        else Environment.Exit(code);
    }

    public static string LayoutLog => Layout.ToString();

    public static void Note(string screen, string text) => Layout.AppendLine($"[{screen}] {text}");
    public static void Append(string line) => Layout.AppendLine(line);

    // 화면마다 글자가 잘리거나(칸보다 긴 글자) 창 밖으로 나간 요소가 있는지 기록
    public static int CheckLayout(TopLevel w, string screen)
    {
        if (w.Content is not Control root) return 0;
        var seen = new HashSet<string>();
        int issues = 0;
        void Issue(string text)
        {
            if (!seen.Add(text)) return;
            issues++;
            Layout.AppendLine($"[{screen}] {text}");
        }
        Layout.AppendLine($"[{screen}] size {w.Bounds.Width:0}x{w.Bounds.Height:0}");

        foreach (var el in root.GetVisualDescendants().OfType<Control>())
        {
            if (!el.IsEffectivelyVisible || el.Bounds.Width <= 0 || el.Opacity == 0) continue;

            // 일부러 … 로 자르게 한 글자는 빼고, 말없이 잘리는 글자만
            if (el is TextBlock tb && tb.TextWrapping == TextWrapping.NoWrap && tb.TextTrimming == TextTrimming.None)
            {
                double need = tb.TextLayout.WidthIncludingTrailingWhitespace;
                double have = tb.Bounds.Width - tb.Padding.Left - tb.Padding.Right;
                if (need > have + 1)
                    Issue($"text cut: \"{Short(string.IsNullOrEmpty(tb.Text) ? string.Concat(tb.Inlines?.OfType<Run>().Select(r => r.Text) ?? []) : tb.Text)}\" needs {need:0.0}px, has {have:0.0}px");
            }

            // 일부러 카드 밖으로 걸쳐 잘리게 둔 장식 그림(Classes="deco")은 빼고
            if (InsideScroll(el, root) || el.Classes.Contains("deco")) continue;
            var at = el.TranslatePoint(default, root);
            if (at is not { } p) continue;
            var r = new Rect(p, el.Bounds.Size);
            if (r.Left < -1 || r.Top < -1 || r.Right > root.Bounds.Width + 1 || r.Bottom > root.Bounds.Height + 1)
                Issue($"outside window: {el.GetType().Name} {el.Name} {r.Left:0},{r.Top:0} {r.Width:0}x{r.Height:0}");
        }
        return issues;
    }

    private static bool InsideScroll(Visual el, Visual root)
    {
        for (var p = el.GetVisualParent(); p != null && p != root; p = p.GetVisualParent())
            if (p is ScrollContentPresenter) return true;
        return false;
    }

    private static string Short(string text)
    {
        text = text.Replace("\r", " ").Replace("\n", " ");
        return text.Length > 30 ? text[..30] + "…" : text;
    }

    // 보이는 글자 모두 (점검: 어떤 글이 화면에 있는지)
    public static IEnumerable<string> Texts(Visual root)
        => root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => string.IsNullOrEmpty(t.Text) ? string.Concat(t.Inlines?.OfType<Run>().Select(r => r.Text) ?? []) : t.Text)
            .Where(s => !string.IsNullOrEmpty(s));
}
