using System.Threading;
using System.Windows;

namespace NornOverlayHost;

public partial class App : Application
{
    private Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstanceMutex = new Mutex(true, @"Local\NornHudGe2rbSingleInstance", out bool createdNew);
        if (!createdNew)
        {
            Shutdown(0);
            return;
        }
        base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
        }
        catch
        {
            // Ignore mutex cleanup errors
        }
        base.OnExit(e);
    }
}
