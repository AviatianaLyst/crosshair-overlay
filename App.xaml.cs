using System.Windows;
using CrosshairOverlay.Services;

namespace CrosshairOverlay;

public partial class App : Application
{
    private AppController? _controller;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        StartupTrace.Write("App.OnStartup begin");
        _controller = AppController.TryCreate(this, e.Args);
        StartupTrace.Write("AppController.TryCreate returned " + (_controller != null));
        if (_controller == null)
        {
            Shutdown(0);
            return;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _controller?.DisposeCore();
        base.OnExit(e);
    }
}
