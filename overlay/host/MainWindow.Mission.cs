using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// MISSION tab: what to take from your gear and where to hit; two columns when the panel is wide
public partial class MainWindow
{
    private void RenderPrepBody(TelemetryState st, bool ghostText, bool isWide)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();

        var b = st.Briefing;
        if (b?.Mission is not { } m)
        {
            BodyStack.Children.Add(PlannerText("Connecting to NORN tactical database...", NornPalette.Slate200, ghostText, wrap: true));
            return;
        }

        if (st.Report is { } report) AddHuntReport(st, report, ghostText);
        int briefing = BodyStack.Children.Count;
        AddMissionHeader(b, m, ghostText);
        if (b.TotalTargets == 0)
        {
            BodyStack.Children.Add(PlannerText("Training or cutscene mission, with no Aragami to study.", NornPalette.Slate200, ghostText, wrap: true));
            return;
        }

        AddWhatToTake(st, b, ghostText);
        AddElements(b, ghostText);
        int split = BodyStack.Children.Count;
        AddWhereToHit(st, b, ghostText);
        if (isWide) SplitBody(briefing > 0 ? briefing : split); // with a report, that takes the first column
    }

    // Moves what comes after the split to a second column
    private void SplitBody(int split)
    {
        var all = BodyStack.Children.Cast<UIElement>().ToList();
        BodyStack.Children.Clear();
        var grid = new Grid();
        foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(14), new GridLength(1, GridUnitType.Star) })
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        StackPanel left = new(), right = new();
        for (int i = 0; i < all.Count; i++) (i < split ? left : right).Children.Add(all[i]);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        BodyStack.Children.Add(grid);
    }

    private void AddMissionHeader(BriefingData b, BriefingMission m, bool ghostText)
    {
        var title = PlannerText(m.Title, NornPalette.White, ghostText, NornType.Hero, true, wrap: true);
        title.FontFamily = NornPalette.FontDisplay;
        BodyStack.Children.Add(title);
        string rank = int.TryParse(m.RankLabel.TrimStart('R'), out int n) ? $"Rank {n}" : "";
        string phases = !m.IsSurvival || m.SurvivalTotal < 2 ? "" : m.SurvivalPhase > 0 ? $"phase {m.SurvivalPhase} of {m.SurvivalTotal}" : $"{m.SurvivalTotal} phases";
        string targets = b.TotalTargets == 0 ? "" : b.TotalTargets == 1 ? "1 target" : $"{b.TotalTargets} targets";
        BodyStack.Children.Add(PlannerText(string.Join(", ", new[] { $"{rank} {m.Category}".Trim(), phases, targets, m.Field }.Where(s => s != "")),
            NornPalette.Muted(ghostText), ghostText, wrap: true));
    }

    // "Variant Scythe" -> "scythe"
    private static string ShortClass(string cls) => cls switch
    {
        "Variant Scythe" => "scythe",
        "Charge Spear" => "spear",
        "Boost Hammer" => "hammer",
        _ => cls.ToLowerInvariant(),
    };

    private void AddWhatToTake(TelemetryState st, BriefingData b, bool ghostText)
    {
        var take = b.Take;
        AddBuildTitle("What to take", take != null ? "from your storage" : "", ghostText);
        if (take?.Blade is { } blade) AddTake(blade, st.Blade, take.Targets, false, ghostText);
        if (take?.Gun is { } gun) AddTake(gun, st.Gun, take.Targets, true, ghostText);
        if (take is { Immune.Count: > 0 })
            BodyStack.Children.Add(PlannerText($"Blades do nothing to {string.Join(" or ", take.Immune)}: use the gun", NornPalette.Rose200, ghostText, wrap: true));
        else if (take?.Blade == null && b.BestElements.FirstOrDefault() is { } best)
            BodyStack.Children.Add(BuildTake($"{best.Element} works best", "", best.Element, ElementFit(best.Weak, best.Resist, b.TotalTargets), false, "Load your save to see which of your weapons to take", ghostText));

        if (b.RecommendedArt is not { } art) return;
        bool open = _openParts.Contains("mission:art");
        StackPanel? details = null;
        if (open && art.Reason != "")
        {
            details = new StackPanel();
            details.Children.Add(PlannerText(art.Reason, NornPalette.Slate200, ghostText, wrap: true));
        }
        var row = BuildLine($"Blood Art: {art.Name}", art.Role, NornPalette.White, NornPalette.Muted(ghostText), details,
            art.Reason == "" ? null : () => ToggleOpen("mission:art"), "Why this one", ghostText);
        if (art.Unlock != "") ((StackPanel)row.Child).Children.Add(PlannerText(art.Unlock, NornPalette.Slate200, ghostText, wrap: true));
        BodyStack.Children.Add(row);
    }

    private static string ElementFit(int weak, int resist, int targets)
    {
        string who = targets == 1 ? weak > 0 ? "The target is weak to it" : "" : weak > 0 ? $"{weak} of {targets} are weak to it" : "";
        string not = resist == 0 ? "" : targets == 1 ? "The target resists it" : who == "" ? $"{resist} of {targets} resist it" : $"{resist} resist{(resist == 1 ? "s" : "")}";
        string fit = string.Join(", ", new[] { who, not }.Where(s => s != ""));
        return fit != "" ? fit : "No target is weak to it";
    }

    // The one that deals the most here, another nearly as good, and the one that is easy to take by mistake
    private void AddTake(TakePick pick, string cls, int targets, bool gun, bool ghostText)
    {
        string Value(TakeWeapon w) => w.Elements.Count > 0 ? $"{w.Attack}, {string.Join(" and ", w.Elements)}" : $"{w.Attack}{(w.Type == "" ? "" : $" {w.Type}")}";
        static int Change(TakeWeapon a, TakeWeapon b) => (int)Math.Round(100.0 * (a.Damage - b.Damage) / Math.Max(1, b.Damage));
        static string Gain(TakeWeapon a, TakeWeapon b) => Change(a, b) < 100 ? $"{Change(a, b)}% more damage here than your {b.Name}"
            : $"{(double)a.Damage / Math.Max(1, b.Damage):0.#} times the damage of your {b.Name} here";
        void Row(string title, TakeWeapon w, string why, bool clear) =>
            BodyStack.Children.Add(BuildTake(title, Value(w), w.Elements.FirstOrDefault() ?? "", why, clear, "", ghostText));

        var best = pick.Best;
        string fit = best.Elements.Count == 0 ? "" : !gun ? ElementFit(best.Weak, best.Resist, targets)
            : best.Weak > 0 ? $"Best with {string.Join(" and ", best.Elements)} bullets" : $"Use other bullets: no target is weak to {string.Join(" or ", best.Elements)}";
        string gain = pick.Worn is { } worn ? Gain(best, worn) : $"Your {ShortClass(cls)} with the most damage here";
        Row($"{(best.Equipped ? "Keep" : "Take")} {best.Name}", best, fit == "" ? gain : $"{gain}. {fit}", true);
        if (pick.Near is { } near)
            Row($"Or {near.Name}", near, Change(near, best) switch { 0 => "The same damage", > 0 and var more => $"{more}% more damage", var less => $"Only {-less}% less damage" }, false);
        if (pick.Trap is { } trap)
            Row($"Not {trap.Name}", trap, $"More attack, but {-Change(trap, best)}% less damage here", false);
    }

    // A click tells how it was chosen
    private Border BuildTake(string title, string value, string element, string why, bool clear, string note, bool ghostText)
    {
        string key = $"mission:take{title}";
        if (note == "" && _openParts.Contains(key))
            note = "Worked out with the damage formula and the defences of the game, hitting the two best parts of each main target. Skills are not counted.";
        var row = BuildPlace(title, value, why, new(), clear, () => ToggleOpen(key), "How it was chosen", ghostText);
        if (note != "") ((StackPanel)row.Child).Children.Add(PlannerText(note, NornPalette.Muted(ghostText), ghostText, wrap: true));
        var line = (DockPanel)((StackPanel)row.Child).Children[0];
        if (element != "") ((NornText)line.Children[0]).Foreground = NornPalette.ElementStyle(element).fg;
        ((NornText)line.Children[1]).FontWeight = FontWeights.Bold;
        ((NornText)((StackPanel)row.Child).Children[1]).Foreground = NornPalette.Slate200;
        return row;
    }

    // Elements to hit with and to guard from, and damage types
    private void AddElements(BriefingData b, bool ghostText)
    {
        string guard = b.Incoming.Count == 0 ? "physical attacks only" : $"guard against {b.Incoming[0].Element}";
        if (!AddFold("mission:elements", "Elements", guard, ghostText)) return;
        void Row(string label, IEnumerable<string> parts)
        {
            string text = string.Join(", ", parts);
            if (text != "") BodyStack.Children.Add(BuildPlace(label, "", text, new(), false, null, null, ghostText));
        }
        Row("Weak to", b.BestElements.Select(e => $"{e.Element} {e.Weak}{(e.Resist > 0 ? $" ({e.Resist} resist{(e.Resist == 1 ? "s" : "")})" : "")}"));
        Row("They attack with", b.Incoming.Select(e => $"{e.Element} {e.Count}"));
        Row("Damage that works", b.PhysicalTypes.Select(p => $"{p.Label} {p.Count}"));
        BodyStack.Children.Add(PlannerText($"Out of {b.TotalTargets} target{(b.TotalTargets == 1 ? "" : "s")}", NornPalette.Muted(ghostText), ghostText));
    }

    private void AddWhereToHit(TelemetryState st, BriefingData b, bool ghostText)
    {
        // The numbers depend on the weapons: this is also the way to look at others
        var title = BuildTitle("Where to hit", $"{ShortClass(st.Blade)}, then {ShortClass(st.Gun)} {(_gearOverrideOpen ? "▴" : "▾")}", ghostText);
        BodyStack.Children.Add(Clickable(new Border { Background = Brushes.Transparent, Child = title, ToolTip = "The numbers are for these weapons. Click to look at others" }, () =>
        {
            _gearOverrideOpen = !_gearOverrideOpen;
            BodyScroll.ScrollToTop();
            RenderAll();
        }));

        if (b.AllDefeatedInField)
        {
            BodyStack.Children.Add(PlannerText($"All targets defeated, {b.DefeatedCount} down", NornPalette.Emerald300, ghostText, bold: true));
            return;
        }
        // In the field every one alive matters
        AddList("targets", b.Targets, st.Field?.InField == true ? int.MaxValue : MaxPlaces, t => BuildPrepTarget(t, ghostText), ghostText);
        if (b.HiddenSmallCount == 0 && !st.ShowSmallEnemies) return;
        BodyStack.Children.Add(BuildButton(st.ShowSmallEnemies ? "Hide small ones" : $"+{b.HiddenSmallCount} small", false, "Show or hide small Aragami", ghostText,
            () => _ = _client.PostConfigAsync(new { showSmallEnemies = !st.ShowSmallEnemies })));
    }

    // Name and weaknesses, and the best part for the blade and the gun. A click shows the rest
    private Border BuildPrepTarget(BriefingTarget t, bool ghostText)
    {
        string key = $"mission:{t.Key}";
        bool open = _openParts.Contains(key);
        var sp = new StackPanel();
        var top = new DockPanel();
        var elements = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var w in t.Weaknesses.Take(3))
        {
            var (code, _, fg, _) = NornPalette.ElementStyle(w);
            var text = PlannerText(Width / UiScale >= 360 ? w : code, fg, ghostText);
            text.Margin = new Thickness(7, 0, 0, 0);
            elements.Children.Add(text);
        }
        elements.Children.Add(PlannerText(open ? " ▴" : " ▾", NornPalette.Muted(ghostText), ghostText));
        DockPanel.SetDock(elements, Dock.Right);
        top.Children.Add(elements);
        top.Children.Add(PlannerText(t.InstanceTag == "" ? t.Name : $"{t.Name} {t.InstanceTag}", NornPalette.White, ghostText, NornType.Lead, true, wrap: true));
        sp.Children.Add(top);

        int bestPct = BestPct(t);
        string Spot(HitSpot h) => h.DmgPct.HasValue ? $"{h.Part} {h.DmgPct}%" : h.Part;
        // The best place of all is the only gold one
        NornText Hit(HitSpot h) => PlannerText(Spot(h), h.DmgPct == bestPct ? NornPalette.CritGold : NornPalette.Slate200, ghostText, wrap: true);
        var hits = new DockPanel();
        if (t.GunHits.FirstOrDefault() is { } gun)
        {
            var right = Hit(gun);
            right.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(right, Dock.Right);
            hits.Children.Add(right);
        }
        hits.Children.Add(t.BladeHits.FirstOrDefault() is { } blade ? Hit(blade) : PlannerText(t.Note == "" ? "No data for this blade" : "", NornPalette.Muted(ghostText), ghostText, wrap: true));
        if (t.BladeHits.Count + t.GunHits.Count > 0 || t.Note == "") sp.Children.Add(hits); // the note already says there is no data
        // Enraged or broken: the numbers are not the usual ones
        if (t.AutoSwitched || t.Enraged)
            sp.Children.Add(PlannerText(t.StateUsed, t.Enraged ? NornPalette.Rose300 : NornPalette.Slate200, ghostText, bold: true));
        if (t.Note != "") sp.Children.Add(PlannerText(t.Note, NornPalette.Slate200, ghostText, wrap: true));

        if (open)
        {
            void Add(string label, IEnumerable<string> parts)
            {
                string text = string.Join(", ", parts);
                if (text != "") sp.Children.Add(PlannerText($"{label}: {text}", NornPalette.Slate200, ghostText, wrap: true));
            }
            string Full(HitSpot h) => $"{h.Part} {h.Type.ToLowerInvariant()}{(h.DmgPct.HasValue ? $" {h.DmgPct}%" : "")}";
            Add("Blade", t.BladeHits.Select(Full));
            Add("Gun", t.GunHits.Select(Full));
            Add("Avoid", t.BladeAvoid.Select(Spot));
            Add("Parts that break", t.Bonds);
            Add("Size", new[] { t.Size });
        }
        var row = PlannerRow(sp, ghostText, () => ToggleOpen(key), open ? null : "Every part, what to avoid and what breaks");
        row.Padding = new Thickness(9, 4, 9, 5);
        if (t.Enraged) row.Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 90 : 34), 244, 63, 94));
        return row;
    }
}
