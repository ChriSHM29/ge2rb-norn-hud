using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace NornOverlayHost;

// How the overlay lives on the desktop: minimize, tray icon, shortcut keys and hiding outside the game
public partial class MainWindow
{
    // F12 is reserved by Windows for debuggers
    private static readonly Dictionary<string, Key> UsableKeys = new()
    {
        ["F1"] = Key.F1, ["F2"] = Key.F2, ["F3"] = Key.F3, ["F4"] = Key.F4, ["F5"] = Key.F5, ["F6"] = Key.F6,
        ["F7"] = Key.F7, ["F8"] = Key.F8, ["F9"] = Key.F9, ["F10"] = Key.F10, ["F11"] = Key.F11,
        ["Ins"] = Key.Insert, ["Home"] = Key.Home, ["End"] = Key.End,
        ["PgUp"] = Key.PageUp, ["PgDn"] = Key.PageDown, ["Pause"] = Key.Pause,
    };

    private static readonly (string action, string label, int id, string fallback, string tip)[] KeyActions =
    {
        ("edit", "Edit", HK_EDIT_LAYOUT, "F7", "Move and resize the overlay"),
        ("combat", "Combat", HK_TOGGLE_COMPACT, "F8", "Switch between the Combat and Prep panels. With Shift it rescans the mission"),
        ("lock", "Lock", HK_CLICK_THROUGH, "F9", "Let clicks pass through the overlay"),
        ("hide", "Hide", HK_TOGGLE_HIDE, "F10", "Minimize or bring back the overlay"),
    };

