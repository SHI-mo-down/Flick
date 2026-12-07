// 连接设置控件、自启和剪贴板偏好，并管理键盘焦点与开关动画。
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Flick.Native;
using Flick.Services;

namespace Flick;

public partial class SettingsWindow : Window
{
    private static readonly DependencyPropertyDescriptor PressedProperty =
        DependencyPropertyDescriptor.FromProperty(ButtonBase.IsPressedProperty, typeof(Button));

    private readonly AppSettings _settings;
    private readonly Action<bool> _setClipboard;
    private readonly Action _trimSelf;
    private readonly Action _quit;
    private readonly IntPtr _previousWindow;
    private readonly string _screenKey;
    private readonly Button[] _buttons;
    private bool _restoringToggle;
    private bool _closing;
    private bool _restoreFocus;

    internal SettingsWindow(AppSettings settings, Action<bool> setClipboard, Action trimSelf, Action quit,
        NativeMethods.MonitorArea monitor, IntPtr previousWindow)
    {
        _settings = settings;
        _setClipboard = setClipboard;
        _trimSelf = trimSelf;
        _quit = quit;
        _previousWindow = previousWindow;
        _screenKey = monitor.ScreenKey;
        InitializeComponent();

        _settings.Autostart = AutoStart.IsEnabled();
        AutostartToggle.IsChecked = _settings.Autostart;
        ClipboardToggle.IsChecked = _settings.ClipboardEnabled;
        CleanModeSelector.SelectedItem = CleanModeSelector.Items.Cast<ComboBoxItem>()
            .Single(item => Equals(item.Tag, _settings.CleanMode));
        _buttons = [CloseButton, SelfTrimButton, QuitButton];
        foreach (var button in _buttons) PressedProperty.AddValueChanged(button, OnButtonPressedChanged);
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (IsVisible) Recenter();
        }));
    }

    internal void Open()
    {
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

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_closing) return;

        AnimateToggle(AutostartToggle, 0);
        AnimateToggle(ClipboardToggle, 0);
        Keyboard.Focus(CloseButton);
        AnimateCard(1, 1, 0, 220, EasingMode.EaseOut);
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
        foreach (var button in _buttons) PressedProperty.RemoveValueChanged(button, OnButtonPressedChanged);
        base.OnClosed(e);
        if (_restoreFocus) NativeMethods.RestoreForegroundWindow(_previousWindow);
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => Dismiss();
    private void OnSelfTrimClick(object sender, RoutedEventArgs e) => _trimSelf();
    private void OnQuitClick(object sender, RoutedEventArgs e) => _quit();

    private void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        SettingsCard.IsHitTestVisible = false;
        AnimateCard(0, 0.98, 4, 160, EasingMode.EaseIn, () =>
        {
            _restoreFocus = IsActive;
            Close();
        });
    }

    private void AnimateCard(double opacity, double scale, double offset, int duration, EasingMode easing,
        Action? completed = null)
    {
        Motion.To(CardScale, ScaleTransform.ScaleXProperty, scale, duration, easing);
        Motion.To(CardScale, ScaleTransform.ScaleYProperty, scale, duration, easing);
        Motion.To(CardOffset, TranslateTransform.YProperty, offset, duration, easing);
        Motion.To(SettingsCard, OpacityProperty, opacity, duration, easing, completed);
    }

    private void OnAutostartChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _restoringToggle || _closing) return;

        var enabled = AutostartToggle.IsChecked == true;
        if (enabled ? AutoStart.Enable() : AutoStart.Disable())
        {
            _settings.Autostart = enabled;
            _settings.Save();
            AutostartStatus.Text = "";
            AnimateToggle(AutostartToggle, 160);
            return;
        }

        _restoringToggle = true;
        AutostartToggle.IsChecked = _settings.Autostart;
        _restoringToggle = false;
        AutostartStatus.Text = "无法修改开机自启：" + (AutoStart.LastError ?? "未知原因");
    }

    private void OnClipboardChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _closing) return;
        _setClipboard(ClipboardToggle.IsChecked == true);
        AnimateToggle(ClipboardToggle, 160);
    }

    private void OnCleanModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CleanModeDescription is null || CleanModeSelector.SelectedItem is not ComboBoxItem { Tag: string mode })
            return;

        CleanModeDescription.Text = mode switch
        {
            MemoryCleaner.Standard => "额外清理低优先级系统缓存，需要管理员。",
            MemoryCleaner.Thorough => "PCL 同款全量操作。需要管理员，部分页会写入分页文件。机械硬盘可能卡顿，固态硬盘通常影响很小。",
            _ => "只清理当前用户的后台进程，无需管理员。",
        };
        AutomationProperties.SetHelpText(CleanModeSelector, CleanModeDescription.Text);
        if (_closing || _settings.CleanMode == mode) return;
        _settings.CleanMode = mode;
        _settings.Save();
    }

    private static void AnimateToggle(ToggleButton toggle, int duration)
    {
        var enabled = toggle.IsChecked == true;
        var template = toggle.Template;
        Motion.To((TranslateTransform)template.FindName("ThumbOffset", toggle),
            TranslateTransform.XProperty, enabled ? 16 : 0, duration);
        Motion.To((Border)template.FindName("TrackOn", toggle), OpacityProperty, enabled ? 1 : 0, duration);
        Motion.To((Ellipse)template.FindName("ThumbOn", toggle), OpacityProperty, enabled ? 1 : 0, duration);
    }

    private static void OnButtonPressedChanged(object? sender, EventArgs e)
    {
        var button = (Button)sender!;
        if (button.Template.FindName("PressScale", button) is not ScaleTransform scale) return;
        var size = button.IsPressed ? 0.98 : 1;
        Motion.To(scale, ScaleTransform.ScaleXProperty, size, 80);
        Motion.To(scale, ScaleTransform.ScaleYProperty, size, 80);
    }
}
