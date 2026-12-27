using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace NornOverlayHost;

public partial class MainWindow : Window
{
    private const int Port = 17420;
    private static readonly string BridgeBase = $"http://127.0.0.1:{Port}";

    // Win32 Extended Styles & Global Hotkeys
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NONE = 0x0000;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_F8 = 0x77;
    private const uint VK_F9 = 0x78;
    private const uint VK_F10 = 0x79;

    private const int HK_TOGGLE_COMPACT = 1001;
    private const int HK_FORCE_RESCAN = 1002;
    private const int HK_CLICK_THROUGH = 1003;
    private const int HK_TOGGLE_HIDE = 1004;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource? _hwndSource;
    private Process? _bridgeProc;
    private DispatcherTimer? _topmostTimer;
    private HpBarWindow? _hpBarWindow;
    private bool _clickThrough;
    private bool _isHidden;
    private bool _isCompact;
    private bool _isDpsOnly;
    private bool _webReady;
    private string _repoRoot = "";

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    public MainWindow()
    {
        InitializeComponent();
        _repoRoot = ResolveRepoRoot();
    }

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "overlay", "overlay_server.py")))
            {
                return dir.FullName;
            }
            dir = dir.Parent;
        }
        return Environment.CurrentDirectory;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);

        RegisterHotKey(_hwnd, HK_TOGGLE_COMPACT, MOD_NONE, VK_F8);
        RegisterHotKey(_hwnd, HK_FORCE_RESCAN, MOD_SHIFT, VK_F8);
        RegisterHotKey(_hwnd, HK_CLICK_THROUGH, MOD_NONE, VK_F9);
        RegisterHotKey(_hwnd, HK_TOGGLE_HIDE, MOD_NONE, VK_F10);

        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _topmostTimer.Tick += (_, _) =>
        {
            if (!_isHidden && _hwnd != IntPtr.Zero)
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                _hpBarWindow?.EnsureTopmost();
            }
        };
        _topmostTimer.Start();

        await EnsureBridgeRunningAsync();
        await ApplyInitialGeometryAsync();
        await InitializeWebViewAsync();
    }

    private async Task EnsureBridgeRunningAsync()
    {
        if (await IsBridgeAliveAsync())
        {
            return;
        }

        ProcessStartInfo? psi = null;

        // 1. Standalone 1-click EXE mode: extract embedded payload.zip once into %LOCALAPPDATA%\NornHudGE2RB\runtime_<hash>\
        string? bundledBridge = await Task.Run(EnsureEmbeddedRuntimeExtracted);
        if (!string.IsNullOrEmpty(bundledBridge) && File.Exists(bundledBridge))
        {
            psi = new ProcessStartInfo
            {
                FileName = bundledBridge,
                Arguments = $"{Port}",
                WorkingDirectory = Path.GetDirectoryName(bundledBridge) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }
        else
        {
            // 2. Developer repo mode: run overlay\overlay_server.py via local Python
            string scriptPath = Path.Combine(_repoRoot, "overlay", "overlay_server.py");
            if (!File.Exists(scriptPath))
            {
                return;
            }

            string pythonExe = FindPythonExecutable();
            psi = new ProcessStartInfo
            {
                FileName = pythonExe,
                Arguments = $"\"{scriptPath}\" {Port}",
                WorkingDirectory = _repoRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }

        try
        {
            _bridgeProc = Process.Start(psi);
        }
        catch
        {
            return;
        }

        for (int i = 0; i < 60; i++)
        {
            if (await IsBridgeAliveAsync())
            {
                return;
            }
            await Task.Delay(150);
        }
    }

    private static string? EnsureEmbeddedRuntimeExtracted()
    {
        const string resName = "NornOverlayHost.payload.zip";
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream(resName);
        if (stream == null) return null;

        string hash;
        using (var sha = SHA256.Create())
        {
            var digest = sha.ComputeHash(stream);
            hash = Convert.ToHexString(digest)[..12].ToLowerInvariant();
        }

        string appRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NornHudGE2RB");
        string runtimeDir = Path.Combine(appRoot, $"runtime_{hash}");
        string bridgeExe = Path.Combine(runtimeDir, "bridge", "norn_bridge.exe");
        string readyMarker = Path.Combine(runtimeDir, ".ready");

        if (File.Exists(bridgeExe) && File.Exists(readyMarker))
        {
            return bridgeExe;
        }

        Directory.CreateDirectory(appRoot);
        string tempDir = Path.Combine(appRoot, $"_staging_{hash}_{Environment.ProcessId}");
        try
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            stream.Position = 0;
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            {
                archive.ExtractToDirectory(tempDir, overwriteFiles: true);
            }
            File.WriteAllText(Path.Combine(tempDir, ".ready"), hash);

            if (Directory.Exists(runtimeDir))
            {
                try { Directory.Delete(runtimeDir, true); } catch { }
            }
            if (!Directory.Exists(runtimeDir))
            {
                Directory.Move(tempDir, runtimeDir);
            }
            else
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }

            foreach (var dir in Directory.GetDirectories(appRoot, "runtime_*"))
            {
                if (!string.Equals(dir, runtimeDir, StringComparison.OrdinalIgnoreCase))
                {
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
        }
        catch
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            return null;
        }

        return File.Exists(bridgeExe) ? bridgeExe : null;
    }

    private static string FindPythonExecutable()
    {
        string[] candidates =
        {
            @"E:\Python\python.exe",
            @"E:\Python\pythonw.exe",
            "python.exe",
            "pythonw.exe",
        };
        foreach (var c in candidates)
        {
            if (!c.Contains('\\') || File.Exists(c))
            {
                return c;
            }
        }
        return "python.exe";
    }

    private static async Task<bool> IsBridgeAliveAsync()
    {
        try
        {
            using var resp = await Http.GetAsync($"{BridgeBase}/api/state");
            return resp.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private async Task ApplyInitialGeometryAsync()
    {
        double targetW = 436;
        double targetH = 640;
        double? savedX = null;
        double? savedY = null;
        int[]? gameRect = null;

        try
        {
            var json = await Http.GetStringAsync($"{BridgeBase}/api/window-geometry");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("saved", out var saved))
            {
                if (saved.TryGetProperty("dpsOnly", out var dp) && dp.ValueKind == JsonValueKind.True)
                {
                    _isDpsOnly = true;
                }
                if (saved.TryGetProperty("compact", out var cmp) && cmp.ValueKind == JsonValueKind.True)
                {
                    _isCompact = true;
                    targetW = _isDpsOnly ? 332 : 344;
                    targetH = _isDpsOnly ? 216 : 380;
                }
                if (saved.TryGetProperty("x", out var sx) && sx.ValueKind == JsonValueKind.Number)
                {
                    savedX = sx.GetDouble();
                }
                if (saved.TryGetProperty("y", out var sy) && sy.ValueKind == JsonValueKind.Number)
                {
                    savedY = sy.GetDouble();
                }
            }
            if (doc.RootElement.TryGetProperty("game", out var game) &&
                game.TryGetProperty("rect", out var gr) &&
                gr.ValueKind == JsonValueKind.Array &&
                gr.GetArrayLength() == 4)
            {
                gameRect = new[]
                {
                    gr[0].GetInt32(),
                    gr[1].GetInt32(),
                    gr[2].GetInt32(),
                    gr[3].GetInt32(),
                };
            }
        }
        catch
        {
            // Use fallback placement
        }

        Width = targetW;
        Height = targetH;

        var dpiScale = VisualTreeHelperDpiScale();
        double workW = SystemParameters.VirtualScreenWidth;
        double workH = SystemParameters.VirtualScreenHeight;
        double workL = SystemParameters.VirtualScreenLeft;
        double workT = SystemParameters.VirtualScreenTop;

        if (savedX.HasValue && savedY.HasValue &&
            savedX.Value >= workL - 40 && savedX.Value <= workL + workW &&
            savedY.Value >= workT - 20 && savedY.Value <= workT + workH - 80)
        {
            Left = Math.Clamp(savedX.Value, workL + 6, Math.Max(workL + 6, workL + workW - targetW - 6));
            Top = Math.Clamp(savedY.Value, workT + 4, Math.Max(workT + 4, workT + workH - targetH - 6));
        }
        else
        {
            var (safeL, safeT) = ComputeSafeDock(gameRect, targetW, targetH, dpiScale);
            Left = safeL;
            Top = safeT;
        }
    }

    private static (double left, double top) ComputeSafeDock(
        int[]? gameRect,
        double targetW,
        double targetH,
        (double x, double y) dpiScale)
    {
        // Zero-collision GE2RB safe dock: Mid-Right BELOW Mission Clock, Burst Gauge, and Circular Minimap
        if (gameRect != null)
        {
            double gl = gameRect[0] / dpiScale.x;
            double gt = gameRect[1] / dpiScale.y;
            double gr = gameRect[2] / dpiScale.x;
            double gb = gameRect[3] / dpiScale.y;
            double gameH = Math.Max(480.0, gb - gt);
            double desiredTop = gt + Math.Round(gameH * 0.43);
            double maxTop = Math.Max(gt + 120.0, gb - targetH - 16.0);
            return (
                Math.Max(gl + 16.0, gr - targetW - 18.0),
                Math.Clamp(desiredTop, gt + 120.0, maxTop)
            );
        }

        double waT = SystemParameters.WorkArea.Top;
        double waB = SystemParameters.WorkArea.Bottom;
        double waR = SystemParameters.WorkArea.Right;
        double waH = Math.Max(480.0, waB - waT);
        double fallbackTop = waT + Math.Round(waH * 0.43);
        double fallbackMaxTop = Math.Max(waT + 120.0, waB - targetH - 16.0);
        return (
            Math.Max(24.0, waR - targetW - 22.0),
            Math.Clamp(fallbackTop, waT + 120.0, fallbackMaxTop)
        );
    }

    private async Task ResetPositionsToSafeDockAsync()
    {
        int[]? gameRect = null;
        try
        {
            var json = await Http.GetStringAsync($"{BridgeBase}/api/window-geometry");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("game", out var game) &&
                game.TryGetProperty("rect", out var gr) &&
                gr.ValueKind == JsonValueKind.Array &&
                gr.GetArrayLength() == 4)
            {
                gameRect = new[]
                {
                    gr[0].GetInt32(),
                    gr[1].GetInt32(),
                    gr[2].GetInt32(),
                    gr[3].GetInt32(),
                };
            }
        }
        catch
        {
            // Fallback to primary work area
        }

        var (safeL, safeT) = ComputeSafeDock(gameRect, Width, Height, VisualTreeHelperDpiScale());
        Left = safeL;
        Top = safeT;
        await SavePositionAsync();
        if (_hpBarWindow != null)
        {
            await _hpBarWindow.ResetToSafeDockAsync();
        }
    }

    private (double x, double y) VisualTreeHelperDpiScale()
    {
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            return (src.CompositionTarget.TransformToDevice.M11, src.CompositionTarget.TransformToDevice.M22);
        }
        return (1.0, 1.0);
    }

    private async Task InitializeWebViewAsync()
    {
        string userData = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NornOverlayGE2RB",
            "WebView2"
        );
        Directory.CreateDirectory(userData);

        var env = await CoreWebView2Environment.CreateAsync(null, userData);
        await HudWebView.EnsureCoreWebView2Async(env);

        HudWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        HudWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        HudWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        HudWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        HudWebView.CoreWebView2.Settings.IsZoomControlEnabled = false;
        HudWebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

        _webReady = true;
        long v = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        HudWebView.CoreWebView2.Navigate($"{BridgeBase}/?mode=overlay&v={v}");

        // Launch companion transparent Top-Center Boss HP Strip sharing the same WebView2 environment
        _hpBarWindow = new HpBarWindow(BridgeBase, env);
        _hpBarWindow.Show();
    }

    private void CoreWebView2_WebMessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string raw = e.TryGetWebMessageAsString();
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("type", out var tProp))
            {
                return;
            }

            string? msgType = tProp.GetString();
            switch (msgType)
            {
                case "drag":
                    if (!_clickThrough)
                    {
                        try
                        {
                            DragMove();
                            _ = SavePositionAsync();
                        }
                        catch
                        {
                            // Ignore if mouse button already released
                        }
                    }
                    break;

                case "set-compact":
                    if (doc.RootElement.TryGetProperty("compact", out var cProp))
                    {
                        ApplyLayoutSize(cProp.GetBoolean(), _isDpsOnly);
                    }
                    break;

                case "set-layout":
                    {
                        bool nextCompact = doc.RootElement.TryGetProperty("compact", out var lcProp)
                            ? lcProp.GetBoolean()
                            : _isCompact;
                        bool nextDpsOnly = doc.RootElement.TryGetProperty("dpsOnly", out var ldProp)
                            ? ldProp.GetBoolean()
                            : _isDpsOnly;
                        ApplyLayoutSize(nextCompact, nextDpsOnly);
                    }
                    break;

                case "toggle-clickthrough":
                    ToggleClickThrough();
                    break;

                case "set-hpbar-move":
                    if (doc.RootElement.TryGetProperty("enabled", out var hpMoveProp))
                    {
                        _hpBarWindow?.SetMoveMode(hpMoveProp.GetBoolean());
                    }
                    break;

                case "reset-positions":
                    _ = ResetPositionsToSafeDockAsync();
                    break;

                case "close":
                    Close();
                    break;
            }
        }
        catch
        {
            // Ignore malformed messages
        }
    }

    private void ApplyLayoutSize(bool compact, bool dpsOnly)
    {
        double targetW = !compact ? 436 : (dpsOnly ? 332 : 344);
        double targetH = !compact ? 640 : (dpsOnly ? 216 : 380);

        if (_isCompact == compact && _isDpsOnly == dpsOnly &&
            Math.Abs(Width - targetW) < 1 && Math.Abs(Height - targetH) < 1)
        {
            return;
        }
        _isCompact = compact;
        _isDpsOnly = dpsOnly;
        double rightEdge = Left + Width;
        double bottomEdge = Top + Height;
        double midY = Top + Height / 2.0;
        double screenMidY = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight / 2.0;
        Width = targetW;
        Height = targetH;

        // Keep right-edge anchored cleanly; anchor bottom edge when in lower half so Prep -> Combat collapses below GE2RB minimap
        double minL = SystemParameters.VirtualScreenLeft + 6;
        double maxL = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - 6;
        double minT = SystemParameters.VirtualScreenTop + 4;
        double maxT = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height - 6;
        Left = Math.Clamp(rightEdge - Width, minL, Math.Max(minL, maxL));
        double nextTop = midY > screenMidY ? (bottomEdge - Height) : Top;
        Top = Math.Clamp(nextTop, minT, Math.Max(minT, maxT));
        _ = SavePositionAsync();
    }

    private void ToggleClickThrough()
    {
        _clickThrough = !_clickThrough;
        if (_hwnd != IntPtr.Zero)
        {
            int style = GetWindowLong(_hwnd, GWL_EXSTYLE);
            if (_clickThrough)
            {
                SetWindowLong(_hwnd, GWL_EXSTYLE, style | WS_EX_LAYERED | WS_EX_TRANSPARENT);
            }
            else
            {
                SetWindowLong(_hwnd, GWL_EXSTYLE, (style | WS_EX_LAYERED) & ~WS_EX_TRANSPARENT);
            }
        }
        PostToWeb(new { type = "clickthrough", locked = _clickThrough });
    }

    private void ToggleHide()
    {
        _isHidden = !_isHidden;
        _hpBarWindow?.SetParentHidden(_isHidden);
        if (_isHidden)
        {
            Hide();
        }
        else
        {
            Show();
            Topmost = true;
            if (_hwnd != IntPtr.Zero)
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            _hpBarWindow?.EnsureTopmost();
        }
    }

    private void PostToWeb(object payload)
    {
        if (!_webReady || HudWebView.CoreWebView2 == null)
        {
            return;
        }
        try
        {
            string json = JsonSerializer.Serialize(payload);
            HudWebView.CoreWebView2.PostWebMessageAsString(json);
        }
        catch
        {
            // Ignore
        }
    }

    private async Task SavePositionAsync()
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                x = Math.Round(Left),
                y = Math.Round(Top),
                width = Math.Round(Width),
                height = Math.Round(Height),
            });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            await Http.PostAsync($"{BridgeBase}/api/config", content);
        }
        catch
        {
            // Ignore if bridge shutting down
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HK_TOGGLE_COMPACT)
            {
                if (_isHidden) ToggleHide();
                ApplyLayoutSize(!_isCompact, _isDpsOnly);
                PostToWeb(new { type = "toggle-compact" });
                handled = true;
            }
            else if (id == HK_FORCE_RESCAN)
            {
                if (_isHidden) ToggleHide();
                PostToWeb(new { type = "force-rescan" });
                handled = true;
            }
            else if (id == HK_CLICK_THROUGH)
            {
                ToggleClickThrough();
                handled = true;
            }
            else if (id == HK_TOGGLE_HIDE)
            {
                ToggleHide();
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        _topmostTimer?.Stop();
        try
        {
            _hpBarWindow?.Close();
            _hpBarWindow = null;
        }
        catch
        {
            // Ignore
        }
        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HK_TOGGLE_COMPACT);
            UnregisterHotKey(_hwnd, HK_FORCE_RESCAN);
            UnregisterHotKey(_hwnd, HK_CLICK_THROUGH);
            UnregisterHotKey(_hwnd, HK_TOGGLE_HIDE);
        }
        _hwndSource?.RemoveHook(WndProc);

        // Guarantee clean unload of 32-bit observer DLL (restoring stock GE2RB bytes) before closing bridge
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(700));
            Http.PostAsync($"{BridgeBase}/api/dps/detach", null, cts.Token).GetAwaiter().GetResult();
        }
        catch
        {
            // Ignore if bridge already stopped
        }

        try
        {
            if (_bridgeProc != null && !_bridgeProc.HasExited)
            {
                _bridgeProc.Kill(entireProcessTree: true);
            }
        }
        catch
        {
            // Ignore cleanup errors
        }
    }
}
