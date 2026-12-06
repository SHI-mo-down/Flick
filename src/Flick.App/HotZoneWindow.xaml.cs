// 显示不抢焦点、可穿透鼠标的热区，并处理其淡入、命中和淡出。
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Flick.Native;

namespace Flick;

public partial class HotZoneWindow : Window
{
    internal const double ZoneWidth = 224;
    internal const double ZoneHeight = 232;

    private readonly DispatcherTimer _delay;
    private NativeMethods.MonitorArea _monitor;
    private IntPtr _rail;
    private bool _requested;
    private bool _highlighted;
    private int _visibilityChange;

    public HotZoneWindow()
    {
        InitializeComponent();
        _delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _delay.Tick += (_, _) => Reveal();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (_requested && IsVisible) PositionWindow();
        }));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeMethods.MakeToolWindow(new WindowInteropHelper(this).Handle, mouseThrough: true);
    }

    internal void Present(NativeMethods.MonitorArea monitor, IntPtr rail)
    {
        _monitor = monitor;
        _rail = rail;
        _requested = true;
        _visibilityChange++;
        SetHighlighted(false, animate: false);
        if (Motion.Duration(120) == 0)
        {
            Reveal();
            return;
        }

        if (IsVisible)
        {
            Motion.To(Zone, OpacityProperty, 0, 0);
            Hide();
        }
        _delay.Start();
    }

    internal void MoveTo(NativeMethods.MonitorArea monitor)
    {
        if (_monitor == monitor) return;
        _monitor = monitor;
        if (IsVisible) PositionWindow();
    }

    internal void SetHighlighted(bool highlighted, bool animate = true)
    {
        if (_highlighted == highlighted && animate) return;
        _highlighted = highlighted;
        var duration = animate ? (highlighted ? 140 : 120) : 0;
        Motion.To(IdleOutline, OpacityProperty, highlighted ? 0 : 1, duration);
        Motion.To(HotOutline, OpacityProperty, highlighted ? 1 : 0, duration);
        IdleText.Visibility = highlighted ? Visibility.Collapsed : Visibility.Visible;
        HotText.Visibility = highlighted ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Dismiss()
    {
        _requested = false;
        _delay.Stop();
        if (!IsVisible) return;

        var change = ++_visibilityChange;
        Motion.To(Zone, OpacityProperty, 0, 140, completed: () =>
        {
            if (change == _visibilityChange) Hide();
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        _requested = false;
        _delay.Stop();
        _visibilityChange++;
        base.OnClosed(e);
    }

    private void Reveal()
    {
        _delay.Stop();
        if (!_requested) return;

        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        PositionWindow();
        if (!IsVisible) Show();
        NativeMethods.PutBehind(hwnd, _rail);
        Motion.To(Zone, OpacityProperty, 1, 140);
    }

    private void PositionWindow()
    {
        var position = _monitor.Centered(Width, Height).TopLeft;
        NativeMethods.MoveWindow(new WindowInteropHelper(this).Handle, position);
    }
}
