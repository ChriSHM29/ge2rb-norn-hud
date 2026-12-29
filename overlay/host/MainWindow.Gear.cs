using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// Prep line with the equipped gear, its override and the resisted element warning
public partial class MainWindow
{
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
        if (alerts != null && alerts.Count > 0 && st.Briefing?.Take == null) // otherwise "What to take" says it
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

    private void GearLineBorder_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _gearOverrideOpen = !_gearOverrideOpen;
        RenderAll();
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
}
