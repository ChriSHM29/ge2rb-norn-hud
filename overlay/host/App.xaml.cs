using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace NornOverlayHost;

public partial class App : Application
{
    private const string Instance = @"Local\NornHudGe2rbSingleInstance";

    private Mutex? _singleInstance;
    private EventWaitHandle? _showRequest;

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, Instance, out bool first);
        if (!first)
        {
            ShowRunningCopy();
            Shutdown(0);
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            HostLog.Write("Unexpected error in the window", args.Exception);
            // Once the overlay is up, one failed redraw must not close it in the middle of a hunt
            args.Handled = MainWindow is { IsLoaded: true };
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            HostLog.Write("Unexpected error, closing", args.ExceptionObject as Exception);

        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, Instance + ".show");
        ThreadPool.RegisterWaitForSingleObject(
            _showRequest,
            (_, _) => Dispatcher.BeginInvoke(() => (MainWindow as MainWindow)?.BringBack()),
            null, Timeout.Infinite, executeOnlyOnce: false);
        base.OnStartup(e);
    }

    private static void ShowRunningCopy()
    {
        const int anyProcess = -1;
        if (EventWaitHandle.TryOpenExisting(Instance + ".show", out var request))
        {
            AllowSetForegroundWindow(anyProcess);
            request.Set();
            request.Dispose();
            return;
        }
        MessageBox.Show(
            "Another version of NORN HUD is already open.\nClose it first, then open this one again.",
            "NORN HUD", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showRequest?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
