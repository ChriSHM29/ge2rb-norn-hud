using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Builds: the best set for a play style with the gear in the storage, and what is worth crafting to improve it.
public partial class MainWindow
{
    private static readonly string[] BuildElements = { "Blaze", "Freeze", "Spark", "Divine" };

    private BuildResponse? _build;
    private string _buildId = "melee";
    private string? _buildBlade, _buildGun; // null: start from the weapons in use; "" means any
    private string _buildElement = "";
    private int _buildRequest;

    private async Task LoadBuildAsync()
    {
        int request = ++_buildRequest;
        _buildBlade ??= _state.Blade;
        _buildGun ??= _state.Gun;
        var result = await _client.GetBuildAsync(_buildId, _buildBlade, _buildGun, _buildElement);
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

        var styles = new WrapPanel();
        foreach (var b in r.Builds)
            AddBuildPill(styles, b.Label, b.Id == _buildId, b.Text, ghostText, () => _buildId = b.Id);
        BodyStack.Children.Add(styles);
        var filters = new WrapPanel();
        AddBuildPill(filters, $"{Any(_buildBlade, "Any blade")} ↻", false, "Next blade type", ghostText,
            () => _buildBlade = Next(BladeOptions, _buildBlade));
        AddBuildPill(filters, $"{Any(_buildGun, "Any gun")} ↻", false, "Next gun type", ghostText,
            () => _buildGun = Next(GunOptions, _buildGun));
        AddBuildPill(filters, $"{Any(_buildElement, "Any element")} ↻", false, "Next blade element", ghostText,
            () => _buildElement = Next(BuildElements, _buildElement));
        BodyStack.Children.Add(filters);

        var about = PlannerText(r.Builds.FirstOrDefault(b => b.Id == r.Build)?.Text ?? "", muted, ghostText, wrap: true);
        about.Margin = new Thickness(0, 2, 0, 0);
        BodyStack.Children.Add(about);
        if (r.Slots.Count == 0)
        {
            BodyStack.Children.Add(PlannerText("Load your save in the game to read your God Arcs.", NornPalette.Slate100, ghostText, wrap: true));
            return;
        }

        AddPlannerTitle("WEAR NOW", "from your storage", ghostText);
        foreach (var slot in r.Slots)
        {
            var sp = new StackPanel();
            sp.Children.Add(PlannerText(slot.Slot, muted, ghostText, NornType.Small, true, true));
            if (slot.Now == null)
                sp.Children.Add(PlannerText("Nothing useful for this build", muted, ghostText, wrap: true));
            else
                AddBuildPart(sp, slot.Now, ghostText);
            BodyStack.Children.Add(PlannerRow(sp, ghostText, null));
        }

        var goals = r.Slots.Where(s => s.Goal?.Plan != null).ToList();
        AddPlannerTitle("CRAFT NEXT", goals.Count > 0 ? "to improve it" : "", ghostText);
        if (goals.Count == 0)
            BodyStack.Children.Add(PlannerText("Nothing within your reach is clearly better.", muted, ghostText, wrap: true));
        foreach (var slot in goals) BodyStack.Children.Add(BuildCraftGoal(slot, ghostText));

        AddPlannerTitle("KEY SKILLS", goals.Count > 0 ? "now → after" : "level", ghostText);
        foreach (var skill in r.Skills.Where(s => s.Now > 0 || s.Goal > 0))
        {
            string level = skill.Goal != skill.Now ? $"{skill.Now} → {skill.Goal}" : $"{skill.Now}";
            var line = BuildCheckLine(skill.Name, level, skill.Now >= 10, false, ghostText);
            ((NornText)line.Children[^1]).Foreground = NornPalette.Slate100;
            line.Margin = new Thickness(0, 1, 0, 1);
            line.ToolTip = skill.Text;
            BodyStack.Children.Add(line);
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

    private void AddBuildPill(WrapPanel host, string text, bool on, string tip, bool ghostText, Action change)
    {
        var pill = NornPalette.MakeClickablePill(text,
            on ? NornPalette.Sky200 : NornPalette.Slate200,
            on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
            ghostText,
            () =>
            {
                change();
                BodyScroll.ScrollToTop();
                RenderAll();
                _ = LoadBuildAsync();
            }, tip);
        pill.Margin = new Thickness(0, 0, 4, 3);
        host.Children.Add(pill);
    }

    private void AddBuildPart(StackPanel host, BuildPart part, bool ghostText)
    {
        host.Children.Add(PlannerText(part.Name, NornPalette.White, ghostText, bold: true));
        AddLocation(host, part.Kind, part.Rank, part.Place, part.PlaceTotal, part.Equipped, part.Elements, 0, ghostText);
        foreach (var skill in part.Skills)
        {
            host.Children.Add(BuildSkillLine(skill, ghostText));
            if (skill.Match) AddSkillContents(host, skill, 19, ghostText);
        }
    }

    private Border BuildCraftGoal(BuildSlot slot, bool ghostText)
    {
        var part = slot.Goal!;
        var plan = part.Plan!;
        var sp = new StackPanel();
        var head = new DockPanel();
        var open = PlannerText(plan.Ready ? "READY ›" : "PLAN IT ›", plan.Ready ? NornPalette.Emerald300 : NornPalette.Sky200, ghostText,
            NornType.Small, true, true);
        DockPanel.SetDock(open, Dock.Right);
        head.Children.Add(open);
        head.Children.Add(PlannerText(slot.Slot, NornPalette.Muted(ghostText), ghostText, NornType.Small, true, true));
        sp.Children.Add(head);
        AddBuildPart(sp, part, ghostText);

        var title = PlannerText($"Materials {plan.DoneCount}/{plan.Materials.Count}", NornPalette.Slate200, ghostText, NornType.Small, true);
        title.Margin = new Thickness(0, 5, 0, 1);
        sp.Children.Add(title);
        if (plan.Base != null) sp.Children.Add(BuildCheckLine(plan.Base.Name, "BASE", plan.Base.Owned, false, ghostText));
        foreach (var mat in plan.Materials.OrderBy(m => m.Done))
        {
            sp.Children.Add(BuildCheckLine(mat.Name, $"{mat.Have}/{mat.Need}", mat.Done, false, ghostText));
            var drop = mat.Done ? null : plan.Missions.FirstOrDefault(m => m.Gives.Any(g => g.Name == mat.Name));
            string? where = drop != null
                ? $"{drop.RankLabel} {drop.Name} · {drop.Gives.First(g => g.Name == mat.Name).Rate}%"
                : mat.Other.FirstOrDefault();
            if (where == null) continue;
            var line = PlannerText(where, NornPalette.Muted(ghostText), ghostText, NornType.Small, wrap: true);
            line.Margin = new Thickness(19, 0, 0, 2);
            sp.Children.Add(line);
        }
        return PlannerRow(sp, ghostText, () =>
        {
            _pickingCraft = false;
            BodyScroll.ScrollToTop();
            _ = _client.PostConfigAsync(new { prepTab = "planner", plannerTarget = part.Id });
        }, "Open it in the planner, with every mission that gives the materials");
    }
}
