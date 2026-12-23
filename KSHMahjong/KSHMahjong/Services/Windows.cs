using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using KshMahjong.Core.Screen;

namespace KshMahjong.Services;

// 화면에 떠 있는 다른 프로그램의 창 하나
public sealed record ScreenWindow(nint Handle, string Title, string App)
{
    // 디스코드 (전체 화면 공유 창을 따로 뗀 것도 같은 프로그램)
    public bool Discord => App.StartsWith("Discord", StringComparison.OrdinalIgnoreCase);
    private static readonly string[] Words = { "Discord", "디스코드", "작혼", "雀魂", "Mahjong Soul", "MahjongSoul" };
    // 저절로 찾아볼 창: 디스코드, 그리고 제목에 디스코드·작혼이 들어간 창 (브라우저로 볼 때)
    public bool Likely => Discord || Words.Any(w => Title.Contains(w, StringComparison.OrdinalIgnoreCase));
    public string Name => Discord ? "디스코드" : Title;
}

// 위에 무엇이 덮고 있는지. All = 한 점도 안 보임 (이러면 디스코드 같은 앱은 그리기를 멈춤), By = 제일 많이 덮은 창
public sealed record Cover(bool Any, bool All, string By)
{
    public static readonly Cover None = new(false, false, "");
}

// 창 목록과 그림 한 장. 점검 모드는 그린 화면으로 바꿔 끼움
public interface IWindows
{
    IReadOnlyList<ScreenWindow> All();
    bool Minimized(ScreenWindow w);
    Frame? Grab(ScreenWindow w);                // 창이 닫혔거나 못 찍으면 null
    void Missed(ScreenWindow w, Frame frame);   // 방금 그림에 게임이 없었음
    Cover Over(ScreenWindow w);
    bool DiscordHidden { get; }                 // 디스코드가 켜져 있는데 창이 하나도 없음 (X 로 닫아서 알림 영역에만 있음)
    void Bring(ScreenWindow? w, nint front);    // 그 창을 front 창 바로 뒤에 띄움 (null = 숨은 디스코드를 엶). 사람이 누를 때만
    void Thin(nint ours, bool on);              // 우리 창이 덮어도 뒤 창이 계속 그리게
    void Rest();                                // 찍기 끝
}

