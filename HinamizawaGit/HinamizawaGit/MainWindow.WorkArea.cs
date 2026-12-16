using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Shell;

namespace HinamizawaGit;

// 최대화할 때 작업 표시줄을 덮지 않게.
// 테두리 없는 창(WindowStyle=None)을 최대화하면 Windows 가 모니터 전체(+테두리 두께만큼 밖)로 키움.
// 그러면 작업 표시줄이 창 밑에 깔려서 안 눌리고, 자동 숨기기 작업 표시줄은 "전체 화면 앱"으로 보고 안 올라옴.
// -> WM_GETMINMAXINFO 에서 최대화 위치·크기를 그 모니터의 작업 영역(작업 표시줄을 뺀 곳)으로 정함.
//    작업 표시줄이 자동 숨기기면 그쪽 가장자리를 2픽셀 비워서 마우스를 대면 올라오게 함
public partial class MainWindow
{
    private const int WM_GETMINMAXINFO = 0x0024;
    private const int MONITOR_DEFAULTTONEAREST = 2;
    private const int ABM_GETAUTOHIDEBAREX = 0x0B;
    private const int AutoHideGap = 2;
    private static readonly Thickness ResizeBorder = new(6);   // MainWindow.xaml 의 WindowChrome ResizeBorderThickness

    private void HookWorkArea()
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        source?.AddHook(WorkAreaHook);
    }

    private static IntPtr WorkAreaHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // handled 는 그대로 둠: WPF 가 이어서 MinWidth/MinHeight 를 ptMinTrackSize 에 넣음
        if (msg == WM_GETMINMAXINFO) FitMaximizeToWorkArea(hwnd, lParam);
        return IntPtr.Zero;
    }

    private static void FitMaximizeToWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return;
        var area = MaximizedArea(info.rcMonitor, info.rcWork, AutoHideTaskbarEdge(info.rcMonitor));

        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        // 위치는 모니터 왼쪽 위 기준
        mmi.ptMaxPosition = new POINT { X = area.Left - info.rcMonitor.Left, Y = area.Top - info.rcMonitor.Top };
        mmi.ptMaxSize = new POINT { X = area.Right - area.Left, Y = area.Bottom - area.Top };
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    // 최대화할 곳: 작업 영역. 작업 영역이 모니터 전체(= 자동 숨기기)면 작업 표시줄 쪽만 2픽셀 비움
    internal static RECT MaximizedArea(RECT monitor, RECT work, int autoHideEdge)
    {
        var r = work;
        bool full = work.Left == monitor.Left && work.Top == monitor.Top && work.Right == monitor.Right && work.Bottom == monitor.Bottom;
        if (!full) return r;
        switch (autoHideEdge)
        {
            case 0: r.Left += AutoHideGap; break;     // ABE_LEFT
            case 1: r.Top += AutoHideGap; break;      // ABE_TOP
            case 2: r.Right -= AutoHideGap; break;    // ABE_RIGHT
            case 3: r.Bottom -= AutoHideGap; break;   // ABE_BOTTOM
        }
        return r;
    }

    // 이 모니터에서 자동 숨기기 작업 표시줄이 붙은 가장자리. 없으면 -1
    private static int AutoHideTaskbarEdge(RECT monitor)
    {
        try
        {
            for (int edge = 0; edge < 4; edge++)
            {
                var data = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), uEdge = edge, rc = monitor };
                if (SHAppBarMessage(ABM_GETAUTOHIDEBAREX, ref data) != IntPtr.Zero) return edge;
            }
        }
        catch
        {
            // 셸이 없는 환경
        }
        return -1;
    }

    // 최대화면 테두리(크기 조절 띠)를 없앰: 화면 가장자리에서 크기 조절 화살표가 안 나오게
    private void UpdateChromeForState()
    {
        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome == null || chrome.IsFrozen) return;
        chrome.ResizeBorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : ResizeBorder;
    }

    // 점검용: 최대화한 창이 작업 영역 안에 딱 맞는지 ("창 / 작업 영역 / 모니터" 픽셀)
    public (RECT Window, RECT Work, RECT Monitor) WindowAndWorkAreaForTest
    {
        get
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            GetWindowRect(hwnd, out var rect);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            GetMonitorInfo(MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST), ref info);
            return (rect, MaximizedArea(info.rcMonitor, info.rcWork, AutoHideTaskbarEdge(info.rcMonitor)), info.rcMonitor);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public override string ToString() => $"{Left},{Top} {Right - Left}x{Bottom - Top}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public int dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uCallbackMessage, uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("shell32.dll")]
    private static extern IntPtr SHAppBarMessage(int message, ref APPBARDATA data);
}
