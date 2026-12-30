using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NornOverlayHost;

// Top and bottom lines of the panel in each style
public partial class MainWindow
{
    private (string label, SolidColorBrush dot, SolidColorBrush fg) GetStatusMeta(TelemetryState st)
    {
        if (_bridge.Down) return ("NO LINK", NornPalette.Rose500, NornPalette.Rose300);
        if (st.Pinned) return ("PINNED", NornPalette.Sky400, NornPalette.Sky200);
        if (st.DetectionSource == "memory")
            return (st.Field?.InField == true ? "FIELD" : "MEM", NornPalette.Emerald400, NornPalette.Emerald300);
        if (st.DetectionSource == "ocr")
            return ($"OCR {st.Confidence}%", NornPalette.Sky400, NornPalette.Sky300);
        if (st.GameRunning) return ("LINKED", NornPalette.Cyan300, NornPalette.Cyan300);
        return (_client.Connected ? "OFFLINE" : "PREVIEW", NornPalette.Slate400, NornPalette.Slate400);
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
            fontSize: NornType.Fine,
            padding: new Thickness(5, 1.5, 5, 1.5));
        stylePill.Margin = new Thickness(0, 0, 4, 0);
        GhostHoverLeft.Children.Add(stylePill);

        GhostHoverLeft.Children.Add(NornPalette.MakePill(
            $"↔ {Math.Round(Width)}px",
            NornPalette.Sky300,
            darkBg,
            ghostText: true,
            fontSize: NornType.Fine,
            padding: new Thickness(5, 1.5, 5, 1.5)));

        var hpBtn = NornPalette.MakeClickablePill(
            "EDIT",
            st.HpBarMoveMode ? NornPalette.Sky200 : NornPalette.Slate100,
            st.HpBarMoveMode ? NornPalette.Freeze(Color.FromArgb(170, 2, 132, 199)) : darkBg,
            ghostText: true,
            ToggleEditMode,
            $"Move & resize the panel and Boss HP Strip ({KeyFor("edit")})",
            fontSize: NornType.Fine,
            padding: new Thickness(5, 1.5, 5, 1.5));
        hpBtn.Margin = new Thickness(0, 0, 3, 0);
        GhostHoverRight.Children.Add(hpBtn);

        var lockBtn = NornPalette.MakeClickablePill(
            KeyFor("lock"),
            NornPalette.Sky200,
            darkBg,
            ghostText: true,
            ToggleClickThrough,
            $"Click-Through Lock ({KeyFor("lock")})",
            fontSize: NornType.Fine,
            padding: new Thickness(5, 1.5, 5, 1.5));
        lockBtn.Margin = new Thickness(0, 0, 3, 0);
        GhostHoverRight.Children.Add(lockBtn);

