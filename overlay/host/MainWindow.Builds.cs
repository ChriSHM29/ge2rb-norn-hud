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
    private readonly HashSet<string> _openParts = new(); // cards showing every skill

    private async Task LoadBuildAsync()
    {
        int request = ++_buildRequest;
        var result = await _client.GetBuildAsync(_buildId, _buildBlade ?? "auto", _buildGun ?? "auto", _buildElement);
        if (request != _buildRequest) return;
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
        var muted = NornPalette.Muted(ghostText);

        var styles = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, -4, 0) };
        foreach (var b in r.Builds)
            styles.Children.Add(IconButton(b.Id, b.Label, b.Id == _buildId, b.Text, ghostText, () => ChangeBuild(() => _buildId = b.Id)));
        BodyStack.Children.Add(styles);

        var about = PlannerText(r.Builds.FirstOrDefault(b => b.Id == r.Build)?.Text ?? "", NornPalette.Slate200, ghostText, wrap: true);
        about.Margin = new Thickness(0, 2, 0, 5);
        BodyStack.Children.Add(about);

        var filters = new WrapPanel();
        AddFilter(filters, $"{Any(_buildBlade ?? r.Blade, "Any blade")} ↻", "Next blade type", ghostText,
            () => _buildBlade = Next(BladeOptions, _buildBlade ?? r.Blade));
        AddFilter(filters, $"{Any(_buildGun ?? r.Gun, "Any gun")} ↻", "Next gun type", ghostText,
            () => _buildGun = Next(GunOptions, _buildGun ?? r.Gun));
        AddFilter(filters, $"{Any(_buildElement, "Any element")} ↻", "Next blade element", ghostText,
            () => _buildElement = Next(BuildElements, _buildElement));
        BodyStack.Children.Add(filters);
        var views = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        views.Children.Add(TogglePill("WITH WHAT I HAVE", !_buildFinal, "Best set from your storage and what to craft next", ghostText, () => ShowFinal(false)));
        views.Children.Add(TogglePill("END GAME", _buildFinal, "Best set of the whole game and how far you are from it", ghostText, () => ShowFinal(true)));
        BodyStack.Children.Add(views);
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

        AddPlannerTitle("WEAR NOW", "from your storage", ghostText);
        foreach (var slot in r.Slots)
        {
            if (slot.Now != null)
            {
                BodyStack.Children.Add(PortraitCard(BuildPartCard(slot.Slot, slot.Now, null, ghostText), slot.Now.Image, slot.Now.Focus, ghostText, null));
                continue;
            }
            var empty = new DockPanel();
            empty.Children.Add(GearTile(slot.Slot.StartsWith("UNIT") ? "Unit" : "material", new(), 30, ghostText));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(PlannerText(slot.Slot, muted, ghostText, NornType.Small, true, true));
            text.Children.Add(PlannerText("Nothing useful for this build", muted, ghostText, wrap: true));
            empty.Children.Add(text);
            BodyStack.Children.Add(PortraitCard(empty, "", new(), ghostText, null));
        }

        var goals = r.Slots.Where(s => s.Goal?.Plan != null).ToList();
        AddPlannerTitle("CRAFT NEXT", goals.Count > 0 ? "to improve it" : "", ghostText);
        if (goals.Count == 0)
            BodyStack.Children.Add(PlannerText("Nothing within your reach is clearly better.", muted, ghostText, wrap: true));
        foreach (var slot in goals) BodyStack.Children.Add(BuildCraftGoal(slot, ghostText));

        AddPlannerTitle("KEY SKILLS", goals.Count > 0 ? "now → after crafting" : "level", ghostText);
        foreach (var skill in r.Skills.Where(s => s.Now > 0 || s.Goal > 0))
            BodyStack.Children.Add(BuildSkillLevel(skill, skill.Now, skill.Goal, ghostText));
        var none = r.Skills.Where(s => s.Now <= 0 && s.Goal <= 0).Select(s => s.Name).ToList();
        if (none.Count > 0)
            BodyStack.Children.Add(PlannerText("Not covered: " + string.Join(", ", none), muted, ghostText, NornType.Small, wrap: true));

        static string Any(string? value, string any) => string.IsNullOrEmpty(value) ? any : value;
        static string Next(string[] options, string? current)
        {
            int i = Array.IndexOf(options, current) + 1;
            return i < options.Length ? options[i] : "";
        }
    }

    private void ShowFinal(bool on)
    {
        _buildFinal = on;
        BodyScroll.ScrollToTop();
        RenderAll();
    }

    private void RenderFinalBuild(BuildResponse r, FinalBuild final, bool ghostText)
    {
        var muted = NornPalette.Muted(ghostText);
        AddPlannerTitle("END-GAME SET", r.Synced ? $"{final.Owned}/{final.Total} yours" : "load your save to see your progress", ghostText);
        BodyStack.Children.Add(ProgressBar(final.Owned, final.Total));
        if (_state.ShowPlanner)
        {
            var ids = final.Slots.Where(s => s.Part != null).Select(s => s.Part!.Id).Distinct().ToList();
            var track = GoalPill("gear", ids, "Follows these pieces in the planner and tells you when each craft is ready", ghostText, "TRACK THIS SET");
            track.HorizontalAlignment = HorizontalAlignment.Left;
            track.Margin = new Thickness(0, 2, 0, 6);
            BodyStack.Children.Add(track);
        }
        foreach (var slot in final.Slots)
        {
            if (slot.Part != null) BodyStack.Children.Add(BuildFinalPart(slot, slot.Part, ghostText));
            else BodyStack.Children.Add(PlannerRow(PlannerText($"{slot.Slot}: free, nothing adds to this build", muted, ghostText, wrap: true), ghostText, null));
        }

        var needed = final.Installs.Where(s => !s.Extra).ToList();
        if (needed.Count > 0)
        {
            AddPlannerTitle("SKILLS TO INSTALL", "aim for Lv10", ghostText);
            if (_state.ShowPlanner)
            {
                var wanted = GoalPill("skills", needed.Select(s => s.Id).ToList(),
                    "Tells you over the game when your gear gets one of them. An Abandoned God Arc counts once you install it", ghostText, "TRACK THESE SKILLS");
                wanted.HorizontalAlignment = HorizontalAlignment.Left;
                wanted.Margin = new Thickness(0, 0, 0, 6);
                BodyStack.Children.Add(wanted);
            }
            foreach (var skill in needed) BodyStack.Children.Add(BuildInstall(skill, ghostText));
        }

        AddPlannerTitle("KEY SKILLS", r.Slots.Count > 0 ? "now → end game" : "end game", ghostText);
        foreach (var skill in r.Skills.Where(s => s.Final > 0))
            BodyStack.Children.Add(BuildSkillLevel(skill, r.Slots.Count > 0 ? skill.Now : skill.Final, skill.Final, ghostText));
        if (final.Missing.Count > 0)
            BodyStack.Children.Add(PlannerText($"Not reached: {string.Join(", ", final.Missing)}", muted, ghostText, NornType.Small, wrap: true));

        var extras = final.Installs.Where(s => s.Extra).ToList();
        if (extras.Count == 0) return;
        AddPlannerTitle("FILL THE FREE SLOTS", "optional", ghostText);
        foreach (var skill in extras) BodyStack.Children.Add(BuildInstall(skill, ghostText));
    }

    // What to install to complete the set. A compound skill takes one slot and gives all it contains
    private Border BuildInstall(SkillInstall skill, bool ghostText)
    {
        var sp = new StackPanel();
        var line = new DockPanel();
        var where = PlannerText(skill.Done ? "DONE ✓" : skill.Slot, skill.Done ? NornPalette.Emerald300 : NornPalette.Muted(ghostText),
            ghostText, NornType.Small, true, true);
        where.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(where, Dock.Right);
        line.Children.Add(where);
        line.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText, bold: true));
        sp.Children.Add(line);
        AddSkillContents(sp, new GearSkill { Contains = skill.Contains, Lowers = skill.Lowers }, 0, ghostText);
        sp.Children.Add(PlannerText((skill.Replaces == "" ? "Free slot" : $"Over {skill.Replaces}") + (skill.OnGear ? "" : " · only on Abandoned God Arcs"),
            NornPalette.Slate200, ghostText, NornType.Small, wrap: true));
        return PlannerRow(sp, ghostText, !_state.ShowSkills ? null : () =>
        {
            _wantedSkills.Clear();
            _wantedSkills.Add(skill.Id);
            OpenPrepTab("skills");
        }, _state.ShowSkills ? "See which of your God Arcs have it" : skill.Text);
    }

    private Border BuildFinalPart(FinalSlot slot, BuildPart part, bool ghostText)
    {
        bool mine = slot.Steps.Count == 0, canPlan = _state.ShowPlanner && !mine;
        var plan = part.Plan;
        string note = mine ? "YOURS ✓" : plan?.Ready == true ? "READY" : "";
        if (canPlan) note = note == "" ? "PLAN IT ›" : "READY ›";
        var corner = PlannerText(note, mine || plan?.Ready == true ? NornPalette.Emerald300 : NornPalette.Sky200, ghostText, NornType.Small, true, true);
        var sp = BuildPartCard(slot.Slot, part, corner, ghostText);
        if (!mine && plan != null)
        {
            bool last = slot.Steps.Count == 1;
            var next = PlannerText(last ? $"Last craft · materials {plan.DoneCount}/{plan.Materials.Count}"
                    : $"{slot.Steps.Count} crafts left · {(plan.Base == null ? "starts with a new" : "next")} {plan.Name} · materials {plan.DoneCount}/{plan.Materials.Count}",
                NornPalette.Slate200, ghostText, NornType.Small, true, wrap: true);
            next.Margin = new Thickness(0, 6, 0, 0);
            next.ToolTip = string.Join(" → ", slot.Steps.Select(s => s.Name));
            sp.Children.Add(next);
            sp.Children.Add(ProgressBar(plan.DoneCount, plan.Materials.Count));
        }
        if (slot.Closer is { } closer)
        {
            string text = $"Closer: {closer.Name}, {closer.Steps} craft{(closer.Steps == 1 ? "" : "s")} from your {closer.From}";
            var row = PlannerRow(PlannerText(text, NornPalette.Sky200, ghostText, NornType.Small, true, wrap: true), ghostText,
                _state.ShowPlanner ? () => PlanCraft(closer.NextId) : null, "Almost as good for this build, and you already own its base");
            row.Margin = new Thickness(0, 5, 0, 0);
            sp.Children.Add(row);
        }
        return PortraitCard(sp, part.Image, part.Focus, ghostText, canPlan ? () => PlanCraft(slot.Steps[0].Id) : null,
            canPlan ? "Open the next craft in the planner, with where to farm it" : null);
    }

    private static StackPanel BuildSkillLevel(BuildSkill skill, int from, int to, bool ghostText)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 7), ToolTip = skill.Text };
        var line = new DockPanel();
        var value = PlannerText(to != from ? $"{from} → {to}" : $"{from}", NornPalette.White, ghostText, NornType.Small, true, true);
        DockPanel.SetDock(value, Dock.Right);
        line.Children.Add(value);
        line.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText));
        sp.Children.Add(line);
        sp.Children.Add(LevelBar(from, to));
        return sp;
    }

    private void ChangeBuild(Action change)
    {
        change();
        BodyScroll.ScrollToTop();
        RenderAll();
        _ = LoadBuildAsync();
    }

    private void AddFilter(WrapPanel host, string text, string tip, bool ghostText, Action change)
    {
        var pill = NornPalette.MakeClickablePill(text, NornPalette.Sky200, NornPalette.SubtlePillBg(ghostText), ghostText,
            () => ChangeBuild(change), tip);
        pill.Margin = new Thickness(0, 0, 4, 3);
        host.Children.Add(pill);
    }

    // Icon, name and what the part adds to the build; the rest of its skills open on click
    private StackPanel BuildPartCard(string slot, BuildPart part, UIElement? corner, bool ghostText)
    {
        var card = new StackPanel();
        if (corner == null && part.Equipped)
            corner = PlannerText("EQUIPPED", NornPalette.Emerald300, ghostText, NornType.Small, true, true);
        card.Children.Add(GearHead(part.Kind, slot.StartsWith("UNIT") ? slot : $"{slot} · {part.Kind}", part.Name,
            part.Rank, part.Place, part.PlaceTotal, part.Elements, corner, ghostText));

        var chips = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        foreach (var help in part.Helps)
            chips.Children.Add(Chip($"{help.Name} {help.Level}", NornPalette.Emerald300, Color.FromRgb(52, 211, 153), ghostText));
        string key = $"{slot}{part.Id}";
        bool open = _openParts.Contains(key);
        if (part.Skills.Count > 0)
        {
            int inside = part.Skills.Sum(s => Math.Max(1, s.Contains.Count)); // a compound skill takes one slot
            var more = NornPalette.MakeClickablePill(open ? "HIDE SKILLS" : inside == 1 ? "1 SKILL ▾" : $"{inside} SKILLS ▾", NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText), ghostText, () =>
                {
                    if (!_openParts.Remove(key)) _openParts.Add(key);
                    RenderAll();
                }, $"Every skill of this part, in {part.Skills.Count} slot{(part.Skills.Count == 1 ? "" : "s")}");
            more.Margin = new Thickness(0, 3, 0, 0);
            chips.Children.Add(more);
        }
        card.Children.Add(chips);
        if (!open) return card;
        foreach (var skill in part.Skills)
        {
            card.Children.Add(BuildSkillLine(skill, ghostText));
            AddSkillContents(card, skill, 19, ghostText);
        }
        return card;
    }

    private Border BuildCraftGoal(BuildSlot slot, bool ghostText)
    {
        var part = slot.Goal!;
        var plan = part.Plan!;
        var muted = NornPalette.Muted(ghostText);
        bool canPlan = _state.ShowPlanner;
        var open = PlannerText(!canPlan ? (plan.Ready ? "READY" : "") : plan.Ready ? "READY ›" : "PLAN IT ›", plan.Ready ? NornPalette.Emerald300 : NornPalette.Sky200, ghostText,
            NornType.Small, true, true);
        var sp = BuildPartCard(slot.Slot, part, open, ghostText);

        var title = PlannerText($"Materials {plan.DoneCount}/{plan.Materials.Count}", NornPalette.Slate200, ghostText, NornType.Small, true);
        title.Margin = new Thickness(0, 7, 0, 0);
        sp.Children.Add(title);
        sp.Children.Add(ProgressBar(plan.DoneCount, plan.Materials.Count));
        if (plan.Base != null) sp.Children.Add(BuildCheckLine(plan.Base.Name, "BASE", plan.Base.Owned, false, ghostText));
        foreach (var mat in plan.Materials.Where(m => !m.Done))
        {
            var drop = plan.Missions.FirstOrDefault(m => m.Gives.Any(g => g.Name == mat.Name));
            string? where = drop != null
                ? $"{drop.RankLabel} {drop.Name} · {drop.Gives.First(g => g.Name == mat.Name).Rate}%"
                : mat.Other.FirstOrDefault();
            sp.Children.Add(BuildMaterial(mat, where == null ? new() : new() { where }, 26, ghostText));
        }
        var have = plan.Materials.Where(m => m.Done).Select(m => m.Name).ToList();
        if (have.Count > 0)
        {
            var done = PlannerText("✓ " + string.Join(", ", have), muted, ghostText, NornType.Small, wrap: true);
            done.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(done);
        }
        return PortraitCard(sp, part.Image, part.Focus, ghostText, !canPlan ? null : () => PlanCraft(part.Id), canPlan ? "Open it in the planner, with every mission that gives the materials" : null);
    }
}
