using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NornOverlayHost;

// Builds: the best set for a play style with the gear in the storage, and what is worth crafting to improve it,
// and the end-game set: the best of the whole game and the way to each piece.
public partial class MainWindow
{
    private static readonly string[] BuildElements = { "Blaze", "Freeze", "Spark", "Divine" };

    private BuildResponse? _build;
    private string _buildId = "melee";
    private string? _buildBlade, _buildGun; // null follows the equipped weapon; "" means any
    private string _buildElement = "";
    private bool _buildFinal; // showing the end-game set
    private int _buildRequest;
    private readonly HashSet<string> _openParts = new(); // pieces and sections showing their details

    private async Task LoadBuildAsync()
    {
        int request = ++_buildRequest;
        var result = await _client.GetBuildAsync(_buildId, _buildBlade ?? "auto", _buildGun ?? "auto", _buildElement);
        if (request != _buildRequest) return;
        if (result == null)
        {
            // Keep what was shown. With nothing yet, the next redraw asks again
            if (_build == null) _buildRequest = 0;
            return;
        }
        _build = result;
        RenderAll();
    }

    private void RenderBuildsBody(bool ghostText)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();
        var r = _build;
        if (r == null)
        {
            // The overlay can start on this tab
            if (_buildRequest == 0) _ = LoadBuildAsync();
            BodyStack.Children.Add(PlannerText("Working out the best sets…", NornPalette.Muted(ghostText), ghostText));
            return;
        }
        RenderBuildHead(r, ghostText);
        if (_buildFinal && r.Final != null)
        {
            RenderFinalBuild(r, r.Final, ghostText);
            return;
        }
        if (r.Slots.Count == 0)
        {
            BodyStack.Children.Add(PlannerText("Load your save in the game to read your God Arcs.", NornPalette.Slate100, ghostText, wrap: true));
            return;
        }

        RenderBuildSteps(r, ghostText);

        int wear = r.Slots.Count(s => s.Now is { Equipped: false });
        AddBuildTitle("Your set", wear > 0 ? $"{wear} to equip" : "equipped", ghostText);
        foreach (var slot in r.Slots) BodyStack.Children.Add(BuildSetRow(slot, ghostText));

