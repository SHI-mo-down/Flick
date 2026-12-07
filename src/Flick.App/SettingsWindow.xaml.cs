// 连接各项偏好，并在设置页处理计划任务授权。
using System.Windows;
using System.Windows.Controls;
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
    private readonly Action _quit;
    private readonly IntPtr _previousWindow;
    private readonly string _screenKey;
    private bool _restoringToggle;
    private bool _restoringMode;
    private bool _taskInstalled;
    private bool _changingTask;
    private bool _closing;
    private bool _restoreFocus;

    internal SettingsWindow(AppSettings settings, Action<bool> setClipboard, Action quit,
        NativeMethods.MonitorArea monitor, IntPtr previousWindow)
    {
        _settings = settings;
        _setClipboard = setClipboard;
        _quit = quit;
        _previousWindow = previousWindow;
        _screenKey = monitor.ScreenKey;
        InitializeComponent();

        _settings.Autostart = AutoStart.IsEnabled();
        AutostartToggle.IsChecked = _settings.Autostart;
        ClipboardToggle.IsChecked = _settings.ClipboardEnabled;
        ShowMode(_settings.CleanMode);
        VersionLabel.Text = $"FLICK {typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3)}";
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

    protected override async void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (_closing) return;

        Keyboard.Focus(CloseButton);
        AnimateCard(1, 1, 0, 220, EasingMode.EaseOut);

        _taskInstalled = await Task.Run(ElevatedClean.IsTaskInstalled);
        if (_closing) return;

        if (!_taskInstalled) SaveMode(MemoryCleaner.Gentle);
        SetTaskControls();
        TaskStatus.Text = TaskDescription;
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
        if (_closing || _changingTask) return;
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
        if (!IsLoaded || _closing || _restoringMode || _changingTask
            || sender is not RadioButton { Tag: string mode })
            return;

        if (mode == MemoryCleaner.Gentle || _taskInstalled)
        {
            SaveMode(mode);
            return;
        }

        ShowMode(_settings.CleanMode);
        await ChangeTask(install: true, mode);
    }

    private async void OnTaskButtonClick(object sender, RoutedEventArgs e) =>
        await ChangeTask(install: !_taskInstalled, _taskInstalled ? MemoryCleaner.Gentle : MemoryCleaner.Thorough);

    private async Task ChangeTask(bool install, string mode)
    {
        if (_closing || _changingTask) return;

        _changingTask = true;
        SetTaskControls();
        TaskStatus.Text = install ? "等待管理员授权…" : "等待授权移除…";

        try
        {
            var status = await Task.Run(() => install ? ElevatedClean.InstallTask() : ElevatedClean.RemoveTask());
            if (_closing) return;
            if (status.Success)
            {
                _taskInstalled = install;
                SaveMode(mode);
            }
            TaskStatus.Text = status.Success
                ? $"{(install ? "已启用" : "已移除")} · {TaskDescription}"
                : status.Message;
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError(e.ToString());
            if (!_closing) TaskStatus.Text = "无法更新计划任务";
        }
        finally
        {
            _changingTask = false;
            if (!_closing) SetTaskControls();
        }
    }

    private string TaskDescription => _taskInstalled
        ? "清理时将直接以管理员身份运行"
        : "标准与彻底共用一次管理员授权";

    private void SetTaskControls()
    {
        CleanModeSelector.IsEnabled = TaskButton.IsEnabled = !_changingTask;
        CloseButton.IsEnabled = QuitButton.IsEnabled = !_changingTask;
        TaskButton.Content = _taskInstalled ? "已启用 · 移除" : "启用彻底清理";
        TaskButton.SetResourceReference(ForegroundProperty, _taskInstalled || _changingTask ? "Muted" : "Ink");
        TaskButton.ToolTip = _taskInstalled ? "删除 FLICK 的计划任务" : "授权标准档和彻底档使用同一个计划任务";
    }

    private void SaveMode(string mode)
    {
        ShowMode(mode);
        if (_settings.CleanMode == mode) return;
        _settings.CleanMode = mode;
        _settings.Save();
    }

    private void ShowMode(string mode)
    {
        _restoringMode = true;
        CleanModeSelector.Children.Cast<RadioButton>().Single(option => Equals(option.Tag, mode)).IsChecked = true;
        _restoringMode = false;
        ModeDescription.Text = mode switch
        {
            MemoryCleaner.Standard => "额外清理低优先级缓存。",
            MemoryCleaner.Thorough => "清理全局缓存和工作集，可能暂时增加磁盘活动。",
            _ => "清理后台进程工作集，无需管理员权限。",
        };
    }
}
