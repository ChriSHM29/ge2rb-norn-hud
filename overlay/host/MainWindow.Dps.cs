using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// DPS meter: slim bars in ghost, full rows in the other styles, one folded line in Prep
public partial class MainWindow
{
    private StackPanel BuildDpsSection(TelemetryState st, bool compact, bool isGhostStyle, bool ghostText, bool isNarrow)
    {
        var combat = st.Combat ?? new CombatDps();
        bool bareGhost = isGhostStyle && compact;
        double panelW = Width / st.Scale;
        double rowInnerW = Math.Max(160, panelW - 28);
        bool tight = rowInnerW < 300;
        // Prep is about the next fight, so there the meter stays folded to one line until it is clicked
        bool folded = !compact && !_prepDpsOpen;
        var root = new StackPanel();

        root.Children.Add(BuildDpsHeader(combat, st.ShowHunts ? st.LastHunt : null, compact, bareGhost, folded, rowInnerW, ghostText));
        if (folded) return root;

        var members = combat.Members ?? new List<DpsMember>();

        if (members.Count == 0)
        {
            root.Children.Add(BuildDpsEmpty(combat, compact ? NornType.Fine : NornType.Small, bareGhost, ghostText, isNarrow));
            return root;
        }

        long maxDmg = Math.Max(1, members.Max(m => m.TotalDamage));
        // Every row has its second line of numbers while the panel fits in the free strip of the game; if not, only yours
        int targets = st.DpsOnly || _activeStyle == "perimeter" ? 0 : st.Briefing?.Targets.Count ?? 0;
        double height = (isGhostStyle ? 65 : 107) + (combat.OtherDamage > 0 ? 18 : 0) + (combat.RestDamage > 0 ? 18 : 0) + members.Count * (isGhostStyle ? 42 : 46) + targets * (targets > MaxFullTargets ? 21 : 50);
        bool roomy = !compact || height * st.Scale <= FreeStrip();

        for (int idx = 0; idx < members.Count; idx++)
        {
            var m = members[idx];
            double barPct = combat.TotalDamage > 0 && m.Known ? Math.Max(0.04, (double)m.TotalDamage / maxDmg) : 0;
            root.Children.Add(bareGhost
                ? BuildGhostDpsRow(m, rowInnerW * barPct, roomy || m.IsLocal ? rowInnerW : 0, isNarrow)
                : BuildDpsRow(m, combat.Guest ? 0 : idx + 1, rowInnerW * barPct, detailed: !compact, tight, ghostText, isNarrow, roomy || m.IsLocal ? rowInnerW - 14 : 0));
        }
        AddOwnerlessDamage(root, combat.OtherDamage, combat.RestDamage, combat.TotalDamage, combat.Guest, roomy, ghostText);

        return root;
    }

