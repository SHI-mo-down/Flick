// 维护竖轨仪表、剪贴板、清理以及拖动停靠和设置入口。
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Flick.Native;
using Flick.Services;

namespace Flick;

public partial class MainWindow : Window
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_CANCELMODE = 0x001F;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int SPI_SETWORKAREA = 0x002F;
    private const int CellCount = 6;
    private const double CellHeight = 9;
    private const double CellGap = 3;

    private const double ShadowPad = 10;
    private const double SideGap = 20;
    private const double VerticalGap = 12;
    private const double DragThreshold = 6;

    private static readonly Brush SunkenBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x34, 0x2D, 0x27)));
    private static readonly Brush SoftBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xEE, 0xE4, 0xD8)));
    private static readonly Brush SoftHoverBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE6, 0xD6, 0xC8)));
    private static readonly Brush InkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x1E, 0x1D)));
    private static readonly Brush PlaceholderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x68, 0x59, 0x4A)));

    /// <summary>越往上越红：底下珊瑚，顶上深红。低占用时只看得到珊瑚那一段。</summary>
    private static readonly Brush[] Fills = BuildFills();

    private readonly SystemMonitor _monitor = new();
    private readonly Border[] _cpuCells = new Border[CellCount];
    private readonly Border[] _memCells = new Border[CellCount];
    private readonly DispatcherTimer _timer;
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly TranslateTransform _snapProgress = new();

    private HwndSource? _source;
    private IntPtr _hwnd;
    private bool _busy;
    private bool _hiddenForFullscreen;
    private bool _captured;
    private bool _geometryQueued;
    private bool _snapping;
    private bool _closed;
    private Point _snapFrom;
    private Point _snapTarget;
    private Point _pointerDown;
    private Vector _grabDip;
    private double _pressScale;
    private Press _press;
    private HotZoneWindow? _hotZone;
    private SettingsWindow? _settingsWindow;
    private IntPtr _beforeMenu;

    private enum Press { None, Rail, Button, Dragging }

    public MainWindow()
    {
        InitializeComponent();

        BuildMeter(CpuMeter, _cpuCells);
        BuildMeter(MemMeter, _memCells);

        _monitor.Sample();
        Render();
        _settings.Autostart = AutoStart.IsEnabled();
        RefreshClipboard();

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnTick, Dispatcher);
        _timer.Start();

        FlickButton.MouseEnter += (_, _) => UpdateFlickBackground();
        FlickButton.MouseLeave += (_, _) => UpdateFlickBackground();
        Card.PreviewMouseLeftButtonDown += OnPointerDown;
        Card.PreviewMouseLeftButtonUp += OnPointerUp;
        Card.LostMouseCapture += (_, _) => CancelPress();

        Card.ContextMenu = BuildMenu();
        Card.ContextMenuOpening += (_, _) => _beforeMenu = NativeMethods.GetForegroundWindow();

        Loaded += (_, _) => { Reposition(); ScheduleSelfTrim(); };
        SizeChanged += (_, _) => { if (!_snapping && _press == Press.None) QueueGeometry(); };
        DpiChanged += (_, _) => { if (!_snapping && _press == Press.None) QueueGeometry(); };
    }

    // ---------------------------------------------------------------- 窗口
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.MakeToolWindow(_hwnd);

        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);

        NativeMethods.AddClipboardFormatListener(_hwnd);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        StopSnap();
        CompositionTarget.Rendering -= TrackPress;
        _press = Press.None;
        _hotZone?.Close();
        if (_hwnd != IntPtr.Zero) NativeMethods.RemoveClipboardFormatListener(_hwnd);
        _source?.RemoveHook(WndProc);
        _timer.Stop();
        base.OnClosed(e);
    }

    private void Reposition()
    {
        ApplyDockCorners(docked: true);
        if (!IsLoaded || _closed || NativeMethods.FindMonitor(_settings.DockScreenKey) is not { } monitor) return;
        StopSnap();
        NativeMethods.MoveWindow(_hwnd, DockPoint(monitor));
    }

    private Point DockPoint(NativeMethods.MonitorArea monitor)
    {
        var work = monitor.Work;
        var scale = monitor.Scale;
        // 不再留缝：贴边时卡片直接咬住工作区边缘，看起来是"从屏幕边长出来的"
        var gap = 0.0;
        var x = _settings.DockSide == "left"
            ? work.Left + gap - ShadowPad * scale
            : work.Right - gap - (Width - ShadowPad) * scale;
        var (first, last) = DockRange(monitor, scale);
        var centerY = first + (last - first) * _settings.DockVertical;
        return new Point(x, centerY - ActualHeight * scale / 2);
    }

    /// <summary>
    /// 贴边时把靠屏幕那一侧的上下圆角抹平，卡片看起来粘在屏幕边上；
    /// 拖动过程中恢复四角圆角。
    /// </summary>
    private void ApplyDockCorners(bool docked)
    {
        const double r = 9;
        Card.CornerRadius = !docked
            ? new CornerRadius(r)
            : _settings.DockSide == "left"
                ? new CornerRadius(0, r, r, 0)
                : new CornerRadius(r, 0, 0, r);
    }

    private (double First, double Last) DockRange(NativeMethods.MonitorArea monitor, double scale)
    {
        var halfCard = Card.ActualHeight * scale / 2;
        var halfWork = monitor.Work.Height / 2.0;
        var inset = Math.Min(halfWork, halfCard + VerticalGap * scale);
        return (monitor.Work.Top + inset, monitor.Work.Bottom - inset);
    }

    private void QueueGeometry(bool cancelPress = false)
    {
        if (_closed) return;
        if (cancelPress) CancelPress();
        if (_geometryQueued) return;
        _geometryQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            _geometryQueued = false;
            if (_closed) return;
            if (_press == Press.None) Reposition();
            _settingsWindow?.Recenter();
        }));
    }

    private ContextMenu BuildMenu()
    {
        var menu = new ContextMenu();
        var settings = new MenuItem { Header = "设置" };
        settings.Click += (_, _) =>
        {
            var previous = _beforeMenu;
            var monitor = NativeMethods.MonitorAt(RailCenter());
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                if (monitor is { } area) OpenSettings(area, previous);
            }));
        };

        var hint = new MenuItem { Header = "也可拖到屏幕中央", FontSize = 11, IsEnabled = false };
        var pause = new MenuItem { Header = "暂停剪贴板提示" };
        pause.Click += (_, _) => SetClipboardEnabled(!_settings.ClipboardEnabled);
        menu.Opened += (_, _) => pause.Header = _settings.ClipboardEnabled ? "暂停剪贴板提示" : "继续剪贴板提示";

        var free = new MenuItem { Header = "释放自身内存" };
        free.Click += (_, _) => TrimSelf();

        var quit = new MenuItem { Header = "退出 FLICK" };
        quit.Click += (_, _) => Close();

        menu.Items.Add(settings);
        menu.Items.Add(hint);
        menu.Items.Add(new Separator());
        menu.Items.Add(pause);
        menu.Items.Add(free);
        menu.Items.Add(new Separator());
        menu.Items.Add(quit);
        return menu;
    }

    private void OpenSettings(NativeMethods.MonitorArea monitor, IntPtr previousWindow)
    {
        if (_closed) return;
        if (_settingsWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new SettingsWindow(_settings, SetClipboardEnabled, TrimSelf, Close, monitor, previousWindow);
        _settingsWindow = window;
        window.Closed += (_, _) => _settingsWindow = null;
        window.Open();
    }

    // ---------------------------------------------------------------- 拖动
    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_press != Press.None || _hiddenForFullscreen || !NativeMethods.TryGetCursor(out _pointerDown)
            || !NativeMethods.GetWindowRect(_hwnd, out var bounds)) return;

        var button = FlickButton.IsMouseOver;
        e.Handled = true;
        if (button && _busy) return;

        // 首次交互时 CaptureMouse 偶尔会失败（窗口还没被输入系统"认领"）。
        // 抓不住也不能放弃，否则用户第一次拖会毫无反应，以为程序坏了。
        _captured = Card.CaptureMouse() || Mouse.Capture(Card, CaptureMode.Element);

        StopSnap();
        ApplyDockCorners(docked: false);
        _pressScale = WindowScale();
        _grabDip = (_pointerDown - new Point(bounds.Left, bounds.Top)) / _pressScale;
        _press = button ? Press.Button : Press.Rail;
        if (button) SetButtonPressed(true);
        else Card.Cursor = Cursors.SizeAll;
        CompositionTarget.Rendering += TrackPress;
    }

    private void OnPointerUp(object sender, MouseButtonEventArgs e)
    {
        if (_press == Press.None || !NativeMethods.TryGetCursor(out var pointer)) return;
        e.Handled = true;
        FinishPress(pointer);
    }

    private void TrackPress(object? sender, EventArgs e)
    {
        if (!NativeMethods.TryGetCursor(out var pointer))
        {
            CancelPress();
            return;
        }

        // 按渲染帧合并窗口移动，松手和捕获丢失由 WPF 输入事件处理。
        UpdatePress(pointer);

        // 没抓住鼠标时，MouseUp 送不到我们这里，用按键状态兜底收尾
        if (!_captured && !NativeMethods.IsLeftButtonDown()) FinishPress(pointer);
    }

    private void UpdatePress(Point pointer)
    {
        var moved = (pointer - _pointerDown).LengthSquared >= Math.Pow(DragThreshold * _pressScale, 2);
        if (_press == Press.Button)
        {
            if (moved) CancelPress();
            return;
        }
        if (_press == Press.Rail && !moved) return;
        if (NativeMethods.MonitorAt(pointer) is not { } monitor)
        {
            CancelPress();
            return;
        }

        if (_press == Press.Rail)
        {
            _press = Press.Dragging;
            LiftRail(true, 120);
            _hotZone ??= new HotZoneWindow();
            _hotZone.Present(monitor, _hwnd);
        }

        if (NativeMethods.GetWindowRect(_hwnd, out var bounds))
        {
            var next = pointer - _grabDip * WindowScale();
            if (bounds.Left != Math.Round(next.X) || bounds.Top != Math.Round(next.Y))
                NativeMethods.MoveWindow(_hwnd, next);
        }
        _hotZone!.MoveTo(monitor);
        _hotZone.SetHighlighted(ZoneContains(monitor, RailCenter()));
    }

    private void FinishPress(Point pointer)
    {
        UpdatePress(pointer);
        if (_press == Press.Dragging) UpdateFullscreenVisibility();
        if (_press == Press.None) return;

        var press = _press;
        ClearPress();
        if (press == Press.Dragging)
        {
            _hotZone?.Dismiss();
            var center = RailCenter();
            if (NativeMethods.MonitorAt(pointer) is { } zone && ZoneContains(zone, center))
            {
                var previous = NativeMethods.GetForegroundWindow();
                LiftRail(false, 0);
                Reposition();
                OpenSettings(zone, previous);
            }
            else if (NativeMethods.MonitorAt(center) is { } dock)
            {
                var distance = center.X - (dock.Work.Left + dock.Work.Width / 2.0);
                if (distance != 0) _settings.DockSide = distance < 0 ? "left" : "right";
                _settings.DockScreenKey = dock.ScreenKey;
                var (first, last) = DockRange(dock, dock.Scale);
                _settings.DockVertical = first == last ? 0.5 : Math.Clamp((center.Y - first) / (last - first), 0, 1);
                _settings.Save();
                SnapTo(DockPoint(dock));
            }
            else
            {
                LiftRail(false, 0);
                Reposition();
            }
            return;
        }

        if (press == Press.Button)
        {
            SetButtonPressed(false);
            var inButton = new Rect(FlickButton.RenderSize).Contains(FlickButton.PointFromScreen(pointer));
            if (inButton) RunCleanup();
        }
        Reposition();
    }

    private void CancelPress()
    {
        if (_press == Press.None) return;
        var press = _press;
        ClearPress();
        if (press == Press.Dragging)
        {
            _hotZone?.Dismiss();
            LiftRail(false, 0);
        }
        else if (press == Press.Button) SetButtonPressed(false);
        Reposition();
        ApplyDockCorners(docked: true);
    }

    private void ClearPress()
    {
        _press = Press.None;
        _captured = false;
        CompositionTarget.Rendering -= TrackPress;
        Card.ClearValue(CursorProperty);
        if (Card.IsMouseCaptured) Card.ReleaseMouseCapture();
    }

    private double WindowScale()
    {
        var dpi = NativeMethods.GetDpiForWindow(_hwnd);
        return dpi != 0 ? dpi / 96.0 : VisualTreeHelper.GetDpi(this).DpiScaleX;
    }

    private Point RailCenter()
    {
        if (!NativeMethods.GetWindowRect(_hwnd, out var bounds)) return _pointerDown;
        return new Point(bounds.Left + bounds.Width / 2.0, bounds.Top + bounds.Height / 2.0);
    }

    private static bool ZoneContains(NativeMethods.MonitorArea monitor, Point center)
    {
        var rectangle = monitor.Centered(HotZoneWindow.ZoneWidth, HotZoneWindow.ZoneHeight);
        return center.X >= rectangle.Left && center.X <= rectangle.Right
            && center.Y >= rectangle.Top && center.Y <= rectangle.Bottom;
    }

    private void LiftRail(bool lifted, int duration)
    {
        var scale = lifted ? 1.03 : 1;
        Motion.To(RailScale, ScaleTransform.ScaleXProperty, scale, duration);
        Motion.To(RailScale, ScaleTransform.ScaleYProperty, scale, duration);
        Motion.To(RailShadow, DropShadowEffect.OpacityProperty, lifted ? 0.29 : 0.18, duration);
    }

    private void SnapTo(Point target)
    {
        LiftRail(false, 180);
        if (Motion.Duration(180) == 0 || !NativeMethods.GetWindowRect(_hwnd, out var bounds))
        {
            NativeMethods.MoveWindow(_hwnd, target);
            return;
        }

        _snapFrom = new Point(bounds.Left, bounds.Top);
        _snapTarget = target;
        _snapProgress.X = 0;
        _snapping = true;
        CompositionTarget.Rendering += RenderSnap;
        // 以同一个 WPF 动画时钟提交 X/Y，避免混合 DPI 时分别写坐标触发两次重算。
        Motion.To(_snapProgress, TranslateTransform.XProperty, 1, 180);
    }

    private void RenderSnap(object? sender, EventArgs e)
    {
        var progress = _snapProgress.X;
        NativeMethods.MoveWindow(_hwnd, _snapFrom + (_snapTarget - _snapFrom) * progress);
        if (progress >= 1)
        {
            StopSnap();
            QueueGeometry();
        }
    }

    private void StopSnap()
    {
        if (!_snapping) return;
        _snapping = false;
        CompositionTarget.Rendering -= RenderSnap;
        _snapProgress.BeginAnimation(TranslateTransform.XProperty, null);
    }

    private void SetButtonPressed(bool pressed)
    {
        var scale = pressed ? 0.98 : 1;
        Motion.To(FlickScale, ScaleTransform.ScaleXProperty, scale, 80);
        Motion.To(FlickScale, ScaleTransform.ScaleYProperty, scale, 80);
        UpdateFlickBackground();
    }

    private void UpdateFlickBackground() =>
        FlickButton.Background = _busy || _press == Press.Button || FlickButton.IsMouseOver ? SoftHoverBrush : SoftBrush;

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
                Height = CellHeight,
                CornerRadius = new CornerRadius(2),
                Background = SunkenBrush,
                Margin = new Thickness(0, 0, 0, i == CellCount - 1 ? 0 : CellGap)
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
        if (fullscreen)
        {
            Card.ContextMenu.IsOpen = false;
            CancelPress();
            Reposition();
            Hide();
        }
        else
        {
            Reposition();
            Show();
        }
    }

    private async void RunCleanup()
    {
        if (_busy) return;
        _busy = true;

        FlickButton.Background = SoftHoverBrush;
        FlickText.Text = "写回中…";

        var before = _monitor.AvailableBytes;
        var foreground = ForegroundPid();

        // T1：只清"同用户、非前台、非系统"的进程，全程不需要管理员
        await Task.Run(() => MemoryCleaner.Trim(Environment.ProcessId, foreground));

        // 脏页要先写回磁盘才会转成可用的备用页，这一步急不得（实测 0.8–1.5s）
        await Task.Delay(1200);
        if (_closed) return;
        _monitor.Sample();
        Render();
        RefreshClipboard();

        var delta = (long)_monitor.AvailableBytes - (long)before;
        FlickText.Text = delta > 0 ? $"↓{delta / 1073741824.0:0.0}G" : "—";

        await Task.Delay(2200);
        if (_closed) return;

        FlickText.Text = "FLICK";
        _busy = false;
        UpdateFlickBackground();
        Render();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_CLIPBOARDUPDATE)
        {
            RefreshClipboard();
            handled = true;
        }
        else if (msg == WM_DISPLAYCHANGE || (msg == WM_SETTINGCHANGE && wParam.ToInt64() == SPI_SETWORKAREA))
        {
            QueueGeometry(cancelPress: true);
        }
        else if (msg == WM_CANCELMODE)
        {
            CancelPress();
        }
        return IntPtr.Zero;
    }

    private void SetClipboardEnabled(bool enabled)
    {
        if (_settings.ClipboardEnabled == enabled) return;
        _settings.ClipboardEnabled = enabled;
        RefreshClipboard();
        _settings.Save();
        _settingsWindow?.SyncClipboard();
    }

    private void RefreshClipboard()
    {
        if (_settings.ClipboardEnabled) ShowClipboard(ClipboardInfo.Read());
        else ClipLine.Text = "";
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
