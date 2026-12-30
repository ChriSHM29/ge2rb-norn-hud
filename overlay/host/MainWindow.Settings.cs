using System.Diagnostics;
using System.IO;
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
        AddSection("Modules", "modules", "Turn each part of the overlay on or off");
        AddSection("Look", "look", "Style, opacity and size");
        AddSection("Window", "window", "Position, shortcut keys and when the overlay shows");

        SettingsRows.Children.Clear();
        SettingsButtonsWrap.Children.Clear();
        LookPanel.Visibility = _settingsSection == "look" ? Visibility.Visible : Visibility.Collapsed;
        KeysRow.Visibility = _settingsSection == "window" ? Visibility.Visible : Visibility.Collapsed;
        if (_settingsSection == "look") RenderLookSettings(st, ghostText);
        else if (_settingsSection == "window") RenderWindowSettings(st, ghostText);
        else RenderModuleSettings(st, ghostText);

        SettingsBack.Child = BuildButton("‹ Back", false, "Close the settings", ghostText, () =>
        {
            _settingsOpen = false;
            RenderAll();
        });
        if (HasNewVersion(st))
        {
            var update = BuildButton($"v{_update!.Version} available", true, $"You have {AppVersion}. Opens the new one's page on GitHub in your browser", ghostText, OpenUpdatePage);
            update.HorizontalAlignment = HorizontalAlignment.Right;
            SettingsVersion.Child = update;
        }
        else SettingsVersion.Child = new NornText
        {
            Text = $"NORN HUD {AppVersion}",
            FontSize = NornType.Small,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };

        void AddSection(string label, string id, string tip)
        {
            bool on = _settingsSection == id;
            var tab = BuildButton(label, on, tip, ghostText, () =>
            {
                _settingsSection = id;
                RenderAll();
            });
            tab.HorizontalAlignment = HorizontalAlignment.Stretch;
            ((NornText)tab.Child).HorizontalAlignment = HorizontalAlignment.Center;
            tab.Margin = new Thickness(id == "modules" ? 0 : 2, 0, id == "window" ? 0 : 2, 5);
            SettingsTabs.Children.Add(tab);
        }
    }

    private void RenderModuleSettings(TelemetryState st, bool ghostText)
    {
        AddSwitch("Boss HP bar", st.ShowHpBar, v => new { showHpBar = v }, ghostText,
            "Life, parts and ailments of the Aragami you fight");
        AddSwitch("Flash on enrage and ailments", st.CombatAlerts, v => new { combatAlerts = v }, ghostText,
            "", under: true, usable: st.ShowHpBar);
        AddSwitch("DPS meter", st.DpsEnabled, v => new { dpsEnabled = v, showDps = v }, ghostText,
            "Loads a small observer into the game to read the damage. Off stops it");
        AddSwitch("Only DPS in combat", st.DpsOnly, v => new { dpsOnly = v }, ghostText,
            "The combat panel hides the targets", under: true, usable: st.DpsEnabled);
        AddSwitch("Combat log", st.CombatLog, v => new { combatLog = v }, ghostText,
            "A text file for each hunt: every hit, what it took and why", under: true, usable: st.DpsEnabled);
        AddSwitch("Hunts", st.ShowHunts, v => new { showHunts = v }, ghostText,
            "Saves the damage of your hunts on this computer. Needs the DPS meter");
        AddSwitch("Next", st.ShowPlanner, v => new { showPlanner = v }, ghostText,
            "What to do now, your goals and where to farm them");
        AddSwitch("Notify crafts and goals", st.CraftAlerts, v => new { craftAlerts = v }, ghostText,
            "Message over the game when a craft is ready or you find a skill you marked", under: true, usable: st.ShowPlanner);
        AddSwitch("Builds", st.ShowBuilds, v => new { showBuilds = v }, ghostText,
            "Best set for each play style and what to do now");

        AddSettingsButton(st.Pinned ? "Unpin mission" : "Pin mission", st.Pinned, ghostText,
            () => _ = _client.PostConfigAsync(new { pinned = !st.Pinned }),
            "Keep this mission on screen even if you accept another one");
        if (st.CombatLog && Directory.Exists(st.CombatLogFolder))
            AddSettingsButton("Open combat logs", false, ghostText, () => Process.Start(new ProcessStartInfo(st.CombatLogFolder) { UseShellExecute = true }),
                "The folder with the text files of your last hunts");
        AddSettingsButton("Rescan mission", false, ghostText, () => _ = _client.RescanAsync(true),
            $"Read the mission again (Shift+{KeyFor("combat")})");
    }

    private void RenderLookSettings(TelemetryState st, bool ghostText)
    {
        StyleSwitcherPanel.Children.Clear();
        foreach (var (id, lbl, tip) in StyleOptions)
        {
            bool active = id == _activeStyle;
            var btn = BuildButton(Sentence(lbl), active, tip, ghostText, () => _ = _client.PostConfigAsync(new { uiStyle = id }));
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
            "Combat panel when a hunt starts, Prep when it ends");
        AddSwitch("Only over the game", st.OnlyOverGame, v => new { onlyOverGame = v }, ghostText,
            "Hides while another program is in front of the game");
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
        var b = BuildButton(label, on, tip, ghostText, click);
        SettingsButtonsWrap.Children.Add(b);
    }

    private void AddSwitch(string label, bool on, Func<bool, object> patch, bool ghostText, string about, bool under = false, bool usable = true) =>
        SettingsRows.Children.Add(MakeSwitch(label, on, patch, ghostText, about, under, usable));

    /// <summary>Name, what it does and its switch. <paramref name="under"/> marks an option of the one above it.</summary>
    private Border MakeSwitch(string label, bool on, Func<bool, object> patch, bool ghostText, string? about, bool under = false, bool usable = true)
    {
        var line = new DockPanel { LastChildFill = true };
        var knob = new Ellipse
        {
            Width = 14,
            Height = 14,
            Fill = on ? NornPalette.White : NornPalette.Slate300,
            HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(2),
        };
        var track = new Border
        {
            Width = 34,
            Height = 18,
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(10, 0, 0, 0),
            Background = NornPalette.Freeze(on ? Color.FromRgb(5, 150, 105) : Color.FromArgb(200, 51, 65, 85)),
            VerticalAlignment = VerticalAlignment.Center,
            Child = knob,
        };
        DockPanel.SetDock(track, Dock.Right);
        line.Children.Add(track);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(PlannerText(label, on ? NornPalette.White : NornPalette.Slate200, ghostText, NornType.Lead, !under, wrap: true));
        if (!string.IsNullOrEmpty(about)) text.Children.Add(PlannerText(about, NornPalette.Muted(ghostText), ghostText, wrap: true));
        line.Children.Add(text);

        var row = new Border
        {
            Background = Brushes.Transparent,
            Padding = new Thickness(under ? 14 : 0, 4, 0, 5),
            Opacity = usable ? 1 : 0.4,
            IsHitTestVisible = usable,
            Cursor = Cursors.Hand,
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