        GhostHoverRight.Children.Add(NornPalette.MakeClickablePill(
            KeyFor("combat"),
            NornPalette.White,
            darkBg,
            ghostText: true,
            () => _ = _client.PostConfigAsync(new { compact = false }),
            $"Expand to Prep Briefing ({KeyFor("combat")})",
            fontSize: NornType.Fine,
            padding: new Thickness(5, 1.5, 5, 1.5)));
        var minimize = MinimizeButton(darkBg, ghostText: true, new Thickness(5, 1.5, 5, 1.5), NornType.Fine);
        minimize.Margin = new Thickness(3, 0, 0, 0);
        GhostHoverRight.Children.Add(minimize);
    }

    private void RenderCombatHeader(TelemetryState st, bool ghostText, bool isNarrow)
    {
        HeaderBorder.Padding = new Thickness(8, 5, 8, 5);
        HeaderLeftContent.Children.Clear();
        HeaderRightButtons.Children.Clear();

        var (_, dotBrush, _) = GetStatusMeta(st);
        var mission = st.Briefing?.Mission;
        bool inField = st.Field?.InField == true;
        double panelW = Width / UiScale;
        bool showStyle = _activeStyle == "perimeter" ? !isNarrow : panelW >= 380;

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
            Text = _activeStyle == "perimeter" && st.DpsEnabled ? "DPS" : (mission?.Title ?? "NORN HUD"),
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Title,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            MaxWidth = Math.Clamp(panelW - (showStyle ? 222 : 184) + (isNarrow ? 35 : 0), 60, 185),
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
                FontSize = NornType.Fine,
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
                $"LOCK {KeyFor("lock")}",
                NornPalette.Sky200,
                NornPalette.Freeze(Color.FromArgb(75, 56, 189, 248)),
                ghostText,
                fontSize: NornType.Fine));
        }
        else
        {
            if (showStyle)
            {
                var stBtn = NornPalette.MakeClickablePill(
                    _activeStyle == "perimeter" ? "PERI" : "TACT",
                    NornPalette.Sky200,
                    NornPalette.SubtlePillBg(ghostText),
                    ghostText,
                    CycleStyle,
                    "Switch overlay style (Ghost / Tactical / Perimeter)",
                    fontSize: NornType.Fine,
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
                $"Move & resize the panel and Boss HP Strip ({KeyFor("edit")})",
                fontSize: NornType.Fine,
                padding: new Thickness(5, 1.5, 5, 1.5));
            mv.Margin = new Thickness(0, 0, 3, 0);
            HeaderRightButtons.Children.Add(mv);

            var lk = NornPalette.MakeClickablePill(
                KeyFor("lock"),
                NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText),
                ghostText,
                ToggleClickThrough,
                $"Click-Through Lock ({KeyFor("lock")})",
                fontSize: NornType.Fine,
                padding: new Thickness(5, 1.5, 5, 1.5));
            lk.Margin = new Thickness(0, 0, 3, 0);
            HeaderRightButtons.Children.Add(lk);

            HeaderRightButtons.Children.Add(NornPalette.MakeClickablePill(
                KeyFor("combat"),
                NornPalette.White,
                NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => _ = _client.PostConfigAsync(new { compact = false }),
                $"Expand to Prep HUD ({KeyFor("combat")})",
                fontSize: NornType.Fine,
                padding: new Thickness(5, 1.5, 5, 1.5)));
            var minimize = MinimizeButton(NornPalette.SubtlePillBg(ghostText), ghostText, new Thickness(5, 1.5, 5, 1.5), NornType.Fine);
            minimize.Margin = new Thickness(3, 0, 0, 0);
            HeaderRightButtons.Children.Add(minimize);
        }
    }

    private Border MinimizeButton(Brush background, bool ghostText, Thickness padding, double size = NornType.Small) => NornPalette.MakeClickablePill(
        "–", NornPalette.Slate200, background, ghostText, ToggleHide,
        $"Minimize to the taskbar ({KeyFor("hide")})", fontSize: size, padding: padding);

    private static readonly Thickness HeaderPad = new(7, 5, 7, 5);

    private void RenderPrepHeader(TelemetryState st, bool ghostText)
    {
        HeaderBorder.Padding = new Thickness(10, 6, 10, 6);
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
        if (Width / UiScale >= 345)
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

        if (Width / UiScale >= 425) // Narrower, the buttons on the right would cut it; ⚙ LOOK has it too
        {
            var quickStyle = NornPalette.MakeClickablePill(
                Sentence(_activeStyle),
                NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText),
                ghostText,
                CycleStyle,
                "Switch overlay style: Ghost / Tactical / Perimeter",
                fontSize: NornType.Small,
                padding: HeaderPad);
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
                BodyScroll.ScrollToTop();
                if (_searchOpen) Dispatcher.BeginInvoke(() =>
                {
                    SearchBox.Focus();
                    SearchBox.SelectAll();
                    _ = RefreshSearch(keepPlace: true);
                });
            },
            "Find gear, skills, materials, missions or Aragami, and look through your skills",
            fontSize: NornType.Body,
            padding: HeaderPad);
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
            "Settings: modules, look and window",
            fontSize: NornType.Body,
            padding: HeaderPad);
        gearBtn.Margin = new Thickness(0, 0, 4, 0);
        HeaderRightButtons.Children.Add(gearBtn);

        var miniBtn = NornPalette.MakeClickablePill(
            KeyFor("combat"),
            NornPalette.Slate100,
            btnBg,
            ghostText,
            () => _ = _client.PostConfigAsync(new { compact = true }),
            $"Switch to Combat Micro-HUD ({KeyFor("combat")})",
            fontSize: NornType.Small,
            padding: HeaderPad);
        miniBtn.Margin = new Thickness(0, 0, 4, 0);
        HeaderRightButtons.Children.Add(miniBtn);

        var minimize = MinimizeButton(btnBg, ghostText, HeaderPad);
        minimize.Margin = new Thickness(0, 0, 4, 0);
        HeaderRightButtons.Children.Add(minimize);

        HeaderRightButtons.Children.Add(NornPalette.MakeClickablePill(
            "✕",
            NornPalette.Slate200,
            btnBg,
            ghostText,
            Close,
            "Close NORN HUD",
            fontSize: NornType.Small,
            padding: HeaderPad));
    }

    // Only when there is something to do or to know; the keys are in ⚙ → Window and in the welcome screen
    private void RenderFooter(TelemetryState st, bool ghostText)
    {
        bool routine = st.DetectionSource == "memory" && !st.Pinned;
        string text = _keysTaken != "" ? $"{_keysTaken} used by another program. Choose other keys in ⚙ → Window"
            : _clickThrough ? $"Clicks go through to the game. {KeyFor("lock")} unlocks the overlay"
            : routine ? "" : st.StatusText;
        if (text == "") FooterBorder.Visibility = Visibility.Collapsed;
        FooterText.Child = PlannerText(text, _keysTaken != "" ? NornPalette.Rose300 : NornPalette.Slate200, ghostText, wrap: true);
    }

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
}
