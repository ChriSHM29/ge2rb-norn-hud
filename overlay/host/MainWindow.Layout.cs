using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// Where the panel sits and how big it is: docks per style, edit mode (F7) and the resize handles
public partial class MainWindow
{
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

    private void UpdateResizeThumbsHitTest()
    {
        bool canResize = !_clickThrough;
        LeftEdgeThumb.IsHitTestVisible = canResize;
        RightEdgeThumb.IsHitTestVisible = canResize;
        BottomEdgeThumb.IsHitTestVisible = canResize;
        BottomLeftCornerThumb.IsHitTestVisible = canResize;
        BottomRightCornerThumb.IsHitTestVisible = canResize;
    }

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
        EditBar.LayoutTransform = HudScaleTransform;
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
        AddBtn($"Done {KeyFor("edit")}", NornPalette.Emerald200, Color.FromArgb(70, 16, 185, 129), ToggleEditMode,
            $"Save and leave edit mode ({KeyFor("edit")})");
        AddBtn($"{_activeStyle.ToUpperInvariant()} ↻", NornPalette.Sky200, neutral, CycleStyle,
            "Next style; each one keeps its own position");
        AddBtn(st.Compact ? "COMBAT ⇄" : "PREP ⇄", NornPalette.Sky200, neutral,
            () => _ = _client.PostConfigAsync(new { compact = !st.Compact }),
            $"Switch between the Combat and Prep panels ({KeyFor("combat")})");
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
        if (deltaY > 0 && (SettingsDrawer.IsVisible ? SettingsScroll : BodyScroll).ScrollableHeight < 1)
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
}
