using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Flick;

internal sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8001;
    private const int WmContextMenu = 0x007B;
    private const int WmLeftButtonUp = 0x0202;
    private const int WmRightButtonUp = 0x0205;
    private const int NinSelect = 0x0400;
    private const int NinKeySelect = 0x0401;
    private const uint NimAdd = 0;
    private const uint NimModify = 1;
    private const uint NimDelete = 2;
    private const uint NimSetVersion = 4;
    private const uint NifMessage = 1;
    private const uint NifIcon = 2;
    private const uint NifTip = 4;
    private const uint NifShowTip = 0x80;

    private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");

    private readonly Action _toggleRail;
    private readonly Action _openMenu;
    private NotifyIconData _data;
    private bool _added;
    private Icon? _iconOwner;
    private bool _version4;
    private int _memoryPercent;
    private string _cleanModeLabel;

    public TrayIcon(IntPtr window, int memoryPercent, string cleanModeLabel, Action toggleRail, Action openMenu)
    {
        _toggleRail = toggleRail;
        _openMenu = openMenu;
        _memoryPercent = memoryPercent;
        _cleanModeLabel = cleanModeLabel;
        _data = new NotifyIconData
        {
            Size = (uint)Marshal.SizeOf<NotifyIconData>(),
            Window = window,
            Id = 1,
            Message = CallbackMessage,
            Icon = LoadTrayIcon(),
            Tip = Tooltip(memoryPercent, cleanModeLabel),
            Info = "",
            InfoTitle = "",
        };
        Add();
    }

    public void UpdateTooltip(int memoryPercent, string cleanModeLabel)
    {
        if (_data.Icon == IntPtr.Zero || (_added && _memoryPercent == memoryPercent && _cleanModeLabel == cleanModeLabel)) return;
        _data.Tip = Tooltip(memoryPercent, cleanModeLabel);
        _memoryPercent = memoryPercent;
        _cleanModeLabel = cleanModeLabel;
        if (!_added)
        {
            Add();
            return;
        }

        _data.Flags = NifTip | (_version4 ? NifShowTip : 0);
        _added = Shell_NotifyIcon(NimModify, ref _data);
    }

    public bool HandleMessage(int message, IntPtr lParam)
    {
        if (TaskbarCreated != 0 && message == TaskbarCreated)
        {
            Add();
            return true;
        }
        if (message != CallbackMessage || !_added) return false;

        var notification = (int)(lParam.ToInt64() & 0xffff);
        if (_version4 ? notification is NinSelect or NinKeySelect : notification == WmLeftButtonUp)
            _toggleRail();
        else if (notification == (_version4 ? WmContextMenu : WmRightButtonUp))
            _openMenu();
        return true;
    }

    public void Dispose()
    {
        if (_data.Icon == IntPtr.Zero) return;
        Shell_NotifyIcon(NimDelete, ref _data);
        _iconOwner?.Dispose();
        _iconOwner = null;
        _data.Icon = IntPtr.Zero;
        _added = false;
    }

    private void Add()
    {
        if (_data.Icon == IntPtr.Zero) return;
        // NIF_SHOWTIP 只对 NIM_SETVERSION 有意义，混进 NIM_ADD 会让调用失败
        _data.Flags = NifMessage | NifIcon | NifTip;
        _added = Shell_NotifyIcon(NimAdd, ref _data);

        _data.Version = 4;
        _version4 = _added && Shell_NotifyIcon(NimSetVersion, ref _data);
    }

    private static string Tooltip(int memoryPercent, string cleanModeLabel) => $"FLICK · 内存 {memoryPercent}% · {cleanModeLabel}";

    /// <summary>从内嵌资源加载托盘图标；按任务栏明暗选择深/浅两种配色。</summary>
    private IntPtr LoadTrayIcon()
    {
        var name = IsLightTaskbar() ? "Flick.tray-dark.ico" : "Flick.tray-light.ico";
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream(name);
        if (stream is null) return IntPtr.Zero;

        _iconOwner = new Icon(stream, SmallIconSize, SmallIconSize);
        return _iconOwner.Handle;
    }

    private static int SmallIconSize =>
        Math.Max(16, GetSystemMetrics(SmCxSmIcon));

    /// <summary>浅色任务栏要用深墨图标，深色任务栏要用白色图标。</summary>
    private static bool IsLightTaskbar()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("SystemUsesLightTheme") is int light && light != 0;
        }
        catch { return false; }
    }

    private const int SmCxSmIcon = 49;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public IntPtr Window;
        public uint Id, Flags, Message;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterWindowMessage(string name);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
