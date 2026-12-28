using System.IO;

namespace NornOverlayHost;

/// <summary>Small local log, so a failure can be explained afterwards. It never leaves this computer.</summary>
internal static class HostLog
{
    private const long MaxBytes = 200_000;
    private static readonly object Gate = new();
    private static string _last = "";

    /// <summary>Next to the settings: %LOCALAPPDATA%\NornHudGE2RB, or the overlay folder when run from the repo.</summary>
    public static string Folder { get; set; } = BridgeHost.UserFolder;

    public static void Write(string message, Exception? ex = null)
    {
        string text = ex == null ? message : $"{message}: {ex}";
        lock (Gate)
        {
            if (text == _last) return; // A failing redraw repeats several times per second
            _last = text;
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, "norn_window.log");
                if (File.Exists(path) && new FileInfo(path).Length > MaxBytes) File.Move(path, path + ".1", overwrite: true);
                File.AppendAllText(path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {text}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Nowhere left to report it
            }
        }
    }
}
