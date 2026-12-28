using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NornOverlayHost;

// Builds: the best set for a play style with the gear in the storage, and what is worth crafting to improve it.
public partial class MainWindow
{
    private static readonly string[] BuildElements = { "Blaze", "Freeze", "Spark", "Divine" };

    private BuildResponse? _build;
    private string _buildId = "melee";
    private string? _buildBlade, _buildGun; // null follows the equipped weapon; "" means any
    private string _buildElement = "";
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
        {
            string level = skill.Goal != skill.Now ? $"{skill.Now} → {skill.Goal}" : $"{skill.Now}";
            var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 7), ToolTip = skill.Text };
            var line = new DockPanel();
            var value = PlannerText(level, NornPalette.White, ghostText, NornType.Small, true, true);
            DockPanel.SetDock(value, Dock.Right);
            line.Children.Add(value);
            line.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText));
            sp.Children.Add(line);
            sp.Children.Add(LevelBar(skill.Now, skill.Goal));
            BodyStack.Children.Add(sp);
        }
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
        var muted = NornPalette.Muted(ghostText);
        var card = new StackPanel();
        var head = new DockPanel();
        head.Children.Add(GearTile(part.Kind, part.Elements, 44, ghostText));
        var text = new StackPanel();
        var top = new DockPanel();
        if (corner == null && part.Equipped)
            corner = PlannerText("EQUIPPED", NornPalette.Emerald300, ghostText, NornType.Small, true, true);
        if (corner != null)
        {
            DockPanel.SetDock(corner, Dock.Right);
            top.Children.Add(corner);
        }
        top.Children.Add(PlannerText(slot.StartsWith("UNIT") ? slot : $"{slot} · {part.Kind}", muted, ghostText, NornType.Small, true));
        text.Children.Add(top);
        text.Children.Add(PlannerText(part.Name, NornPalette.White, ghostText, NornType.Title, true, wrap: true));
        text.Children.Add(FactChips(part.Rank, part.Place, part.PlaceTotal, part.Kind, part.Elements, ghostText));
        head.Children.Add(text);
        card.Children.Add(head);

        var chips = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        foreach (var help in part.Helps)
            chips.Children.Add(Chip($"{help.Name} {help.Level}", NornPalette.Emerald300, Color.FromRgb(52, 211, 153), ghostText));
        string key = $"{slot}{part.Id}";
        bool open = _openParts.Contains(key);
        if (part.Skills.Count > 0)
        {
            var more = NornPalette.MakeClickablePill(open ? "HIDE SKILLS" : part.Skills.Count == 1 ? "1 SKILL ▾" : $"{part.Skills.Count} SKILLS ▾", NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText), ghostText, () =>
                {
                    if (!_openParts.Remove(key)) _openParts.Add(key);
                    RenderAll();
                }, "Every skill of this part");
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
        return PortraitCard(sp, part.Image, part.Focus, ghostText, !canPlan ? null : () =>
        {
            _pickingCraft = false;
            BodyScroll.ScrollToTop();
            _ = _client.PostConfigAsync(new { prepTab = "planner", plannerTarget = part.Id });
        }, canPlan ? "Open it in the planner, with every mission that gives the materials" : null);
    }
}