    private const int SW_SHOWNOACTIVATE = 4, SW_MINIMIZE = 6, SW_SHOWMINNOACTIVE = 7;

    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out int processId);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEventProc proc, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);

    private BridgeHost _bridge = null!;
    private TrayIcon? _tray;
    private DispatcherTimer? _bridgeTimer;
    private WinEventProc? _onForeground; // Kept here so it is not collected while Windows still calls it
    private IntPtr _foregroundHook;
    private bool _offGame;       // Hidden because another program is in front
    private IntPtr _broughtOver; // Program that was in front when the user asked to see the overlay
    private bool _keysHeld;      // Shortcut keys registered right now
    private string _keysInUse = "";
    private string _keysTaken = ""; // Shortcut keys another program already owns
    private string? _capturingKey;

    private string KeyFor(string action) =>
        _state.Hotkeys.TryGetValue(action, out var name) && UsableKeys.ContainsKey(name)
            ? name
            : KeyActions.First(k => k.action == action).fallback;

    private void StartShell()
    {
        ShowActivated = false; // From now on, coming back must not take the focus from the game
        _tray = new TrayIcon("NORN HUD", ToggleFromTray, TrayMenu);

        const uint foregroundChanged = 3;
        _onForeground = (_, _, _, _, _, _, _) => UpdateForeground();
        _foregroundHook = SetWinEventHook(foregroundChanged, foregroundChanged, IntPtr.Zero, _onForeground, 0, 0, 0);
        UpdateForeground();

        _bridgeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _bridgeTimer.Tick += async (_, _) =>
        {
            if (!await _bridge.CheckAsync()) return;
            if (_bridge.Down) _client.PublishOffline("Lost contact with the game reader · restarting it…");
            else await _client.FetchStateOnceAsync();
        };
        _bridgeTimer.Start();
    }

    private void StopShell()
    {
        _bridgeTimer?.Stop();
        if (_foregroundHook != IntPtr.Zero) UnhookWinEvent(_foregroundHook);
        ReleaseKeys();
        _tray?.Dispose();
    }

    // =========================================================================
    // VISIBILITY
    // =========================================================================
    private void ToggleHide()
    {
        if (_isHidden)
        {
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
            return;
        }
        // Minimizing hands the focus to the next window only if the overlay had it
        ShowWindow(_hwnd, GetForegroundWindow() == _hwnd ? SW_MINIMIZE : SW_SHOWMINNOACTIVE);
    }

    // The taskbar button and Win+D end up here too, so this is the only place that tracks it
    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        bool minimized = WindowState == WindowState.Minimized;
        if (minimized == _isHidden) return;
        _isHidden = minimized;
        _hpBarWindow?.SetParentHidden(_isHidden || _offGame);
        if (_isHidden) return;

        ApplyLayoutSize(_state.Compact, _state.DpsOnly, NormalizeStyle(_state.UiStyle), save: false);
        RenderAll();
        PlaceFromDock();
        KeepOnTop();
    }

    /// <summary>Shows the overlay in front, on the user's request from the desktop.</summary>
    public void BringBack()
    {
        if (_offGame) Show();
        if (_isHidden) ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
        Activate();
        _broughtOver = GetForegroundWindow(); // Windows may refuse the focus; stay visible until the user moves on
        UpdateForeground();
    }

    private void ToggleFromTray()
    {
        if (_isHidden || _offGame) BringBack();
        else ToggleHide();
    }

    private void KeepOnTop()
    {
        if (_isHidden || _offGame || _hwnd == IntPtr.Zero) return;
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        _hpBarWindow?.EnsureTopmost();
    }

    private void UpdateForeground()
    {
        IntPtr front = GetForegroundWindow();
        if (front == IntPtr.Zero) return; // Between two windows
        GetWindowThreadProcessId(front, out int pid);
        bool inUse = pid == Environment.ProcessId || pid == _state.GamePid;

        // The keys go back to the other programs as soon as neither the game nor the overlay is in front
        if (inUse && _capturingKey == null) HoldKeys();
        else ReleaseKeys();

        if (front != _broughtOver) _broughtOver = IntPtr.Zero;
        bool offGame = _state.OnlyOverGame && _state.GameRunning && !inUse && _broughtOver == IntPtr.Zero;
        if (offGame == _offGame) return;
        _offGame = offGame;
        _hpBarWindow?.SetParentHidden(_isHidden || _offGame);
        if (!_isHidden)
        {
            if (_offGame) Hide();
            else Show();
        }
        KeepOnTop();
    }

    private List<TrayIcon.Item> TrayMenu() => new()
    {
        new(_isHidden || _offGame ? "Show" : "Minimize", ToggleFromTray),
        new(null),
        new("Edit layout", () => { BringBack(); ToggleEditMode(); }),
        new("Click-through lock", ToggleClickThrough, _clickThrough),
        new("Only over the game", ToggleOnlyOverGame, _state.OnlyOverGame),
        new(null),
        new("Open log folder", () => Process.Start(new ProcessStartInfo(HostLog.Folder) { UseShellExecute = true })),
        new("Quit", Close),
    };

    private void ToggleOnlyOverGame() => _ = _client.PostConfigAsync(new { onlyOverGame = !_state.OnlyOverGame });

    // =========================================================================
    // SHORTCUT KEYS
    // =========================================================================
    private void HoldKeys()
    {
        string wanted = string.Join(" ", KeyActions.Select(k => KeyFor(k.action)));
        if (_keysHeld && wanted == _keysInUse) return;
        ReleaseKeys();
        (_keysHeld, _keysInUse) = (true, wanted);

        var taken = new List<string>();
        foreach (var (action, _, id, _, _) in KeyActions)
        {
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(UsableKeys[KeyFor(action)]);
            if (!RegisterHotKey(_hwnd, id, MOD_NONE, vk)) taken.Add(KeyFor(action));
            if (id == HK_TOGGLE_COMPACT) RegisterHotKey(_hwnd, HK_FORCE_RESCAN, MOD_SHIFT, vk);
        }

        string before = _keysTaken;
        _keysTaken = string.Join(", ", taken);
        if (_keysTaken == before) return;
        if (taken.Count > 0)
        {
            HostLog.Write($"Keys used by another program: {_keysTaken}");
            _tray?.Notify("NORN HUD", $"Another program is using {_keysTaken}. You can choose other keys in the overlay settings.");
        }
        RenderAll();
    }

    private void ReleaseKeys()
    {
        if (!_keysHeld) return;
        _keysHeld = false;
        foreach (var k in KeyActions) UnregisterHotKey(_hwnd, k.id);
        UnregisterHotKey(_hwnd, HK_FORCE_RESCAN);
    }

    private void RenderKeySettings(bool ghostText)
    {
        KeysWrap.Children.Clear();
        foreach (var (action, label, _, _, tip) in KeyActions)
        {
            bool capturing = _capturingKey == action;
            string key = KeyFor(action);
            bool taken = _keysTaken.Split(", ").Contains(key);
            var pill = NornPalette.MakeClickablePill(
                capturing ? $"{label}: press a key…" : $"{label} {key}",
                taken ? NornPalette.Rose300 : NornPalette.Sky200,
                capturing ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => CaptureKey(capturing ? null : action),
                (taken ? "Another program is using this key. " : "") + $"{tip}. Click to choose another key",
                fontSize: NornType.Small,
                padding: new Thickness(7, 3, 7, 3));
            pill.Margin = new Thickness(0, 0, 5, 5);
            KeysWrap.Children.Add(pill);
        }
    }

    private void CaptureKey(string? action)
    {
        _capturingKey = action;
        Activate();
        Focus();
        UpdateForeground();
        RenderAll();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (_capturingKey is not { } action) return;
        e.Handled = true;
        Key pressed = e.Key == Key.System ? e.SystemKey : e.Key; // F10 arrives as a system key
        if (pressed == Key.Escape) CaptureKey(null);
        string? name = UsableKeys.FirstOrDefault(k => k.Value == pressed).Key;
        if (name == null) return;

        var keys = KeyActions.ToDictionary(k => k.action, k => KeyFor(k.action));
        string? other = keys.FirstOrDefault(k => k.Value == name).Key;
        if (other != null) keys[other] = keys[action]; // Already in use here: the two actions swap keys
        keys[action] = name;
        _state.Hotkeys = keys;
        CaptureKey(null);
        _ = _client.PostConfigAsync(new { hotkeys = keys });
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        if (_capturingKey == null) return;
        _capturingKey = null;
        RenderAll();
    }
}
