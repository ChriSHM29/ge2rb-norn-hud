using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NornOverlayHost;

public partial class MainWindow : Window
{
    private const int Port = 17420;

    private static readonly string[] BladeOptions =
        { "Short Blade", "Long Blade", "Buster Blade", "Boost Hammer", "Charge Spear", "Variant Scythe" };
    private static readonly string[] GunOptions =
        { "Sniper", "Assault", "Blast", "Shotgun" };
    private static readonly string[] StateOptions =
        { "Normal", "Unbound", "Enraged" };
    private static readonly (string id, string label, string tip)[] StyleOptions =
    {
        ("ghost", "GHOST", "Prot. 5: Zero boxes/headers in combat, bare floating bars & 1px outline, hover controls"),
        ("tactical", "TACTICAL", "Prot. 1: Classic translucent Relink panel with persistent header & 4-edge resize"),
        ("perimeter", "PERIMETER", "Prot. 4: Zero right-side HUD in combat — horizontal DPS pill + Hitzone inside Boss HP bar"),
    };

    // Win32 Extended Styles & Global Hotkeys
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;

    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_NONE = 0x0000;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_F7 = 0x76;
    private const uint VK_F8 = 0x77;
    private const uint VK_F9 = 0x78;
    private const uint VK_F10 = 0x79;

    private const int HK_TOGGLE_COMPACT = 1001;
    private const int HK_FORCE_RESCAN = 1002;
    private const int HK_CLICK_THROUGH = 1003;
    private const int HK_TOGGLE_HIDE = 1004;
    private const int HK_EDIT_LAYOUT = 1005;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    private readonly TelemetryClient _client = new(Port);
    private readonly string _repoRoot;
    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource? _hwndSource;
    private Process? _bridgeProc;
    private DispatcherTimer? _topmostTimer;
    private HpBarWindow? _hpBarWindow;

    private TelemetryState _state = new();
    private bool _clickThrough;
    private bool _isHidden;
    private bool _isCompact;
    private bool _isDpsOnly;
    private string _activeStyle = "ghost";
    private double _prepWidth = 436;
    private double _combatWidth = 340;
    private double _prepMaxHeight = 650;
    private double _combatMaxHeight = 420;
    private bool _settingsOpen;
    private bool _searchOpen;
    private bool _gearOverrideOpen;
    private bool _prepDpsOpen;
    private bool _isHovering;
    // Starts true: XAML sliders raise ValueChanged while InitializeComponent is still building the tree
    private bool _suppressUiEvents = true;
    private bool _geometryInitialized;
    private List<MissionSearchHit> _searchResults = new();
    private CancellationTokenSource? _searchCts;
    private readonly DispatcherTimer _sliderSaveTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _isResizing;
    private bool _isMoving;
    private bool _editMode;
    private bool _relockAfterEdit;
    private readonly EdgeSnap _snap = new();

    // Panel position, remembered per slot (see DockSlot). It is stored as distances to the nearest screen
    // side, so width and height changes grow the panel inwards.
    private readonly record struct PanelDock(bool FromRight, double X, bool FromBottom, double Y);
    private PanelDock _dock = new(true, 0, true, 0);
    private readonly Dictionary<string, PanelDock> _docks = new();

    // Boss being fought, inferred from which one is losing HP (the game exposes no lock-on target)
    private static readonly TimeSpan FocusHold = TimeSpan.FromSeconds(3);
    private readonly Dictionary<string, int> _lastBossHp = new();
    private string? _focusKey;
    private DateTime _focusHitAt;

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

        foreach (var b in BladeOptions) BladeCombo.Items.Add(b);
        foreach (var g in GunOptions) GunCombo.Items.Add(g);
        BladeCombo.SelectedItem = "Short Blade";
        GunCombo.SelectedItem = "Sniper";
        _suppressUiEvents = false;