    private DockPanel BuildDpsHeader(CombatDps combat, HuntResult? result, bool compact, bool bareGhost, bool folded, double rowInnerW, bool ghostText)
    {
        bool isLive = combat.Status == "active";
        bool isLastHunt = combat.IsLastHunt && combat.TotalDamage > 0;
        bool tight = rowInnerW < 300;
        double small = compact ? NornType.Fine : NornType.Small;
        var hdr = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, folded ? 0 : (bareGhost ? 3 : 5)) };
        if (!_clickThrough && !folded && (!bareGhost || _isHovering))
        {
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var subBg = NornPalette.SubtlePillBg(ghostText);

            var rstBtn = NornPalette.MakeClickablePill(
                "↺",
                NornPalette.Slate100,
                subBg,
                ghostText,
                () => _ = _client.ResetDpsAsync(),
                "Reset combat DPS parse",
                fontSize: small,
                padding: compact ? new Thickness(5, 1, 5, 1) : new Thickness(7, 4, 7, 4));
            btns.Children.Add(rstBtn);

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
            ToolTip = combat.TotalDamage == 0 ? null : combat.Guest
                ? "You are a guest: your game knows your damage and the total of the party. Only the game of the host knows the others"
                : "The game tells how much HP each hit takes",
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
                result?.Best == true ? "NEW BEST" : "LAST HUNT",
                result?.Best == true ? NornPalette.Emerald300 : NornPalette.Slate100,
                NornPalette.Freeze(Color.FromArgb(40, 255, 255, 255)),
                ghostText,
                fontSize: small,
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
                FontSize = small,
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
                FontSize = small,
                FontWeight = FontWeights.Bold,
                Foreground = NornPalette.White,
                GhostOutline = ghostText,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }
        if (isLastHunt && result?.VsBest is int versus)
        {
            left.Children.Add(new NornText
            {
                Text = $"{(versus < 0 ? "−" : "+")}{Math.Abs(versus)}%",
                FontFamily = NornPalette.FontMono,
                FontSize = small,
                Foreground = result.Best ? NornPalette.Emerald300 : NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = "Your DPS against your best in this mission. See the HUNTS tab",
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
                    FontSize = small,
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
                FontSize = small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
                Margin = new Thickness(6, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            var toggle = new Border
            {
                Background = Brushes.Transparent,
                MinHeight = 24,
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
        return hdr;
    }

    private static Border BuildDpsEmpty(CombatDps combat, double small, bool bareGhost, bool ghostText, bool isNarrow)
    {
        var emptyDock = new DockPanel { LastChildFill = true };
        if (!isNarrow)
        {
            var hint = new NornText
            {
                Text = "Hit an Aragami",
                FontFamily = NornPalette.FontMono,
                FontSize = small,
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
            FontSize = small,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
        });
        return new Border
        {
            Background = bareGhost ? Brushes.Transparent : NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 110 : 12), 0, 0, 0)),
            CornerRadius = new CornerRadius(4),
            Padding = bareGhost ? new Thickness(2, 1, 2, 2) : new Thickness(8, 5, 8, 5),
            Child = emptyDock,
        };
    }

    // What cannot be given to anybody. The rest of a guest is always there, as without it the total would not add up
    private static void AddOwnerlessDamage(Panel into, long poison, long rest, long total, bool guest, bool roomy, bool ghostText)
    {
        if (roomy && poison * 200 > total)
            into.Children.Add(BuildOwnerlessDamage("Poison", "Poison that did not come from a hit, so it only counts for the party", poison, total, ghostText));
        if (guest && rest > 0)
            into.Children.Add(BuildOwnerlessDamage("Rest of the party", "You are a guest, and only the game of the host knows who did it", rest, total, ghostText));
        else if (roomy && rest * 200 > total)
            into.Children.Add(BuildOwnerlessDamage("Unknown", "HP that the enemies lost without the game saying who took it", rest, total, ghostText));
    }

    private static DockPanel BuildOwnerlessDamage(string name, string tip, long damage, long total, bool ghostText)
    {
        var line = new DockPanel
        {
            Margin = new Thickness(0, 1, 0, 1),
            ToolTip = tip,
        };
        NornText Text(string text) => new()
        {
            Text = text, FontFamily = NornPalette.FontUi, FontSize = NornType.Fine, Foreground = NornPalette.Slate200, GhostOutline = ghostText,
        };
        var value = Text($"{NornPalette.FormatCompactNum(damage)} · {damage * 100.0 / Math.Max(1, total):0}%");
        DockPanel.SetDock(value, Dock.Right);
        line.Children.Add(value);
        line.Children.Add(Text(name));
        return line;
    }

    // What the last seconds and the hits look like, as much as fits in a line. The first ones matter the most
    private static NornText CombatNumbers(DpsMember m, double width, bool ghostText)
    {
        int gun = m.TotalDamage > 0 ? (int)Math.Round(m.GunDamage * 100.0 / m.TotalDamage) : 0;
        var parts = new List<string>();
        if (m.BurstDps >= 1) parts.Add($"now {NornPalette.FormatCompactNum(m.BurstDps)}/s");
        if (m.CritRatePct is { } crit) parts.Add($"crit {crit:0}%");
        if (m.PoisonDamage > 0) parts.Add($"poison {NornPalette.FormatCompactNum(m.PoisonDamage)}");
        parts.Add($"max {NornPalette.FormatCompactNum(m.MaxHit)}");
        parts.Add($"{m.Hits} hits");
        if (gun > 0 && m.WeaponKnown) parts.Add($"gun {gun}%");
        while (parts.Count > 1 && string.Join(" · ", parts).Length * 6.4 > width) parts.RemoveAt(parts.Count - 1);
        return new NornText
        {
            Text = string.Join(" · ", parts),
            FontFamily = NornPalette.FontUi,
            FontSize = NornType.Fine,
            Foreground = NornPalette.Slate200,
            GhostOutline = ghostText,
            Margin = new Thickness(0, 1, 0, 0),
        };
    }

    // Floating name and numbers over a 4px bar, without a box. detailWidth is 0 without the second line
    private static StackPanel BuildGhostDpsRow(DpsMember m, double barWidth, double detailWidth, bool isNarrow)
    {
        var gStack = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
        var line = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 2) };
        var nums = new StackPanel { Orientation = Orientation.Horizontal };
        nums.Children.Add(new NornText
        {
            Text = !m.Known ? "—" : isNarrow
                ? $"{Math.Round(m.Dps)}/s"
                : $"{NornPalette.FormatCompactNum(m.TotalDamage)} · {Math.Round(m.Dps)}/s",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Fine,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Slate100,
            GhostOutline = true,
        });
        if (!isNarrow && m.Known)
        {
            nums.Children.Add(new NornText
            {
                Text = $"  {m.SharePct:0}%",
                FontFamily = NornPalette.FontMono,
                FontSize = NornType.Fine,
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
            Width = barWidth,
            CornerRadius = new CornerRadius(2),
            Background = NornPalette.FromHex(m.Color),
        };
        gStack.Children.Add(track);
        if (detailWidth > 0 && m.Hits > 0 && m.Known) gStack.Children.Add(CombatNumbers(m, detailWidth, ghostText: true));
        return gStack;
    }

    // The share of damage fills the row behind the text, with a solid line under it
    private static Border BuildDpsRow(DpsMember m, int rank, double barWidth, bool detailed, bool tight, bool ghostText, bool isNarrow, double combatWidth = 0)
    {
        double small = detailed ? NornType.Small : NornType.Fine;
        var rowContainer = new Border
        {
            Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 115 : 14), 0, 0, 0)),
            CornerRadius = new CornerRadius(4),
            Margin = new Thickness(0, 0, 0, 3),
            ClipToBounds = true,
        };
        var rowGrid = new Grid();
        if (barWidth > 0)
        {
            var barGrad = new LinearGradientBrush(
                NornPalette.FromHex(m.Color, 82).Color,
                NornPalette.FromHex(m.Color, 22).Color,
                0);
            barGrad.Freeze();
            rowGrid.Children.Add(new Border
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = barWidth,
                Background = barGrad,
                BorderBrush = NornPalette.FromHex(m.Color, 205),
                BorderThickness = new Thickness(0, 0, 0, 2),
            });
        }

        var rowStack = new StackPanel { Margin = new Thickness(7, 3, 7, 4) };
        var topLine = new DockPanel { LastChildFill = true };

        var rightNums = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        rightNums.Children.Add(new NornText
        {
            Text = m.Known ? NornPalette.FormatCompactNum(m.TotalDamage) : "—",
            FontFamily = NornPalette.FontMono,
            FontSize = NornType.Body,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.White,
            GhostOutline = ghostText,
            Margin = new Thickness(0, 0, 6, 0),
        });
        rightNums.Children.Add(new NornText
        {
            Text = m.Known ? $"{Math.Round(m.Dps)}/s" : "",
            FontFamily = NornPalette.FontMono,
            FontSize = small,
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
                Text = m.Known ? $"{m.SharePct:0}%" : "",
                FontFamily = NornPalette.FontMono,
                FontSize = small,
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
            Text = rank > 0 ? rank.ToString(CultureInfo.InvariantCulture) : "", // a guest does not know who did more
            FontFamily = NornPalette.FontMono,
            FontSize = small,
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
                fontSize: small,
                padding: new Thickness(4, 0.5, 4, 0.5));
            you.Margin = new Thickness(5, 0, 0, 0);
            leftName.Children.Add(you);
        }
        topLine.Children.Add(leftName);
        rowStack.Children.Add(topLine);

        if (detailed && m.Hits > 0 && m.Known) rowStack.Children.Add(BuildDpsRowDetail(m, tight, ghostText, isNarrow));
        else if (combatWidth > 0 && m.Hits > 0 && m.Known) rowStack.Children.Add(CombatNumbers(m, combatWidth, ghostText));

        rowGrid.Children.Add(rowStack);
        rowContainer.Child = rowGrid;
        return rowContainer;
    }

    private static DockPanel BuildDpsRowDetail(DpsMember m, bool tight, bool ghostText, bool isNarrow)
    {
        int Pct(long damage) => m.TotalDamage > 0 ? (int)Math.Round(damage * 100.0 / m.TotalDamage) : 0;
        var sub = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 1, 0, 0) };
        if (!isNarrow)
        {
            var rSub = new NornText
            {
                Text = $"Max {NornPalette.FormatCompactNum(m.MaxHit)}" + (tight ? "" : $", {m.Hits} hits"),
                FontFamily = NornPalette.FontUi,
                FontSize = NornType.Small,
                Foreground = NornPalette.Muted(ghostText),
                GhostOutline = ghostText,
            };
            DockPanel.SetDock(rSub, Dock.Right);
            sub.Children.Add(rSub);
        }
        sub.Children.Add(new NornText
        {
            Text = string.Join(", ", new[]
            {
                m.WeaponKnown ? $"Blade {Pct(m.BladeDamage)}%, gun {Pct(m.GunDamage)}%" : "",
                m.PoisonDamage > 0 ? $"poison {Pct(m.PoisonDamage)}%" : "",
                m.CritRatePct is { } crit ? $"crit {crit:0}%" : "",
            }.Where(t => t != "")),
            FontFamily = NornPalette.FontUi,
            FontSize = NornType.Small,
            Foreground = NornPalette.Muted(ghostText),
            GhostOutline = ghostText,
        });
        return sub;
    }

    // Pinned DPS meter: the line stays at the foot of the panel and the list opens under it
    private void RenderPrepDps(TelemetryState st, bool ghostText, bool isNarrow)
    {
        PrepDpsBar.Visibility = st.DpsEnabled ? Visibility.Visible : Visibility.Collapsed;
        PrepDpsLine.Child = null;
        PrepDpsList.Child = null;
        if (!st.DpsEnabled) return;

        var section = BuildDpsSection(st, compact: false, isGhostStyle: false, ghostText, isNarrow);
        var line = section.Children[0];
        section.Children.RemoveAt(0);
        PrepDpsLine.Child = line;
        PrepDpsList.Child = section;
    }
}
