using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// The ⚙ drawer: which parts are on, how they look and how the window behaves
public partial class MainWindow
{
    private static readonly string AppVersion =
        "v" + Assembly.GetExecutingAssembly().GetName().Version!.ToString(3) + (BridgeHost.HasPayload ? "" : " · dev");

    private string _settingsSection = "modules";

    private void RenderSettingsDrawer(TelemetryState st, bool ghostText)
    {
        SettingsDrawer.Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 205 : 100), 8, 11, 16));

        SettingsTabs.Children.Clear();
        AddSection("MODULES", "modules", "Turn each part of the overlay on or off");
        AddSection("LOOK", "look", "Style, opacity and size");
        AddSection("WINDOW", "window", "Position, shortcut keys and when the overlay shows");

        SettingsRows.Children.Clear();
        SettingsButtonsWrap.Children.Clear();
        LookPanel.Visibility = _settingsSection == "look" ? Visibility.Visible : Visibility.Collapsed;
        KeysRow.Visibility = _settingsSection == "window" ? Visibility.Visible : Visibility.Collapsed;
        if (_settingsSection == "look") RenderLookSettings(st, ghostText);
        else if (_settingsSection == "window") RenderWindowSettings(st, ghostText);
        else RenderModuleSettings(st, ghostText);

        SettingsBack.Child = NornPalette.MakeClickablePill("‹ Back", NornPalette.Sky200, NornPalette.SubtlePillBg(ghostText), ghostText,
            () =>
            {
                _settingsOpen = false;
                RenderAll();
            },
            "Close the settings", padding: new Thickness(8, 3, 8, 3));
        if (HasNewVersion(st))
        {
            var update = NornPalette.MakeClickablePill($"v{_update!.Version} available", NornPalette.Sky200, NornPalette.SubtlePillBg(ghostText),
                ghostText, OpenUpdatePage, $"You have {AppVersion}. Opens the new one's page on GitHub in your browser");
            update.HorizontalAlignment = HorizontalAlignment.Right;
            SettingsVersion.Child = update;
        }
        else SettingsVersion.Child = new NornText
        {
            Text = $"NORN HUD {AppVersion}",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Small,
            Foreground = NornPalette.Faint(ghostText),
            GhostOutline = ghostText,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        void AddSection(string label, string id, string tip)
        {
            bool on = _settingsSection == id;
            var tab = NornPalette.MakeClickablePill(
                label,
                on ? NornPalette.Sky200 : NornPalette.Muted(ghostText),
                on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () =>
                {
                    _settingsSection = id;
                    RenderAll();
                },
                tip,
                padding: new Thickness(2, 2.5, 2, 2.5));
            ((NornText)tab.Child).HorizontalAlignment = HorizontalAlignment.Center;
            tab.Margin = new Thickness(id == "modules" ? 0 : 2, 0, id == "window" ? 0 : 2, 5);
            SettingsTabs.Children.Add(tab);
        }
    }

    private void RenderModuleSettings(TelemetryState st, bool ghostText)
    {
        AddSwitch("Boss HP bar", st.ShowHpBar, v => new { showHpBar = v }, ghostText,
            "Life, parts and ailments of the Aragami you are fighting");
        AddSwitch("Flash on enrage and ailments", st.CombatAlerts, v => new { combatAlerts = v }, ghostText,
            "The bar flashes when the Aragami enrages or an ailment runs out", under: true, usable: st.ShowHpBar);
        AddSwitch("DPS meter", st.DpsEnabled, v => new { dpsEnabled = v, showDps = v }, ghostText,
            "While on, it loads a small observer into the game to read the damage. Off removes it");
        AddSwitch("Only DPS in combat", st.DpsOnly, v => new { dpsOnly = v }, ghostText,
            "The combat panel shows just the damage list, without the targets", under: true, usable: st.DpsEnabled);
        AddSwitch("Planner", st.ShowPlanner, v => new { showPlanner = v }, ghostText,
            "Tab to choose what to craft and where to farm it");
        AddSwitch("Notify crafts and goals", st.CraftAlerts, v => new { craftAlerts = v }, ghostText,
            "Message over the game once you can craft a goal or the last piece you opened, or find a skill you marked", under: true, usable: st.ShowPlanner);
        AddSwitch("Skills", st.ShowSkills, v => new { showSkills = v }, ghostText,
            "Tab to find which of your God Arcs have a skill");
        AddSwitch("Builds", st.ShowBuilds, v => new { showBuilds = v }, ghostText,
            "Tab with the best set for each play style");
        AddSwitch("Hunts", st.ShowHunts, v => new { showHunts = v }, ghostText,
            "Saves the damage of each hunt on this computer and compares it with your best. Needs the DPS meter");

        AddSettingsButton(st.Pinned ? "Unpin mission" : "Pin mission", st.Pinned, ghostText,
            () => _ = _client.PostConfigAsync(new { pinned = !st.Pinned }),
            "Keep this mission on screen even if you accept another one");
        AddSettingsButton("Rescan mission", false, ghostText, () => _ = _client.RescanAsync(true),
            $"Read the mission again (Shift+{KeyFor("combat")})");
    }

    private void RenderLookSettings(TelemetryState st, bool ghostText)
    {
        StyleSwitcherPanel.Children.Clear();
        foreach (var (id, lbl, tip) in StyleOptions)
        {
            bool active = id == _activeStyle;
            var btn = NornPalette.MakeClickablePill(
                lbl,
                active ? NornPalette.White : NornPalette.Slate300,
                active ? NornPalette.AccentFill : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => _ = _client.PostConfigAsync(new { uiStyle = id }),
                tip,
                padding: new Thickness(8, 3, 8, 3));
            btn.Margin = new Thickness(0, 0, 5, 0);
            StyleSwitcherPanel.Children.Add(btn);
        }

        _suppressUiEvents = true;
        if (Math.Abs(OpacitySlider.Value - st.Opacity) > 0.005)
            OpacitySlider.Value = Math.Clamp(st.Opacity, 0.0, 0.95);
        OpacityPctText.Text = $"{Math.Round(st.Opacity * 100)}%";
        if (!ScaleSlider.IsMouseCaptureWithin)
        {
            if (Math.Abs(ScaleSlider.Value - UiScale) > 0.005) ScaleSlider.Value = UiScale;
            ScalePctText.Text = $"{Math.Round(UiScale * 100)}%";
        }
        _suppressUiEvents = false;
    }

    private void RenderWindowSettings(TelemetryState st, bool ghostText)
    {
        AddSwitch("Change panel with the hunt", st.AutoCombatMode, v => new { autoCombatMode = v }, ghostText,
            "Goes to the Combat panel when a hunt starts and back to Prep when it ends");
        AddSwitch("Only over the game", st.OnlyOverGame, v => new { onlyOverGame = v }, ghostText,
            "Hide the overlay while another program is in front of the game");
        AddSwitch("Tell me about new versions", st.CheckUpdates, v => new { checkUpdates = v }, ghostText,
            "Asks GitHub once a day. It never downloads or installs anything");

        AddSettingsButton($"{(st.HpBarMoveMode ? "Done" : "Edit layout")} {KeyFor("edit")}", st.HpBarMoveMode, ghostText,
            ToggleEditMode, "Move and resize the panel and the Boss HP bar");
        AddSettingsButton($"Lock clicks {KeyFor("lock")}", _clickThrough, ghostText, ToggleClickThrough,
            $"Clicks go through to the game. {KeyFor("lock")} or the tray icon unlocks it");
        AddSettingsButton("Reset position", false, ghostText, () => _ = ResetPositionsToSafeDockAsync(),
            "Put the panel and the Boss HP bar back in their default places");
        AddSettingsButton("Welcome screen", false, ghostText, () =>
        {
            _settingsOpen = false;
            _welcomeOpen = true;
            RenderAll();
        }, "See the first screen again");
        RenderKeySettings(ghostText);
    }

    private void AddSettingsButton(string label, bool on, bool ghostText, Action click, string tip)
    {
        var b = NornPalette.MakeClickablePill(
            label,
            NornPalette.Sky200,
            on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
            ghostText, click, tip, padding: new Thickness(7, 3, 7, 3));
        b.Margin = new Thickness(0, 3, 5, 3);
        SettingsButtonsWrap.Children.Add(b);
    }

    private void AddSwitch(string label, bool on, Func<bool, object> patch, bool ghostText, string tip, bool under = false, bool usable = true) =>
        SettingsRows.Children.Add(MakeSwitch(label, on, patch, ghostText, tip, under, usable));

    /// <summary>One line with its switch. <paramref name="under"/> marks an option of the line above it.</summary>
    private Border MakeSwitch(string label, bool on, Func<bool, object> patch, bool ghostText, string? tip, bool under = false, bool usable = true)
    {
        var line = new DockPanel { LastChildFill = true };
        var knob = new Ellipse
        {
            Width = 10,
            Height = 10,
            Fill = on ? NornPalette.White : NornPalette.Slate300,
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(2),
        };
        var track = new Border
        {
            Width = 28,
            Height = 14,
            CornerRadius = new CornerRadius(7),
            Background = NornPalette.Freeze(on ? Color.FromRgb(5, 150, 105) : Color.FromArgb(200, 51, 65, 85)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = knob,
        };
        DockPanel.SetDock(track, Dock.Right);
        line.Children.Add(track);
        line.Children.Add(new NornText
        {
            Text = label,
            FontSize = under ? NornType.Small : NornType.Body,
            FontWeight = under ? FontWeights.Normal : FontWeights.SemiBold,
            Foreground = under || !on ? NornPalette.Muted(ghostText) : NornPalette.White,
            GhostOutline = ghostText,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var row = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(under ? 14 : 0, 3, 0, 3),
            Opacity = usable ? 1 : 0.4,
            IsHitTestVisible = usable,
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Child = line,
        };
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            _ = _client.PostConfigAsync(patch(!on));
        };
        return row;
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
        ScalePctText.Text = $"{Math.Round(e.NewValue * 100)}%";
        // Resizing during a drag would move the slider away from the cursor, so that waits for the release
        if (!ScaleSlider.IsMouseCaptureWithin) ApplyScale();
    }

    private void ScaleSlider_LostMouseCapture(object sender, MouseEventArgs e) => ApplyScale();

    private void ApplyScale()
    {
        double val = Math.Round(ScaleSlider.Value, 2);
        if (Math.Abs(val - UiScale) < 0.005) return;
        _state.UiScale = val;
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
}
