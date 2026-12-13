// 连接各项偏好，并显示清理档位和授权状态。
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

public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly Action<bool> _setClipboard;
    private readonly Func<string, Task> _setCleanMode;
    private readonly Action _quit;
    private readonly IntPtr _previousWindow;
    private readonly string _screenKey;
    private bool _restoringToggle;
    private bool _restoringMode;
    private bool _closing;
    private bool _restoreFocus;
    private bool _fromDrag;
    private string? _displayedMode;

    internal SettingsWindow(AppSettings settings, Action<bool> setClipboard, Func<string, Task> setCleanMode, Action quit,
        NativeMethods.MonitorArea monitor, IntPtr previousWindow)
    {
        _settings = settings;
        _setClipboard = setClipboard;
        _setCleanMode = setCleanMode;
        _quit = quit;
        _previousWindow = previousWindow;
        _screenKey = monitor.ScreenKey;
        InitializeComponent();

        _settings.Autostart = AutoStart.IsEnabled();
        AutostartToggle.IsChecked = _settings.Autostart;
        ClipboardToggle.IsChecked = _settings.ClipboardEnabled;
        SyncCleanMode();
        VersionLabel.Text = $"FLICK {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)}";
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (IsVisible) Recenter();
        }));
    }

    internal void Open(bool fromDrag)
    {
        _fromDrag = fromDrag;
        new WindowInteropHelper(this).EnsureHandle();
        Recenter();
        Show();
        Activate();
        NativeMethods.ForceForeground(new WindowInteropHelper(this).Handle);
    }

    internal void Recenter()
    {
        if (NativeMethods.FindMonitor(_screenKey) is { } monitor)
            NativeMethods.MoveWindow(new WindowInteropHelper(this).Handle, monitor.Centered(Width, Height).TopLeft);
    }

    internal void SyncClipboard() => ClipboardToggle.IsChecked = _settings.ClipboardEnabled;

    internal static string CleanModeLabel(string mode) => mode switch
    {
        MemoryCleaner.Standard => "标准",
        MemoryCleaner.Thorough => "彻底",
        MemoryCleaner.Extreme => "极彻底",
        _ => "温和",
    };

    internal void SyncCleanMode(string? notice = null, bool failed = false, bool busy = false)
    {
        var mode = _settings.CleanMode;
        _restoringMode = true;
        var selected = CleanModeSelector.Children.Cast<RadioButton>().Single(option => Equals(option.Tag, mode));
        selected.IsChecked = true;
        _restoringMode = false;

        CleanModeSelector.IsEnabled = CloseButton.IsEnabled = QuitButton.IsEnabled = !busy;
        var (summary, description) = mode switch
        {
            MemoryCleaner.Standard => ("再清理低优先级备用内存", "保留其他备用内存，供应用再次使用。"),
            MemoryCleaner.Thorough => ("清理全局工作集和文件缓存", "同时写回修改页。切回应用时，可能需要重新载入数据。"),
            MemoryCleaner.Extreme => ("再清空全部备用内存", "备用内存本就可用，清空后可用量未必增加。"),
            _ => ("只清理后台进程", "保留当前应用的工作集，适合日常使用。"),
        };
        if (_displayedMode != mode)
        {
            var x = CleanModeSelector.Children.IndexOf(selected) * ModeHighlight.Width;
            Motion.To(ModeOffset, TranslateTransform.XProperty, x, IsLoaded ? 160 : 0);
            if (IsLoaded) Motion.Reveal(ModeExplanation);
            _displayedMode = mode;
        }
        ModeSummary.Text = summary;
        CleanModeStatus.Text = notice ?? description;
        CleanModeStatus.SetResourceReference(TextBlock.ForegroundProperty, failed ? "CoralError" : "Muted");
    }

    private void OnSwitchVisualChanged(object sender, RoutedEventArgs e)
    {
        var toggle = (ToggleButton)sender;
        if (!toggle.IsLoaded && e.RoutedEvent != LoadedEvent) return;
        if (toggle.Template?.FindName("Thumb", toggle) is not Border thumb) return;
        // WPF 会冻结控件模板里的变换。滑块各自持有可打断的动画对象。
        if (thumb.RenderTransform is not TranslateTransform) thumb.RenderTransform = new TranslateTransform();
        var duration = e.RoutedEvent == LoadedEvent ? 0 : 120;
        Motion.To(thumb.RenderTransform, TranslateTransform.XProperty, toggle.IsChecked == true ? 24 : 0, duration);
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_closing) return;

        if (CloseButton.IsEnabled) Keyboard.Focus(CloseButton);
        AnimateCard(1, 1, 0, 180, EasingMode.EaseOut, delay: _fromDrag ? 55 : 0);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Dismiss();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        base.OnClosed(e);
        if (_restoreFocus) NativeMethods.RestoreForegroundWindow(_previousWindow);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Dismiss();
    private void OnQuitClick(object sender, RoutedEventArgs e) => _quit();

    private void Dismiss()
    {
        if (_closing || !CloseButton.IsEnabled) return;
        _closing = true;
        SettingsCard.IsHitTestVisible = false;
        AnimateCard(0, 0.99, 3, 120, EasingMode.EaseIn, () =>
        {
            _restoreFocus = IsActive;
            Close();
        });
    }

    private void AnimateCard(double opacity, double scale, double offset, int duration, EasingMode easing,
        Action? completed = null, int delay = 0)
    {
        Motion.To(CardScale, ScaleTransform.ScaleXProperty, scale, duration, easing, delay: delay);
        Motion.To(CardScale, ScaleTransform.ScaleYProperty, scale, duration, easing, delay: delay);
        Motion.To(CardOffset, TranslateTransform.YProperty, offset, duration, easing, delay: delay);
        Motion.To(SettingsCard, OpacityProperty, opacity, duration, easing, completed, delay);
    }

    private void OnAutostartChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _restoringToggle || _closing) return;

        var enabled = AutostartToggle.IsChecked == true;
        if (enabled ? AutoStart.Enable() : AutoStart.Disable())
        {
            _settings.Autostart = enabled;
            _settings.Save();
            AutostartHint.Text = "登录 Windows 后启动 FLICK";
            AutostartHint.ToolTip = null;
            return;
        }

        _restoringToggle = true;
        AutostartToggle.IsChecked = _settings.Autostart;
        _restoringToggle = false;
        AutostartHint.Text = "无法修改开机自启";
        AutostartHint.ToolTip = AutoStart.LastError;
    }

    private void OnClipboardChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _closing) return;
        _setClipboard(ClipboardToggle.IsChecked == true);
    }

    private async void OnCleanModeChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _closing || _restoringMode || !CleanModeSelector.IsEnabled
            || sender is not RadioButton { Tag: string mode })
            return;

        await _setCleanMode(mode);
    }

    private void OnCleanModeClicked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true, Tag: string mode }
            && mode == _settings.CleanMode && MemoryCleaner.RequiresElevation(mode))
            OnCleanModeChanged(sender, e);
    }
}
