using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NornOverlayHost;

/// <summary>
/// Owns the Python bridge that reads the game: starts it, replaces one left over by another version,
/// and starts it again when it stops answering.
/// </summary>
internal sealed class BridgeHost
{
    private const string PayloadName = "NornOverlayHost.payload.zip";
    private const int MissesBeforeRestart = 2;
    private const int MissesBeforeKill = 5; // Still running but silent: it may just be busy

    public static readonly string UserFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NornHudGE2RB");

    private readonly TelemetryClient _client;
    private readonly int _port;
    private readonly string _repoRoot;
    private Process? _process;
    private bool _checking;
    private int _misses;
    private int _restarts;
    private DateTime _nextRestart;

    /// <summary>True from the moment the bridge is found dead until it answers again.</summary>
    public bool Down { get; private set; }

    public BridgeHost(TelemetryClient client, int port, string repoRoot)
    {
        (_client, _port, _repoRoot) = (client, port, repoRoot);
        if (!HasPayload && File.Exists(Script)) HostLog.Folder = Path.GetDirectoryName(Script)!;
    }

    private static bool HasPayload => Assembly.GetExecutingAssembly().GetManifestResourceInfo(PayloadName) != null;
    private string Script => Path.Combine(_repoRoot, "overlay", "overlay_server.py");

    public async Task<bool> StartAsync()
    {
        string? bundled = HasPayload ? await Task.Run(ExtractRuntime) : null;
        string build = bundled != null ? Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(bundled)))! : SourceBuild();

        string? running = await _client.GetBridgeBuildAsync();
        if (running == build || running == "manual") return true;
        if (running != null)
        {
            HostLog.Write($"Replacing a bridge left by another version ('{running}', this one is '{build}')");
            await StopLeftoverAsync();
        }

        string args = $"{_port} {build} {Environment.ProcessId}";
        var psi = bundled != null
            ? new ProcessStartInfo(bundled, args) { WorkingDirectory = Path.GetDirectoryName(bundled)! }
            : new ProcessStartInfo(FindPython(), $"\"{Script}\" {args}") { WorkingDirectory = _repoRoot };
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        try
        {
            _process = Process.Start(psi);
        }
        catch (Exception ex)
        {
            HostLog.Write("The bridge could not be started", ex);
            return false;
        }

        for (int i = 0; i < 80; i++)
        {
            if (await _client.GetBridgeBuildAsync() == build) return true;
            if (_process is { HasExited: true })
            {
                HostLog.Write($"The bridge closed while starting (code {_process.ExitCode})");
                return false;
            }
            await Task.Delay(150);
        }
        HostLog.Write("The bridge did not answer in time");
        return false;
    }

    /// <summary>Call it every couple of seconds. Returns true when <see cref="Down"/> changed.</summary>
    public async Task<bool> CheckAsync()
    {
        if (_checking) return false;
        _checking = true;
        bool before = Down;
        try
        {
            if (_client.Connected || await _client.IsBridgeAliveAsync())
            {
                if (Down) HostLog.Write("The bridge is answering again");
                Down = false;
                _misses = 0;
                if (DateTime.UtcNow > _nextRestart.AddMinutes(1)) _restarts = 0;
                return before;
            }

            bool dead = _process is not { HasExited: false };
            if (++_misses < (dead ? MissesBeforeRestart : MissesBeforeKill)) return false;
            if (!Down) HostLog.Write(dead ? "The bridge stopped" : "The bridge is not answering");
            Down = true;
            if (DateTime.UtcNow < _nextRestart) return !before;

            KillOwn();
            _misses = 0;
            _nextRestart = DateTime.UtcNow.AddSeconds(Math.Min(60, 3 << Math.Min(_restarts++, 5)));
            _ = StartAsync();
            return !before;
        }
        finally
        {
            _checking = false;
        }
    }

    public void Stop() => KillOwn();

    private void KillOwn()
    {
        try
        {
            if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            HostLog.Write("The bridge could not be closed", ex);
        }
        _process = null;
    }

    // Only called once the program on our port has answered as a NORN bridge
    private async Task StopLeftoverAsync()
    {
        await Task.Run(_client.DetachDpsSync);
        try
        {
            if (PortOwner(_port) is int pid) Process.GetProcessById(pid).Kill(entireProcessTree: true);
        }
        catch (Exception ex)
        {
            HostLog.Write("The leftover bridge could not be closed", ex);
        }
        for (int i = 0; i < 20 && PortOwner(_port) != null; i++) await Task.Delay(100);
    }

    // Run from the repo: any edited source file makes the running bridge an old one
    private string SourceBuild()
    {
        try
        {
            var newest = Directory.GetFiles(Path.GetDirectoryName(Script)!, "*.py").Max(File.GetLastWriteTimeUtc);
            return $"source_{newest.Ticks:x}";
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return "source";
        }
    }

    private static string? ExtractRuntime()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(PayloadName)!;
        string hash;
        using (var sha = SHA256.Create())
            hash = Convert.ToHexString(sha.ComputeHash(stream))[..12].ToLowerInvariant();

        string runtimeDir = Path.Combine(UserFolder, $"runtime_{hash}");
        string exe = Path.Combine(runtimeDir, "bridge", "norn_bridge.exe");
        if (File.Exists(exe) && File.Exists(Path.Combine(runtimeDir, ".ready"))) return exe;

        string staging = Path.Combine(UserFolder, $"_staging_{hash}_{Environment.ProcessId}");
        try
        {
            Directory.CreateDirectory(UserFolder);
            TryDelete(staging);
            stream.Position = 0;
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
                archive.ExtractToDirectory(staging, overwriteFiles: true);
            File.WriteAllText(Path.Combine(staging, ".ready"), hash);

            TryDelete(runtimeDir);
            if (Directory.Exists(runtimeDir)) TryDelete(staging);
            else Directory.Move(staging, runtimeDir);

            foreach (var dir in Directory.GetDirectories(UserFolder, "runtime_*"))
                if (!string.Equals(dir, runtimeDir, StringComparison.OrdinalIgnoreCase)) TryDelete(dir);
        }
        catch (Exception ex)
        {
            HostLog.Write("The bundled bridge could not be unpacked", ex);
            TryDelete(staging);
            return null;
        }
        return File.Exists(exe) ? exe : null;
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // In use by another copy; the next start tries again
        }
    }

    private static string FindPython() =>
        new[] { @"E:\Python\python.exe", @"E:\Python\pythonw.exe" }.FirstOrDefault(File.Exists) ?? "python.exe";

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sort, int family, int tableClass, uint reserved);

    private static int? PortOwner(int port)
    {
        const int ipv4 = 2, ownerPidListener = 3;
        int size = 0;
        GetExtendedTcpTable(IntPtr.Zero, ref size, false, ipv4, ownerPidListener, 0);
        IntPtr table = Marshal.AllocHGlobal(size + 1024);
        try
        {
            size += 1024;
            if (GetExtendedTcpTable(table, ref size, false, ipv4, ownerPidListener, 0) != 0) return null;
            // Rows of six 32-bit values: state, local address, local port, remote address, remote port, pid
            for (int row = 0, count = Marshal.ReadInt32(table); row < count; row++)
            {
                int at = 4 + row * 24;
                int local = (Marshal.ReadByte(table, at + 8) << 8) | Marshal.ReadByte(table, at + 9);
                if (local == port) return Marshal.ReadInt32(table, at + 20);
            }
            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(table);
        }
    }
}