        SizeChanged += MainWindow_SizeChanged;
        _sliderSaveTimer.Tick += async (_, _) =>
        {
            _sliderSaveTimer.Stop();
            await _client.PostConfigAsync(new { opacity = _state.Opacity, uiScale = _state.UiScale });
        };
    }

    private static string ResolveRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++)
        {
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "overlay", "overlay_server.py")))
                return dir.FullName;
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
        RegisterHotKey(_hwnd, HK_EDIT_LAYOUT, MOD_NONE, VK_F7);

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

        _client.StateUpdated += OnStateUpdated;
        _client.Start();
        await _client.FetchStateOnceAsync();

        _hpBarWindow = new HpBarWindow(_client);
        _hpBarWindow.Show();
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_geometryInitialized || _isResizing || _isMoving) return;
        PlaceFromDock();
    }

    private async Task EnsureBridgeRunningAsync()
    {
        if (await _client.IsBridgeAliveAsync()) return;

        ProcessStartInfo? psi = null;

        string? bundledBridge = await Task.Run(EnsureEmbeddedRuntimeExtracted);
        if (!string.IsNullOrEmpty(bundledBridge) && File.Exists(bundledBridge))
        {
            psi = new ProcessStartInfo
            {
                FileName = bundledBridge,
                Arguments = $"{Port}",
                WorkingDirectory = System.IO.Path.GetDirectoryName(bundledBridge) ?? Environment.CurrentDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
        }
        else
        {
            string scriptPath = System.IO.Path.Combine(_repoRoot, "overlay", "overlay_server.py");
            if (!File.Exists(scriptPath)) return;

            psi = new ProcessStartInfo
            {
                FileName = FindPythonExecutable(),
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
            if (await _client.IsBridgeAliveAsync()) return;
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

        string appRoot = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NornHudGE2RB");
        string runtimeDir = System.IO.Path.Combine(appRoot, $"runtime_{hash}");
        string bridgeExe = System.IO.Path.Combine(runtimeDir, "bridge", "norn_bridge.exe");
        string readyMarker = System.IO.Path.Combine(runtimeDir, ".ready");

        if (File.Exists(bridgeExe) && File.Exists(readyMarker))
            return bridgeExe;

        Directory.CreateDirectory(appRoot);
        string tempDir = System.IO.Path.Combine(appRoot, $"_staging_{hash}_{Environment.ProcessId}");
        try
        {
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            stream.Position = 0;
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            {
                archive.ExtractToDirectory(tempDir, overwriteFiles: true);
            }
            File.WriteAllText(System.IO.Path.Combine(tempDir, ".ready"), hash);

            if (Directory.Exists(runtimeDir))
            {
                try { Directory.Delete(runtimeDir, true); } catch { }
            }
            if (!Directory.Exists(runtimeDir))
                Directory.Move(tempDir, runtimeDir);
            else
                try { Directory.Delete(tempDir, true); } catch { }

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
            if (!c.Contains('\\') || File.Exists(c)) return c;
        }
        return "python.exe";
    }

    private async Task ApplyInitialGeometryAsync()
    {
        double? savedX = null;
        double? savedY = null;
        double? savedWidth = null;
        int[]? gameRect = null;

        using (var doc = await _client.GetWindowGeometryAsync())
        {
            if (doc != null)
            {
                if (doc.RootElement.TryGetProperty("saved", out var saved))
                {
                    if (saved.TryGetProperty("uiStyle", out var stProp) && stProp.ValueKind == JsonValueKind.String)
                        _activeStyle = NormalizeStyle(stProp.GetString());
                    if (saved.TryGetProperty("prepWidth", out var pw) && pw.ValueKind == JsonValueKind.Number)
                        _prepWidth = Math.Clamp(pw.GetDouble(), 300, 720);
                    if (saved.TryGetProperty("combatWidth", out var cw) && cw.ValueKind == JsonValueKind.Number)
                        _combatWidth = Math.Clamp(cw.GetDouble(), 220, 560);
                    if (saved.TryGetProperty("prepMaxHeight", out var ph) && ph.ValueKind == JsonValueKind.Number)
                        _prepMaxHeight = Math.Clamp(ph.GetDouble(), 280, 900);
                    if (saved.TryGetProperty("combatMaxHeight", out var ch) && ch.ValueKind == JsonValueKind.Number)
                        _combatMaxHeight = Math.Clamp(ch.GetDouble(), 160, 900);
                    if (saved.TryGetProperty("uiScale", out var us) && us.ValueKind == JsonValueKind.Number)
                        _state.UiScale = us.GetDouble();
                    if (saved.TryGetProperty("dpsOnly", out var dp) && dp.ValueKind == JsonValueKind.True)
                        _isDpsOnly = true;
                    if (saved.TryGetProperty("compact", out var cmp) && cmp.ValueKind == JsonValueKind.True)
                        _isCompact = true;
                    if (saved.TryGetProperty("x", out var sx) && sx.ValueKind == JsonValueKind.Number)
                        savedX = sx.GetDouble();
                    if (saved.TryGetProperty("y", out var sy) && sy.ValueKind == JsonValueKind.Number)
                        savedY = sy.GetDouble();
                    if (saved.TryGetProperty("width", out var wd) && wd.ValueKind == JsonValueKind.Number)
                        savedWidth = wd.GetDouble();
                    if (saved.TryGetProperty("docks", out var dk) && dk.ValueKind == JsonValueKind.Object)
                        LoadDocks(dk);
                }
                if (doc.RootElement.TryGetProperty("game", out var game) &&
                    game.TryGetProperty("rect", out var gr) &&
                    gr.ValueKind == JsonValueKind.Array &&
                    gr.GetArrayLength() == 4)
                {
                    gameRect = new[] { gr[0].GetInt32(), gr[1].GetInt32(), gr[2].GetInt32(), gr[3].GetInt32() };
                }
            }
        }

        double targetW = GetTargetWidth(_isCompact, _isDpsOnly, _activeStyle);
        Width = targetW;
        ApplyMaxHeight();

        var dpiScale = VisualTreeHelperDpiScale();
        double workW = SystemParameters.VirtualScreenWidth;
        double workH = SystemParameters.VirtualScreenHeight;
        double workL = SystemParameters.VirtualScreenLeft;
        double workT = SystemParameters.VirtualScreenTop;

        string slot = DockSlot(_isCompact, _activeStyle);
        if (_docks.TryGetValue(slot, out var known))
        {
            _dock = known;
        }
        else if (slot != "perimeter" && savedX.HasValue && savedY.HasValue &&
            savedX.Value >= workL - 40 && savedX.Value <= workL + workW &&
            savedY.Value >= workT - 20 && savedY.Value <= workT + workH - 60)
        {
            // Config from before per-style positions: x/y was the top-left corner
            bool low = savedY.Value > workT + workH / 2.0 - 120;
            _dock = new PanelDock(
                true,
                savedX.Value + (savedWidth ?? targetW),
                low,
                low ? SystemParameters.WorkArea.Bottom - 16.0 : savedY.Value);
        }
        else
        {
            _dock = SafeDock(slot, gameRect, dpiScale);
        }

        PlaceFromDock();
        _geometryInitialized = true;
    }

    // Perimeter splits into its own bottom-left combat panel and a regular Prep panel
    private static string DockSlot(bool compact, string style) =>
        style == "perimeter" && !compact ? "perimeter-prep" : style;

    private static PanelDock SafeDock(string slot, int[]? gameRect, (double x, double y) dpiScale)
    {
        var work = SystemParameters.WorkArea;
        double left = work.Left, right = work.Right, bottom = work.Bottom;
        if (gameRect != null)
        {
            left = gameRect[0] / dpiScale.x;
            right = gameRect[2] / dpiScale.x;
            bottom = gameRect[3] / dpiScale.y;
        }
        return slot == "perimeter"
            ? new PanelDock(false, left + 18.0, true, bottom - 16.0)
            : new PanelDock(true, right - 20.0, true, bottom - 16.0);
    }

    private void LoadDocks(JsonElement json)
    {
        try
        {
            var saved = json.Deserialize<Dictionary<string, PanelDock>>(TelemetryClient.JsonOpts);
            foreach (var (slot, dock) in saved ?? new()) _docks[slot] = dock;
        }
        catch (JsonException)
        {
            // Hand-edited or damaged entry: fall back to the default positions
        }
    }

    private void PlaceFromDock()
    {
        double h = ActualHeight > 20 ? ActualHeight : 180;
        double minL = SystemParameters.VirtualScreenLeft + 6;
        double maxL = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - 6;
        double minT = SystemParameters.VirtualScreenTop + 4;
        double maxT = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - h - 6;
        Left = Math.Clamp(_dock.FromRight ? _dock.X - Width : _dock.X, minL, Math.Max(minL, maxL));
        Top = Math.Clamp(_dock.FromBottom ? _dock.Y - h : _dock.Y, minT, Math.Max(minT, maxT));
    }

    private void CaptureDock()
    {
        var (cx, cy) = EdgeSnap.MonitorCenter(_hwnd);
        var dpi = VisualTreeHelperDpiScale();
        bool right = Left + Width / 2.0 > cx / dpi.x;
        bool bottom = Top + ActualHeight / 2.0 > cy / dpi.y;
        _dock = new PanelDock(right, right ? Left + Width : Left, bottom, bottom ? Top + ActualHeight : Top);
    }

    private void SwitchDockSlot(string from, string to)
    {
        if (from == to) return;
        _docks[from] = _dock;
        if (_docks.TryGetValue(to, out var known))
            _dock = known;
        else if (to == "perimeter" || from == "perimeter")
            _dock = to != "perimeter" && _docks.TryGetValue("ghost", out var home)
                ? home
                : SafeDock(to, _state.GameRect, VisualTreeHelperDpiScale());
        // Otherwise a style used for the first time starts where the previous one was
    }

    private static string NormalizeStyle(string? raw) => (raw ?? "ghost").ToLowerInvariant() switch
    {
        "tactical" => "tactical",
        "perimeter" => "perimeter",
        _ => "ghost",
    };

    private double UiScale => Math.Clamp(_state.UiScale > 0 ? _state.UiScale : 1.0, 0.80, 1.30);

    // Unscaled width limits; resizing and layout share them so a dragged width never snaps back
    private static (double min, double max) WidthLimits(bool compact, bool dpsOnly, string style)
    {
        if (!compact) return (300, 720);
        if (style == "perimeter") return (240, 420);
        return dpsOnly ? (220, 332) : (220, 560);
    }

    private double GetTargetWidth(bool compact, bool dpsOnly, string style)
    {
        var (min, max) = WidthLimits(compact, dpsOnly, style);
        double scaled = Math.Clamp(compact ? _combatWidth : _prepWidth, min, max) * UiScale;
        return Math.Min(scaled, SystemParameters.WorkArea.Width - 24);
    }

    private void ApplyMaxHeight()
    {
        double wanted = _isCompact ? _combatMaxHeight : _prepMaxHeight;
        ShellBorder.MaxHeight = Math.Min(wanted, (SystemParameters.WorkArea.Height - 24) / UiScale);
        // An open DPS list scrolls on its own instead of pushing the briefing out of the Prep panel
        PrepDpsScroll.MaxHeight = Math.Max(48, ShellBorder.MaxHeight * 0.4 - 60);
    }

    private async Task ResetPositionsToSafeDockAsync()
    {
        int[]? gameRect = null;
        using (var doc = await _client.GetWindowGeometryAsync())
        {
            if (doc != null &&
                doc.RootElement.TryGetProperty("game", out var game) &&
                game.TryGetProperty("rect", out var gr) &&
                gr.ValueKind == JsonValueKind.Array &&
                gr.GetArrayLength() == 4)
            {
                gameRect = new[] { gr[0].GetInt32(), gr[1].GetInt32(), gr[2].GetInt32(), gr[3].GetInt32() };
            }
        }

        _docks.Clear();
        _dock = SafeDock(DockSlot(_isCompact, _activeStyle), gameRect, VisualTreeHelperDpiScale());
        PlaceFromDock();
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

    private void ApplyLayoutSize(bool compact, bool dpsOnly, string style, bool save = true)
    {
        string normStyle = NormalizeStyle(style);
        double targetW = GetTargetWidth(compact, dpsOnly, normStyle);
        bool styleChanged = normStyle != _activeStyle;
        bool modeChanged = _isCompact != compact || _isDpsOnly != dpsOnly;

        if (!modeChanged && !styleChanged && Math.Abs(Width - targetW) < 1)
            return;

        SwitchDockSlot(DockSlot(_isCompact, _activeStyle), DockSlot(compact, normStyle));
        _isCompact = compact;
        _isDpsOnly = dpsOnly;
        _activeStyle = normStyle;

        ApplyMaxHeight();
        Width = targetW;
        PlaceFromDock();
        if (save) _ = SavePositionAsync();
    }

    private void OnStateUpdated(TelemetryState st)
    {
        if (_sliderSaveTimer.IsEnabled)
        {
            // Keep the value under the user's cursor until it has been saved
            st.Opacity = _state.Opacity;
            st.UiScale = _state.UiScale;
        }
        _state = st;
        ShowCraftAlert(st);
        UpdateFocusBoss(st);
        ApplyEditMode(st.HpBarMoveMode);
        if (!_isResizing && !_isMoving)
        {
            if (st.PrepWidth >= 300 && st.PrepWidth <= 720) _prepWidth = st.PrepWidth;
            if (st.CombatWidth >= 220 && st.CombatWidth <= 560) _combatWidth = st.CombatWidth;
            ApplyLayoutSize(st.Compact, st.DpsOnly, NormalizeStyle(st.UiStyle), save: false);
        }
        RenderAll();
    }

    private void UpdateFocusBoss(TelemetryState st)
    {
        var alive = (st.Field?.InField == true ? st.Field.Enemies : new List<LiveEnemy>())
            .Where(e => e.Alive)
            .ToDictionary(e => $"live-{e.Uid}-{e.Ptr}", e => e.Hp);
        var now = DateTime.UtcNow;

        string? mostHit = null;
        int biggestDrop = 0;
        foreach (var (key, hp) in alive)
        {
            int drop = _lastBossHp.TryGetValue(key, out int prev) ? prev - hp : 0;
            if (drop <= 0) continue;
            if (key == _focusKey) _focusHitAt = now;
            if (drop > biggestDrop) (mostHit, biggestDrop) = (key, drop);
        }

        if (_focusKey != null && !alive.ContainsKey(_focusKey)) _focusKey = null;
        if (mostHit != null && mostHit != _focusKey && (_focusKey == null || now - _focusHitAt > FocusHold))
        {
            _focusKey = mostHit;
            _focusHitAt = now;
        }

        _lastBossHp.Clear();
        foreach (var (key, hp) in alive) _lastBossHp[key] = hp;
    }

    private void UpdateResizeThumbsHitTest()
    {
        bool canResize = !_clickThrough;
        LeftEdgeThumb.IsHitTestVisible = canResize;
        RightEdgeThumb.IsHitTestVisible = canResize;
        BottomEdgeThumb.IsHitTestVisible = canResize;
        BottomLeftCornerThumb.IsHitTestVisible = canResize;
        BottomRightCornerThumb.IsHitTestVisible = canResize;
    }

    private void RenderAll()
    {
        var st = _state;
        string style = NormalizeStyle(st.UiStyle);
        bool isGhostStyle = style == "ghost";
        bool isPerimeterStyle = style == "perimeter";

        double scale = Math.Clamp(st.UiScale > 0 ? st.UiScale : 1.0, 0.80, 1.30);
        HudScaleTransform.ScaleX = scale;
        HudScaleTransform.ScaleY = scale;

        double effectiveWidth = Width / scale;
        bool isNarrow = effectiveWidth < 295;
        bool isWide = !st.Compact && effectiveWidth >= 480;

        double alpha = Math.Clamp(st.Opacity, 0.0, 0.95);
        bool isGhostCombat = isGhostStyle && st.Compact;
        bool isGhostGlass = isGhostCombat || alpha < 0.16;
        bool isGhostText = isGhostStyle || alpha < 0.30;

        // Alpha 1/255 is invisible but keeps the whole ghost panel hoverable; F9 lock drops it to 0
        byte shellA = isGhostCombat ? (byte)(_clickThrough ? 0 : 1) : (byte)Math.Round(alpha * 255);
        byte hitHeaderA = _clickThrough ? shellA : Math.Max((byte)1, shellA);

        ShellBorder.Background = NornPalette.Freeze(Color.FromArgb(shellA, 8, 11, 16));
        HeaderBorder.Background = NornPalette.Freeze(Color.FromArgb(hitHeaderA, 8, 11, 16));
        ShellBorder.CornerRadius = new CornerRadius(isGhostCombat ? 4 : (st.Compact ? 8 : 11));
        ShellBorder.BorderBrush = _clickThrough
            ? (isGhostCombat ? Brushes.Transparent : NornPalette.BorderLock)
            : (isGhostGlass ? NornPalette.BorderGhost : NornPalette.BorderGlass);
        ShellBorder.BorderThickness = new Thickness((!isGhostCombat && (_clickThrough || !isGhostGlass)) ? 1 : 0);

        UpdateResizeThumbsHitTest();
        RenderEditBar(st);

        if (st.Compact)
        {
            SettingsDrawer.Visibility = Visibility.Collapsed;
            SearchDrawer.Visibility = Visibility.Collapsed;
            GearSection.Visibility = Visibility.Collapsed;
            FooterBorder.Visibility = Visibility.Collapsed;
            PrepDpsBar.Visibility = Visibility.Collapsed;
            PrepTabsBar.Visibility = Visibility.Collapsed;

            if (isGhostStyle)
            {
                HeaderBorder.Visibility = Visibility.Collapsed;
                GhostHoverBar.Visibility = Visibility.Visible;
                RenderGhostHoverBar(st);
            }
            else
            {
                HeaderBorder.Visibility = Visibility.Visible;
                GhostHoverBar.Visibility = Visibility.Collapsed;
                RenderCombatHeader(st, isGhostText, isNarrow);
            }

            if (isPerimeterStyle)
                RenderPerimeterCombatBody(st, isGhostText, isNarrow);
            else
                RenderCombatBody(st, isGhostStyle, isGhostText, isNarrow);
        }
        else
        {
            HeaderBorder.Visibility = Visibility.Visible;
            GhostHoverBar.Visibility = Visibility.Collapsed;
            bool onMission = st.PrepTab is not ("planner" or "skills" or "builds");
            GearSection.Visibility = onMission ? Visibility.Visible : Visibility.Collapsed;
            FooterBorder.Visibility = isGhostStyle ? Visibility.Collapsed : Visibility.Visible;
            SettingsDrawer.Visibility = _settingsOpen ? Visibility.Visible : Visibility.Collapsed;
            SearchDrawer.Visibility = _searchOpen ? Visibility.Visible : Visibility.Collapsed;

            RenderPrepHeader(st, isGhostText, isNarrow);
            if (_settingsOpen) RenderSettingsDrawer(st, isGhostText);
            if (_searchOpen) RenderSearchResults(isGhostText);
            RenderPrepTabs(st, isGhostText);
            if (st.PrepTab == "planner")
            {
                RenderPlannerBody(st, isGhostText);
            }
            else if (st.PrepTab == "skills")
            {
                RenderSkillsBody(isGhostText);
            }
            else if (st.PrepTab == "builds")
            {
                RenderBuildsBody(isGhostText);
            }
            else
            {
                RenderGearSection(st, isGhostText, isNarrow);
                RenderPrepBody(st, isGhostStyle, isGhostText, isNarrow, isWide);
            }
            RenderPrepDps(st, isGhostText, isNarrow);
            if (!isGhostStyle) RenderFooter(st, isGhostText);
        }
    }

    private (string label, SolidColorBrush dot, SolidColorBrush fg) GetStatusMeta(TelemetryState st)
    {
        if (st.Pinned) return ("PINNED", NornPalette.Sky400, NornPalette.Sky200);
        if (st.DetectionSource == "memory")
            return (st.Field?.InField == true ? "FIELD" : "MEM", NornPalette.Emerald400, NornPalette.Emerald300);
        if (st.DetectionSource == "ocr")
            return ($"OCR {st.Confidence}%", NornPalette.Sky400, NornPalette.Sky300);
        if (st.GameRunning) return ("LINKED", NornPalette.Cyan300, NornPalette.Cyan300);
        return (_client.Connected ? "OFFLINE" : "PREVIEW", NornPalette.Slate400, NornPalette.Slate400);
    }

    // =========================================================================
    // EDIT MODE (F7): move & resize the panel and the Boss HP Strip together
    // =========================================================================
    private void ToggleEditMode() =>
        _ = _client.PostConfigAsync(new { hpBarMoveMode = !_state.HpBarMoveMode });

    private void ApplyEditMode(bool editing)
    {
        if (_editMode == editing) return;
        if (editing && _clickThrough)
        {
            // F9 lets clicks through, which would make the panel impossible to grab
            ToggleClickThrough();
            _relockAfterEdit = true;
        }
        _editMode = editing;
        if (!editing && _relockAfterEdit)
        {
            _relockAfterEdit = false;
            ToggleClickThrough();
        }
    }

    private void EditBarHost_SizeChanged(object sender, SizeChangedEventArgs e) => ReserveEditBarSpace();

    private void ReserveEditBarSpace()
    {
        if (!_editMode) return;
        double room = EditBarHost.ActualHeight + EditBarHost.Margin.Top + EditBarHost.Margin.Bottom;
        ShellBorder.Margin = EditBarHost.VerticalAlignment == VerticalAlignment.Top
            ? new Thickness(0, room, 0, 0)
            : new Thickness(0, 0, 0, room);
    }

    private void RenderEditBar(TelemetryState st)
    {
        EditFrame.Visibility = _editMode ? Visibility.Visible : Visibility.Collapsed;
        EditBar.Children.Clear();
        if (!_editMode)
        {
            ShellBorder.Margin = new Thickness(0);
            return;
        }
        // The bar sits on the side the panel grows toward, so its content neither moves nor gets covered
        EditBarHost.VerticalAlignment = _dock.FromBottom ? VerticalAlignment.Top : VerticalAlignment.Bottom;
        ReserveEditBarSpace();

        void AddBtn(string label, Brush fg, Color bg, Action click, string tip)
        {
            var b = NornPalette.MakeClickablePill(label, fg, NornPalette.Freeze(bg), ghostText: false, click, tip,
                fontSize: NornType.Small, padding: new Thickness(5, 2, 5, 2));
            b.Margin = new Thickness(0, 1, 3, 1);
            EditBar.Children.Add(b);
        }

        var neutral = Color.FromArgb(40, 255, 255, 255);
        AddBtn("Done F7", NornPalette.Emerald200, Color.FromArgb(70, 16, 185, 129), ToggleEditMode,
            "Save and leave edit mode (F7)");
        AddBtn($"{_activeStyle.ToUpperInvariant()} ↻", NornPalette.Sky200, neutral, CycleStyle,
            "Next style; each one keeps its own position");
        AddBtn(st.Compact ? "COMBAT ⇄" : "PREP ⇄", NornPalette.Sky200, neutral,
            () => _ = _client.PostConfigAsync(new { compact = !st.Compact }),
            "Switch between the Combat and Prep panels (F8)");
        AddBtn("Reset", NornPalette.Slate200, neutral, () => _ = ResetPositionsToSafeDockAsync(),
            "Put both windows back in their default places, for every style");
        EditBar.Children.Add(new NornText
        {
            Text = $"{Math.Round(Width)}px",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Sky200,
            VerticalAlignment = VerticalAlignment.Center,
        });
    }

    private void CycleStyle()
    {
        string next = _activeStyle switch
        {
            "ghost" => "tactical",
            "tactical" => "perimeter",
            _ => "ghost",
        };
        _ = _client.PostConfigAsync(new { uiStyle = next });
    }

    // =========================================================================
    // HEADERS (GHOST HOVER MICRO-BAR + COMBAT + PREP)
    // =========================================================================
    private void RenderGhostHoverBar(TelemetryState st)
    {
        GhostHoverLeft.Children.Clear();
        GhostHoverRight.Children.Clear();

        // Completely invisible when mouse is away or locked (zero window chrome!)
        bool showControls = _isHovering && !_clickThrough && !_editMode;
        GhostHoverBar.Opacity = showControls ? 1.0 : 0.0;
        GhostHoverBar.Height = showControls ? double.NaN : 6;

        if (!showControls) return;

        var darkBg = NornPalette.Freeze(Color.FromArgb(185, 8, 11, 16));
        var stylePill = NornPalette.MakeClickablePill(
            "GHOST ↻",
            NornPalette.Sky200,
            darkBg,
            ghostText: true,
            CycleStyle,
            "Click to cycle overlay style: Ghost → Tactical → Perimeter",
            fontSize: NornType.Small,
            padding: new Thickness(5, 1.5, 5, 1.5));
        stylePill.Margin = new Thickness(0, 0, 4, 0);
        GhostHoverLeft.Children.Add(stylePill);

        GhostHoverLeft.Children.Add(NornPalette.MakePill(
            $"↔ {Math.Round(Width)}px",
            NornPalette.Sky300,
            darkBg,
            ghostText: true,
            fontSize: NornType.Small,
            padding: new Thickness(5, 1.5, 5, 1.5)));

        var hpBtn = NornPalette.MakeClickablePill(
            "EDIT",
            st.HpBarMoveMode ? NornPalette.Sky200 : NornPalette.Slate100,
            st.HpBarMoveMode ? NornPalette.Freeze(Color.FromArgb(170, 2, 132, 199)) : darkBg,
            ghostText: true,
            ToggleEditMode,
            "Move & resize the panel and Boss HP Strip (F7)",
            fontSize: NornType.Small,
            padding: new Thickness(5, 1.5, 5, 1.5));
        hpBtn.Margin = new Thickness(0, 0, 3, 0);
        GhostHoverRight.Children.Add(hpBtn);

        var lockBtn = NornPalette.MakeClickablePill(
            "F9",
            NornPalette.Sky200,
            darkBg,
            ghostText: true,
            ToggleClickThrough,
            "Click-Through Lock (F9)",
            fontSize: NornType.Small,
            padding: new Thickness(5, 1.5, 5, 1.5));
        lockBtn.Margin = new Thickness(0, 0, 3, 0);
        GhostHoverRight.Children.Add(lockBtn);

        GhostHoverRight.Children.Add(NornPalette.MakeClickablePill(
            "F8",
            NornPalette.White,
            darkBg,
            ghostText: true,
            () => _ = _client.PostConfigAsync(new { compact = false }),
            "Expand to Prep Briefing (F8)",
            fontSize: NornType.Small,
            padding: new Thickness(5, 1.5, 5, 1.5)));
    }

    private void RenderCombatHeader(TelemetryState st, bool ghostText, bool isNarrow)
    {
        HeaderBorder.Padding = new Thickness(8, 5, 8, 5);
        HeaderLeftContent.Children.Clear();
        HeaderRightButtons.Children.Clear();

        var (_, dotBrush, _) = GetStatusMeta(st);
        var mission = st.Briefing?.Mission;
        bool inField = st.Field?.InField == true;

        HeaderLeftContent.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = inField ? NornPalette.Emerald400 : dotBrush,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        HeaderLeftContent.Children.Add(new NornText
        {
            Text = _activeStyle == "perimeter" ? "DPS" : (mission?.Title ?? "NORN HUD"),
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            MaxWidth = isNarrow ? 105 : 185,
            VerticalAlignment = VerticalAlignment.Center,
        });

        if (!isNarrow && _activeStyle != "perimeter")
        {
            string badge = (mission != null && mission.SurvivalPhase > 0)
                ? $"P{mission.SurvivalPhase}/{mission.SurvivalTotal}"
                : (mission?.RankLabel ?? "R--");
            HeaderLeftContent.Children.Add(new NornText
            {
                Text = badge,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = (mission?.SurvivalPhase ?? 0) > 0 ? FontWeights.Bold : FontWeights.Normal,
                Foreground = (mission?.SurvivalPhase ?? 0) > 0 ? NornPalette.White : NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                Margin = new Thickness(5, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        if (_clickThrough)
        {
            HeaderRightButtons.Children.Add(NornPalette.MakePill(
                "LOCK F9",
                NornPalette.Sky200,
                NornPalette.Freeze(Color.FromArgb(75, 56, 189, 248)),
                ghostText,
                fontSize: NornType.Small));
        }
        else
        {
            if (!isNarrow)
            {
                var stBtn = NornPalette.MakeClickablePill(
                    _activeStyle == "perimeter" ? "PERI" : "TACT",
                    NornPalette.Sky200,
                    NornPalette.SubtlePillBg(ghostText),
                    ghostText,
                    CycleStyle,
                    "Switch overlay style (Ghost / Tactical / Perimeter)",
                    fontSize: NornType.Small,
                    padding: new Thickness(4, 1.5, 4, 1.5));
                stBtn.Margin = new Thickness(0, 0, 3, 0);
                HeaderRightButtons.Children.Add(stBtn);
            }

            var mv = NornPalette.MakeClickablePill(
                "EDIT",
                st.HpBarMoveMode ? NornPalette.Sky200 : NornPalette.Slate200,
                st.HpBarMoveMode ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                ToggleEditMode,
                "Move & resize the panel and Boss HP Strip (F7)",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1.5, 5, 1.5));
            mv.Margin = new Thickness(0, 0, 3, 0);
            HeaderRightButtons.Children.Add(mv);

            var lk = NornPalette.MakeClickablePill(
                "F9",
                NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText),
                ghostText,
                ToggleClickThrough,
                "Click-Through Lock (F9)",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1.5, 5, 1.5));
            lk.Margin = new Thickness(0, 0, 3, 0);
            HeaderRightButtons.Children.Add(lk);

            HeaderRightButtons.Children.Add(NornPalette.MakeClickablePill(
                "F8",
                NornPalette.White,
                NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => _ = _client.PostConfigAsync(new { compact = false }),
                "Expand to Prep HUD (F8)",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1.5, 5, 1.5)));
        }
    }

    private void RenderPrepHeader(TelemetryState st, bool ghostText, bool isNarrow)
    {
        HeaderBorder.Padding = new Thickness(10, 7, 10, 7);
        HeaderLeftContent.Children.Clear();
        HeaderRightButtons.Children.Clear();

        var emblem = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(4),
            Background = NornPalette.Freeze(Color.FromArgb(220, 230, 57, 70)),
            Margin = new Thickness(0, 0, 7, 0),
            Child = new TextBlock
            {
                Text = "N",
                FontFamily = NornPalette.FontDisplay,
                FontSize = NornType.Body,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        HeaderLeftContent.Children.Add(emblem);
        HeaderLeftContent.Children.Add(new NornText
        {
            Text = "NORN HUD",
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var (stLabel, stDot, stFg) = GetStatusMeta(st);
        HeaderLeftContent.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = stDot,
            Margin = new Thickness(7, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (Width / UiScale >= 330)
        {
            HeaderLeftContent.Children.Add(new NornText
            {
                Text = stLabel,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = ghostText && stFg == NornPalette.Slate400 ? NornPalette.Slate200 : stFg,
                GhostOutline = ghostText,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        if (Width / UiScale >= 330)
        {
            var quickStyle = NornPalette.MakeClickablePill(
                _activeStyle.ToUpperInvariant(),
                NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText),
                ghostText,
                CycleStyle,
                "Switch overlay style: Ghost / Tactical / Perimeter",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1.5, 5, 1.5));
            quickStyle.Margin = new Thickness(7, 0, 0, 0);
            HeaderLeftContent.Children.Add(quickStyle);
        }

        var btnBg = NornPalette.SubtlePillBg(ghostText);
        bool hasActive = st.HpBarMoveMode || st.Pinned || _clickThrough;

        var searchBtn = NornPalette.MakeClickablePill(
            "⌕",
            _searchOpen ? NornPalette.Sky200 : NornPalette.Slate100,
            _searchOpen ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : btnBg,
            ghostText,
            () =>
            {
                _searchOpen = !_searchOpen;
                _settingsOpen = false;
                RenderAll();
                if (_searchOpen) Dispatcher.BeginInvoke(() => SearchBox.Focus());
            },
            "Search missions or Aragami",
            fontSize: NornType.Body,
            padding: new Thickness(7, 2, 7, 2));
        searchBtn.Margin = new Thickness(0, 0, 4, 0);
        HeaderRightButtons.Children.Add(searchBtn);

        var gearBtn = NornPalette.MakeClickablePill(
            "⚙",
            (_settingsOpen || hasActive) ? NornPalette.Sky200 : NornPalette.Slate100,
            (_settingsOpen || hasActive) ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : btnBg,
            ghostText,
            () =>
            {
                _settingsOpen = !_settingsOpen;
                _searchOpen = false;
                RenderAll();
            },
            "Settings: Style, Scale, Move HP Bar, Safe Dock, Auto-HUD, Pin, Rescan, Opacity",
            fontSize: NornType.Body,
            padding: new Thickness(7, 2, 7, 2));
        gearBtn.Margin = new Thickness(0, 0, 4, 0);
        HeaderRightButtons.Children.Add(gearBtn);

        var miniBtn = NornPalette.MakeClickablePill(
            "F8",
            NornPalette.Slate100,
            btnBg,
            ghostText,
            () => _ = _client.PostConfigAsync(new { compact = true }),
            "Switch to Combat Micro-HUD (F8)",
            fontSize: NornType.Small,
            padding: new Thickness(7, 2.5, 7, 2.5));
        miniBtn.Margin = new Thickness(0, 0, 4, 0);
        HeaderRightButtons.Children.Add(miniBtn);

        HeaderRightButtons.Children.Add(NornPalette.MakeClickablePill(
            "✕",
            NornPalette.Slate200,
            btnBg,
            ghostText,
            Close,
            "Close NORN HUD",
            fontSize: NornType.Small,
            padding: new Thickness(7, 2.5, 7, 2.5)));
    }

    // =========================================================================
    // SETTINGS & SEARCH DRAWERS
    // =========================================================================
    private void RenderSettingsDrawer(TelemetryState st, bool ghostText)
    {
        SettingsDrawer.Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 205 : 100), 8, 11, 16));

        // Style Preset Switcher
        StyleSwitcherPanel.Children.Clear();
        foreach (var (id, lbl, tip) in StyleOptions)
        {
            bool active = id == _activeStyle;
            string captured = id;
            var btn = NornPalette.MakeClickablePill(
                lbl,
                active ? NornPalette.White : NornPalette.Slate300,
                active ? NornPalette.AccentFill : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => _ = _client.PostConfigAsync(new { uiStyle = captured }),
                tip,
                fontSize: NornType.Small,
                padding: new Thickness(8, 3, 8, 3));
            btn.Margin = new Thickness(0, 0, 5, 0);
            StyleSwitcherPanel.Children.Add(btn);
        }

        SettingsButtonsWrap.Children.Clear();
        var baseBg = NornPalette.SubtlePillBg(ghostText);

        void AddBtn(string label, Brush fg, Brush bg, Action click, string tip)
        {
            var b = NornPalette.MakeClickablePill(label, fg, bg, ghostText, click, tip, fontSize: NornType.Small, padding: new Thickness(7, 3, 7, 3));
            b.Margin = new Thickness(0, 0, 5, 5);
            SettingsButtonsWrap.Children.Add(b);
        }

        AddBtn(
            st.HpBarMoveMode ? "Done F7" : "Edit layout F7",
            st.HpBarMoveMode ? NornPalette.Sky200 : NornPalette.Sky200,
            st.HpBarMoveMode ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : baseBg,
            ToggleEditMode,
            "Move & resize the panel and Boss HP Strip together (F7)");

        AddBtn(
            "Safe Dock",
            NornPalette.Sky200,
            baseBg,
            () => _ = ResetPositionsToSafeDockAsync(),
            "Snap NORN HUD and Boss HP Strip to GE2RB zero-collision zones");

        AddBtn(
            $"Auto-HUD {(st.AutoCombatMode ? "ON" : "OFF")}",
            st.AutoCombatMode ? NornPalette.Emerald300 : NornPalette.Slate300,
            st.AutoCombatMode ? NornPalette.Freeze(Color.FromArgb(65, 16, 185, 129)) : baseBg,
            () => _ = _client.PostConfigAsync(new { autoCombatMode = !st.AutoCombatMode }),
            "Auto-switch Prep <-> Combat Micro-HUD on field entry/exit");

        AddBtn(
            st.ShowDps ? "DPS shown" : "DPS hidden",
            st.ShowDps ? NornPalette.Emerald300 : NornPalette.Slate300,
            st.ShowDps ? NornPalette.Freeze(Color.FromArgb(65, 16, 185, 129)) : baseBg,
            () => _ = _client.PostConfigAsync(new { showDps = !st.ShowDps }),
            "Show or hide the DPS list. The meter keeps recording; METER ON/OFF turns it off");

        AddBtn(
            st.Pinned ? "Unpin" : "Pin",
            st.Pinned ? NornPalette.Sky200 : NornPalette.Slate200,
            st.Pinned ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : baseBg,
            () => _ = _client.PostConfigAsync(new { pinned = !st.Pinned }),
            "Pin current mission briefing");

        AddBtn(
            "Rescan",
            NornPalette.Slate100,
            baseBg,
            () => _ = _client.RescanAsync(true),
            "Force memory rescan / OCR fallback (Shift+F8)");

        AddBtn(
            _clickThrough ? "Locked F9" : "Lock F9",
            NornPalette.Sky200,
            _clickThrough ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : baseBg,
            ToggleClickThrough,
            "Toggle Click-Through Lock (F9)");

        _suppressUiEvents = true;
        if (Math.Abs(OpacitySlider.Value - st.Opacity) > 0.005)
            OpacitySlider.Value = Math.Clamp(st.Opacity, 0.0, 0.95);
        OpacityPctText.Text = $"{Math.Round(st.Opacity * 100)}%";

        double sc = Math.Clamp(st.UiScale > 0 ? st.UiScale : 1.0, 0.80, 1.30);
        if (Math.Abs(ScaleSlider.Value - sc) > 0.005)
            ScaleSlider.Value = sc;
        ScalePctText.Text = $"{Math.Round(sc * 100)}%";
        _suppressUiEvents = false;
    }

    private void RenderSearchResults(bool ghostText)
    {
        SearchResultsPanel.Children.Clear();
        foreach (var hit in _searchResults)
        {
            var dp = new DockPanel { LastChildFill = true };
            var fieldTxt = new NornText
            {
                Text = hit.Field,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            };
            DockPanel.SetDock(fieldTxt, Dock.Right);
            dp.Children.Add(fieldTxt);

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(new NornText
            {
                Text = hit.RankLabel,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Sky400,
                GhostOutline = ghostText,
                Margin = new Thickness(0, 0, 6, 0),
            });
            left.Children.Add(new NornText
            {
                Text = hit.Name,
                FontSize = NornType.Body,
                FontWeight = FontWeights.Medium,
                Foreground = NornPalette.Slate100,
                GhostOutline = ghostText,
                MaxWidth = 220,
            });
            dp.Children.Add(left);

            var row = new Border
            {
                Background = NornPalette.Freeze(Color.FromArgb(30, 255, 255, 255)),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 3),
                Cursor = Cursors.Hand,
                Child = dp,
            };
            string missionId = hit.Id;
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _searchOpen = false;
                _searchResults.Clear();
                SearchBox.Text = "";
                _ = _client.SelectMissionAsync(missionId);
                RenderAll();
            };
            SearchResultsPanel.Children.Add(row);
        }
    }

    // =========================================================================
    // PREP GEAR STRIP + RESISTED ELEMENT WARNING
    // =========================================================================
    private void RenderGearSection(TelemetryState st, bool ghostText, bool isNarrow)
    {
        GearLeftSummary.Children.Clear();
        GearRightHint.Children.Clear();

        bool synced = st.AutoEquip && st.Equipped?.Synced == true;
        string bladeLabel = (st.AutoEquip && !string.IsNullOrEmpty(st.Equipped?.BladeName)) ? st.Equipped!.BladeName : st.Blade;
        string gunLabel = (st.AutoEquip && !string.IsNullOrEmpty(st.Equipped?.GunName)) ? st.Equipped!.GunName : st.Gun;
        string shieldLabel = (st.AutoEquip && !string.IsNullOrEmpty(st.Equipped?.ShieldName)) ? st.Equipped!.ShieldName : "";

        GearLeftSummary.Children.Add(new NornText
        {
            Text = st.AutoEquip ? "AUTO" : "MAN",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = synced ? NornPalette.Emerald400 : (st.AutoEquip ? NornPalette.Slate300 : NornPalette.Sky200),
            GhostOutline = ghostText,
            Margin = new Thickness(0, 0, 6, 0),
        });
        GearLeftSummary.Children.Add(new NornText
        {
            Text = bladeLabel,
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Slate200,
            GhostOutline = ghostText,
            MaxWidth = isNarrow ? 85 : 130,
        });
        GearLeftSummary.Children.Add(new NornText
        {
            Text = " · ",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Faint(ghostText),
            GhostOutline = ghostText,
        });
        GearLeftSummary.Children.Add(new NornText
        {
            Text = gunLabel,
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Slate200,
            GhostOutline = ghostText,
            MaxWidth = isNarrow ? 75 : 115,
        });
        if (!isNarrow && !string.IsNullOrEmpty(shieldLabel))
        {
            GearLeftSummary.Children.Add(new NornText
            {
                Text = $" · {shieldLabel}",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                MaxWidth = 90,
            });
        }

        if (st.StateMode != "Normal")
        {
            GearRightHint.Children.Add(new NornText
            {
                Text = st.StateMode == "Unbound" ? "UNBOUND " : "ENRAGED ",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = st.StateMode == "Unbound" ? NornPalette.Slate200 : NornPalette.Rose300,
                GhostOutline = ghostText,
            });
        }
        GearRightHint.Children.Add(new NornText
        {
            Text = _gearOverrideOpen ? "▴" : (isNarrow ? "▾" : "Override ▾"),
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
        });

        var alerts = st.Briefing?.ResistedAlerts;
        if (alerts != null && alerts.Count > 0)
        {
            ResistedAlertBorder.Visibility = Visibility.Visible;
            ResistedAlertDock.Children.Clear();
            var first = alerts[0];
            if (!isNarrow)
            {
                var rightTxt = new NornText
                {
                    Text = $"{string.Join("+", first.Slots)} vs {string.Join(", ", first.ResistedBy)}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Rose200,
                    GhostOutline = ghostText,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                DockPanel.SetDock(rightTxt, Dock.Right);
                ResistedAlertDock.Children.Add(rightTxt);
            }
            string summary = string.Join(" · ", alerts.Select(a => $"⚠ {a.Element.ToUpperInvariant()} RESISTED"));
            ResistedAlertDock.Children.Add(new NornText
            {
                Text = summary,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Rose300,
                GhostOutline = ghostText,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        else
        {
            ResistedAlertBorder.Visibility = Visibility.Collapsed;
        }

        GearOverrideDrawer.Visibility = _gearOverrideOpen ? Visibility.Visible : Visibility.Collapsed;
        if (_gearOverrideOpen)
        {
            AutoEquipBtnHost.Child = NornPalette.MakeClickablePill(
                st.AutoEquip ? "AUTO ON" : "SYNC AUTO",
                st.AutoEquip ? NornPalette.Emerald300 : NornPalette.Slate200,
                st.AutoEquip ? NornPalette.Freeze(Color.FromArgb(65, 16, 185, 129)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => _ = _client.PostConfigAsync(new { autoEquip = !st.AutoEquip }),
                "Toggle automatic equipped weapon sync from GE2RB.exe",
                fontSize: NornType.Small,
                padding: new Thickness(6, 4, 6, 4));

            _suppressUiEvents = true;
            BladeCombo.SelectedItem = st.Blade;
            GunCombo.SelectedItem = st.Gun;
            _suppressUiEvents = false;

            StateModeButtons.Children.Clear();
            foreach (var opt in StateOptions)
            {
                bool active = string.Equals(st.StateMode, opt, StringComparison.OrdinalIgnoreCase);
                string captured = opt;
                var b = NornPalette.MakeClickablePill(
                    opt.ToUpperInvariant(),
                    active ? NornPalette.White : NornPalette.Slate300,
                    active ? NornPalette.AccentFill : NornPalette.Freeze(Color.FromArgb(130, 0, 0, 0)),
                    ghostText,
                    () => _ = _client.PostConfigAsync(new { stateMode = captured }),
                    $"Preview hitzones for {opt} state",
                    fontSize: NornType.Small,
                    padding: new Thickness(6, 3.5, 6, 3.5));
                b.Margin = new Thickness(0, 0, 3, 0);
                StateModeButtons.Children.Add(b);
            }
        }
    }

    // =========================================================================
    // DPS METER SECTION (GHOST BARE SLIM BARS + TACTICAL FULL-ROW BARS)
    // =========================================================================
    private StackPanel BuildDpsSection(TelemetryState st, bool compact, bool isGhostStyle, bool ghostText, bool isNarrow)
    {
        var combat = st.Combat ?? new CombatDps();
        bool isLive = combat.Status == "active";
        bool isLastHunt = combat.IsLastHunt && combat.TotalDamage > 0;
        bool bareGhost = isGhostStyle && compact;
        double panelW = Width / Math.Clamp(st.UiScale > 0 ? st.UiScale : 1.0, 0.80, 1.30);
        double rowInnerW = Math.Max(160, panelW - 28);
        bool tight = rowInnerW < 300;
        // Prep is about the next fight, so there the meter stays folded to one line until it is clicked
        bool folded = !compact && !_prepDpsOpen;
        var root = new StackPanel();

        // Slim header line (minimal in bareGhost)
        var hdr = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, folded ? 0 : (bareGhost ? 3 : 5)) };
        if (!_clickThrough && (!bareGhost || _isHovering))
        {
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var subBg = NornPalette.SubtlePillBg(ghostText);

            var onlyBtn = NornPalette.MakeClickablePill(
                st.DpsOnly ? "FULL HUD" : "DPS ONLY",
                st.DpsOnly ? NornPalette.Sky100 : NornPalette.Slate100,
                st.DpsOnly ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : subBg,
                ghostText,
                () =>
                {
                    if (compact)
                        _ = _client.PostConfigAsync(new { dpsOnly = !st.DpsOnly, showDps = true });
                    else
                        _ = _client.PostConfigAsync(new { compact = true, dpsOnly = true, showDps = true });
                },
                st.DpsOnly ? "Show the targets again" : "Combat view with just the DPS list, without the targets",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1.5, 5, 1.5));
            onlyBtn.Margin = new Thickness(0, 0, 3, 0);
            if (!folded) btns.Children.Add(onlyBtn);

            var rstBtn = NornPalette.MakeClickablePill(
                "↺",
                NornPalette.Slate100,
                subBg,
                ghostText,
                () => _ = _client.ResetDpsAsync(),
                "Reset combat DPS parse",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1, 5, 1));
            rstBtn.Margin = new Thickness(0, 0, 3, 0);
            if (!folded) btns.Children.Add(rstBtn);

            btns.Children.Add(NornPalette.MakeClickablePill(
                (isNarrow ? "" : "METER ") + (combat.Enabled ? "ON" : "OFF"),
                combat.Enabled ? NornPalette.Emerald200 : NornPalette.Slate300,
                combat.Enabled
                    ? NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 185 : 55), 16, 185, 129))
                    : subBg,
                ghostText,
                () => _ = _client.PostConfigAsync(new { dpsEnabled = !combat.Enabled }),
                combat.Enabled
                    ? "Turn the DPS meter off: stops recording and restores the game code"
                    : "Turn the DPS meter on: starts recording damage",
                fontSize: NornType.Small,
                padding: new Thickness(5, 1.5, 5, 1.5)));

            DockPanel.SetDock(btns, Dock.Right);
            hdr.Children.Add(btns);
        }

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var dotColor = combat.InCombat
            ? NornPalette.Emerald400
            : (isLastHunt ? NornPalette.Slate300 : (isLive ? NornPalette.Slate300 : (combat.Status == "error" ? NornPalette.Rose500 : NornPalette.Slate500)));
        left.Children.Add(new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = dotColor,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        left.Children.Add(new NornText
        {
            Text = "DPS",
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Slate200,
            GhostOutline = ghostText,
            Margin = new Thickness(0, 0, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (isLastHunt)
        {
            var lh = NornPalette.MakePill(
                "LAST HUNT",
                NornPalette.Slate100,
                NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)),
                ghostText,
                fontSize: NornType.Small,
                padding: new Thickness(5, 1, 5, 1));
            lh.Margin = new Thickness(0, 0, 5, 0);
            if (!string.IsNullOrEmpty(combat.LastHuntMission))
                lh.ToolTip = $"Frozen final parse from {combat.LastHuntMission}";
            left.Children.Add(lh);
        }
        // On a tight line the buttons need the room of the timer
        if (hdr.Children.Count == 0 || folded || rowInnerW >= 360)
        {
            left.Children.Add(new NornText
            {
                Text = NornPalette.FormatTimer(combat.ElapsedSec),
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        if (combat.TotalDamage > 0)
        {
            left.Children.Add(new NornText
            {
                Text = tight
                    ? $"{Math.Round(combat.PartyDps)}/s"
                    : $"{NornPalette.FormatCompactNum(combat.TotalDamage)} · {Math.Round(combat.PartyDps)}/s",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.White,
                GhostOutline = ghostText,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        if (compact)
        {
            hdr.Children.Add(left);
        }
        else
        {
            if (folded && combat.Status == "error")
            {
                left.Children.Add(new NornText
                {
                    Text = "METER ERROR",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    FontWeight = FontWeights.Bold,
                    Foreground = NornPalette.Rose300,
                    GhostOutline = ghostText,
                    ToolTip = combat.Detail,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }
            left.Children.Add(new NornText
            {
                Text = folded ? "▾" : "▴",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var toggle = new Border
            {
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = folded ? "Show damage per player" : "Fold the DPS list",
                Child = left,
            };
            toggle.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _prepDpsOpen = !_prepDpsOpen;
                RenderAll();
            };
            hdr.Children.Add(toggle);
        }
        root.Children.Add(hdr);
        if (folded) return root;

        var members = combat.Members ?? new List<DpsMember>();

        if (members.Count == 0)
        {
            var emptyDock = new DockPanel { LastChildFill = true };
            if (!isNarrow)
            {
                var hint = new NornText
                {
                    Text = "Hit an Aragami",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Faint(ghostText),
                    GhostOutline = ghostText,
                };
                DockPanel.SetDock(hint, Dock.Right);
                emptyDock.Children.Add(hint);
            }
            emptyDock.Children.Add(new NornText
            {
                Text = string.IsNullOrEmpty(combat.Detail) ? "Waiting for GE2RB.exe" : combat.Detail,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            });
            root.Children.Add(new Border
            {
                Background = bareGhost ? Brushes.Transparent : NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 110 : 12), 0, 0, 0)),
                CornerRadius = new CornerRadius(4),
                Padding = bareGhost ? new Thickness(2, 1, 2, 2) : new Thickness(8, 5, 8, 5),
                Child = emptyDock,
            });
            return root;
        }

        long maxDmg = Math.Max(1, members.Max(m => m.TotalDamage));

        for (int idx = 0; idx < members.Count; idx++)
        {
            var m = members[idx];
            double barPct = combat.TotalDamage > 0 ? Math.Max(0.04, (double)m.TotalDamage / maxDmg) : 0;
            int bladePct = m.TotalDamage > 0 ? (int)Math.Round(m.BladeDamage * 100.0 / m.TotalDamage) : 0;

            if (bareGhost)
            {
                // Prototype 5: Bare floating typography + sleek 4px bar (zero box!)
                var gStack = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
                var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
                var nums = new StackPanel { Orientation = Orientation.Horizontal };
                nums.Children.Add(new NornText
                {
                    Text = isNarrow
                        ? $"{Math.Round(m.Dps)}/s"
                        : $"{NornPalette.FormatCompactNum(m.TotalDamage)} · {Math.Round(m.Dps)}/s",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    FontWeight = FontWeights.Bold,
                    Foreground = NornPalette.Slate100,
                    GhostOutline = true,
                });
                if (!isNarrow)
                {
                    nums.Children.Add(new NornText
                    {
                        Text = $"  {m.SharePct:0}%",
                        FontFamily = NornPalette.FontMono,
                        FontSize = NornType.Small,
                        Foreground = NornPalette.Slate200,
                        GhostOutline = true,
                    });
                }
                DockPanel.SetDock(nums, Dock.Right);
                line.Children.Add(nums);

                var nm = new StackPanel { Orientation = Orientation.Horizontal };
                nm.Children.Add(new NornText
                {
                    Text = m.Name.ToUpperInvariant(),
                    FontFamily = NornPalette.FontDisplay,
                    FontSize = NornType.Body,
                    FontWeight = FontWeights.Bold,
                    Foreground = m.IsLocal ? NornPalette.White : NornPalette.Slate200,
                    GhostOutline = true,
                    MaxWidth = isNarrow ? 95 : 130,
                });
                line.Children.Add(nm);
                gStack.Children.Add(line);

                var track = new Border
                {
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = NornPalette.Freeze(Color.FromArgb(205, 0, 0, 0)),
                    ClipToBounds = true,
                };
                track.Child = new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = rowInnerW * barPct,
                    CornerRadius = new CornerRadius(2),
                    Background = NornPalette.FromHex(m.Color),
                };
                gStack.Children.Add(track);
                root.Children.Add(gStack);
                continue;
            }

            // Tactical / Prep full-row translucent bar
            var rowContainer = new Border
            {
                Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 115 : 14), 0, 0, 0)),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 0, 3),
                ClipToBounds = true,
            };
            var rowGrid = new Grid();
            if (barPct > 0)
            {
                var barGrad = new LinearGradientBrush(
                    NornPalette.FromHex(m.Color, 82).Color,
                    NornPalette.FromHex(m.Color, 22).Color,
                    0);
                barGrad.Freeze();
                rowGrid.Children.Add(new Border
                {
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Width = rowInnerW * barPct,
                    Background = barGrad,
                    BorderBrush = NornPalette.FromHex(m.Color, 205),
                    BorderThickness = new Thickness(0, 0, 2, 0),
                });
            }

            var rowStack = new StackPanel { Margin = new Thickness(7, 3.5, 7, 3.5) };
            var topLine = new DockPanel { LastChildFill = true };

            var rightNums = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rightNums.Children.Add(new NornText
            {
                Text = NornPalette.FormatCompactNum(m.TotalDamage),
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Body,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.White,
                GhostOutline = ghostText,
                Margin = new Thickness(0, 0, 6, 0),
            });
            rightNums.Children.Add(new NornText
            {
                Text = $"{Math.Round(m.Dps)}/s",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.SemiBold,
                Foreground = NornPalette.Slate100,
                GhostOutline = ghostText,
                Width = 50,
                TextAlignment = TextAlignment.Right,
            });
            if (!isNarrow)
            {
                rightNums.Children.Add(new NornText
                {
                    Text = $"{m.SharePct:0}%",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Slate300,
                    GhostOutline = ghostText,
                    Width = 30,
                    TextAlignment = TextAlignment.Right,
                    Margin = new Thickness(5, 0, 0, 0),
                });
            }
            DockPanel.SetDock(rightNums, Dock.Right);
            topLine.Children.Add(rightNums);

            var leftName = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftName.Children.Add(new NornText
            {
                Text = (idx + 1).ToString(CultureInfo.InvariantCulture),
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.FromHex(m.Color),
                GhostOutline = ghostText,
                Width = 12,
            });
            leftName.Children.Add(new NornText
            {
                Text = m.Name,
                FontFamily = NornPalette.FontDisplay,
                FontSize = NornType.Title,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.White,
                GhostOutline = ghostText,
                MaxWidth = isNarrow ? 78 : 118,
            });
            if (m.IsLocal && !isNarrow)
            {
                var you = NornPalette.MakePill(
                    "YOU",
                    NornPalette.Slate200,
                    NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)),
                    ghostText,
                    fontSize: NornType.Small,
                    padding: new Thickness(4, 0.5, 4, 0.5));
                you.Margin = new Thickness(5, 0, 0, 0);
                leftName.Children.Add(you);
            }
            topLine.Children.Add(leftName);
            rowStack.Children.Add(topLine);

            if (!compact && m.Hits > 0)
            {
                var sub = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 1, 0, 0) };
                if (!isNarrow)
                {
                    var rSub = new NornText
                    {
                        Text = $"Max {NornPalette.FormatCompactNum(m.MaxHit)}" + (tight ? "" : $" · {m.Hits} hits"),
                        FontFamily = NornPalette.FontMono,
                        FontSize = NornType.Small,
                        Foreground = NornPalette.Muted(ghostText),
                        GhostOutline = ghostText,
                    };
                    DockPanel.SetDock(rSub, Dock.Right);
                    sub.Children.Add(rSub);
                }
                sub.Children.Add(new NornText
                {
                    Text = $"B:{bladePct}% · G:{100 - bladePct}% · Crit {m.CritRatePct:0}%",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Muted(ghostText),
                    GhostOutline = ghostText,
                });
                rowStack.Children.Add(sub);
            }

            rowGrid.Children.Add(rowStack);
            rowContainer.Child = rowGrid;
            root.Children.Add(rowContainer);
        }

        return root;
    }

    // =========================================================================
    // PERIMETER COMBAT BODY (Horizontal Bottom-Left DPS Pill; Hitzones live inside Boss HP Strip!)
    // =========================================================================
    private void RenderPerimeterCombatBody(TelemetryState st, bool ghostText, bool isNarrow)
    {
        BodyScroll.Padding = new Thickness(8, 6, 8, 6);
        BodyStack.Children.Clear();
        BodyStack.Children.Add(BuildDpsSection(st, compact: true, isGhostStyle: false, ghostText, isNarrow));
    }

    // =========================================================================
    // COMBAT MICRO-HUD BODY (GHOST BARE vs TACTICAL FRAMELESS)
    // =========================================================================
    private void RenderCombatBody(TelemetryState st, bool isGhostStyle, bool ghostText, bool isNarrow)
    {
        BodyScroll.Padding = isGhostStyle ? new Thickness(6, 2, 6, 4) : new Thickness(9, 7, 9, 7);
        BodyStack.Children.Clear();

        if (st.ShowDps || st.DpsOnly)
        {
            BodyStack.Children.Add(BuildDpsSection(st, compact: true, isGhostStyle, ghostText, isNarrow));
        }

        if (st.DpsOnly) return;

        var b = st.Briefing;
        if (b == null) return;

        if (!isGhostStyle)
        {
            BodyStack.Children.Add(new Border
            {
                Height = 1,
                Background = NornPalette.Divider,
                Margin = new Thickness(0, 6, 0, 6),
            });

            // Sub-strip: Blade · Gun + defeated + Small toggle
            var subStrip = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
            if (!_clickThrough && (b.HiddenSmallCount > 0 || st.ShowSmallEnemies))
            {
                var smallBtn = NornPalette.MakeClickablePill(
                    st.ShowSmallEnemies ? "All ON" : $"+{b.HiddenSmallCount} Small",
                    st.ShowSmallEnemies ? NornPalette.Sky100 : NornPalette.Slate100,
                    st.ShowSmallEnemies ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                    ghostText,
                    () => _ = _client.PostConfigAsync(new { showSmallEnemies = !st.ShowSmallEnemies }),
                    "Show or hide Small Aragami mobs",
                    fontSize: NornType.Small,
                    padding: new Thickness(5, 1.5, 5, 1.5));
                DockPanel.SetDock(smallBtn, Dock.Right);
                subStrip.Children.Add(smallBtn);
            }

            var gearSp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            gearSp.Children.Add(new NornText
            {
                Text = st.Blade,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Slate200,
                GhostOutline = ghostText,
            });
            gearSp.Children.Add(new NornText
            {
                Text = " · ",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Faint(ghostText),
                GhostOutline = ghostText,
            });
            gearSp.Children.Add(new NornText
            {
                Text = st.Gun,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Slate200,
                GhostOutline = ghostText,
            });
            if (b.DefeatedCount > 0)
            {
                gearSp.Children.Add(new NornText
                {
                    Text = $"  {b.DefeatedCount} down",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Emerald400,
                    GhostOutline = ghostText,
                });
            }
            subStrip.Children.Add(gearSp);
            BodyStack.Children.Add(subStrip);
        }
        else
        {
            BodyStack.Children.Add(new Border { Height = 4, Background = Brushes.Transparent });
        }

        if (b.AllDefeatedInField)
        {
            BodyStack.Children.Add(new NornText
            {
                Text = $"ALL TARGETS DEFEATED · {b.DefeatedCount} DOWN",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Emerald300,
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 2),
            });
        }
        else if (b.Targets.Count == 0)
        {
            BodyStack.Children.Add(new NornText
            {
                Text = "No Aragami targets linked.",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 2),
            });
        }
        else
        {
            bool focusListed = b.Targets.Any(t => t.Key == _focusKey);
            foreach (var t in b.Targets)
            {
                BodyStack.Children.Add(isGhostStyle
                    ? BuildGhostTargetRow(t, b.Targets.Count == 1, dimmed: focusListed && t.Key != _focusKey, isNarrow)
                    : BuildCombatTargetRow(t, ghostText, isNarrow));
            }
        }
    }

    // Ghost row: the Boss HP Strip already shows name and ENRAGED, so this only answers "where do I hit?"
    private static UIElement BuildGhostTargetRow(BriefingTarget t, bool isOnlyTarget, bool dimmed, bool isNarrow)
    {
        bool onHpStrip = t.Key.StartsWith("live-", StringComparison.Ordinal);
        static NornText Mono(string text, double size, Brush fg, bool bold) => new()
        {
            Text = text,
            FontFamily = NornPalette.FontMono,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            Foreground = fg,
            GhostOutline = true,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var root = new StackPanel { Margin = new Thickness(0, 2, 0, 6), Opacity = dimmed ? 0.55 : 1.0 };

        var label = new StackPanel { Orientation = Orientation.Horizontal };
        if (!onHpStrip || !isOnlyTarget)
        {
            label.Children.Add(new NornText
            {
                Text = t.Name.ToUpperInvariant(),
                FontFamily = NornPalette.FontDisplay,
                FontSize = onHpStrip ? NornType.Small : NornType.Title,
                FontWeight = FontWeights.Bold,
                Foreground = onHpStrip ? NornPalette.Slate300 : NornPalette.White,
                GhostOutline = true,
                MaxWidth = isNarrow ? 115 : 175,
                VerticalAlignment = VerticalAlignment.Center,
            });
            if (!string.IsNullOrEmpty(t.InstanceTag))
                label.Children.Add(Mono($" {t.InstanceTag}", NornType.Small, NornPalette.Slate200, bold: true));
        }
        if (t.Enraged && !onHpStrip)
            label.Children.Add(Mono(" ● ENRAGED", NornType.Small, NornPalette.Rose300, bold: true));
        else if (t.AutoSwitched && !t.Enraged)
            label.Children.Add(Mono($" {t.StateUsed}", NornType.Small, NornPalette.Slate200, bold: true));
        if (label.Children.Count > 0) root.Children.Add(label);

        var line = new DockPanel { LastChildFill = true };
        var elements = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var w in t.Weaknesses.Take(3))
        {
            var code = Mono(NornPalette.ElementStyle(w).shortCode, NornType.Small, NornPalette.ElementStyle(w).fg, bold: true);
            code.Margin = new Thickness(5, 0, 0, 0);
            elements.Children.Add(code);
        }
        DockPanel.SetDock(elements, Dock.Right);
        line.Children.Add(elements);

        // Best part first and larger, whichever weapon it belongs to; the rest stays quiet
        var spots = t.BladeHits.Take(isNarrow ? 1 : 2).Select(h => (icon: "⚔", iconFg: NornPalette.Slate300, hit: h))
            .Concat(t.GunHits.Take(1).Select(h => (icon: "◎", iconFg: NornPalette.Slate300, hit: h)))
            .OrderByDescending(s => s.hit.DmgPct ?? 0)
            .ToList();
        var hits = new WrapPanel();
        for (int i = 0; i < spots.Count; i++)
        {
            var (icon, iconFg, hit) = spots[i];
            bool best = i == 0;
            var spot = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, i < spots.Count - 1 ? 7 : 0, 0) };
            spot.Children.Add(new NornText
            {
                Text = $"{icon} ",
                FontFamily = NornPalette.FontUi,
                FontSize = best ? NornType.Body : NornType.Small,
                Foreground = iconFg,
                GhostOutline = true,
                VerticalAlignment = VerticalAlignment.Center,
            });
            spot.Children.Add(Mono(
                hit.DmgPct.HasValue ? $"{hit.Part} {hit.DmgPct}%" : hit.Part,
                best ? NornType.Title : NornType.Small,
                best ? NornPalette.CritGold : NornPalette.Slate300,
                bold: best));
            hits.Children.Add(spot);
        }
        line.Children.Add(hits);
        root.Children.Add(line);
        return root;
    }

    private static int BestPct(BriefingTarget t) =>
        t.BladeHits.Concat(t.GunHits).Select(h => h.DmgPct ?? 0).DefaultIfEmpty(0).Max();

    private static UIElement BuildCombatTargetRow(BriefingTarget t, bool ghostText, bool isNarrow)
    {
        var railBrush = t.Enraged
            ? NornPalette.Rose500
            : (t.AutoSwitched ? NornPalette.Slate300 : NornPalette.Freeze(Color.FromArgb(155, 100, 116, 139)));

        var outer = new Border
        {
            BorderBrush = railBrush,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Background = t.Enraged ? NornPalette.Freeze(Color.FromArgb(28, 244, 63, 94)) : Brushes.Transparent,
            Padding = new Thickness(8, 3, 4, 3),
            Margin = new Thickness(0, 0, 0, 4),
        };
        var sp = new StackPanel();

        // Line 1: Name + Tag + Enraged/State + Element Short Codes
        var line1 = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 1.5) };
        if (t.Weaknesses.Count > 0)
        {
            var els = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var w in t.Weaknesses.Take(3))
            {
                var (code, _, fg, _) = NornPalette.ElementStyle(w);
                els.Children.Add(new NornText
                {
                    Text = code,
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    FontWeight = FontWeights.Bold,
                    Foreground = fg,
                    GhostOutline = ghostText,
                    Margin = new Thickness(5, 0, 0, 0),
                });
            }
            DockPanel.SetDock(els, Dock.Right);
            line1.Children.Add(els);
        }

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new NornText
        {
            Text = t.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            MaxWidth = isNarrow ? (t.Enraged ? 100 : 115) : 175,
        });
        if (!string.IsNullOrEmpty(t.InstanceTag))
        {
            var tg = NornPalette.MakePill(
                t.InstanceTag,
                NornPalette.Slate200,
                NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)),
                ghostText,
                fontSize: NornType.Small,
                padding: new Thickness(3, 0, 3, 0));
            tg.Margin = new Thickness(4, 0, 0, 0);
            left.Children.Add(tg);
        }
        if (t.Enraged)
        {
            left.Children.Add(new NornText
            {
                Text = "ENRAGED",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Rose300,
                GhostOutline = ghostText,
                Margin = new Thickness(6, 0, 0, 0),
            });
        }
        else if (t.AutoSwitched)
        {
            left.Children.Add(new NornText
            {
                Text = t.StateUsed,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
                Margin = new Thickness(6, 0, 0, 0),
            });
        }
        line1.Children.Add(left);
        sp.Children.Add(line1);

        // Line 2: Combined Blade + Gun Weakpoints on ONE crisp line
        var line2 = new WrapPanel();
        var topBlades = t.BladeHits.Take(isNarrow ? 1 : 2).ToList();
        var topGun = t.GunHits.FirstOrDefault();
        int bestPct = BestPct(t);

        if (topBlades.Count > 0)
        {
            line2.Children.Add(new NornText
            {
                Text = "⚔ ",
                FontFamily = NornPalette.FontUi,
                FontSize = NornType.Small,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
            });
            for (int i = 0; i < topBlades.Count; i++)
            {
                var h = topBlades[i];
                if (i > 0)
                {
                    line2.Children.Add(new NornText
                    {
                        Text = " · ",
                        FontFamily = NornPalette.FontMono,
                        FontSize = NornType.Small,
                        Foreground = NornPalette.Faint(ghostText),
                        GhostOutline = ghostText,
                    });
                }
                int pct = h.DmgPct ?? 0;
                var fg = NornPalette.HitColor(pct, bestPct);
                line2.Children.Add(new NornText
                {
                    Text = h.DmgPct.HasValue ? $"{h.Part} {h.DmgPct}%" : h.Part,
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    FontWeight = pct >= 50 ? FontWeights.Bold : FontWeights.Normal,
                    Foreground = fg,
                    GhostOutline = ghostText,
                });
            }
        }
        if (topBlades.Count > 0 && topGun != null)
        {
            line2.Children.Add(new NornText
            {
                Text = isNarrow ? " · " : "  |  ",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                Foreground = NornPalette.Faint(ghostText),
                GhostOutline = ghostText,
            });
        }
        if (topGun != null)
        {
            int gpct = topGun.DmgPct ?? 0;
            line2.Children.Add(new NornText
            {
                Text = "◎ ",
                FontFamily = NornPalette.FontUi,
                FontSize = NornType.Small,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
            });
            line2.Children.Add(new NornText
            {
                Text = topGun.DmgPct.HasValue ? $"{topGun.Part} {topGun.DmgPct}%" : topGun.Part,
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = gpct >= 50 ? FontWeights.Bold : FontWeights.Normal,
                Foreground = NornPalette.HitColor(gpct, bestPct),
                GhostOutline = ghostText,
            });
        }
        sp.Children.Add(line2);
        outer.Child = sp;
        return outer;
    }

    // =========================================================================
    // PREP / LOBBY BRIEFING BODY (RESPONSIVE 1-COL <480px · 2-COL >=480px!)
    // =========================================================================
    private void RenderPrepBody(TelemetryState st, bool isGhostStyle, bool ghostText, bool isNarrow, bool isWide)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();

        var b = st.Briefing;
        var m = b?.Mission;
        if (b == null || m == null)
        {
            BodyStack.Children.Add(new NornText
            {
                Text = "Connecting to NORN tactical database...",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 14, 0, 14),
            });
            return;
        }

        // Left Column (Mission Header + Loadout) & Right Column (WHERE TO HIT)
        var leftCol = new StackPanel();
        var rightCol = new StackPanel();

        // Mission Header + Angled Flagship Cut-In Banner
        var mHeader = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 9) };
        if (b.Flagship != null && !isNarrow)
        {
            var banner = BuildFlagshipCutIn(b.Flagship, RenderAll);
            DockPanel.SetDock(banner, Dock.Right);
            mHeader.Children.Add(banner);
        }

        var mInfo = new StackPanel { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var metaSp = new StackPanel { Orientation = Orientation.Horizontal };
        metaSp.Children.Add(new NornText
        {
            Text = $"{m.RankLabel} {m.Category}",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Slate200,
            GhostOutline = ghostText,
        });
        if (m.IsSurvival)
        {
            metaSp.Children.Add(new NornText
            {
                Text = m.SurvivalPhase > 0 ? $" · PHASE {m.SurvivalPhase}/{m.SurvivalTotal}" : $" · {m.SurvivalTotal}P SURVIVAL",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate200,
                GhostOutline = ghostText,
            });
        }
        // The header already says FIELD; repeat it only where the banner leaves room
        if (st.Field?.InField == true && !isWide && Width / UiScale >= 360)
        {
            metaSp.Children.Add(new NornText
            {
                Text = " · IN FIELD",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Emerald300,
                GhostOutline = ghostText,
            });
        }
        mInfo.Children.Add(metaSp);
        mInfo.Children.Add(new NornText
        {
            Text = m.Title,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Hero,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            Margin = new Thickness(0, 1, 0, 1),
        });
        mInfo.Children.Add(new NornText
        {
            Text = m.Field,
            FontSize = NornType.Body,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
        });
        mHeader.Children.Add(mInfo);
        leftCol.Children.Add(mHeader);

        if (b.TotalTargets == 0)
        {
            leftCol.Children.Add(new NornText
            {
                Text = "Training / cutscene mission — no Aragami combat dossier linked.",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 10, 0, 10),
            });
            BodyStack.Children.Add(leftCol);
            return;
        }

        // Loadout Summary
        var loadoutOuter = new Border
        {
            BorderBrush = NornPalette.Freeze(Color.FromArgb(155, 100, 116, 139)),
            BorderThickness = new Thickness(2, 0, 0, 0),
            Padding = new Thickness(9, 1, 0, 1),
            Margin = new Thickness(0, 0, 0, isWide ? 0 : 9),
        };
        var loadoutStack = new StackPanel();

        // WEAK
        var weakRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
        var weakLbl = new NornText
        {
            Text = "WEAK",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Emerald400,
            GhostOutline = ghostText,
            Width = 42,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(weakLbl, Dock.Left);
        weakRow.Children.Add(weakLbl);
        var weakWrap = new WrapPanel();
        if (b.BestElements.Count > 0)
        {
            foreach (var rec in b.BestElements.Take(3))
            {
                var (_, _, fg, bg) = NornPalette.ElementStyle(rec.Element);
                // How many of the mission's targets are weak to it, and how many resist it
                string share = b.TotalTargets == 1 ? "" : (rec.Weak == b.TotalTargets ? " ALL" : $" {rec.Weak} of {b.TotalTargets}");
                string resists = rec.Resist > 0 ? $" · {rec.Resist} {(rec.Resist == 1 ? "resists" : "resist")}" : "";
                var pill = NornPalette.MakePill(
                    $"{rec.Element}{share}{resists}",
                    fg,
                    bg,
                    ghostText,
                    fontSize: NornType.Small,
                    padding: new Thickness(6, 1.5, 6, 1.5));
                pill.Margin = new Thickness(0, 0, 5, 3);
                pill.ToolTip = $"{rec.Weak} of {b.TotalTargets} targets are weak to {rec.Element}" + (rec.Resist > 0 ? $", {rec.Resist} resist it" : "");
                weakWrap.Children.Add(pill);
            }
        }
        else
        {
            weakWrap.Children.Add(new NornText
            {
                Text = "Non-Elemental",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            });
        }
        weakRow.Children.Add(weakWrap);
        loadoutStack.Children.Add(weakRow);

        // DEF
        var defRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
        var defLbl = new NornText
        {
            Text = "DEF",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Rose300,
            GhostOutline = ghostText,
            Width = 42,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(defLbl, Dock.Left);
        defRow.Children.Add(defLbl);
        var defWrap = new WrapPanel();
        if (b.Incoming.Count > 0)
        {
            foreach (var inc in b.Incoming)
            {
                var (code, _, fg, bg) = NornPalette.ElementStyle(inc.Element);
                var pill = NornPalette.MakePill(code, fg, bg, ghostText, fontSize: NornType.Small, padding: new Thickness(6, 1.5, 6, 1.5));
                pill.Margin = new Thickness(0, 0, 5, 3);
                defWrap.Children.Add(pill);
            }
        }
        else
        {
            defWrap.Children.Add(new NornText
            {
                Text = "Physical only",
                FontSize = NornType.Body,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            });
        }
        defRow.Children.Add(defWrap);
        loadoutStack.Children.Add(defRow);

        // DMG
        var dmgRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
        var dmgLbl = new NornText
        {
            Text = "DMG",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
            Width = 42,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(dmgLbl, Dock.Left);
        dmgRow.Children.Add(dmgLbl);
        var dmgWrap = new WrapPanel();
        foreach (var pt in b.PhysicalTypes)
        {
            var (lbl, fg, bg) = NornPalette.PhysicalStyle(pt.Type);
            var pill = NornPalette.MakePill(lbl, fg, bg, ghostText, fontSize: NornType.Small, padding: new Thickness(6, 1.5, 6, 1.5));
            pill.Margin = new Thickness(0, 0, 5, 3);
            dmgWrap.Children.Add(pill);
        }
        dmgRow.Children.Add(dmgWrap);
        loadoutStack.Children.Add(dmgRow);

        // Recommended Blood Art
        if (b.RecommendedArt != null)
        {
            var artSp = new StackPanel { Margin = new Thickness(0, 2, 0, 0) };
            var artTop = new StackPanel { Orientation = Orientation.Horizontal };
            artTop.Children.Add(new NornText
            {
                Text = $"★ {b.RecommendedArt.Name}",
                FontSize = NornType.Body,
                FontWeight = FontWeights.SemiBold,
                Foreground = NornPalette.CritGold,
                GhostOutline = ghostText,
            });
            if (!string.IsNullOrEmpty(b.RecommendedArt.Role))
            {
                artTop.Children.Add(new NornText
                {
                    Text = $" · {b.RecommendedArt.Role}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Slate200,
                    GhostOutline = ghostText,
                    VerticalAlignment = VerticalAlignment.Bottom,
                });
            }
            artSp.Children.Add(artTop);
            if (!string.IsNullOrEmpty(b.RecommendedArt.Reason))
            {
                artSp.Children.Add(new NornText
                {
                    Text = b.RecommendedArt.Reason,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Muted(ghostText),
                    GhostOutline = ghostText,
                    Wrap = true,
                    Margin = new Thickness(0, 1, 0, 0),
                });
            }
            loadoutStack.Children.Add(artSp);
        }

        loadoutOuter.Child = loadoutStack;
        leftCol.Children.Add(loadoutOuter);

        // Right Column: WHERE TO HIT
        var wthHeader = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
        if (b.HiddenSmallCount > 0 || st.ShowSmallEnemies)
        {
            var smallBtn = NornPalette.MakeClickablePill(
                st.ShowSmallEnemies ? "All ON" : $"+{b.HiddenSmallCount} Small",
                st.ShowSmallEnemies ? NornPalette.Sky100 : NornPalette.Slate100,
                st.ShowSmallEnemies ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => _ = _client.PostConfigAsync(new { showSmallEnemies = !st.ShowSmallEnemies }),
                "Show or hide Small Aragami mobs",
                fontSize: NornType.Small,
                padding: new Thickness(6, 2, 6, 2));
            DockPanel.SetDock(smallBtn, Dock.Right);
            wthHeader.Children.Add(smallBtn);
        }
        wthHeader.Children.Add(new NornText
        {
            Text = $"WHERE TO HIT · {st.Blade.ToUpperInvariant()} + {st.Gun.ToUpperInvariant()}",
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Gold,
            GhostOutline = ghostText,
            VerticalAlignment = VerticalAlignment.Center,
        });
        rightCol.Children.Add(wthHeader);

        if (b.AllDefeatedInField)
        {
            rightCol.Children.Add(new NornText
            {
                Text = $"ALL TARGETS DEFEATED · {b.DefeatedCount} DOWN",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Body,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Emerald300,
                GhostOutline = ghostText,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 6),
            });
        }
        else
        {
            foreach (var t in b.Targets)
            {
                rightCol.Children.Add(BuildPrepTargetRow(t, ghostText));
            }
        }

        // Responsive Reflow: 2 columns side-by-side when stretched wide (>= 480px)!
        if (isWide)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });

            Grid.SetColumn(leftCol, 0);
            var midDivider = new Border
            {
                Width = 1,
                Background = NornPalette.Divider,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            Grid.SetColumn(midDivider, 1);
            Grid.SetColumn(rightCol, 2);

            grid.Children.Add(leftCol);
            grid.Children.Add(midDivider);
            grid.Children.Add(rightCol);
            BodyStack.Children.Add(grid);
        }
        else
        {
            BodyStack.Children.Add(leftCol);
            BodyStack.Children.Add(new Border
            {
                Height = 1,
                Background = NornPalette.Divider,
                Margin = new Thickness(0, 0, 0, 7),
            });
            BodyStack.Children.Add(rightCol);
        }
    }

    // Pinned DPS meter: the line stays at the foot of the panel and the list opens under it
    private void RenderPrepDps(TelemetryState st, bool ghostText, bool isNarrow)
    {
        PrepDpsBar.Visibility = st.ShowDps ? Visibility.Visible : Visibility.Collapsed;
        PrepDpsLine.Child = null;
        PrepDpsList.Child = null;
        if (!st.ShowDps) return;

        var section = BuildDpsSection(st, compact: false, isGhostStyle: false, ghostText, isNarrow);
        var line = section.Children[0];
        section.Children.RemoveAt(0);
        PrepDpsLine.Child = line;
        PrepDpsList.Child = section;
    }

    private static UIElement BuildFlagshipCutIn(BriefingFlagship f, Action onImageReady)
    {
        var (_, elColor, _, _) = NornPalette.ElementStyle(f.PrimaryElement);
        var host = new Grid
        {
            Width = 128,
            Height = 48,
            Clip = new PathGeometry(new[]
            {
                new PathFigure(
                    new Point(10, 0),
                    new PathSegment[]
                    {
                        new LineSegment(new Point(128, 0), true),
                        new LineSegment(new Point(128, 48), true),
                        new LineSegment(new Point(0, 48), true),
                        new LineSegment(new Point(0, 34), true),
                    },
                    closed: true),
            }),
        };

        var grad = new LinearGradientBrush(Color.FromArgb(80, elColor.R, elColor.G, elColor.B), Color.FromRgb(13, 20, 31), 35);
        grad.Freeze();
        host.Children.Add(new Border { Background = grad });

        var bmp = NornPalette.LoadCachedImage(f.ImagePath, f.ImageUrl, onImageReady);
        if (bmp != null)
        {
            host.Children.Add(new Image
            {
                Source = bmp,
                Stretch = Stretch.UniformToFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        var vig = new LinearGradientBrush(Color.FromArgb(30, 7, 10, 16), Color.FromArgb(235, 7, 10, 16), 90);
        vig.Freeze();
        host.Children.Add(new Border { Background = vig });

        var railGrad = new LinearGradientBrush(Color.FromRgb(203, 213, 225), elColor, 90);
        railGrad.Freeze();
        host.Children.Add(new Border
        {
            Width = 3,
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = railGrad,
        });

        if (f.ExtraCount > 0)
        {
            var extra = NornPalette.MakePill(
                $"+{f.ExtraCount}",
                NornPalette.Slate200,
                NornPalette.Freeze(Color.FromArgb(195, 0, 0, 0)),
                ghostText: false,
                fontSize: NornType.Small,
                padding: new Thickness(4, 0.5, 4, 0.5));
            extra.HorizontalAlignment = HorizontalAlignment.Right;
            extra.VerticalAlignment = VerticalAlignment.Top;
            extra.Margin = new Thickness(0, 2, 3, 0);
            host.Children.Add(extra);
        }

        host.Children.Add(new NornText
        {
            Text = f.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = true,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(8, 0, 6, 2),
        });
        return host;
    }

    private static UIElement BuildPrepTargetRow(BriefingTarget t, bool ghostText)
    {
        var railBrush = t.Enraged
            ? NornPalette.Rose500
            : (t.AutoSwitched ? NornPalette.Slate300 : NornPalette.Freeze(Color.FromArgb(155, 100, 116, 139)));

        var outer = new Border
        {
            BorderBrush = railBrush,
            BorderThickness = new Thickness(2, 0, 0, 0),
            Background = t.Enraged ? NornPalette.Freeze(Color.FromArgb(26, 244, 63, 94)) : Brushes.Transparent,
            Padding = new Thickness(9, 4, 4, 4),
            Margin = new Thickness(0, 0, 0, 6),
        };
        var sp = new StackPanel();
        int bestPct = BestPct(t);

        var top = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 4) };
        var sizeState = new NornText
        {
            Text = $"{t.Size} · {t.StateUsed}",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            FontWeight = t.AutoSwitched ? FontWeights.Bold : FontWeights.Normal,
            Foreground = t.AutoSwitched ? (t.Enraged ? NornPalette.Rose300 : NornPalette.Slate200) : NornPalette.Faint(ghostText),
            GhostOutline = ghostText,
            VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(sizeState, Dock.Right);
        top.Children.Add(sizeState);

        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new NornText
        {
            Text = t.Name,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            MaxWidth = 170,
        });
        if (!string.IsNullOrEmpty(t.InstanceTag))
        {
            var tg = NornPalette.MakePill(t.InstanceTag, NornPalette.Slate200, NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)), ghostText, NornType.Small);
            tg.Margin = new Thickness(5, 0, 0, 0);
            left.Children.Add(tg);
        }
        foreach (var w in t.Weaknesses.Take(3))
        {
            var (code, _, fg, bg) = NornPalette.ElementStyle(w);
            var wp = NornPalette.MakePill(code, fg, bg, ghostText, fontSize: NornType.Small, padding: new Thickness(5, 1, 5, 1));
            wp.Margin = new Thickness(5, 0, 0, 0);
            left.Children.Add(wp);
        }
        top.Children.Add(left);
        sp.Children.Add(top);

        if (t.BladeHits.Count > 0)
        {
            var bRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 3) };
            var lbl = new NornText
            {
                Text = "BLADE",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
                Width = 42,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(lbl, Dock.Left);
            bRow.Children.Add(lbl);
            var wrap = new WrapPanel();
            foreach (var h in t.BladeHits.Take(3))
            {
                int pct = h.DmgPct ?? 0;
                var bg = NornPalette.HitFill(pct, bestPct, ghostText);
                var fg = NornPalette.HitColor(pct, bestPct);
                string txt = h.DmgPct.HasValue ? $"{h.Part} {h.Type.ToUpperInvariant()} {h.DmgPct}%" : $"{h.Part} {h.Type.ToUpperInvariant()}";
                var pill = NornPalette.MakePill(txt, fg, bg, ghostText, fontSize: NornType.Small, weight: pct >= 50 ? FontWeights.Bold : FontWeights.Normal);
                pill.Margin = new Thickness(0, 0, 4, 2);
                wrap.Children.Add(pill);
            }
            bRow.Children.Add(wrap);
            sp.Children.Add(bRow);
        }

        if (t.GunHits.Count > 0)
        {
            var gRow = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 3) };
            var lbl = new NornText
            {
                Text = "GUN",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.Slate300,
                GhostOutline = ghostText,
                Width = 42,
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(lbl, Dock.Left);
            gRow.Children.Add(lbl);
            var wrap = new WrapPanel();
            foreach (var h in t.GunHits.Take(2))
            {
                int pct = h.DmgPct ?? 0;
                var bg = NornPalette.HitFill(pct, bestPct, ghostText);
                var fg = NornPalette.HitColor(pct, bestPct);
                string txt = h.DmgPct.HasValue ? $"{h.Part} {h.Type.ToUpperInvariant()} {h.DmgPct}%" : $"{h.Part} {h.Type.ToUpperInvariant()}";
                var pill = NornPalette.MakePill(txt, fg, bg, ghostText, fontSize: NornType.Small, weight: pct >= 50 ? FontWeights.Bold : FontWeights.Normal);
                pill.Margin = new Thickness(0, 0, 4, 2);
                wrap.Children.Add(pill);
            }
            gRow.Children.Add(wrap);
            sp.Children.Add(gRow);
        }

        if (t.BladeAvoid.Count > 0 || t.Bonds.Count > 0)
        {
            var info = new WrapPanel { Margin = new Thickness(0, 1, 0, 0) };
            if (t.BladeAvoid.Count > 0)
            {
                string avoidStr = string.Join(" · ", t.BladeAvoid.Select(x => $"{x.Part} {x.DmgPct}%"));
                info.Children.Add(new NornText
                {
                    Text = $"AVOID {avoidStr}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Muted(ghostText),
                    GhostOutline = ghostText,
                    Margin = new Thickness(0, 0, 10, 0),
                });
            }
            if (t.Bonds.Count > 0)
            {
                info.Children.Add(new NornText
                {
                    Text = $"BONDS {string.Join(" · ", t.Bonds)}",
                    FontFamily = NornPalette.FontMono,
                    FontSize = NornType.Small,
                    Foreground = NornPalette.Slate200,
                    GhostOutline = ghostText,
                });
            }
            sp.Children.Add(info);
        }

        outer.Child = sp;
        return outer;
    }

    private void RenderFooter(TelemetryState st, bool ghostText)
    {
        FooterLeftHost.Margin = new Thickness(0, 0, 10, 0);
        FooterLeftHost.Child = new NornText
        {
            Text = st.StatusText,
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Faint(ghostText),
            GhostOutline = ghostText,
            MaxWidth = 210,
        };
        FooterRightHost.Child = new NornText
        {
            Text = "F7 Edit layout · F8 · F9 · F10",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Faint(ghostText),
            GhostOutline = ghostText,
        };
    }

    // =========================================================================
    // EDGE & CORNER RESIZE HANDLERS (SMOOTH LIVE REFLOW)
    // =========================================================================
    private void ApplyResizedWidth(double nextW, bool anchorRight)
    {
        _isResizing = true;
        double scale = UiScale;
        var (minW, maxW) = WidthLimits(_isCompact, _isDpsOnly, _activeStyle);
        double clamped = Math.Clamp(nextW, minW * scale, maxW * scale);
        double delta = clamped - Width;
        if (Math.Abs(delta) < 0.5) return;

        if (anchorRight)
        {
            double rightEdge = Left + Width;
            Width = clamped;
            Left = Math.Max(SystemParameters.VirtualScreenLeft + 4, rightEdge - clamped);
        }
        else
        {
            Width = clamped;
        }

        if (_isCompact) _combatWidth = Width / scale;
        else _prepWidth = Width / scale;

        RenderAll();
    }

    private void ApplyResizedMaxHeight(double deltaY)
    {
        _isResizing = true;
        // Everything already fits: growing further would only leave a dead drag zone
        if (deltaY > 0 && BodyScroll.ScrollableHeight < 1)
        {
            if (_isCompact) _combatMaxHeight = Math.Max(_combatMaxHeight, 420);
            else _prepMaxHeight = Math.Max(_prepMaxHeight, 650);
            ApplyMaxHeight();
            return;
        }
        double current = Math.Min(ShellBorder.MaxHeight, ShellBorder.ActualHeight);
        double nextMax = Math.Clamp(current + deltaY / UiScale, _isCompact ? 160 : 280, 900);
        if (_isCompact) _combatMaxHeight = nextMax;
        else _prepMaxHeight = nextMax;
        ApplyMaxHeight();
    }

    private void LeftEdgeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_clickThrough) return;
        ApplyResizedWidth(Width - e.HorizontalChange, anchorRight: true);
    }

    private void RightEdgeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_clickThrough) return;
        ApplyResizedWidth(Width + e.HorizontalChange, anchorRight: false);
    }

    private void BottomEdgeThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_clickThrough) return;
        ApplyResizedMaxHeight(e.VerticalChange);
    }

    private void BottomLeftCornerThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_clickThrough) return;
        ApplyResizedWidth(Width - e.HorizontalChange, anchorRight: true);
        ApplyResizedMaxHeight(e.VerticalChange);
    }

    private void BottomRightCornerThumb_DragDelta(object sender, DragDeltaEventArgs e)
    {
        if (_clickThrough) return;
        ApplyResizedWidth(Width + e.HorizontalChange, anchorRight: false);
        ApplyResizedMaxHeight(e.VerticalChange);
    }

    private async void ResizeThumb_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        CaptureDock();
        await SavePositionAsync();
        _isResizing = false;
    }

    // =========================================================================
    // HOVER, DRAG, SLIDERS & HOTKEYS
    // =========================================================================
    private void Window_MouseEnter(object sender, MouseEventArgs e)
    {
        _isHovering = true;
        if (_isCompact && _activeStyle == "ghost")
        {
            RenderAll();
        }
    }

    private void Window_MouseLeave(object sender, MouseEventArgs e)
    {
        _isHovering = false;
        if (_isCompact && _activeStyle == "ghost")
        {
            RenderAll();
        }
    }

    private void HeaderBorder_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_clickThrough) return;
        try
        {
            _isMoving = true;
            DragMove();
            CaptureDock();
            _ = SavePositionAsync();
        }
        catch
        {
            // Ignore
        }
        finally
        {
            _isMoving = false;
        }
    }

    private void GearLineBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _gearOverrideOpen = !_gearOverrideOpen;
        RenderAll();
    }

    private void OpacitySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        double val = Math.Round(e.NewValue, 2);
        _state.Opacity = val;
        OpacityPctText.Text = $"{Math.Round(val * 100)}%";
        RenderAll();
        RestartSliderSave();
    }

    private void ScaleSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressUiEvents) return;
        double val = Math.Round(e.NewValue, 2);
        _state.UiScale = val;
        ScalePctText.Text = $"{Math.Round(val * 100)}%";
        ApplyLayoutSize(_isCompact, _isDpsOnly, _activeStyle, save: false);
        ApplyMaxHeight();
        RenderAll();
        RestartSliderSave();
    }

    // Trailing save: always persists the final slider value, unlike a leading-edge throttle
    private void RestartSliderSave()
    {
        _sliderSaveTimer.Stop();
        _sliderSaveTimer.Start();
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        string q = SearchBox.Text.Trim();
        _searchCts?.Cancel();
        if (q.Length < 2)
        {
            _searchResults.Clear();
            RenderSearchResults(_state.Opacity < 0.30 || _activeStyle == "ghost");
            return;
        }
        _searchCts = new CancellationTokenSource();
        var ct = _searchCts.Token;
        try
        {
            await Task.Delay(120, ct);
            var hits = await _client.SearchMissionsAsync(q);
            if (!ct.IsCancellationRequested)
            {
                _searchResults = hits;
                RenderSearchResults(_state.Opacity < 0.30 || _activeStyle == "ghost");
            }
        }
        catch
        {
            // Cancelled or offline
        }
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _searchOpen = false;
            RenderAll();
        }
        else if (e.Key == Key.Enter && _searchResults.Count > 0)
        {
            var first = _searchResults[0];
            _searchOpen = false;
            _searchResults.Clear();
            SearchBox.Text = "";
            _ = _client.SelectMissionAsync(first.Id);
            RenderAll();
        }
    }

    private void BladeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || BladeCombo.SelectedItem is not string blade) return;
        _ = _client.PostConfigAsync(new { blade, autoEquip = false });
    }

    private void GunCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressUiEvents || GunCombo.SelectedItem is not string gun) return;
        _ = _client.PostConfigAsync(new { gun, autoEquip = false });
    }

    private void ToggleClickThrough()
    {
        if (_editMode)
        {
            // Locking while editing means "done": leave edit mode and lock
            _relockAfterEdit = true;
            ToggleEditMode();
            return;
        }
        _clickThrough = !_clickThrough;
        if (_hwnd != IntPtr.Zero)
        {
            int style = GetWindowLong(_hwnd, GWL_EXSTYLE);
            if (_clickThrough)
                SetWindowLong(_hwnd, GWL_EXSTYLE, style | WS_EX_LAYERED | WS_EX_TRANSPARENT);
            else
                SetWindowLong(_hwnd, GWL_EXSTYLE, (style | WS_EX_LAYERED) & ~WS_EX_TRANSPARENT);
        }
        _ = _client.PostConfigAsync(new { clickThrough = _clickThrough });
        RenderAll();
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
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            _hpBarWindow?.EnsureTopmost();
        }
    }

    private Task SavePositionAsync()
    {
        _docks[DockSlot(_isCompact, _activeStyle)] = _dock;
        return _client.PostConfigAsync(new
        {
            docks = _docks,
            width = Math.Round(Width),
            height = Math.Round(ActualHeight),
            prepWidth = Math.Round(_prepWidth),
            combatWidth = Math.Round(_combatWidth),
            prepMaxHeight = Math.Round(_prepMaxHeight),
            combatMaxHeight = Math.Round(_combatMaxHeight),
        });
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (_snap.Handle(hwnd, msg, lParam, _state.GameRect))
        {
            handled = true;
            return new IntPtr(1);
        }
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HK_EDIT_LAYOUT)
            {
                if (_isHidden) ToggleHide();
                ToggleEditMode();
                handled = true;
            }
            else if (id == HK_TOGGLE_COMPACT)
            {
                if (_isHidden) ToggleHide();
                bool nextCompact = !_isCompact;
                ApplyLayoutSize(nextCompact, _isDpsOnly, _activeStyle);
                _ = _client.PostConfigAsync(new { compact = nextCompact });
                handled = true;
            }
            else if (id == HK_FORCE_RESCAN)
            {
                if (_isHidden) ToggleHide();
                _ = _client.RescanAsync(true);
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
        _sliderSaveTimer.Stop();
        _client.StateUpdated -= OnStateUpdated;
        _craftToast?.Close();

        try
        {
            _hpBarWindow?.Close();
            _hpBarWindow = null;
        }
        catch { }

        if (_hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(_hwnd, HK_TOGGLE_COMPACT);
            UnregisterHotKey(_hwnd, HK_FORCE_RESCAN);
            UnregisterHotKey(_hwnd, HK_CLICK_THROUGH);
            UnregisterHotKey(_hwnd, HK_TOGGLE_HIDE);
            UnregisterHotKey(_hwnd, HK_EDIT_LAYOUT);
        }
        _hwndSource?.RemoveHook(WndProc);

        _client.DetachDpsSync();
        _client.Dispose();

        try
        {
            if (_bridgeProc != null && !_bridgeProc.HasExited)
                _bridgeProc.Kill(entireProcessTree: true);
        }
        catch { }
    }
}
