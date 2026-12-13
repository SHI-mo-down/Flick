// 维护竖轨仪表、剪贴板、清理以及拖动停靠和设置入口。
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Flick.Native;
using Flick.Services;

namespace Flick;

public partial class MainWindow : Window
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    private const int WM_CANCELMODE = 0x001F;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_DISPLAYCHANGE = 0x007E;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const int SPI_SETWORKAREA = 0x002F;
    private const int CellCount = 6;
    private const int IdleSlideDuration = 260;
    private const int IdleTextDuration = 80;
    private const int IdlePanelDuration = 140;

    private const double ShadowPad = 10;
    private const double VerticalGap = 12;
    private const double DragThreshold = 6;
    private const long TrimThresholdBytes = 64L * 1024 * 1024;

    private static readonly Color SunkenBrushColor = Color.FromRgb(0xFF, 0xF1, 0xDA);
    private static readonly Color IdleSunkenColor = Color.FromRgb(0xE8, 0xDF, 0xD1);
    private static readonly Brush LitBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xC8, 0x6A, 0x43)));
    private static readonly Color SoftColor = Color.FromRgb(0xEE, 0xD9, 0xBF);
    private static readonly Color SoftHoverColor = Color.FromRgb(0xE5, 0xC8, 0xAA);
    private static readonly Brush InkBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x30, 0x21, 0x19)));
    private static readonly Brush PlaceholderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x6A, 0x4B, 0x36)));

    private readonly SystemMonitor _monitor = new();
    private readonly Meter _cpuMeter;
    private readonly Meter _memMeter;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _idleTimer;
    private readonly AppSettings _settings = AppSettings.Load();
    private readonly TranslateTransform _snapProgress = new();
    private readonly RectangleGeometry _idleClip = new();
    private readonly SolidColorBrush _sunkenBrush = new(SunkenBrushColor);
    private readonly SolidColorBrush _slotRim = new(Color.FromRgb(0x8F, 0x71, 0x54)) { Opacity = 0 };
    private readonly (FrameworkElement Section, double Height)[] _idleSections;
    private readonly StringBuilder? _motionFrames = Environment.GetEnvironmentVariable("FLICK_MOTION_LOG") == "1"
        ? new StringBuilder() : null;
    private readonly bool _previewArmed = Environment.GetEnvironmentVariable("FLICK_ARMED") == "1";
    private readonly Popup _menu;
    private readonly Button _pauseMenuItem;
    private readonly Button _revokeMenuItem;

    private HwndSource? _source;
    private TrayIcon? _trayIcon;
    private IntPtr _hwnd;
    private bool _busy;
    private long? _cleanupStarted;
    private string? _lastCleanup;
    private bool _showingCleanupFeedback;
    private bool _hiddenForFullscreen;
    private bool _hiddenByTray;
    private bool _showOverFullscreen;
    private bool _captured;
    private bool _armedVisual;
    private bool _isIdle;
    private int? _idleClipEdge;
    private double _idlePhase;
    private (double ExpandedX, double HiddenX, double CenterY)? _idleSnap;
    private Point? _idleResizeAnchor;
    private long _motionStarted;
    private TimeSpan? _lastIdleFrame;
    private double _expandedCardHeight;
    private long _nextTrimCheck = Environment.TickCount64 + 4000;
    private bool _clipboardReading;
    private bool _clipboardPending;
    // 帧探针：只在设置 FLICK_FRAME_LOG 环境变量时启用，用于量化拖动掉帧
    private readonly System.Diagnostics.Stopwatch _frameClock = new();
    private readonly List<double> _frameGaps = new();
    private NativeMethods.MonitorArea? _dragMonitor;
    private bool _geometryQueued;
    private bool _snapping;
    private bool _closed;
    private Point _snapFrom;
    private Point _snapTarget;
    private Point _pointerDown;
    private Vector _grabDip;
    private double _pressScale;
    private Press _press;
    private SettingsWindow? _settingsWindow;
    private string? _cleanModeNotice;
    private bool _changingCleanAccess;
    private IntPtr _beforeMenu;
    private NativeMethods.MonitorArea? _menuMonitor;
    private bool _menuFromTray;

    private enum Press { None, Rail, Button, Dragging }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition
    {
        public IntPtr Window, InsertAfter;
        public int X, Y, Width, Height;
        public uint Flags;
    }

    public MainWindow()
    {
        InitializeComponent();

        _idleSections = new[] { ClipboardSection, CpuLabelSection, MemLabelSection, FlickSection }
            .Select(section => ((FrameworkElement)section, section.Height)).ToArray();

        _cpuMeter = new Meter(CpuGroup, CpuMeter, CpuLabel, CellCount, _sunkenBrush, _slotRim, LitBrush);
        _memMeter = new Meter(MemGroup, MemMeter, MemLabel, CellCount, _sunkenBrush, _slotRim, LitBrush);

        _monitor.Sample();
        Render();
        RefreshCleanupHint();
        _settings.Autostart = AutoStart.IsEnabled();
        RefreshClipboard();
        if (_previewArmed) SetArmed(false, duration: 0);

        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnTick, Dispatcher);
        _timer.Start();

        _idleTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(8)
        };
        _idleTimer.Tick += OnIdleTick;
        Card.MouseEnter += (_, _) =>
        {
            SetIdle(false);
            ResetIdleTimer();
        };
        Card.MouseLeave += (_, _) => ResetIdleTimer();

        FlickButton.MouseEnter += (_, _) => UpdateFlickBackground();
        FlickButton.MouseLeave += (_, _) => UpdateFlickBackground();
        Card.PreviewMouseLeftButtonDown += OnPointerDown;
        Card.PreviewMouseLeftButtonUp += OnPointerUp;
        Card.LostMouseCapture += (_, _) => CancelPress();

        _menu = BuildMenu(out _pauseMenuItem, out _revokeMenuItem);
        Card.PreviewMouseRightButtonUp += (_, e) =>
        {
            e.Handled = true;
            OpenMenu(fromTray: false);
        };

        Loaded += (_, _) =>
        {
            if (_expandedCardHeight == 0) _expandedCardHeight = Card.ActualHeight;
            Reposition();
            ResetIdleTimer();
        };
        SizeChanged += (_, _) => { if (_idleResizeAnchor is null && !_snapping && _press == Press.None) QueueGeometry(); };
        DpiChanged += (_, _) => { if ((!_snapping || _idleClipEdge.HasValue) && _press == Press.None) QueueGeometry(); };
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
        _trayIcon = new TrayIcon(_hwnd, (int)_monitor.MemoryPercent, SettingsWindow.CleanModeLabel(_settings.CleanMode),
            ToggleRail, () => OpenMenu(fromTray: true));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_changingCleanAccess) e.Cancel = true;
        if (e.Cancel) return;
        CloseMenu();
        _trayIcon?.Dispose();
        _trayIcon = null;
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;
        StopSnap();
        CompositionTarget.Rendering -= TrackPress;
        _press = Press.None;
        if (_hwnd != IntPtr.Zero) NativeMethods.RemoveClipboardFormatListener(_hwnd);
        _source?.RemoveHook(WndProc);
        _timer.Stop();
        _idleTimer.Stop();
        base.OnClosed(e);
    }

    private void Reposition()
    {
        ApplyDockCorners(docked: true);
        if (!IsLoaded || _closed || NativeMethods.FindMonitor(_settings.DockScreenKey) is not { } monitor) return;
        StopSnap();
        _idleClipEdge = _isIdle ? GetScreenEdge(monitor) : null;
        var dock = DockPoint(monitor, _idleClipEdge);
        MoveIdleRail(_isIdle ? 1 : 0, new Point(dock.X, DockCenterY(monitor)));
    }

    private Point DockPoint(NativeMethods.MonitorArea monitor, int? idleEdge = null)
    {
        var work = monitor.Work;
        var scale = monitor.Scale;
        // 不再留缝：贴边时卡片直接咬住工作区边缘，看起来是"从屏幕边长出来的"
        var gap = 0.0;
        var x = _settings.DockSide == "left"
            ? work.Left + gap - ShadowPad * scale
            : work.Right - gap - (Width - ShadowPad) * scale;
        if (idleEdge is int edge)
        {
            scale = WindowScale();
            // 阴影留白左右等宽，窗口中线也是 52 DIP 卡片的中线。
            x = edge - Width * scale / 2;
        }
        return new Point(x, DockCenterY(monitor) - ActualHeight * scale / 2);
    }

    private double DockCenterY(NativeMethods.MonitorArea monitor)
    {
        var (first, last) = DockRange(monitor, monitor.Scale);
        return first + (last - first) * _settings.DockVertical;
    }

    private int GetScreenEdge(NativeMethods.MonitorArea monitor)
    {
        var info = new NativeMethods.MONITORINFO { cbSize = (uint)Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        var screen = NativeMethods.GetMonitorInfo(monitor.Handle, ref info) ? info.rcMonitor : monitor.Work;
        return _settings.DockSide == "left" ? screen.Left : screen.Right;
    }

    private void MoveRail(Point position, bool moveWindow = true)
    {
        if (_idleClipEdge is int edge)
        {
            // 邻屏接壤时仍沿停靠屏边缘裁切。
            var origin = Rail.TranslatePoint(new Point(), this);
            var cut = (edge - Math.Round(position.X)) / WindowScale() - origin.X;
            var left = _settings.DockSide == "left" ? cut : -ShadowPad;
            var right = _settings.DockSide == "left" ? Rail.ActualWidth + ShadowPad : cut;
            _idleClip.Rect = new Rect(left, -Rail.Margin.Top, Math.Max(0, right - left),
                Rail.ActualHeight + Rail.Margin.Top + Rail.Margin.Bottom);
            Rail.Clip = _idleClip;
        }
        else if (Rail.Clip is not null) Rail.Clip = null;

        if (moveWindow) NativeMethods.MoveWindow(_hwnd, position);
    }

    /// <summary>
    /// 贴边时把靠屏幕那一侧的上下圆角抹平，卡片看起来粘在屏幕边上；
    /// 拖动过程中恢复四角圆角。
    /// </summary>
    private void ApplyDockCorners(bool docked)
    {
        const double r = 9;
        CleanupTip.Placement = _settings.DockSide == "left" ? PlacementMode.Right : PlacementMode.Left;
        Card.CornerRadius = !docked
            ? new CornerRadius(r)
            : _settings.DockSide == "left"
                ? new CornerRadius(0, r, r, 0)
                : new CornerRadius(r, 0, 0, r);
    }

    private (double First, double Last) DockRange(NativeMethods.MonitorArea monitor, double scale)
    {
        // 停靠比例始终按展开高度解释，收起时只移动窗口顶边。
        var halfCard = _expandedCardHeight * scale / 2;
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

    private Popup BuildMenu(out Button pause, out Button revoke)
    {
        var items = new StackPanel { MinWidth = 128 };
        KeyboardNavigation.SetTabNavigation(items, KeyboardNavigationMode.Cycle);
        KeyboardNavigation.SetDirectionalNavigation(items, KeyboardNavigationMode.Cycle);
        var paper = new Border
        {
            Background = Freeze(new SolidColorBrush((Color)Resources["RailPaper"])),
            BorderBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xD9, 0xC4, 0xAF))),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(4),
            Child = items,
            Focusable = true,
            FocusVisualStyle = null,
            UseLayoutRounding = true,
            SnapsToDevicePixels = true,
        };
        var menu = new Popup
        {
            AllowsTransparency = true,
            StaysOpen = false,
            Placement = PlacementMode.MousePoint,
            Child = paper,
        };
        paper.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            CloseMenu();
        };
        menu.Opened += (_, _) =>
        {
            if (PresentationSource.FromVisual(paper) is not HwndSource source) return;
            NativeMethods.ForceForeground(source.Handle);
            Keyboard.Focus(paper);
        };

        var style = (Style)FindResource("PopupMenuButton");
        Button AddItem(string caption, Action action)
        {
            var item = new Button { Content = caption, Style = style };
            item.Click += (_, _) =>
            {
                CloseMenu();
                action();
            };
            items.Children.Add(item);
            return item;
        }

        AddItem("设置", () =>
        {
            if (_menuMonitor is { } area) OpenSettings(area, _beforeMenu);
        });
        pause = AddItem("暂停剪贴板提示", () => SetClipboardEnabled(!_settings.ClipboardEnabled));
        revoke = AddItem("撤销管理员授权", RevokeCleanAccess);
        AddItem("释放自身内存", TrimSelf);
        AddItem("退出 FLICK", Close).Foreground = Freeze(new SolidColorBrush(Color.FromRgb(0x77, 0x30, 0x12)));
        return menu;
    }

    private void OpenMenu(bool fromTray)
    {
        if (_closed || _menu.IsOpen) return;
        CancelPress();
        _beforeMenu = NativeMethods.GetForegroundWindow();
        _menuMonitor = NativeMethods.MonitorAt(fromTray && NativeMethods.TryGetCursor(out var cursor) ? cursor : RailCenter());
        _menuFromTray = fromTray;
        _pauseMenuItem.Content = _settings.ClipboardEnabled ? "暂停剪贴板提示" : "继续剪贴板提示";
        _revokeMenuItem.Visibility = ElevatedClean.HasOwnedTask() ? Visibility.Visible : Visibility.Collapsed;
        _revokeMenuItem.IsEnabled = !_changingCleanAccess && !_busy;
        _menu.IsOpen = true;
    }

    private void CloseMenu()
    {
        if (!_menu.IsOpen) return;
        var restore = PresentationSource.FromVisual(_menu.Child) is HwndSource source
            && source.Handle == NativeMethods.GetForegroundWindow();
        _menu.IsOpen = false;
        if (restore) NativeMethods.RestoreForegroundWindow(_beforeMenu);
    }

    private void OpenSettings(NativeMethods.MonitorArea monitor, IntPtr previousWindow, bool fromDrag = false)
    {
        if (_closed) return;
        if (_settingsWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        var window = new SettingsWindow(_settings, SetClipboardEnabled, SelectCleanMode, Close, monitor, previousWindow);
        _settingsWindow = window;
        SetIdle(false);
        ResetIdleTimer();
        window.Closed += (_, _) =>
        {
            _settingsWindow = null;
            ResetIdleTimer();
        };
        SyncSettingsCleanMode();
        window.Open(fromDrag);
    }

    private async Task SelectCleanMode(string mode)
    {
        if (_changingCleanAccess) return;
        if (mode == MemoryCleaner.Gentle)
        {
            SaveCleanMode(mode);
            SyncSettingsCleanMode();
            return;
        }

        _changingCleanAccess = true;
        _settingsWindow?.SyncCleanMode("正在准备管理员权限…", busy: true);
        try
        {
            var result = await Task.Run(ElevatedClean.PrepareTask);
            if (result == ElevatedClean.MaintenanceResult.Success) SaveCleanMode(mode);
            else
            {
                var reason = result == ElevatedClean.MaintenanceResult.Cancelled
                    ? "未获得管理员授权" : "无法准备管理员权限";
                _cleanModeNotice = $"{reason}，已保持{SettingsWindow.CleanModeLabel(_settings.CleanMode)}模式";
            }
        }
        finally
        {
            _changingCleanAccess = false;
            SyncSettingsCleanMode();
        }
    }

    private async void RevokeCleanAccess()
    {
        if (_changingCleanAccess || _busy) return;
        _changingCleanAccess = true;
        SyncSettingsCleanMode();
        try
        {
            if (await Task.Run(ElevatedClean.RemoveTask)) SaveCleanMode(MemoryCleaner.Gentle);
        }
        finally
        {
            _changingCleanAccess = false;
            SyncSettingsCleanMode();
        }
    }

    private void SaveCleanMode(string mode)
    {
        _cleanModeNotice = null;
        if (_settings.CleanMode == mode) return;
        _settings.CleanMode = mode;
        _settings.Save();
        if (!_busy) RefreshCleanupHint();
        UpdateCleanupStatus();
    }

    private void SyncSettingsCleanMode() =>
        _settingsWindow?.SyncCleanMode(_cleanModeNotice, failed: _cleanModeNotice is not null, busy: _changingCleanAccess);

    // ---------------------------------------------------------------- 拖动
    private void OnPointerDown(object sender, MouseButtonEventArgs e)
    {
        if (_press != Press.None || !NativeMethods.TryGetCursor(out _pointerDown)
            || !NativeMethods.GetWindowRect(_hwnd, out var bounds)) return;
        SetIdle(false);

        var button = FlickButton.IsMouseOver;
        e.Handled = true;
        if (button && _busy) return;

        // 首次交互时 CaptureMouse 偶尔会失败（窗口还没被输入系统"认领"）。
        // 抓不住也不能放弃，否则用户第一次拖会毫无反应，以为程序坏了。
        _captured = Card.CaptureMouse() || Mouse.Capture(Card, CaptureMode.Element);

        if (_idleSnap is null) StopSnap();
        if (!button && Environment.GetEnvironmentVariable("FLICK_FRAME_LOG") == "1")
        {
            _frameGaps.Clear();
            _frameClock.Restart();
        }
        _pressScale = WindowScale();
        _grabDip = (_pointerDown - new Point(bounds.Left, bounds.Top)) / _pressScale;
        _press = button ? Press.Button : Press.Rail;
        ResetIdleTimer();
        if (button) SetButtonPressed(true);
        else
        {
            Card.Cursor = Cursors.SizeAll;
            // HWND 移位不会使 WPF 的视觉树失效。按住时保持动画时钟推进，避免渲染回调降频。
            if (SystemParameters.ClientAreaAnimation)
                DragEdge.BeginAnimation(OpacityProperty, new DoubleAnimation(0.90, 1, TimeSpan.FromSeconds(1))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever
                });
        }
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
        if (_frameClock.IsRunning)
        {
            _frameGaps.Add(_frameClock.Elapsed.TotalMilliseconds);
            _frameClock.Restart();
        }
        UpdatePress(pointer);

        // 没抓住鼠标时，MouseUp 送不到我们这里，用按键状态兜底收尾
        if (!_captured && !NativeMethods.IsLeftButtonDown()) FinishPress(pointer);
    }

    private NativeMethods.MonitorArea? UpdatePress(Point pointer)
    {
        var moved = (pointer - _pointerDown).LengthSquared >= Math.Pow(DragThreshold * _pressScale, 2);
        if (_press == Press.Button)
        {
            if (moved) CancelPress();
            return null;
        }
        if (_press == Press.None || (_press == Press.Rail && !moved)) return null;

        if (_press == Press.Rail)
        {
            if (_idleSnap is not null) Reposition();
            ApplyDockCorners(docked: false);
        }
        _press = Press.Dragging;
        if (NativeMethods.GetWindowRect(_hwnd, out var bounds))
        {
            var next = pointer - _grabDip * WindowScale();
            if (bounds.Left != Math.Round(next.X) || bounds.Top != Math.Round(next.Y))
                NativeMethods.MoveWindow(_hwnd, next);
        }

        var center = RailCenter();
        if (_dragMonitor is not { } current || center.X < current.Work.Left || center.X >= current.Work.Right
            || center.Y < current.Work.Top || center.Y >= current.Work.Bottom)
            _dragMonitor = NativeMethods.MonitorAt(center);
        var target = _dragMonitor is { } monitor && ZoneContains(monitor, center)
            ? monitor
            : (NativeMethods.MonitorArea?)null;
        SetArmed(target.HasValue);
        return target;
    }

    private void FinishPress(Point pointer)
    {
        var target = UpdatePress(pointer);
        if (_press == Press.Dragging) UpdateFullscreenVisibility();
        if (_press == Press.None) return;

        var press = _press;
        ClearPress();
        if (press == Press.Dragging)
        {
            if (target is { } zone)
            {
                var previous = NativeMethods.GetForegroundWindow();
                if (NativeMethods.FindMonitor(_settings.DockScreenKey) is { } home)
                    SnapTo(DockPoint(home));
                else Reposition();
                OpenSettings(zone, previous, fromDrag: true);
            }
            else
            {
                var center = RailCenter();
                if (NativeMethods.MonitorAt(center) is not { } dock)
                {
                    Reposition();
                    return;
                }
                var distance = center.X - (dock.Work.Left + dock.Work.Width / 2.0);
                if (distance != 0) _settings.DockSide = distance < 0 ? "left" : "right";
                _settings.DockScreenKey = dock.ScreenKey;
                var (first, last) = DockRange(dock, dock.Scale);
                _settings.DockVertical = first == last ? 0.5 : Math.Clamp((center.Y - first) / (last - first), 0, 1);
                _settings.Save();
                SnapTo(DockPoint(dock));
            }
            return;
        }

        if (press == Press.Button)
        {
            SetButtonPressed(false);
            var inButton = new Rect(FlickButton.RenderSize).Contains(FlickButton.PointFromScreen(pointer));
            if (inButton) RunCleanup();
        }
        if (_idleSnap is null) Reposition();
    }

    private void CancelPress()
    {
        if (_press == Press.None) return;
        var press = _press;
        ClearPress();
        if (press == Press.Button) SetButtonPressed(false);
        if (_idleSnap is null) Reposition();
    }

    private void ClearPress()
    {
        WriteFrameLog();
        _press = Press.None;
        _captured = false;
        _dragMonitor = null;
        CompositionTarget.Rendering -= TrackPress;
        DragEdge.BeginAnimation(OpacityProperty, null);
        SetArmed(false);
        Card.ClearValue(CursorProperty);
        if (Card.IsMouseCaptured) Card.ReleaseMouseCapture();
        ResetIdleTimer();
    }

    private void WriteFrameLog()
    {
        if (!_frameClock.IsRunning) return;
        _frameClock.Stop();
        if (_press != Press.Dragging || _frameGaps.Count <= 3) return;

        _frameGaps.Sort();
        var count = _frameGaps.Count;
        var average = _frameGaps.Average();
        try
        {
            var directory = Directory.CreateDirectory(Path.Combine("docs", "tmp"));
            File.WriteAllText(Path.Combine(directory.FullName, "frames.txt"),
                $"帧数 {count}\n平均 {average:F1} ms\nP50 {_frameGaps[count / 2]:F1} ms\n" +
                $"P95 {_frameGaps[(int)(count * 0.95)]:F1} ms\n最大 {_frameGaps[^1]:F1} ms\n" +
                $"预估 FPS(按平均) {1000.0 / average:F0}\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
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
        var work = monitor.Work;
        var offsetX = center.X - (work.Left + work.Width / 2.0);
        var offsetY = center.Y - (work.Top + work.Height / 2.0);
        return Math.Abs(offsetX) <= work.Width * 0.56 / 2
            && Math.Abs(offsetY) <= work.Height * 0.64 / 2;
    }

    private void SetArmed(bool armed, int duration = 170)
    {
        armed |= _previewArmed;
        if (_armedVisual == armed) return;
        _armedVisual = armed;
        var opacity = armed ? 1 : 0;
        Motion.To(RailScale, ScaleTransform.ScaleXProperty, armed ? 1.08 : 1, duration);
        Motion.To(RailScale, ScaleTransform.ScaleYProperty, armed ? 1.07 : 1, duration);
        Motion.To(ArmedGlow, OpacityProperty, opacity, duration);
        Motion.To(ArmedButtonTint, OpacityProperty, opacity, duration);
        Motion.To(ArmedHint, OpacityProperty, opacity, duration);
        Motion.To(FlickFace, OpacityProperty, 1 - opacity, duration);
        var fill = armed ? Color.FromRgb(0xF8, 0xDD, 0xCB) : (Color)Resources["RailPaper"];
        Motion.Tint(CardFill, fill, duration);
    }

    private void SnapTo(Point target, int duration = 180)
    {
        if (_idleSnap is not null)
        {
            var end = _isIdle ? 1.0 : 0.0;
            if (!IsVisible || Motion.Duration(duration) == 0 || _idlePhase == end)
            {
                RenderIdleSnap(end);
                StopSnap();
                return;
            }

            var remaining = TimeSpan.FromMilliseconds(duration * Math.Abs(end - _idlePhase));
            _snapProgress.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(_idlePhase, end, remaining));
        }
        else
        {
            if (Motion.Duration(duration) == 0 || !NativeMethods.GetWindowRect(_hwnd, out var bounds))
            {
                MoveRail(target);
                ApplyDockCorners(docked: true);
                return;
            }

            _snapFrom = new Point(bounds.Left, bounds.Top);
            _snapTarget = target;
            _snapProgress.X = 0;
            Motion.To(_snapProgress, TranslateTransform.XProperty, 1, duration);
        }

        _snapping = true;
        CompositionTarget.Rendering += RenderSnap;
    }

    private void RenderSnap(object? sender, EventArgs e)
    {
        var progress = _snapProgress.X;
        if (_idleSnap is not null)
        {
            var frame = ((RenderingEventArgs)e).RenderingTime;
            if (_lastIdleFrame == frame) return;
            _lastIdleFrame = frame;
            RenderIdleSnap(progress);
            if (progress == (_isIdle ? 1 : 0)) StopSnap();
            return;
        }

        MoveRail(_snapFrom + (_snapTarget - _snapFrom) * progress);
        if (progress >= 1)
        {
            StopSnap();
            QueueGeometry();
        }
    }

    private void StopSnap()
    {
        if (_idleSnap is not null)
        {
            _idleSnap = null;
            WriteMotionLog();
        }
        if (!_snapping) return;
        _snapping = false;
        CompositionTarget.Rendering -= RenderSnap;
        _snapProgress.BeginAnimation(TranslateTransform.XProperty, null);
    }

    private void SetButtonPressed(bool pressed)
    {
        var scale = pressed ? 0.97 : 1;
        var duration = pressed ? 60 : 90;
        Motion.To(FlickScale, ScaleTransform.ScaleXProperty, scale, duration);
        Motion.To(FlickScale, ScaleTransform.ScaleYProperty, scale, duration);
        Motion.To(FlickOffset, TranslateTransform.YProperty, pressed ? 1 : 0, duration);
        UpdateFlickBackground();
    }

    private void UpdateFlickBackground()
    {
        var color = _busy || _press == Press.Button || FlickButton.IsMouseOver ? SoftHoverColor : SoftColor;
        Motion.Tint(ButtonFill, color, 100);
    }

    // 复用采样计时器。只在竖轨稳定闲置时检查工作集，避免打断交互或强制回收托管堆。
    private void TrimIfHeavy()
    {
        if (Environment.TickCount64 < _nextTrimCheck || !_isIdle || _snapping || !CanIdle
            || _menu.IsOpen || _busy || _changingCleanAccess || _clipboardReading) return;
        _nextTrimCheck = Environment.TickCount64 + 60_000;
        using var self = Process.GetCurrentProcess();
        if (self.WorkingSet64 >= TrimThresholdBytes) TrimSelf();
    }

    private void TrimSelf()
    {
        var h = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_SET_QUOTA | NativeMethods.PROCESS_QUERY_INFORMATION,
            false, Environment.ProcessId);
        if (h == IntPtr.Zero) return;
        try { NativeMethods.EmptyWorkingSet(h); }
        finally { NativeMethods.CloseHandle(h); }
    }

    // ---------------------------------------------------------------- 绘制
    private void Render()
    {
        _cpuMeter.Paint(_monitor.CpuPercent);
        _memMeter.Paint(_monitor.MemoryPercent);
    }

    private static Brush Freeze(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }

    // ---------------------------------------------------------------- 行为
    private bool CanIdle => IsLoaded && !_closed && !_previewArmed && !Card.IsMouseOver
        && _press == Press.None && _settingsWindow is null && !_showingCleanupFeedback;

    private void ResetIdleTimer()
    {
        _idleTimer.Stop();
        if (!_isIdle && CanIdle) _idleTimer.Start();
    }

    private void OnIdleTick(object? sender, EventArgs e)
    {
        _idleTimer.Stop();
        if (CanIdle) SetIdle(true);
    }

    private void SetIdle(bool idle)
    {
        if (_isIdle == idle || !IsLoaded || _closed
            || NativeMethods.FindMonitor(_settings.DockScreenKey) is not { } monitor) return;
        _isIdle = idle;
        StopSnap();

        _idleClipEdge = GetScreenEdge(monitor);
        var expanded = DockPoint(monitor);
        var hidden = DockPoint(monitor, _idleClipEdge);
        _idleSnap = (expanded.X, hidden.X, DockCenterY(monitor));
        _lastIdleFrame = null;
        _motionStarted = Stopwatch.GetTimestamp();
        SampleIdleMotion(0, expanded.X);
        SnapTo(idle ? hidden : expanded, IdleSlideDuration);
    }

    // 位置、高度与文字均由同一相位推导，打断后可从当前画面反向运行。
    private static double IdleEase(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    // 两端仍为零速度，将中段峰值斜率由 1.5 降为 1.25，给像素取整和帧间隔波动留余量。
    private static double IdleTravel(double phase)
    {
        var arc = phase * (1 - phase);
        return IdleEase(phase) + 2 * arc * arc * (1 - 2 * phase);
    }

    private void ApplyIdleLayout(double phase)
    {
        var ms = phase * IdleSlideDuration;
        var open = 1 - IdleTravel(phase);
        var opacity = 1 - IdleEase(ms / IdleTextDuration);
        foreach (var (section, height) in _idleSections)
        {
            section.Height = height * open;
            section.Opacity = opacity;
            section.IsHitTestVisible = opacity > 0;
            section.Visibility = phase == 1 ? Visibility.Collapsed : Visibility.Visible;
        }
        MeterGap.Height = 4 + open;

        // 保留原底板的短加减速，空槽由亮转暗时以短暂的内缘阴影保留轮廓。
        var t = Math.Min(1, ms / IdlePanelDuration);
        const double ramp = 0.12;
        var edge = Math.Min(t, 1 - t);
        var fade = (edge < ramp ? edge * edge / (2 * ramp) : edge - ramp / 2) / (1 - ramp);
        if (t > 0.5) fade = 1 - fade;
        CpuBackdrop.Opacity = MemBackdrop.Opacity = 1 - fade;
        _sunkenBrush.Color = SunkenBrushColor + (IdleSunkenColor - SunkenBrushColor) * (float)fade;
        _slotRim.Opacity = 0.30 * IdleEase((ms - 48) / 48) * (1 - IdleEase((ms - 108) / 54));
    }

    private void RenderIdleSnap(double phase)
    {
        if (_idleSnap is not { } dock) return;
        var x = dock.ExpandedX + (dock.HiddenX - dock.ExpandedX) * IdleTravel(phase);
        if (phase == 0 && !_isIdle) _idleClipEdge = null;
        MoveIdleRail(phase, new Point(x, dock.CenterY));
        if (_motionFrames is not null)
            SampleIdleMotion(Stopwatch.GetElapsedTime(_motionStarted).TotalMilliseconds, dock.ExpandedX);
    }

    private void MoveIdleRail(double phase, Point anchor)
    {
        if (_idlePhase != phase)
        {
            _idlePhase = phase;
            _idleResizeAnchor = anchor;
            ApplyIdleLayout(phase);
            // 让 SizeToContent 在提交这一帧的横坐标前测量新高度。
            UpdateLayout();
            _idleResizeAnchor = null;
        }

        var hasBounds = NativeMethods.GetWindowRect(_hwnd, out var bounds);
        var heightPx = hasBounds ? bounds.Height : ActualHeight * WindowScale();
        var position = new Point(Math.Round(anchor.X), Math.Round(anchor.Y - heightPx / 2));
        MoveRail(position, !hasBounds || position.X != bounds.Left || position.Y != bounds.Top);
    }

    private void SampleIdleMotion(double elapsed, double expandedX)
    {
        if (_motionFrames is null || !NativeMethods.GetWindowRect(_hwnd, out var bounds)) return;
        var scale = WindowScale();
        // 记录实际原生尺寸，扣除卡片上下的透明留白。
        var height = bounds.Height / scale - Rail.Margin.Top - Rail.Margin.Bottom;
        var offset = (bounds.Left - Math.Round(expandedX)) / scale;
        _motionFrames.AppendLine(FormattableString.Invariant($"{elapsed:0.###},{height:0.###},{offset:0.###}"));
    }

    private void WriteMotionLog()
    {
        if (_motionFrames is null || _motionFrames.Length == 0) return;
        try
        {
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "flick-motion.log"), _motionFrames.AppendLine().ToString());
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        _motionFrames.Clear();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        TrimIfHeavy();
        _monitor.Sample();
        Render();
        UpdateCleanupStatus();
        UpdateFullscreenVisibility();
    }

    private void UpdateCleanupStatus()
    {
        int? seconds = _cleanupStarted is long started ? (int)Stopwatch.GetElapsedTime(started).TotalSeconds : null;
        if (seconds is int elapsed && !_showingCleanupFeedback)
            SetFlickText($"清理中\n{elapsed}s", elapsed == 0 ? 0.25 : 0.8);
        _trayIcon?.UpdateTooltip((int)_monitor.MemoryPercent, SettingsWindow.CleanModeLabel(_settings.CleanMode), seconds);
    }

    private void ToggleRail()
    {
        CloseMenu();
        _hiddenByTray = IsVisible;
        _showOverFullscreen = !_hiddenByTray && (_hiddenForFullscreen || NativeMethods.IsForegroundFullscreen());
        UpdateRailVisibility();
    }

    /// <summary>前台是铺满整块屏幕的应用（游戏 / 全屏视频）时自动躲起来。</summary>
    private void UpdateFullscreenVisibility()
    {
        // 菜单有独立的前台窗口，打开菜单本身不算离开全屏。
        if (_menu.IsOpen && PresentationSource.FromVisual(_menu.Child) is HwndSource source
            && source.Handle == NativeMethods.GetForegroundWindow()) return;

        var fullscreen = NativeMethods.IsForegroundFullscreen();
        if (fullscreen == _hiddenForFullscreen) return;

        _hiddenForFullscreen = fullscreen;
        if (!fullscreen) _showOverFullscreen = false;
        UpdateRailVisibility();
    }

    private void UpdateRailVisibility()
    {
        var visible = !_hiddenByTray && (!_hiddenForFullscreen || _showOverFullscreen);
        if (visible == IsVisible) return;
        if (!visible)
        {
            if (!_menuFromTray) CloseMenu();
            CancelPress();
        }
        Reposition();
        if (visible) Show();
        else Hide();
    }

    private void RunCleanup()
    {
        if (_busy || _changingCleanAccess) return;
        _busy = true;
        _cleanupStarted = Stopwatch.GetTimestamp();
        CleanupHint.Text = $"{SettingsWindow.CleanModeLabel(_settings.CleanMode)}档清理中";
        UpdateFlickBackground();
        UpdateCleanupStatus();
        _ = CompleteCleanupAsync(_settings.CleanMode, ForegroundPid());
    }

    private async Task CompleteCleanupAsync(string mode, int foreground)
    {
        var restoreIdle = false;
        var noticeDelay = Task.CompletedTask;
        CleanupFeedback? fallback = null;
        CleanupFeedback feedback;
        try
        {
            MemoryCleaner.Result? result = null;
            if (mode != MemoryCleaner.Gentle)
            {
                var run = await ElevatedClean.RunTask(mode, foreground);
                if (_closed) return;
                result = run.Result;
                if (result is null || result.Steps.All(step => step.Error is not null))
                {
                    fallback = CleanupFeedback.Fallback(run.Failure);
                    restoreIdle = ShowCleanupFeedback(fallback.Value);
                    noticeDelay = Task.Delay(1200 + (restoreIdle ? Motion.Duration(IdleSlideDuration) : 0));
                    result = null;
                }
            }

            if (result is null)
            {
                result = await Task.Run(() => MemoryCleaner.RunGentle(foreground));
                if (_closed) return;
            }

            _monitor.Sample();
            Render();
            feedback = CleanupFeedback.FromResult(result, _monitor.AvailableBytes);
        }
        catch (Exception e) when (e is Win32Exception or IOException or UnauthorizedAccessException
            or JsonException or InvalidOperationException)
        {
            if (_closed) return;
            feedback = new CleanupFeedback("清理失败", e.Message);
        }

        var elapsed = Stopwatch.GetElapsedTime(_cleanupStarted!.Value).TotalSeconds;
        _cleanupStarted = null;
        UpdateCleanupStatus();
        await noticeDelay;
        if (_closed) return;
        var actualMode = fallback.HasValue ? "温和" : SettingsWindow.CleanModeLabel(mode);
        var details = $"上次清理 · {actualMode}档 · {elapsed:0.0} 秒\n";
        if (fallback is { } notice)
        {
            details += notice.Detail + "\n";
            feedback = feedback with { Label = "温和\n" + feedback.Label };
        }
        _lastCleanup = details + feedback.Detail;
        var expanded = ShowCleanupFeedback(feedback with { Detail = _lastCleanup });
        restoreIdle |= expanded;
        await Task.Delay(2200 + (expanded ? Motion.Duration(IdleSlideDuration) : 0));
        if (_closed) return;

        SetFlickText("FLICK");
        RefreshCleanupHint();
        _busy = false;
        _showingCleanupFeedback = false;
        if (restoreIdle && CanIdle) SetIdle(true);
        ResetIdleTimer();
        UpdateFlickBackground();
    }

    private void RefreshCleanupHint()
    {
        var mode = SettingsWindow.CleanModeLabel(_settings.CleanMode);
        CleanupHint.Text = $"点击清理内存 · {mode}档" + (_lastCleanup is null ? "" : "\n" + _lastCleanup);
    }

    private void SetFlickText(string label, double from = 0.25)
    {
        if (FlickText.Text == label) return;
        FlickText.Text = label;
        if (FlickSection.Opacity > 0 && IsVisible) Motion.Reveal(FlickText, from);
    }

    private bool ShowCleanupFeedback(CleanupFeedback feedback)
    {
        var wasIdle = _isIdle;
        _showingCleanupFeedback = true;
        SetIdle(false);
        ResetIdleTimer();
        SetFlickText(feedback.Label);
        CleanupHint.Text = feedback.Detail;
        return wasIdle;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_trayIcon?.HandleMessage(msg, lParam) == true)
        {
            handled = true;
        }
        else if (msg == WM_CLIPBOARDUPDATE)
        {
            RefreshClipboard();
            handled = true;
        }
        else if (msg == WM_WINDOWPOSCHANGING && _idleResizeAnchor is { } anchor)
        {
            // 在 WPF 提交新高度的同一次窗口操作中修正顶边，避免中间一帧偏离中心。
            var position = Marshal.PtrToStructure<WindowPosition>(lParam);
            if ((position.Flags & SWP_NOSIZE) == 0)
            {
                position.X = (int)Math.Round(anchor.X);
                position.Y = (int)Math.Round(anchor.Y - position.Height / 2.0);
                position.Flags &= ~SWP_NOMOVE;
                Marshal.StructureToPtr(position, lParam, false);
            }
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

    private async void RefreshClipboard()
    {
        if (!_settings.ClipboardEnabled)
        {
            _clipboardPending = false;
            ClipLine.Foreground = PlaceholderBrush;
            ClipLine.Text = "已暂停";
            return;
        }
        // 连续复制只保留最后一次刷新，旧读取不能覆盖暂停状态或较新的内容。
        _clipboardPending = true;
        if (_clipboardReading) return;
        _clipboardReading = true;
        try
        {
            while (_clipboardPending && !_closed)
            {
                _clipboardPending = false;
                var info = await ClipboardInfo.ReadAsync();
                if (!_closed && _settings.ClipboardEnabled && !_clipboardPending) ShowClipboard(info);
            }
        }
        finally { _clipboardReading = false; }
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
