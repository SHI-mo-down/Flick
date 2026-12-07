// 在同一 Windows 登录会话中只启动一条 FLICK 竖轨。
using System.Windows;
using Flick.Services;

namespace Flick;

public partial class App : Application
{
    private Mutex? _instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        switch (e.Args)
        {
            case ["--install-task", ..]:
            case ["--remove-task", ..]:
                Shutdown(ElevatedClean.RunMaintenance(e.Args));
                return;
            case ["--clean-run", ..]:
                Shutdown(ElevatedClean.RunWorker(e.Args));
                return;
        }

        _instance = new Mutex(false, @"Local\FLICK_SINGLE_INSTANCE", out var firstInstance);
        if (!firstInstance)
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);
        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        base.OnExit(e);
        _instance?.Dispose();
    }
}
