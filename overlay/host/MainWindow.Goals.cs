using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Goals: gear and skills the player marked. The planner opens on this list, one line each.
public partial class MainWindow
{
    private bool _planOpen; // the planner shows one piece instead of the list

    // "final" is the piece it leads to, so the planner can show the whole line
    private void PlanCraft(int id, int? final = null)
    {
        (_planOpen, _pickingCraft) = (true, false);
        BodyScroll.ScrollToTop();
        _ = _client.PostConfigAsync(new { prepTab = "planner", plannerTarget = id, plannerFor = final });
    }

    private bool IsGoal(string kind, List<int> ids)
    {
        var marked = kind == "gear" ? _state.Goals.Gear.Select(g => g.Id) : _state.Goals.Skills.Select(s => s.Id);
        return ids.Count > 0 && ids.All(marked.Contains);
    }

    private void MarkGoal(string kind, List<int> ids, bool on) => _ = _client.PostConfigAsync(new { goal = new { kind, ids, on } });

    private void ShowGoalList()
    {
        (_planOpen, _pickingCraft) = (false, false);
        BodyScroll.ScrollToTop();
        RenderAll();
    }

    private void RenderGoals(TelemetryState st, bool ghostText)
    {
        var goals = st.Goals;
        if (!goals.Synced) BodyStack.Children.Add(PlannerText("Load your save in the game to check your goals.", NornPalette.Slate200, ghostText, wrap: true));

        // The closest to being crafted go first
        var gear = goals.Gear.OrderBy(g => g.Done).ThenBy(g => !g.Ready).ThenBy(g => g.Steps).ThenBy(g => g.Total - g.DoneCount).ToList();
        AddBuildTitle("Gear goals", gear.Count > 0 ? $"{gear.Count(g => g.Done)} of {gear.Count} yours" : "", ghostText);
        if (gear.Count == 0) BodyStack.Children.Add(PlannerText("None yet. Add the gear you want to craft.", NornPalette.Slate200, ghostText, wrap: true));
        AddList("geargoals", gear, MaxGoals, g => BuildGearGoal(g, ghostText), ghostText);
        BodyStack.Children.Add(BuildButton("+ Add a goal", false, "Search gear to craft", ghostText, () =>
        {
            _pickingCraft = true;
            BodyScroll.ScrollToTop();
            RenderAll();
            Dispatcher.BeginInvoke(() => PlannerSearchBox.Focus());
        }));

        if (goals.Skills.Count > 0)
        {
            AddBuildTitle("Skill goals", $"{goals.Skills.Count(s => s.Level > 0)} of {goals.Skills.Count} on your gear", ghostText);
            AddList("goals", goals.Skills.OrderBy(s => s.Level > 0).ThenBy(s => s.Arc == null).ToList(), MaxGoals, s => BuildSkillGoal(s, ghostText), ghostText);
        }

        if (st.Planner is not { } plan || IsGoal("gear", new() { FinalOf(plan).Id })) return;
        AddBuildTitle("Last opened", "not a goal", ghostText);
        var row = BuildLine(FinalOf(plan).Name, plan.Ready ? "ready to craft ›" : "›", NornPalette.White, plan.Ready ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        BodyStack.Children.Add(Clickable(row, () =>
        {
            _planOpen = true;
            BodyScroll.ScrollToTop();
            RenderAll();
        }));
    }

    private const int MaxGoals = 8;

    private static (int Id, string Name) FinalOf(CraftPlan plan) => plan.Final is { } final ? (final.Id, final.Name) : (plan.Id, plan.Name);

    private Border BuildGearGoal(GearGoal gear, bool ghostText)
    {
        string note = gear.Done ? "yours ✓" : gear.Ready ? "ready to craft ›" : gear.Steps == 1 ? "1 craft ›" : $"{gear.Steps} crafts ›";
        var row = BuildLine(gear.Name, note, NornPalette.White, gear.Done || gear.Ready ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        row.ToolTip = $"{gear.Kind}, rank {gear.Rank}" + (gear.Done ? "" : $"\nNext craft: {gear.NextName}, materials {gear.DoneCount} of {gear.Total}");
        return Clickable(row, () => PlanCraft(gear.Done ? gear.Id : gear.NextId, gear.Id));
    }

    private Border BuildSkillGoal(SkillGoal skill, bool ghostText)
    {
        bool better = skill.Arc is { } a && a.Level > skill.Level, install = better && skill.Arc!.Worn != "";
        string note = install ? $"Install Lv{skill.Arc!.Level}" : skill.Level > 0 ? $"Lv{skill.Level} ✓" : better ? $"Lv{skill.Arc!.Level}, for {skill.Arc.Kind}" : "Missing";
        var row = BuildLine(skill.Name, _state.ShowSkills ? $"{note} ›" : note, NornPalette.White, install || skill.Level > 0 ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        row.ToolTip = skill.Text + (skill.Level > 0 ? $"\nOn {skill.Best}{(skill.Count > 1 ? $" and {skill.Count - 1} more" : "")}" : "") + (_state.ShowSkills ? "\nSee where to get it" : "");
        return _state.ShowSkills ? Clickable(row, () => OpenSkill(skill.Id)) : row;
    }
}
