using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace NornOverlayHost;

// Notice of a new version: a line under the header that opens its page in the browser
public partial class MainWindow
{
    private static readonly Version CurrentVersion = Assembly.GetExecutingAssembly().GetName().Version!;

    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromHours(1) };
    private UpdateCheck.Release? _update;
    private DateTime _nextUpdateCheck = DateTime.MinValue;

    private void StartUpdateChecks()
    {
        _updateTimer.Tick += (_, _) => _ = LookForUpdateAsync();
        _updateTimer.Start();
        _ = LookForUpdateAsync();
    }

    private async Task LookForUpdateAsync()
    {
        // Not before the welcome screen has asked whether to do it
        if (!_state.CheckUpdates || !_state.Welcomed || DateTime.UtcNow < _nextUpdateCheck) return;
        _nextUpdateCheck = DateTime.UtcNow.AddHours(1); // Offline, usually, if this one fails
        try
        {
            _update = await UpdateCheck.FindAsync(CurrentVersion);
            _nextUpdateCheck = DateTime.UtcNow.AddHours(24);
            if (_update != null && !_isHidden) RenderAll();
        }
        catch (Exception ex)
        {
            HostLog.Write($"Could not ask for new versions: {ex.Message}");
        }
    }

    private bool HasNewVersion(TelemetryState st) => _update != null && st.CheckUpdates;

    private DispatcherTimer? _sendFailed; // running while the player is told that a click did nothing

    private void OnSendFailed()
    {
        if (_sendFailed == null)
        {
            _sendFailed = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
            _sendFailed.Tick += (_, _) =>
            {
                _sendFailed.Stop();
                RenderAll();
            };
        }
        _sendFailed.Stop();
        _sendFailed.Start();
        RenderAll();
    }

    private void RenderUpdateBar(TelemetryState st, bool ghostText, bool show)
    {
        if (_sendFailed?.IsEnabled == true)
        {
            UpdateBar.Visibility = Visibility.Visible;
            UpdateBar.Child = PlannerText("That did not go through. Try again in a moment.", NornPalette.Rose300, ghostText, bold: true, wrap: true);
            return;
        }
        var update = show && HasNewVersion(st) && st.UpdateSkipped != _update!.Version ? _update : null;
        UpdateBar.Visibility = update != null ? Visibility.Visible : Visibility.Collapsed;
        if (update == null) return;

        var line = new DockPanel();
        var skip = BuildButton("✕", false, "Do not show this version again", ghostText, () => _ = _client.PostConfigAsync(new { updateSkipped = update.Version }));
        DockPanel.SetDock(skip, Dock.Right);
        line.Children.Add(skip);
        var see = BuildButton("See what's new", true, "Opens its page on GitHub in your browser", ghostText, OpenUpdatePage);
        see.Margin = new Thickness(8, 0, 4, 4);
        DockPanel.SetDock(see, Dock.Right);
        line.Children.Add(see);
        line.Children.Add(PlannerText($"v{update.Version} is out", NornPalette.White, ghostText, bold: true));
        UpdateBar.Child = line;
    }

    private void OpenUpdatePage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(_update!.Page) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            HostLog.Write($"Could not open the browser: {ex.Message}");
        }
    }
}
