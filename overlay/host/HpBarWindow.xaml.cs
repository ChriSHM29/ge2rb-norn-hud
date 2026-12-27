using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace NornOverlayHost;

public partial class HpBarWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_LAYERED = 0x00080000;
    private const int WS_EX_TRANSPARENT = 0x00000020;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(2) };

    private readonly string _bridgeBase;
    private readonly CoreWebView2Environment _sharedEnv;
    private IntPtr _hwnd = IntPtr.Zero;
    private bool _webReady;
    private bool _moveMode;
    private bool _wantsVisible;
    private bool _parentHidden;
    private double _anchorCenterX;
    private double _anchorTop;
    private bool _hasAnchor;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd,
        IntPtr hWndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    public HpBarWindow(string bridgeBase, CoreWebView2Environment sharedEnv)
    {
        InitializeComponent();
        _bridgeBase = bridgeBase;
        _sharedEnv = sharedEnv;
    }

    private async void HpBarWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        ApplyWindowInteractivity(interactive: false);
        await ApplyInitialPositionAsync();
        await InitializeWebViewAsync();
    }

    private async Task ApplyInitialPositionAsync()
    {
        double? savedCenterX = null;
        double? savedY = null;
        int[]? gameRect = null;

        try
        {
            var json = await Http.GetStringAsync($"{_bridgeBase}/api/window-geometry");
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("saved", out var saved))
            {
                if (saved.TryGetProperty("hpBarX", out var sx) && sx.ValueKind == JsonValueKind.Number)
                {
                    savedCenterX = sx.GetDouble();
                }
                if (saved.TryGetProperty("hpBarY", out var sy) && sy.ValueKind == JsonValueKind.Number)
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
            // Fallback to primary work area top-center
        }

        var dpiScale = GetDpiScale();
        double workL = SystemParameters.VirtualScreenLeft;
        double workT = SystemParameters.VirtualScreenTop;
        double workW = SystemParameters.VirtualScreenWidth;
        double workH = SystemParameters.VirtualScreenHeight;

        if (savedCenterX.HasValue && savedY.HasValue &&
            savedCenterX.Value >= workL && savedCenterX.Value <= workL + workW &&
            savedY.Value >= workT - 10 && savedY.Value <= workT + workH - 40)
        {
            _anchorCenterX = savedCenterX.Value;
            _anchorTop = savedY.Value;
        }
        else
        {
            ApplySafeDockCoords(gameRect, dpiScale);
        }

        _hasAnchor = true;
        ApplyCenteredBounds(Width, Height);
    }

    private void ApplySafeDockCoords(int[]? gameRect, (double x, double y) dpiScale)
    {
        // Zero-collision GE2RB safe dock: Bottom-Center (completely clear of top-left Player HP/OP/ST bars)
        if (gameRect != null)
        {
            double gl = gameRect[0] / dpiScale.x;
            double gt = gameRect[1] / dpiScale.y;
            double gr = gameRect[2] / dpiScale.x;
            double gb = gameRect[3] / dpiScale.y;
            _anchorCenterX = (gl + gr) / 2.0;
            _anchorTop = Math.Max(gt + 120.0, gb - 124.0);
        }
        else
        {
            _anchorCenterX = SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2.0;
            _anchorTop = Math.Max(SystemParameters.WorkArea.Top + 120.0, SystemParameters.WorkArea.Bottom - 124.0);
        }
    }

    public async Task ResetToSafeDockAsync()
    {
        int[]? gameRect = null;
        try
        {
            var json = await Http.GetStringAsync($"{_bridgeBase}/api/window-geometry");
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
            // Fallback to primary work area bottom-center
        }

        ApplySafeDockCoords(gameRect, GetDpiScale());
        _hasAnchor = true;
        ApplyCenteredBounds(Width, Height);
        await SavePositionAsync();
    }

    private (double x, double y) GetDpiScale()
    {
        var src = PresentationSource.FromVisual(this);
        if (src?.CompositionTarget != null)
        {
            return (src.CompositionTarget.TransformToDevice.M11, src.CompositionTarget.TransformToDevice.M22);
        }
        return (1.0, 1.0);
    }

    private void ApplyCenteredBounds(double width, double height)
    {
        Width = Math.Clamp(width, 320, 960);
        Height = Math.Clamp(height, 88, 320);

        if (!_hasAnchor) return;

        double minL = SystemParameters.VirtualScreenLeft + 8;
        double maxL = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width - 8;
        double minT = SystemParameters.VirtualScreenTop + 4;
        double maxT = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height - 8;

        Left = Math.Clamp(_anchorCenterX - Width / 2.0, minL, Math.Max(minL, maxL));
        Top = Math.Clamp(_anchorTop, minT, Math.Max(minT, maxT));
    }

    private async Task InitializeWebViewAsync()
    {
        await HpWebView.EnsureCoreWebView2Async(_sharedEnv);
        HpWebView.DefaultBackgroundColor = System.Drawing.Color.Transparent;
        HpWebView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
        HpWebView.CoreWebView2.Settings.AreDevToolsEnabled = false;
        HpWebView.CoreWebView2.Settings.IsStatusBarEnabled = false;
        HpWebView.CoreWebView2.Settings.IsZoomControlEnabled = false;
        HpWebView.CoreWebView2.WebMessageReceived += CoreWebView2_WebMessageReceived;

        _webReady = true;
        long v = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        HpWebView.CoreWebView2.Navigate($"{_bridgeBase}/?mode=hpbar&v={v}");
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
                    if (_moveMode)
                    {
                        try
                        {
                            DragMove();
                            _anchorCenterX = Left + Width / 2.0;
                            _anchorTop = Top;
                            _hasAnchor = true;
                            _ = SavePositionAsync();
                        }
                        catch
                        {
                            // Ignore if mouse button already released
                        }
                    }
                    break;

                case "set-hpbar-move":
                    if (doc.RootElement.TryGetProperty("enabled", out var enProp))
                    {
                        SetMoveMode(enProp.GetBoolean());
                    }
                    break;

                case "hpbar-layout":
                    bool vis = doc.RootElement.TryGetProperty("visible", out var vProp) && vProp.GetBoolean();
                    bool mv = doc.RootElement.TryGetProperty("moveMode", out var mProp) && mProp.GetBoolean();
                    double w = doc.RootElement.TryGetProperty("width", out var wProp) ? wProp.GetDouble() : Width;
                    double h = doc.RootElement.TryGetProperty("height", out var hProp) ? hProp.GetDouble() : Height;

                    _wantsVisible = vis;
                    _moveMode = mv;
                    ApplyCenteredBounds(w, h);
                    RefreshVisibilityAndInteractivity();
                    break;
            }
        }
        catch
        {
            // Ignore malformed messages
        }
    }

    public void SetMoveMode(bool enabled)
    {
        _moveMode = enabled;
        if (enabled)
        {
            _wantsVisible = true;
        }
        RefreshVisibilityAndInteractivity();
    }

    public void SetParentHidden(bool hidden)
    {
        _parentHidden = hidden;
        RefreshVisibilityAndInteractivity();
    }

    public void EnsureTopmost()
    {
        if (_hwnd != IntPtr.Zero && !_parentHidden && (_wantsVisible || _moveMode))
        {
            SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private void RefreshVisibilityAndInteractivity()
    {
        bool showNow = !_parentHidden && (_wantsVisible || _moveMode);
        Opacity = showNow ? 1.0 : 0.0;
        ApplyWindowInteractivity(interactive: showNow && _moveMode);
        if (showNow)
        {
            EnsureTopmost();
        }
    }

    private void ApplyWindowInteractivity(bool interactive)
    {
        if (_hwnd == IntPtr.Zero) return;
        int style = GetWindowLong(_hwnd, GWL_EXSTYLE);
        if (interactive)
        {
            int next = (style | WS_EX_LAYERED | WS_EX_TOOLWINDOW) & ~(WS_EX_TRANSPARENT | WS_EX_NOACTIVATE);
            SetWindowLong(_hwnd, GWL_EXSTYLE, next);
        }
        else
        {
            int next = style | WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            SetWindowLong(_hwnd, GWL_EXSTYLE, next);
        }
    }

    private async Task SavePositionAsync()
    {
        try
        {
            var payload = JsonSerializer.Serialize(new
            {
                hpBarX = Math.Round(_anchorCenterX),
                hpBarY = Math.Round(_anchorTop),
            });
            using var content = new StringContent(payload, Encoding.UTF8, "application/json");
            await Http.PostAsync($"{_bridgeBase}/api/config", content);
        }
        catch
        {
            // Ignore
        }
    }

    private void HpBarWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_webReady && HpWebView.CoreWebView2 != null)
        {
            HpWebView.CoreWebView2.WebMessageReceived -= CoreWebView2_WebMessageReceived;
        }
    }
}
