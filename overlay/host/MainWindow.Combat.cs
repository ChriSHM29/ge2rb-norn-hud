using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// Combat panel: the meter and where to hit each target
public partial class MainWindow
{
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

    private void RenderPerimeterCombatBody(TelemetryState st, bool ghostText, bool isNarrow)
    {
        BodyScroll.Padding = new Thickness(8, 6, 8, 6);
        BodyStack.Children.Clear();
        // Its combat panel is only the meter; without it the header is all that is left
        BodyScroll.Visibility = st.DpsEnabled ? Visibility.Visible : Visibility.Collapsed;
        if (!st.DpsEnabled) return;
        BodyStack.Children.Add(BuildDpsSection(st, compact: true, isGhostStyle: false, ghostText, isNarrow));
    }

    private void RenderCombatBody(TelemetryState st, bool isGhostStyle, bool ghostText, bool isNarrow)
    {
        BodyScroll.Padding = isGhostStyle ? new Thickness(6, 2, 6, 4) : new Thickness(9, 7, 9, 7);
        BodyStack.Children.Clear();

        if (st.DpsEnabled)
        {
            BodyStack.Children.Add(BuildDpsSection(st, compact: true, isGhostStyle, ghostText, isNarrow));
        }

        if (st.DpsOnly) return;

        var b = st.Briefing;
        if (b == null) return;

        if (!isGhostStyle)
        {
            if (st.DpsEnabled) BodyStack.Children.Add(new Border
            {
                Height = 1,
                Background = NornPalette.Divider,
                Margin = new Thickness(0, 6, 0, 6),
            });

            // Sub-strip: Blade · Gun + defeated + Small toggle
            var subStrip = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 5) };
            if (!_clickThrough && (b.HiddenSmallCount > 0 || st.ShowSmallEnemies))
            {
                var smallBtn = SmallToggle(st, b, ghostText, new Thickness(5, 1.5, 5, 1.5));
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

    // Shared with the MISSION tab
    private Border SmallToggle(TelemetryState st, BriefingData b, bool ghostText, Thickness padding)
    {
        return NornPalette.MakeClickablePill(
            st.ShowSmallEnemies ? "All ON" : $"+{b.HiddenSmallCount} Small",
            st.ShowSmallEnemies ? NornPalette.Sky100 : NornPalette.Slate100,
            st.ShowSmallEnemies ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
            ghostText,
            () => _ = _client.PostConfigAsync(new { showSmallEnemies = !st.ShowSmallEnemies }),
            "Show or hide Small Aragami mobs",
            fontSize: NornType.Small,
            padding: padding);
    }
}
