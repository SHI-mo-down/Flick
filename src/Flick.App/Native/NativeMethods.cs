// 封装进程、剪贴板、显示器和窗口所需的 Win32 调用。
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Flick.Native;

internal static class NativeMethods
{
    // ---------------------------------------------------------------- 内存
    [StructLayout(LayoutKind.Sequential)]
    public struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_MEMORY_COUNTERS
    {
        public uint cb;
        public uint PageFaultCount;
        public UIntPtr PeakWorkingSetSize;
        public UIntPtr WorkingSetSize;
        public UIntPtr QuotaPeakPagedPoolUsage;
        public UIntPtr QuotaPagedPoolUsage;
        public UIntPtr QuotaPeakNonPagedPoolUsage;
        public UIntPtr QuotaNonPagedPoolUsage;
        public UIntPtr PagefileUsage;
        public UIntPtr PeakPagefileUsage;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    // ---------------------------------------------------------------- 工作集
    public const int PROCESS_QUERY_INFORMATION = 0x0400;
    public const int PROCESS_SET_QUOTA = 0x0100;

    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool EmptyWorkingSet(IntPtr hProcess);

    [DllImport("psapi.dll", SetLastError = true)]
    public static extern bool GetProcessMemoryInfo(IntPtr hProcess,
        ref PROCESS_MEMORY_COUNTERS counters, uint cb);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(int access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern bool CloseHandle(IntPtr h);

    // ---------------------------------------------------------------- 窗口
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hwnd);

    public static void RestoreForegroundWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero && IsWindowVisible(hwnd) && !IsIconic(hwnd))
            SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    // ---------------------------------------------------------------- 显示器与坐标
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT(int x, int y)
    {
        public int X = x;
        public int Y = y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public uint Size;
        public RECT Bounds, Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string Device;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DISPLAY_DEVICE
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, IntPtr bounds, IntPtr data);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFOEX info);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE info, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, uint flags);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private const int VK_LBUTTON = 0x01;

    /// <summary>左键是否仍按着。用于鼠标捕获失效时的兜底判断。</summary>
    public static bool IsLeftButtonDown() => (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;

    public static bool TryGetCursor(out Point point)
    {
        var ok = GetCursorPos(out var raw);
        point = new Point(raw.X, raw.Y);
        return ok;
    }

    public static void MoveWindow(IntPtr hwnd, Point position) =>
        SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(position.X), (int)Math.Round(position.Y),
            0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    public static void PutBehind(IntPtr hwnd, IntPtr front) =>
        SetWindowPos(hwnd, front, 0, 0, 0, 0, SWP_NOSIZE | SWP_NOMOVE | SWP_NOACTIVATE);

    internal readonly record struct MonitorArea(IntPtr Handle, RECT Work, string Device)
    {
        // 目标屏还没有窗口时，按显示器查询其有效缩放。
        public double Scale => GetDpiForMonitor(Handle, 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;

        public string ScreenKey
        {
            get
            {
                var display = new DISPLAY_DEVICE { Size = (uint)Marshal.SizeOf<DISPLAY_DEVICE>() };
                const uint deviceInterfaceName = 1;
                return EnumDisplayDevices(Device, 0, ref display, deviceInterfaceName)
                    && !string.IsNullOrWhiteSpace(display.DeviceId) ? display.DeviceId : Device;
            }
        }

        public Rect Centered(double widthDip, double heightDip)
        {
            var scale = Scale;
            var width = widthDip * scale;
            var height = heightDip * scale;
            return new Rect(Work.Left + (Work.Width - width) / 2, Work.Top + (Work.Height - height) / 2,
                width, height);
        }
    }

    public static MonitorArea? ReadMonitor(IntPtr handle)
    {
        var info = new MONITORINFOEX { Size = (uint)Marshal.SizeOf<MONITORINFOEX>() };
        return GetMonitorInfo(handle, ref info) ? new MonitorArea(handle, info.Work, info.Device) : null;
    }

    public static MonitorArea? MonitorAt(Point point) =>
        ReadMonitor(MonitorFromPoint(new POINT((int)Math.Round(point.X), (int)Math.Round(point.Y)), 2));

    public static MonitorArea? PrimaryMonitor() => ReadMonitor(MonitorFromPoint(new POINT(0, 0), 1));

    public static MonitorArea? FindMonitor(string? screenKey)
    {
        if (!string.IsNullOrEmpty(screenKey))
        {
            MonitorArea? match = null;
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
            {
                if (ReadMonitor(monitor) is not { } area
                    || !string.Equals(area.ScreenKey, screenKey, StringComparison.OrdinalIgnoreCase))
                    return true;
                match = area;
                return false;
            }, IntPtr.Zero);
            if (match is not null) return match;
        }
        return PrimaryMonitor();
    }

    // ---------------------------------------------------------------- 全屏检测
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder lpClassName, int nMaxCount);

    /// <summary>桌面和任务栏这几个窗口天生铺满整屏，不能当全屏应用处理。</summary>
    private static readonly string[] ShellClasses =
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow", "SysShadow"
    };

    private static bool IsShellWindow(IntPtr hwnd)
    {
        var buffer = new System.Text.StringBuilder(256);
        if (GetClassName(hwnd, buffer, buffer.Capacity) <= 0) return false;
        var name = buffer.ToString();
        foreach (var shell in ShellClasses)
            if (string.Equals(name, shell, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    /// <summary>
    /// 前台窗口正好铺满所在显示器 → 认为全屏（游戏、全屏视频、演示）。
    /// 用整块矩形相等来判断，比"有没有边框"稳。
    /// </summary>
    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    /// <summary>
    /// 把窗口真正推到前台。竖轨本身是"不激活"窗口，进程从来不是前台进程，
    /// 所以系统会拒绝普通的 Activate()。前台被锁住时借用前台线程的输入队列。
    /// </summary>
    public static void ForceForeground(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        SetForegroundWindow(hwnd);
        if (GetForegroundWindow() == hwnd) return;

        var foreground = GetForegroundWindow();
        var fgThread = foreground == IntPtr.Zero ? 0 : GetWindowThreadProcessId(foreground, out _);
        var ourThread = GetCurrentThreadId();
        if (fgThread == 0 || fgThread == ourThread)
        {
            SetFocus(hwnd);
            return;
        }

        AttachThreadInput(fgThread, ourThread, true);
        try
        {
            SetForegroundWindow(hwnd);
            SetFocus(hwnd);
        }
        finally
        {
            AttachThreadInput(fgThread, ourThread, false);
        }
    }

    public static bool IsForegroundFullscreen()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;

        // 点一下桌面，前台就变成铺满整屏的 Progman；
        // 不排除它的话竖轨会被当成"进了全屏游戏"而躲起来。
        if (IsShellWindow(hwnd)) return false;

        if (!GetWindowRect(hwnd, out var win)) return false;
        var monitor = MonitorFromWindow(hwnd, 2 /*MONITOR_DEFAULTTONEAREST*/);
        if (monitor == IntPtr.Zero) return false;

        var mi = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref mi)) return false;

        return win.Left <= mi.rcMonitor.Left && win.Top <= mi.rcMonitor.Top
            && win.Right >= mi.rcMonitor.Right && win.Bottom >= mi.rcMonitor.Bottom;
    }

    // ---------------------------------------------------------------- 剪贴板
    public const uint CF_UNICODETEXT = 13;
    public const uint CF_HDROP = 15;
    public const uint CF_DIB = 8;
    public const uint CF_BITMAP = 2;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool OpenClipboard(IntPtr hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    public static extern IntPtr GetClipboardData(uint uFormat);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool IsClipboardFormatAvailable(uint format);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern uint DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder? lpszFile, uint cch);

    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalLock(IntPtr hMem);

    [DllImport("kernel32.dll")]
    public static extern bool GlobalUnlock(IntPtr hMem);

    // ---------------------------------------------------------------- 扩展样式
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

    /// <summary>不进 Alt+Tab、点击不抢焦点。</summary>
    public static void MakeToolWindow(IntPtr hwnd, bool mouseThrough = false)
    {
        var flags = WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | (mouseThrough ? WS_EX_TRANSPARENT : 0);
        if (IntPtr.Size == 8)
        {
            var cur = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(cur | (uint)flags));
        }
        else
        {
            var cur = GetWindowLong32(hwnd, GWL_EXSTYLE);
            SetWindowLong32(hwnd, GWL_EXSTYLE, cur | flags);
        }
    }
}
