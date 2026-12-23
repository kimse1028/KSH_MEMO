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

// 창 목록과 그림 한 장. 점검 모드는 그린 화면으로 바꿔 끼움
public interface IWindows
{
    IReadOnlyList<ScreenWindow> All();
    bool Minimized(ScreenWindow w);
    Frame? Grab(ScreenWindow w);                // 창이 닫혔거나 못 찍으면 null
}

// Windows: 보이는 그림만 복사해 옴. 다른 프로그램의 메모리·통신은 건드리지 않음
//  1) PrintWindow (다른 창에 가려져 있어도 찍힘)  2) 까맣게만 나오면 화면에서 그 자리를 그대로 복사 (가려지면 안 됨)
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

    private bool _copyScreen;                   // 앞 창에서 PrintWindow 가 까맣게 나왔음
    private nint _last;

    public Frame? Grab(ScreenWindow w)
    {
        if (!OperatingSystem.IsWindows() || !IsWindow(w.Handle) || IsIconic(w.Handle)) return null;
        if (!GetClientRect(w.Handle, out var r) || r.Right < 200 || r.Bottom < 150) return null;
        if (_last != w.Handle) (_last, _copyScreen) = (w.Handle, false);
        if (!_copyScreen)
        {
            var printed = Print(w.Handle, r.Right, r.Bottom);
            if (printed != null && !Blank(printed)) return printed;
        }
        var copied = Copy(w.Handle, r.Right, r.Bottom);
        _copyScreen = copied != null && !Blank(copied);
        return copied;
    }

    private static Frame? Print(nint h, int width, int height) => Draw(width, height, (dc, _) => PrintWindow(h, dc, ClientOnly | FullContent));

    private static Frame? Copy(nint h, int width, int height)
    {
        var at = new Point();
        ClientToScreen(h, ref at);
        return Draw(width, height, (dc, screen) => BitBlt(dc, 0, 0, width, height, screen, at.X, at.Y, SrcCopy));
    }

    // 점검용: 두 방법을 따로따로
    internal static (Frame? Printed, Frame? Copied) BothForTest(nint h)
        => GetClientRect(h, out var r) ? (Print(h, r.Right, r.Bottom), Copy(h, r.Right, r.Bottom)) : (null, null);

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
    private const int Cloaked = 14;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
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
}
