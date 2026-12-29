using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Key skills of a build, by what is left to do: what changes, what is missing and what is already at Lv10.
public partial class MainWindow
{
    private void OpenSkill(int id)
    {
        _wantedSkills.Clear();
        _wantedSkills.Add(id);
        OpenPrepTab("skills");
    }

    private void RenderKeySkills(List<BuildSkill> skills, Func<BuildSkill, int> from, Func<BuildSkill, int> to, bool endGame, bool ghostText)
    {
        var changes = skills.Where(s => from(s) != to(s)).OrderBy(s => to(s) < from(s)).ToList();
        var same = skills.Where(s => from(s) == to(s)).ToList();
        var missing = same.Where(s => to(s) <= 0).ToList();
        var partly = same.Where(s => to(s) is > 0 and < 10).ToList();
        var full = same.Where(s => to(s) >= 10).ToList();
        string Of(int n) => $"{n} of {skills.Count} key skills";

        if (changes.Count > 0) AddPlannerTitle("WHAT CHANGES", endGame ? "now → end game" : "after crafting", ghostText);
        foreach (var skill in changes) BodyStack.Children.Add(BuildSkillLevel(skill, from(skill), to(skill), ghostText));

        if (missing.Count > 0) AddPlannerTitle("STILL MISSING", Of(missing.Count), ghostText);
        foreach (var skill in missing) BodyStack.Children.Add(BuildMissingSkill(skill, endGame, ghostText));

        if (partly.Count > 0) AddPlannerTitle("BELOW LV10", Of(partly.Count), ghostText);
        foreach (var skill in partly) BodyStack.Children.Add(BuildSkillLevel(skill, to(skill), to(skill), ghostText));

        if (full.Count == 0) return;
        AddPlannerTitle("AT LV10", Of(full.Count), ghostText);
        var chips = new WrapPanel();
        foreach (var skill in full)
            chips.Children.Add(Chip($"✓ {skill.Name}", NornPalette.Emerald300, Color.FromRgb(52, 211, 153), ghostText, skill.Text));
        BodyStack.Children.Add(chips);
    }

    // A skill the set lacks and how the end-game set gets it. A click opens that piece or the search
    private Border BuildMissingSkill(BuildSkill skill, bool endGame, bool ghostText)
    {
        var source = endGame ? null : skill.Source;
        bool plan = source?.Kind == "craft" && _state.ShowPlanner, search = !plan && _state.ShowSkills;
        string how = source?.Kind switch
        {
            "own" => $"On your {source.Name}, in the end-game set",
            "craft" => $"Comes with {source.Name}",
            "install" when source.Name == skill.Name => $"For the {source.Slot.ToLowerInvariant()}, from an Abandoned God Arc",
            "install" => $"Inside {source.Name}, for the {source.Slot.ToLowerInvariant()}, from an Abandoned God Arc",
            _ => endGame ? "This set does not reach it" : "The end-game set does not use it either",
        };
        string note = source?.Kind == "craft" ? source.Steps == 1 ? "1 CRAFT" : $"{source.Steps} CRAFTS" : source?.Kind == "install" ? "INSTALL" : search ? "FIND" : "";
        var row = new DockPanel();
        if (note != "")
        {
            var right = PlannerText(plan || search ? $"{note} ›" : note, NornPalette.Sky200, ghostText, NornType.Small, true, true);
            right.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
        }
        var text = new StackPanel();
        text.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText));
        text.Children.Add(PlannerText(how, NornPalette.Muted(ghostText), ghostText, NornType.Small, wrap: true));
        row.Children.Add(text);
        string tip = plan ? "Open its next craft in the planner" : search ? "See which God Arcs have it and where to get it" : "";
        int id = source?.Kind == "install" ? source.Id : skill.Id;
        return PlannerRow(row, ghostText, plan ? () => PlanCraft(source!.NextId, source.Id) : search ? () => OpenSkill(id) : null,
            tip == "" ? skill.Text : $"{skill.Text}\n{tip}");
    }
}
