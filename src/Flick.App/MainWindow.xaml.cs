using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Flick.Native;
using Flick.Services;

namespace Flick;

public partial class MainWindow : Window
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int CellCount = 6;

    // 窗口比可见卡片大 10px（四周），给阴影留画布
    private const double ShadowPad = 10;
    private const double RightGap = 20;

    private static readonly Brush SunkenBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF0, 0xEE, 0xE6)));
    private static readonly Brush SoftBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xF3, 0xE2, 0xD9)));
    private static readonly Brush SoftHoverBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEB, 0xD3, 0xC7)));
    private static readonly Brush InkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x1E, 0x1D)));
    private static readonly Brush PlaceholderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x8A, 0x87, 0x80)));

    /// <summary>越往上越红：底下珊瑚，顶上深红。低占用时只看得到珊瑚那一段。</summary>
    private static readonly Brush[] Fills = BuildFills();

    private readonly SystemMonitor _monitor = new();
    private readonly Border[] _cpuCells = new Border[CellCount];
    private readonly Border[] _memCells = new Border[CellCount];
    private readonly DispatcherTimer _timer;

    private HwndSource? _source;
    private bool _busy;
    private bool _clipboardPaused;
    private bool _hiddenForFullscreen;

    public MainWindow()
    {
        InitializeComponent();

        BuildMeter(CpuMeter, _cpuCells);
        BuildMeter(MemMeter, _memCells);

        _monitor.Sample();
        Render();
        ShowClipboard(ClipboardInfo.Read());   // 启动时先读一次已有内容

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnTick, Dispatcher);
        _timer.Start();

        FlickButton.MouseLeftButtonUp += OnFlick;
        FlickButton.MouseEnter += (_, _) => { if (!_busy) FlickButton.Background = SoftHoverBrush; };
        FlickButton.MouseLeave += (_, _) => { if (!_busy) FlickButton.Background = SoftBrush; };

        Card.ContextMenu = BuildMenu();

        Loaded += (_, _) => { Reposition(); ScheduleSelfTrim(); };
        SizeChanged += (_, _) => Reposition();
    }

    // ---------------------------------------------------------------- 窗口
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.MakeToolWindow(hwnd);

        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);

        NativeMethods.AddClipboardFormatListener(hwnd);
        Reposition();
    }

    protected override void OnClosed(EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) NativeMethods.RemoveClipboardFormatListener(hwnd);
        _source?.RemoveHook(WndProc);
        _timer.Stop();
        base.OnClosed(e);
    }

    /// <summary>贴右侧、垂直居中。可见卡片的右边缘离屏幕 20px。</summary>
    private void Reposition()
    {
        if (ActualHeight <= 0) return;
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - RightGap - Width + ShadowPad;
        Top = wa.Top + (wa.Height - ActualHeight) / 2.0;
    }

    private ContextMenu BuildMenu()
    {
        var pause = new MenuItem { Header = "暂停剪贴板提示" };
        pause.Click += (_, _) =>
        {
            _clipboardPaused = !_clipboardPaused;
            pause.Header = _clipboardPaused ? "继续剪贴板提示" : "暂停剪贴板提示";
        };

        var free = new MenuItem { Header = "释放自身内存" };
        free.Click += (_, _) => TrimSelf();

        var quit = new MenuItem { Header = "退出 FLICK" };
        quit.Click += (_, _) => Close();

        var menu = new ContextMenu();
        menu.Items.Add(pause);
        menu.Items.Add(free);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        return menu;
    }

    /// <summary>
    /// WPF 启动后会把一大堆托管页和 JIT 页留在工作集里，几分钟都不会放。
    /// 一个"性能工具"自己占 140MB 说不过去，所以窗口稳定后主动放一次。
    /// 只做一次：反复清自己会造成缺页，反而变慢。
    /// </summary>
    private void ScheduleSelfTrim()
    {
        var once = new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.ApplicationIdle, (s, e) =>
        {
            ((DispatcherTimer)s!).Stop();
            TrimSelf();
        }, Dispatcher);
        once.Start();

        // 之后每 5 分钟放一次，让它长期待在 30–50MB 区间而不是一路涨
        var periodic = new DispatcherTimer(TimeSpan.FromMinutes(5), DispatcherPriority.ApplicationIdle,
            (_, _) => TrimSelf(), Dispatcher);
        periodic.Start();
    }

    private void TrimSelf()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var h = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_SET_QUOTA | NativeMethods.PROCESS_QUERY_INFORMATION,
            false, Environment.ProcessId);
        if (h == IntPtr.Zero) return;
        try { NativeMethods.EmptyWorkingSet(h); }
        finally { NativeMethods.CloseHandle(h); }
    }

    // ---------------------------------------------------------------- 绘制
    private void BuildMeter(Panel panel, Border[] cells)
    {
        for (var i = 0; i < CellCount; i++)
        {
            var cell = new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(2),
                Background = SunkenBrush,
                Margin = new Thickness(0, 0, 0, i == CellCount - 1 ? 0 : 3)
            };
            cells[i] = cell;
            panel.Children.Add(cell);
        }
    }

    private void Render()
    {
        Paint(_cpuCells, _monitor.CpuPercent);
        Paint(_memCells, _monitor.MemoryPercent);
    }

    private static void Paint(Border[] cells, double percent)
    {
        var lit = Math.Clamp((int)Math.Round(percent / 100.0 * cells.Length), 0, cells.Length);
        for (var i = 0; i < cells.Length; i++)
        {
            var isLit = i >= cells.Length - lit;
            var brush = isLit ? Fills[i] : SunkenBrush;
            if (!ReferenceEquals(cells[i].Background, brush)) cells[i].Background = brush;
        }
    }

    private static Brush[] BuildFills()
    {
        var accent = Color.FromRgb(0xD9, 0x77, 0x57);
        var danger = Color.FromRgb(0xB2, 0x3A, 0x2E);
        var fills = new Brush[CellCount];
        for (var i = 0; i < CellCount; i++)
        {
            var t = (double)(CellCount - 1 - i) / (CellCount - 1);   // 0 = 底，1 = 顶
            fills[i] = Freeze(new SolidColorBrush(Color.FromRgb(
                (byte)(accent.R + (danger.R - accent.R) * t),
                (byte)(accent.G + (danger.G - accent.G) * t),
                (byte)(accent.B + (danger.B - accent.B) * t))));
        }
        return fills;
    }

    private static Brush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }

    // ---------------------------------------------------------------- 行为
    private void OnTick(object? sender, EventArgs e)
    {
        _monitor.Sample();
        if (!_busy) Render();
        UpdateFullscreenVisibility();
    }

    /// <summary>前台是铺满整块屏幕的应用（游戏 / 全屏视频）时自动躲起来。</summary>
    private void UpdateFullscreenVisibility()
    {
        var fullscreen = NativeMethods.IsForegroundFullscreen();
        if (fullscreen == _hiddenForFullscreen) return;

        _hiddenForFullscreen = fullscreen;
        Visibility = fullscreen ? Visibility.Hidden : Visibility.Visible;
        if (!fullscreen) Reposition();
    }

    private async void OnFlick(object sender, MouseButtonEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        e.Handled = true;

        FlickButton.Background = SoftHoverBrush;
        FlickText.Text = "写回中…";

        var before = _monitor.AvailableBytes;
        var foreground = ForegroundPid();

        // T1：只清"同用户、非前台、非系统"的进程，全程不需要管理员
        await Task.Run(() => MemoryCleaner.Trim(Environment.ProcessId, foreground));

        // 脏页要先写回磁盘才会转成可用的备用页，这一步急不得（实测 0.8–1.5s）
        await Task.Delay(1200);
        _monitor.Sample();
        Render();
        ShowClipboard(ClipboardInfo.Read());   // 启动时先读一次已有内容

        var delta = (long)_monitor.AvailableBytes - (long)before;
        FlickText.Text = delta > 0 ? $"↓{delta / 1073741824.0:0.0}G" : "—";

        await Task.Delay(2200);

        FlickText.Text = "FLICK";
        FlickButton.Background = SoftBrush;
        _busy = false;
        Render();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE && !_clipboardPaused)
        {
            ShowClipboard(ClipboardInfo.Read());
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void ShowClipboard(ClipInfo info)
    {
        ClipLine.Text = info.Label;
        ClipLine.Foreground = info.Kind == ClipKind.None ? PlaceholderBrush : InkBrush;
    }

    private static int ForegroundPid()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return -1;
        NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }
}
