using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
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
    private IntPtr _hwnd = IntPtr.Zero;
    private HwndSource? _hwndSource;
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
    private bool _styleKnown; // the play style of BUILDS comes from the saved settings only once
    private bool _searchOpen;
    private bool _gearOverrideOpen;
    private bool _prepDpsOpen;
    private bool _isHovering;
    // Starts true: XAML sliders raise ValueChanged while InitializeComponent is still building the tree
    private bool _suppressUiEvents = true;
    private bool _geometryInitialized;
    private FindResponse? _found;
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
        _bridge = new BridgeHost(_client, Port, ResolveRepoRoot());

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

        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _topmostTimer.Tick += (_, _) =>
        {
            KeepOnTop();
            UpdateForeground();
        };
        _topmostTimer.Start();

        await _bridge.StartAsync();
        await ApplyInitialGeometryAsync();

        _client.StateUpdated += OnStateUpdated;
        _client.SendFailed += OnSendFailed;
        _client.Start();
        await _client.FetchStateOnceAsync();

        _hpBarWindow = new HpBarWindow(_client) { KeyFor = KeyFor };
        _hpBarWindow.Show();
        StartShell();
        StartUpdateChecks();
    }

    private void MainWindow_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_geometryInitialized || _isResizing || _isMoving || _isHidden) return;
        PlaceFromDock();
    }

    private static string NormalizeStyle(string? raw) => (raw ?? "ghost").ToLowerInvariant() switch
    {
        "tactical" => "tactical",
        "perimeter" => "perimeter",
        _ => "ghost",
    };

    private double UiScale => _state.Scale;

    private void OnStateUpdated(TelemetryState st)
    {
        if (_sliderSaveTimer.IsEnabled)
        {
            // Keep the value under the user's cursor until it has been saved
            st.Opacity = _state.Opacity;
            st.UiScale = _state.UiScale;
        }
        st.DpsOnly &= st.DpsEnabled;
        _state = st;
        ShowCraftAlert(st);
        if (!_styleKnown) (_styleKnown, _buildId) = (true, st.BuildStyle);
        FollowStorage(st);
        FollowLastHunt(st);
        _ = LookForUpdateAsync();
        UpdateFocusBoss(st);
        ApplyEditMode(st.HpBarMoveMode);
        UpdateForeground();
        if (_isHidden) return; // Nobody sees it; it is redrawn on the way back
        if (!_isResizing && !_isMoving)
        {
            if (st.PrepWidth >= 300 && st.PrepWidth <= 720) _prepWidth = st.PrepWidth;
            if (st.CombatWidth >= 220 && st.CombatWidth <= 560) _combatWidth = st.CombatWidth;
            ApplyLayoutSize(st.Compact, st.DpsOnly, NormalizeStyle(st.UiStyle), save: false);
        }
        RenderAll();
    }

    private void RenderAll()
    {
        var st = _state;
        string style = NormalizeStyle(st.UiStyle);
        bool isGhostStyle = style == "ghost";
        bool isPerimeterStyle = style == "perimeter";

        double scale = st.Scale;
        HudScaleTransform.ScaleX = scale;
        HudScaleTransform.ScaleY = scale;
        // Display is sharper at 100%, but it blurs once the text is scaled
        TextOptions.SetTextFormattingMode(ShellBorder, scale == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal);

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

        bool settings = _settingsOpen && !st.Compact;
        BodyScroll.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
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
            UpdateBar.Visibility = Visibility.Collapsed;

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
            bool onMission = st.PrepTab is not ("planner" or "skills" or "builds" or "hunts");
            bool welcome = !settings && (!st.Welcomed || _welcomeOpen);
            // Only when it says something the briefing does not: other weapons, another state, or a clash it could not check
            bool gearLine = _gearOverrideOpen || !st.AutoEquip || st.StateMode != "Normal" || (st.Briefing?.Take == null && st.Briefing?.ResistedAlerts.Count > 0);
            bool finding = _searchOpen && !settings && !welcome;
            GearSection.Visibility = onMission && !settings && !welcome && !finding && gearLine ? Visibility.Visible : Visibility.Collapsed;
            FooterBorder.Visibility = isGhostStyle ? Visibility.Collapsed : Visibility.Visible;
            SettingsDrawer.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
            SearchDrawer.Visibility = finding ? Visibility.Visible : Visibility.Collapsed;

            RenderPrepHeader(st, isGhostText);
            RenderUpdateBar(st, isGhostText, show: !welcome);
            RenderPrepTabs(st, isGhostText);
            if (settings)
            {
                // They take the place of the tabs instead of pushing them down
                PrepTabsBar.Visibility = Visibility.Collapsed;
                RenderSettingsDrawer(st, isGhostText);
            }
            else if (welcome)
            {
                PrepTabsBar.Visibility = Visibility.Collapsed;
                RenderWelcome(st, isGhostText);
            }
            else if (finding)
            {
                PrepTabsBar.Visibility = Visibility.Collapsed;
                RenderFind(isGhostText);
            }
            else if (st.PrepTab == "planner")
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
            else if (st.PrepTab == "hunts")
            {
                RenderHuntsBody(st, isGhostText);
            }
            else
            {
                RenderGearSection(st, isGhostText, isNarrow);
                RenderPrepBody(st, isGhostText, isWide);
            }
            RenderPrepDps(st, isGhostText, isNarrow);
            if (welcome) PrepDpsBar.Visibility = Visibility.Collapsed;
            if (!isGhostStyle) RenderFooter(st, isGhostText);
        }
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
        _client.SendFailed -= OnSendFailed;
        _craftToast?.Close();

        try
        {
            _hpBarWindow?.Close();
            _hpBarWindow = null;
        }
        catch (InvalidOperationException ex)
        {
            HostLog.Write($"The boss HP bar did not close: {ex.Message}");
        }

        StopShell();
        _hwndSource?.RemoveHook(WndProc);

        _client.DetachDpsSync();
        _client.Dispose();

        _bridge.Stop();
    }
}