        int full = r.Skills.Count(s => s.Now >= 10);
        if (AddFold("keys", "Key skills", $"{full} of {r.Skills.Count} at Lv10", ghostText))
            RenderKeySkills(r.Skills, s => s.Now, s => s.Goal, false, ghostText);
        else BodyStack.Children.Add(ProgressBar(full, r.Skills.Count));
    }

    // One line says what the set is for. A click opens the styles and filters
    private void RenderBuildHead(BuildResponse r, bool ghostText)
    {
        bool open = _openParts.Contains("setup");
        string style = r.Builds.FirstOrDefault(b => b.Id == _buildId)?.Label ?? _buildId;
        string blade = _buildBlade ?? r.Blade, gun = _buildGun ?? r.Gun;
        var picked = new[] { Sentence(style), blade, gun, _buildElement }.Where(s => s != "");
        var setup = BuildButton($"{string.Join(" · ", picked)} {(open ? "▴" : "▾")}", open, "Play style, weapon types and element", ghostText, () => ToggleOpen("setup"));
        var views = new StackPanel { Orientation = Orientation.Horizontal };
        views.Children.Add(BuildButton("Now", !_buildFinal, "Best set from your storage and what to do next", ghostText, () => ShowFinal(false)));
        views.Children.Add(BuildButton("End game", _buildFinal, "Best set of the whole game and how far you are from it", ghostText, () => ShowFinal(true)));
        var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 2) };
        head.Children.Add(setup);
        head.Children.Add(views);
        BodyStack.Children.Add(head);
        if (!open) return;

        var styles = new UniformGrid { Columns = 3, Margin = new Thickness(0, 2, -4, 0) };
        foreach (var b in r.Builds)
            styles.Children.Add(IconButton(b.Id, b.Label, b.Id == _buildId, b.Text, ghostText, () => ChangeBuild(() =>
            {
                _buildId = b.Id;
                _openParts.Remove("setup");
                _ = _client.PostConfigAsync(new { buildStyle = b.Id });
            })));
        BodyStack.Children.Add(styles);
        var filters = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
        AddFilter(filters, $"{Any(blade, "Any blade")} ↻", "Next blade type", ghostText, () => _buildBlade = Next(BladeOptions, blade));
        AddFilter(filters, $"{Any(gun, "Any gun")} ↻", "Next gun type", ghostText, () => _buildGun = Next(GunOptions, gun));
        AddFilter(filters, $"{Any(_buildElement, "Any element")} ↻", "Next blade element", ghostText, () => _buildElement = Next(BuildElements, _buildElement));
        BodyStack.Children.Add(filters);

        static string Any(string? value, string any) => string.IsNullOrEmpty(value) ? any : value;
        static string Next(string[] options, string? current)
        {
            int i = Array.IndexOf(options, current) + 1;
            return i < options.Length ? options[i] : "";
        }
    }

    private static string Sentence(string label) => label.Length < 2 ? label : label[..1].ToUpperInvariant() + label[1..].ToLowerInvariant();

    private void ShowFinal(bool on)
    {
        _buildFinal = on;
        BodyScroll.ScrollToTop();
        RenderAll();
    }

    private void ToggleOpen(string key)
    {
        if (!_openParts.Remove(key)) _openParts.Add(key);
        RenderAll();
    }

    private const int MaxSteps = 3;

    // What to do with the set. The list is in Next, together with the goals and the hunts; here, how much of it there is
    private void RenderBuildSteps(BuildResponse r, bool ghostText)
    {
        if (!_state.ShowPlanner)
        {
            var steps = NextSteps(ghostText);
            AddBuildTitle("Do this now", steps.Count > 0 ? $"{steps.Count}, best first" : "", ghostText);
            if (steps.Count == 0) BodyStack.Children.Add(PlannerText("Nothing you own makes it better.", NornPalette.Slate200, ghostText, wrap: true));
            AddList("steps", steps, MaxSteps, s => s.Build(), ghostText);
            if (r.Installs.Count > 0) AddInGameHelp(ghostText);
        }
        else
        {
            var names = r.Installs.Select(i => i.Arc!.Name).Concat(SetCrafts(r, true).Select(s => s.Goal!.Name)).ToList();
            BodyStack.Children.Add(names.Count == 0
                ? PlannerText("Nothing you own makes it better.", NornPalette.Slate200, ghostText, wrap: true)
                : BuildPlace(names.Count == 1 ? "1 upgrade" : $"{names.Count} upgrades", "in Next ›", string.Join(", ", names.Take(2)) + (names.Count > 2 ? $" and {names.Count - 2} more" : ""),
                    new(), true, OpenNext, "What to do first, with your goals and the next hunt", ghostText));
        }
        var far = SetCrafts(r, false);
        if (far.Count == 0) return;
        AddBuildTitle("Worth crafting", "materials missing", ghostText);
        AddList("far", far, MaxSteps, s => BuildCraftStep(s, ghostText), ghostText);
    }

    // Pieces close to being crafted that improve the set
    private static List<BuildSlot> SetCrafts(BuildResponse r, bool ready) => r.Slots.Where(s => s.Goal?.Plan is { } plan && plan.Ready == ready).ToList();

    private void AddInGameHelp(bool ghostText)
    {
        var help = PlannerText(InGame, NornPalette.Muted(ghostText), ghostText, wrap: true);
        help.Margin = new Thickness(0, 0, 0, 5);
        BodyStack.Children.Add(help);
    }

    private Border BuildInstallStep(SkillInstall install, bool replaced, bool ghostText)
    {
        var arc = install.Arc!;
        var loses = install.Adds.Where(a => a.Level < 0).Select(a => $"{a.Name} −{-a.Level}").ToList();
        var adds = install.Adds.Where(a => a.Level > 0).ToList();
        string where = arc.Over == "" ? $"{arc.Piece}, free slot" : $"{arc.Piece}, over {arc.Over}";
        if (adds.Count > 1) where += $"\nAlso {string.Join(", ", adds.Skip(1).Select(a => $"{a.Name} +{a.Level}"))}";
        if (ArcWhere(arc) is { Length: > 0 } find) where += $"\n{find}";
        string gain = adds.Count == 0 ? "" : arc.Name == adds[0].Name ? $"+{adds[0].Level}" : $"{adds[0].Name} +{adds[0].Level}";
        string style = _build?.Builds.FirstOrDefault(b => b.Id == _build.Build)?.Label ?? "";
        string tip = $"For your {style} set: {string.Join(", ", install.Adds.Select(a => $"{a.Name} {a.Level:+0;−0}"))}\nYou have it on an Abandoned God Arc, Lv{arc.Level}"
            + (replaced ? "\nA craft for your set replaces this piece" : "") + (ArcClash(arc) == "" ? "" : $"\n{ClashTip}");
        return BuildStep("install", $"Install {arc.Name}", gain, where, true, () => OpenSkill(install.SkillId), tip, ghostText,
            loses.Count > 0 ? "Loses " + string.Join(", ", loses) : "", ArcClash(arc));
    }

    private Border BuildCraftStep(BuildSlot slot, bool ghostText)
    {
        var part = slot.Goal!;
        var plan = part.Plan!;
        string kind = slot.Slot.StartsWith("UNIT") ? "Unit" : part.Kind;
        return BuildStep("craft", $"Craft {part.Name}", part.Helps.FirstOrDefault() is { } gain ? $"{gain.Name} +{gain.Level}" : "",
            plan.Ready ? $"{kind} for your set, you have every material" : $"{kind}, materials {plan.DoneCount} of {plan.Materials.Count}", plan.Ready,
            _state.ShowPlanner ? () => PlanCraft(part.Id) : null, _state.ShowPlanner ? "See its materials and where to farm them" : null, ghostText);
    }

    // What to do, where, and what it gives. Green can be done right now
    private Border BuildStep(string icon, string title, string note, string where, bool ready, Action? open, string? tip, bool ghostText, string loses = "", string care = "")
    {
        var row = new DockPanel();
        row.Children.Add(new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 1, 9, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Background = ready ? NornPalette.Emerald300 : icon == "hunt" ? NornPalette.Sky200 : NornPalette.Slate300,
            Child = NornIcons.Make(icon, NornPalette.OutlineBlack, 13),
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var head = new DockPanel();
        if (note != "")
        {
            // It takes its own line when it would squeeze the name
            bool beside = title.Length + note.Length < Width / UiScale / 9;
            var right = PlannerText(note, ready ? NornPalette.Emerald300 : NornPalette.Slate200, ghostText);
            right.Margin = new Thickness(beside ? 8 : 0, 0, 0, 0);
            DockPanel.SetDock(right, beside ? Dock.Right : Dock.Bottom);
            head.Children.Add(right);
        }
        head.Children.Add(PlannerText(title, NornPalette.White, ghostText, NornType.Lead, true, wrap: true));
        text.Children.Add(head);
        text.Children.Add(PlannerText(where, NornPalette.Slate300, ghostText, wrap: true));
        if (loses != "") text.Children.Add(PlannerText(loses, NornPalette.Rose300, ghostText, wrap: true));
        if (care != "") text.Children.Add(PlannerText(care, NornPalette.CritGold, ghostText, wrap: true));
        row.Children.Add(text);
        var card = PlannerRow(row, ghostText, open, tip);
        card.CornerRadius = new CornerRadius(6);
        card.Padding = new Thickness(9, 7, 10, 8);
        card.Margin = new Thickness(0, 0, 0, 5);
        if (!ready) return card;
        card.BorderThickness = new Thickness(1);
        card.BorderBrush = NornPalette.Freeze(Color.FromArgb(90, 52, 211, 153));
        if (!ghostText) card.Background = NornPalette.Freeze(Color.FromArgb(26, 52, 211, 153));
        return card;
    }

    // Piece and slot in one line. A click shows what it adds, its skills and where it is in the game's list
    private Border BuildSetRow(BuildSlot slot, bool ghostText)
    {
        string kind = Sentence(slot.Slot);
        if (slot.Now is not { } part) return BuildLine("Nothing useful", kind, NornPalette.Muted(ghostText), NornPalette.Muted(ghostText), null, null, null, ghostText);
        string key = $"{slot.Slot}{part.Id}";
        return BuildLine(part.Name, part.Equipped ? kind : $"Equip · {kind}", NornPalette.White, part.Equipped ? NornPalette.Muted(ghostText) : NornPalette.Emerald300,
            _openParts.Contains(key) ? BuildPartDetails(part, ghostText) : null, () => ToggleOpen(key), "What it adds and its skills", ghostText);
    }

    private Border BuildLine(string name, string note, Brush nameColor, Brush noteColor, UIElement? details, Action? toggle, string? tip, bool ghostText)
    {
        var sp = new StackPanel();
        var line = new DockPanel { MinHeight = 18 };
        var right = PlannerText(note + (toggle == null ? "" : details != null ? " ▴" : " ▾"), noteColor, ghostText);
        right.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(right);
        line.Children.Add(PlannerText(name, nameColor, ghostText, NornType.Lead, wrap: true));
        sp.Children.Add(line);
        if (details != null) sp.Children.Add(details);
        var row = PlannerRow(sp, ghostText, toggle, details == null ? tip : null);
        row.Padding = new Thickness(9, 4, 9, 5);
        return row;
    }

    // Rank and place in the game's list, what it adds to the build and every skill
    private StackPanel BuildPartDetails(BuildPart part, bool ghostText)
    {
        var card = new StackPanel { Margin = new Thickness(0, 0, 0, 3) };
        card.Children.Add(FactChips(part.Rank, part.Place, part.PlaceTotal, part.Kind, part.Elements, ghostText));
        foreach (var skill in part.Skills)
        {
            card.Children.Add(BuildSkillLine(skill, ghostText));
            AddSkillContents(card, skill, 19, ghostText);
        }
        return card;
    }

    private void AddBuildTitle(string text, string note, bool ghostText) => BodyStack.Children.Add(BuildTitle(text, note, ghostText));

    private static DockPanel BuildTitle(string text, string note, bool ghostText)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 11, 0, 5) };
        var right = PlannerText(note, NornPalette.Muted(ghostText), ghostText);
        DockPanel.SetDock(right, Dock.Right);
        dp.Children.Add(right);
        dp.Children.Add(PlannerText(text, NornPalette.White, ghostText, NornType.Lead, true));
        return dp;
    }

    // Title that opens and closes what follows. Returns whether it is open
    private bool AddFold(string key, string text, string note, bool ghostText)
    {
        bool open = _openParts.Contains(key);
        var title = BuildTitle(text, $"{note} {(open ? "▴" : "▾")}", ghostText);
        title.Margin = new Thickness(0, 4, 0, 4);
        var row = Clickable(new Border { Background = Brushes.Transparent, Child = title, Margin = new Thickness(0, 6, 0, 0), ToolTip = open ? "Show less" : "Show the details" }, () => ToggleOpen(key));
        BodyStack.Children.Add(row);
        return open;
    }

    private static Border BuildButton(string text, bool on, string tip, bool ghostText, Action onClick)
    {
        var button = NornPalette.MakePill(text, on ? NornPalette.Sky200 : NornPalette.Slate200,
            on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText), ghostText,
            NornType.Body, FontWeights.SemiBold, NornPalette.FontUi, new Thickness(9, 4, 9, 5));
        button.Margin = new Thickness(0, 0, 4, 4);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.ToolTip = tip;
        return Clickable(button, onClick);
    }

    private void RenderFinalBuild(BuildResponse r, FinalBuild final, bool ghostText)
    {
        AddBuildTitle("End-game set", r.Synced ? $"{final.Owned} of {final.Total} yours" : "load your save to see your progress", ghostText);
        BodyStack.Children.Add(ProgressBar(final.Owned, final.Total));
        foreach (var slot in final.Slots) BodyStack.Children.Add(BuildFinalRow(slot, ghostText));
        if (_state.ShowPlanner)
        {
            var ids = final.Slots.Where(s => s.Part != null).Select(s => s.Part!.Id).Distinct().ToList();
            BodyStack.Children.Add(GoalButton("gear", ids, "Follows these pieces in Next and tells you when each craft is ready", ghostText));
        }

        var needed = final.Installs.Where(s => !s.Extra).ToList();
        if (needed.Count > 0)
        {
            AddBuildTitle("Skills to install", $"{needed.Count(s => s.Done)} of {needed.Count} done", ghostText);
            foreach (var skill in needed) BodyStack.Children.Add(BuildInstall(skill, ghostText));
            if (_state.ShowPlanner)
                BodyStack.Children.Add(GoalButton("skills", needed.Select(s => s.Id).ToList(),
                    "Tells you over the game when you find one of them on an Abandoned God Arc, and when your gear gets it", ghostText));
        }

        int full = r.Skills.Count(s => s.Now >= 10);
        if (AddFold("finalkeys", "Key skills", r.Slots.Count > 0 ? $"{full} of {r.Skills.Count} at Lv10" : $"{r.Skills.Count}", ghostText))
            RenderKeySkills(r.Skills, s => r.Slots.Count > 0 ? s.Now : s.Final, s => s.Final, true, ghostText);

        var extras = final.Installs.Where(s => s.Extra).ToList();
        if (extras.Count == 0 || !AddFold("extras", "Fill the free slots", $"{extras.Count} optional", ghostText)) return;
        foreach (var skill in extras) BodyStack.Children.Add(BuildInstall(skill, ghostText));
    }

    private Border GoalButton(string kind, List<int> ids, string tip, bool ghostText)
    {
        bool on = IsGoal(kind, ids);
        var button = BuildButton(on ? "✓ In your goals" : "Set as goal", on, on ? "Remove it from your goals" : tip, ghostText, () => MarkGoal(kind, ids, !on));
        button.Margin = new Thickness(0, 3, 0, 0);
        return button;
    }

    // What to install to complete the set. A compound skill takes one slot and gives all it contains
    private Border BuildInstall(SkillInstall skill, bool ghostText)
    {
        var sp = new StackPanel();
        var line = new DockPanel { MinHeight = 18 };
        var where = PlannerText(skill.Done ? "Done ✓" : Sentence(skill.Slot), skill.Done ? NornPalette.Emerald300 : NornPalette.Muted(ghostText), ghostText);
        where.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(where, Dock.Right);
        line.Children.Add(where);
        line.Children.Add(PlannerText(skill.Name, NornPalette.White, ghostText, NornType.Lead, wrap: true));
        sp.Children.Add(line);
        void Add(string text, Brush color) => sp.Children.Add(PlannerText(text, color, ghostText, wrap: true));
        if (skill.Contains.Count > 0) Add(string.Join(" + ", skill.Contains), NornPalette.Muted(ghostText));
        if (skill.Lowers.Count > 0) Add("Lowers " + string.Join(", ", skill.Lowers), NornPalette.Rose300);
        if (skill.Replaces != "") Add($"Over {skill.Replaces}", NornPalette.Slate300);
        if (skill.Arc is { } arc && !skill.Done)
        {
            Add(ArcText(arc, skill.Name) + (arc.Piece != "" ? $". Install it now: {ArcWhere(arc)}" : arc.UsedOn != "" ? "" : ". Keep it for this piece"), NornPalette.Emerald300);
            if (arc.UsedOn != "") Add(ArcClash(arc), NornPalette.CritGold);
        }
        string tip = $"Aim for Lv10{(skill.OnGear ? "" : ". Only Abandoned God Arcs have it")}\nSee which of your God Arcs have it{(skill.Arc is { UsedOn: not "" } ? $"\n{ClashTip}" : "")}";
        var row = PlannerRow(sp, ghostText, () => OpenSkill(skill.Id), $"{skill.Text}\n{tip}");
        row.Padding = new Thickness(9, 4, 9, 5);
        return row;
    }

    // One line per piece with how far it is; a click shows its next craft, line and skills
    private Border BuildFinalRow(FinalSlot slot, bool ghostText)
    {
        var muted = NornPalette.Muted(ghostText);
        if (slot.Part is not { } part) return BuildLine("Free, nothing adds to this build", Sentence(slot.Slot), muted, muted, null, null, null, ghostText);
        string key = $"final{slot.Slot}{part.Id}";
        int left = slot.Steps.Count;
        string note = left == 0 ? "yours ✓" : part.Plan?.Ready == true ? "ready to craft" : left == 1 ? "1 craft" : $"{left} crafts";
        return BuildLine(part.Name, $"{Sentence(slot.Slot)} · {note}", NornPalette.White, left == 0 || part.Plan?.Ready == true ? NornPalette.Emerald300 : NornPalette.Slate200,
            _openParts.Contains(key) ? BuildFinalDetails(slot, part, ghostText) : null, () => ToggleOpen(key),
            $"{(slot.Slot.StartsWith("UNIT") ? "Unit" : part.Kind)}. See its next craft and its skills", ghostText);
    }

    private StackPanel BuildFinalDetails(FinalSlot slot, BuildPart part, bool ghostText)
    {
        var sp = BuildPartDetails(part, ghostText);
        if (slot.Steps.Count == 0) return sp;
        if (part.Plan is { } plan)
        {
            var next = PlannerText($"Next craft: {slot.Steps[0].Name}, materials {plan.DoneCount} of {plan.Materials.Count}", NornPalette.Slate100, ghostText, wrap: true);
            next.Margin = new Thickness(0, 7, 0, 0);
            sp.Children.Add(next);
            sp.Children.Add(ProgressBar(plan.DoneCount, plan.Materials.Count));
            AddShortLine(sp, slot.Line, ghostText);
        }
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        if (_state.ShowPlanner)
            actions.Children.Add(BuildButton("See its craft ›", false, "Its next craft, with where to farm it", ghostText, () => PlanCraft(slot.Steps[0].Id, part.Id)));
        sp.Children.Add(actions);
        if (slot.Closer is not { } closer) return sp;
        string text = $"Closer: {closer.Name}, {closer.Steps} craft{(closer.Steps == 1 ? "" : "s")} from your {closer.From}";
        if (_state.ShowPlanner)
            actions.Children.Add(BuildButton($"{text} ›", false, "Almost as good for this build, and you already own its base", ghostText, () => PlanCraft(closer.NextId, closer.Id)));
        else sp.Children.Add(PlannerText(text, NornPalette.Slate200, ghostText, wrap: true));
        return sp;
    }

    private static StackPanel BuildSkillLevel(BuildSkill skill, int from, int to, bool ghostText, SkillArc? arc = null)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 7), ToolTip = skill.Text };
        var line = new DockPanel();
        var value = PlannerText(to != from ? $"{to - from:+0;−0} · {from} → {to}" : $"{from}",
            to > from ? NornPalette.Sky200 : to < from ? NornPalette.Rose300 : NornPalette.White, ghostText, NornType.Small, true, true);
        DockPanel.SetDock(value, Dock.Right);
        line.Children.Add(value);
        line.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText));
        sp.Children.Add(line);
        sp.Children.Add(LevelBar(from, to));
        if (arc == null) return sp;
        sp.Children.Add(PlannerText(ArcText(arc, skill.Name), NornPalette.Emerald300, ghostText, NornType.Small, true, wrap: true));
        sp.Children.Add(PlannerText($"{ArcPlace(arc)}. {ArcWhere(arc)}", NornPalette.Slate100, ghostText, NornType.Small, wrap: true));
        if (ArcClash(arc) is { Length: > 0 } clash) sp.Children.Add(PlannerText(clash, NornPalette.CritGold, ghostText, NornType.Small, wrap: true));
        return sp;
    }

    private void ChangeBuild(Action change)
    {
        change();
        BodyScroll.ScrollToTop();
        RenderAll();
        _ = LoadBuildAsync();
    }

    private void AddFilter(WrapPanel host, string text, string tip, bool ghostText, Action change) =>
        host.Children.Add(BuildButton(text, false, tip, ghostText, () => ChangeBuild(change)));
}