// Windows: 보이는 그림만 복사해 옴. 다른 프로그램의 메모리·통신은 건드리지 않음
//  1) PrintWindow  2) 까맣게만 나오면 Windows 화면 캡처 기능(WindowCapture)으로 그 창만
//     둘 다 모니터가 아니라 창을 찍는 것이라 다른 창에 가려져 있어도 됨
//  3) 그래도 안 되면 화면에서 그 자리를 복사. 위에 덮은 창이 하나도 없을 때만 (있으면 그 창을 읽어 버림)
// 원래(3.8.0): 2) 가 없었고, 1) 이 한 번이라도 까맣게 나오면 그 뒤로는 늘 3) 이었음 -> 훈수 창을 앞에 띄우면 훈수 창을 읽고 있었음
//
// 디스코드(Chromium)는 창이 한 점도 안 보이거나 내려가 있으면 그리기를 멈춰서, 찍어도 멈춘 그림만 나옴.
// "안 보임" 을 따질 때 비치는 창은 가리는 것으로 안 침 -> 훈수 창을 254/255 만큼만 불투명하게 해 둠 (Thin, 눈으로는 차이 없음)
public sealed class DesktopWindows : IWindows
{
    public IReadOnlyList<ScreenWindow> All()
    {
        var list = new List<ScreenWindow>();
        if (!OperatingSystem.IsWindows()) return list;
        int me = Environment.ProcessId;
        var names = new Dictionary<int, string>();
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindowTextLengthW(h) is var n && n == 0) return true;
            if (DwmGetWindowAttribute(h, Cloaked, out int cloaked, 4) == 0 && cloaked != 0) return true;       // 다른 바탕화면, 숨은 스토어 앱
            GetWindowThreadProcessId(h, out int pid);
            if (pid == me) return true;
            if (!IsIconic(h) && (!GetClientRect(h, out var r) || r.Right < 400 || r.Bottom < 240)) return true;
            var text = new StringBuilder(n + 1);
            GetWindowTextW(h, text, text.Capacity);
            if (!names.TryGetValue(pid, out var app))
            {
                try { using var p = Process.GetProcessById(pid); app = p.ProcessName; } catch { app = ""; }
                names[pid] = app;
            }
            if (app == "TextInputHost" || text.ToString() == "Program Manager") return true;                    // 입력기, 바탕화면
            list.Add(new(h, text.ToString(), app));
            return true;
        }, 0);
        return list.OrderByDescending(w => w.Discord).ThenByDescending(w => w.Likely).ToList();
    }

    public bool Minimized(ScreenWindow w) => OperatingSystem.IsWindows() && IsIconic(w.Handle);

    private readonly object _lock = new();      // 나갔다가 바로 다시 들어오면 앞 읽기의 Rest 와 새 읽기의 Grab 이 겹칠 수 있음
    private nint _last;
    private bool _useCapture;                   // 이 창은 PrintWindow 로 안 찍힘 (원래: _copyScreen, 까맣게 나왔으면 계속 화면 복사)
    private bool _noCapture;                    // 이 PC 에서 화면 캡처 기능이 안 됨
    private WindowCapture? _capture;

    public Frame? Grab(ScreenWindow w)
    {
        lock (_lock) return GrabCore(w);
    }

    private Frame? GrabCore(ScreenWindow w)
    {
        // 원래: IsWindowVisible 을 안 봤음 (X 로 닫아 숨은 창에서도 옛 그림이 나옴)
        if (!OperatingSystem.IsWindows() || !IsWindow(w.Handle) || !IsWindowVisible(w.Handle) || IsIconic(w.Handle)) return null;
        if (!GetClientRect(w.Handle, out var r) || r.Right < 200 || r.Bottom < 150) return null;
        if (_last != w.Handle) { Rest(); _last = w.Handle; }

        Frame? printed = null;
        if (!_useCapture)
        {
            printed = Print(w.Handle, r.Right, r.Bottom);
            if (printed != null && !Blank(printed)) return printed;
        }
        if (Capture(w.Handle, r) is { } captured && !Blank(captured))
        {
            _useCapture = true;
            return captured;
        }
        _useCapture = false;                    // 다음엔 처음부터 다시
        if (!Over(w).Any && Copy(w.Handle, r.Right, r.Bottom) is { } copied && !Blank(copied)) return copied;
        return printed;                         // 정말로 한 가지 색인 창 (공유를 켜는 중 같은 때)
    }

    // 게임이 안 보이는 그림이 나왔음: 새까만 데가 넓으면 그 자리의 동영상만 안 찍힌 것일 수 있어서 다음엔 화면 캡처 기능으로.
    // 거기서도 안 보였으면 도로 PrintWindow (화면 캡처 기능은 Windows 10 에서 노란 테두리가 보여서 꼭 필요할 때만)
    public void Missed(ScreenWindow w, Frame f)
    {
        int black = 0, all = 0;
        for (int y = 3; y < f.Height; y += 11)
            for (int x = 3; x < f.Width; x += 11)
            {
                int p = (y * f.Width + x) * 4;
                all++;
                if ((f.Data[p] | f.Data[p + 1] | f.Data[p + 2]) == 0) black++;
            }
        lock (_lock)
        {
            if (_last != w.Handle) return;
            bool next = !_useCapture && !_noCapture && black * 5 > all;
            if (_useCapture && !next) Rest();
            (_last, _useCapture) = (w.Handle, next);
        }
    }

    public void Rest()
    {
        lock (_lock)
        {
            _capture?.Dispose();
            _capture = null;
            _useCapture = false;
            _last = 0;
        }
    }

    // 화면 캡처 기능은 제목 줄까지 창 전체를 줌 -> 안쪽만 잘라냄
    private Frame? Capture(nint h, Rect client)
    {
        if (_noCapture) return null;
        try
        {
            if (_capture == null)
            {
                _capture = WindowCapture.Open(h);
                if (_capture == null) { _noCapture = true; return null; }
            }
            if (_capture.Take() is not { } f) return null;
            var at = new Point();
            if (!ClientToScreen(h, ref at) || DwmGetWindowAttribute(h, ExtendedFrame, out Rect frame, 16) != 0) return f;
            int left = Math.Clamp(at.X - frame.Left, 0, f.Width), top = Math.Clamp(at.Y - frame.Top, 0, f.Height);
            int w = Math.Min(client.Right, f.Width - left), t = Math.Min(client.Bottom, f.Height - top);
            if ((left, top, w, t) == (0, 0, f.Width, f.Height) || w < 200 || t < 150) return f;
            var data = new byte[w * t * 4];
            for (int y = 0; y < t; y++) Buffer.BlockCopy(f.Data, ((top + y) * f.Width + left) * 4, data, y * w * 4, w * 4);
            return new Frame(w, t, data);
        }
        catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or UnauthorizedAccessException)
        {
            // 그래픽 드라이버가 다시 시작됐거나 창이 막 닫힘 -> 다음에 새로 엶
            _capture?.Dispose();
            _capture = null;
            return null;
        }
    }

    // ================= 가려짐 =================
    // Chromium 이 "안 보이는 창" 을 가리는 규칙 그대로: 위에 있는 불투명한 네모 창들을 빼고 남는 자리가 있는지
    public Cover Over(ScreenWindow w)
    {
        if (!OperatingSystem.IsWindows() || !Bounds(w.Handle, out var target)) return Cover.None;
        var left = new List<Rect> { target };
        bool any = false;
        nint by = 0;
        long most = 0;
        EnumWindows((h, data) =>                                            // 앞에 있는 창부터 옴
        {
            if (h == w.Handle) return false;
            if (!IsWindowVisible(h) || IsIconic(h) || !Bounds(h, out var r)) return true;
            if (DwmGetWindowAttribute(h, Cloaked, out int cloaked, 4) == 0 && cloaked != 0) return true;
            var both = new Rect { Left = Math.Max(r.Left, target.Left), Top = Math.Max(r.Top, target.Top), Right = Math.Min(r.Right, target.Right), Bottom = Math.Min(r.Bottom, target.Bottom) };
            if (both.Right <= both.Left || both.Bottom <= both.Top) return true;
            long style = GetWindowLongPtrW(h, ExStyle);
            if ((style & ClickThrough) != 0) return true;                   // 눌러도 뒤로 넘어가는 투명 창 (오버레이)
            any = true;
            bool thin = (style & Layered) != 0 && (!GetLayeredWindowAttributes(h, out _, out byte alpha, out uint how) || (how & AlphaOn) != 0 && alpha < 255 || (how & ColorKey) != 0);
            if (thin || (style & ToolWindow) != 0) return true;
            long area = (long)(both.Right - both.Left) * (both.Bottom - both.Top);
            if (area > most) (most, by) = (area, h);
            left = left.SelectMany(x => Minus(x, both)).ToList();
            return true;
        }, 0);
        if (left.Count > 0) return new(any, false, "");
        var text = new StringBuilder(200);
        GetWindowTextW(by, text, text.Capacity);
        return new(true, true, text.ToString());
    }

    private static IEnumerable<Rect> Minus(Rect a, Rect b)
    {
        int l = Math.Max(a.Left, b.Left), t = Math.Max(a.Top, b.Top), r = Math.Min(a.Right, b.Right), d = Math.Min(a.Bottom, b.Bottom);
        if (r <= l || d <= t) { yield return a; yield break; }
        if (t > a.Top) yield return a with { Bottom = t };
        if (d < a.Bottom) yield return a with { Top = d };
        if (l > a.Left) yield return new Rect { Left = a.Left, Top = t, Right = l, Bottom = d };
        if (r < a.Right) yield return new Rect { Left = r, Top = t, Right = a.Right, Bottom = d };
    }

    // 눈에 보이는 창 테두리 (Windows 10 부터 진짜 창 크기에는 안 보이는 여백이 붙어 있음)
    private static bool Bounds(nint h, out Rect r) => DwmGetWindowAttribute(h, ExtendedFrame, out r, 16) == 0 || GetWindowRect(h, out r);

    // ================= 디스코드 창 꺼내기 (사람이 누를 때만) =================
    public bool DiscordHidden => OperatingSystem.IsWindows() && DiscordPath() != null && !All().Any(w => w.Discord);

    private static string? DiscordPath()
    {
        string? found = null;
        foreach (var p in Process.GetProcesses())
            using (p)
            {
                if (found != null || !p.ProcessName.StartsWith("Discord", StringComparison.OrdinalIgnoreCase)) continue;
                try { found = p.MainModule?.FileName; } catch { }
            }
        return found;
    }

    public void Bring(ScreenWindow? w, nint front)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (w == null)
        {
            // 알림 영역에만 있음: 켜져 있는 디스코드를 한 번 더 실행하면 디스코드가 자기 창을 도로 띄움
            if (DiscordPath() is { } path)
                try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose(); } catch { }
            return;
        }
        if (IsIconic(w.Handle)) ShowWindowAsync(w.Handle, ShowNoActivate);
        SetWindowPos(w.Handle, front, 0, 0, 0, 0, NoSize | NoMove | NoActivate | AsyncPos);
    }

    public void Thin(nint ours, bool on)
    {
        if (!OperatingSystem.IsWindows() || ours == 0) return;
        long style = GetWindowLongPtrW(ours, ExStyle);
        if ((style & Layered) != 0 == on) return;
        SetWindowLongPtrW(ours, ExStyle, (nint)(on ? style | Layered : style & ~Layered));
        if (on) SetLayeredWindowAttributes(ours, 0, 254, AlphaOn);
    }

    private static Frame? Print(nint h, int width, int height) => Draw(width, height, (dc, _) => PrintWindow(h, dc, ClientOnly | FullContent));

    private static Frame? Copy(nint h, int width, int height)
    {
        var at = new Point();
        ClientToScreen(h, ref at);
        return Draw(width, height, (dc, screen) => BitBlt(dc, 0, 0, width, height, screen, at.X, at.Y, SrcCopy));
    }

    // 점검용: 세 방법을 따로따로
    internal static (Frame? Printed, Frame? Copied, Frame? Captured) AllForTest(nint h)
        => GetClientRect(h, out var r) ? (Print(h, r.Right, r.Bottom), Copy(h, r.Right, r.Bottom), CaptureOnce(h, r)) : default;
    private static Frame? CaptureOnce(nint h, Rect r)
    {
        var one = new DesktopWindows();
        try { return one.Capture(h, r); } finally { one.Rest(); }
    }
    internal static void ShowForTest(nint h, int how) => ShowWindowAsync(h, how);       // 0 숨김, 6 내림, 8 보임

    private static Frame? Draw(int width, int height, Func<nint, nint, bool> draw)
    {
        nint screen = GetDC(0), dc = CreateCompatibleDC(screen);
        var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, Bits = 32 };     // 높이가 음수 = 위에서부터
        nint bitmap = CreateDIBSection(dc, ref info, 0, out nint bits, 0, 0), old = 0;
        try
        {
            if (bitmap == 0) return null;
            old = SelectObject(dc, bitmap);
            if (!draw(dc, screen)) return null;
            GdiFlush();
            var data = new byte[width * height * 4];
            Marshal.Copy(bits, data, 0, data.Length);
            return new Frame(width, height, data);
        }
        finally
        {
            if (old != 0) SelectObject(dc, old);
            if (bitmap != 0) DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(0, screen);
        }
    }

    // 가운데 절반이 한 가지 색뿐이면 못 찍은 것
    private static bool Blank(Frame f)
    {
        int first = -1;
        for (int y = f.Height / 4; y < f.Height * 3 / 4; y += 7)
            for (int x = f.Width / 4; x < f.Width * 3 / 4; x += 7)
            {
                int p = (y * f.Width + x) * 4, c = f.Data[p] | f.Data[p + 1] << 8 | f.Data[p + 2] << 16;
                if (first < 0) first = c;
                else if (c != first) return false;
            }
        return true;
    }

    // ================= Win32 =================
    private const uint ClientOnly = 1, FullContent = 2, SrcCopy = 0x00CC0020;
    private const int Cloaked = 14, ExtendedFrame = 9, ExStyle = -20, ShowNoActivate = 4;
    private const long Layered = 0x80000, ClickThrough = 0x20, ToolWindow = 0x80;
    private const uint AlphaOn = 2, ColorKey = 1, NoSize = 1, NoMove = 2, NoActivate = 0x10, AsyncPos = 0x4000;

    [StructLayout(LayoutKind.Sequential)] private record struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public int Size, Width, Height;
        public short Planes, Bits;
        public int Compression, ImageSize, XPels, YPels, Used, Important, Colors;
    }
    private delegate bool EnumProc(nint window, nint data);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc proc, nint data);
    [DllImport("user32.dll")] private static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] private static extern int GetWindowTextLengthW(nint h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowTextW(nint h, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint h, out Rect r);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint h, ref Point p);
    [DllImport("user32.dll")] private static extern bool PrintWindow(nint h, nint dc, uint flags);
    [DllImport("user32.dll")] private static extern nint GetDC(nint h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateDIBSection(nint dc, ref BitmapInfo info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint o);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint o);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int fx, int fy, uint how);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int what, out int value, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmGetWindowAttribute(nint h, int what, out Rect value, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint h, out Rect r);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint h, int what);
    [DllImport("user32.dll")] private static extern nint SetWindowLongPtrW(nint h, int what, nint value);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint how);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(nint h, uint key, byte alpha, uint how);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint h, int how);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint h, nint after, int x, int y, int w, int t, uint how);
}
