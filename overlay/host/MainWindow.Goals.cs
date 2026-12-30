using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Goals: gear and skills the player marked, and how each one and its hunts are shown. The list itself is in MainWindow.Next.cs
public partial class MainWindow
{
    private bool _planOpen; // the planner shows one piece instead of the list

    // "final" is the piece it leads to, so the planner can show the whole line
    private void PlanCraft(int id, int? final = null)
    {
        (_planOpen, _pickingCraft, _searchOpen) = (true, false, false);
        BodyScroll.ScrollToTop();
        _ = _client.PostConfigAsync(new { prepTab = "planner", plannerTarget = id, plannerFor = final });
    }

    private bool IsGoal(string kind, List<int> ids)
    {
        var marked = kind == "gear" ? _state.Goals.Gear.Select(g => g.Id) : _state.Goals.Skills.Select(s => s.Id);
        return ids.Count > 0 && ids.All(marked.Contains);
    }

    private void MarkGoal<T>(string kind, List<T> ids, bool on) => _ = _client.PostConfigAsync(new { goal = new { kind, ids, on } });

    private void ShowGoalList()
    {
        (_planOpen, _pickingCraft) = (false, false);
        BodyScroll.ScrollToTop();
        RenderAll();
        if (_state.ShowBuilds) _ = LoadBuildAsync();
    }

    private const int MaxGoals = 8;

    private Border BuildNextHunt(NextHunt hunt, bool open, bool folds, bool ghostText)
    {
        string key = $"hunt:{hunt.MissionId}";
        string note = open ? $"rank {hunt.Rank}" : $"{(hunt.Goals.Count == 1 ? "1 goal" : $"{hunt.Goals.Count} goals")}, rank {hunt.Rank}";
        if (!open) return BuildLine(hunt.Name, note, NornPalette.White, NornPalette.Slate200, null, () => ToggleOpen(key), "What it gives", ghostText);

        var details = new StackPanel();
        void Line(string text, Brush brush) => details.Children.Add(PlannerText(text, brush, ghostText, wrap: true));
        foreach (var end in hunt.Ends.Take(2))
            Line($"{(end.Rate == 100 ? "" : "Can ")}{(end.Final ? (end.Rate == 100 ? "Finishes" : "finish") : (end.Rate == 100 ? "Completes" : "complete"))} {(end.Final ? end.Goal : $"{end.Craft}, for {end.Goal}")}, {end.Rate}%",
                end.Rate == 100 ? NornPalette.Emerald300 : NornPalette.Slate200);
        // What closes a craft is already said
        var ended = hunt.Ends.Take(2).Select(e => e.Goal).ToHashSet();
        foreach (var goal in hunt.Goals.Where(g => !ended.Contains(g)))
        {
            var gives = hunt.Gives.Where(g => g.Goals.Contains(goal)).ToList();
            Line($"{goal}: {string.Join(", ", gives.Take(2).Select(g => $"{g.Name} {g.Rate}%"))}{(gives.Count > 2 ? $" and {gives.Count - 2} more" : "")}", NornPalette.Slate200);
        }
        var actions = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        actions.Children.Add(BuildButton("See mission ›", false, "Its briefing: what to take and where to hit", ghostText, async () =>
        {
            await _client.SelectMissionAsync(hunt.MissionId);
            OpenPrepTab("mission");
        }));
        actions.Children.Add(BuildButton("Not this one", false, "Hide it, for example if you have not unlocked it yet", ghostText, () => MarkGoal("skip", new List<string> { hunt.MissionId }, true)));
        details.Children.Add(actions);
        var row = BuildLine(hunt.Name, note, NornPalette.White, NornPalette.Slate200, folds ? details : null, folds ? () => ToggleOpen(key) : null, null, ghostText);
        if (folds) return row;
        ((StackPanel)row.Child).Children.Add(details);
        row.Padding = new Thickness(9, 6, 9, 5);
        row.BorderThickness = new Thickness(1);
        row.BorderBrush = NornPalette.Freeze(Color.FromArgb(90, 125, 211, 252));
        ((NornText)((DockPanel)((StackPanel)row.Child).Children[0]).Children[1]).FontWeight = FontWeights.Bold;
        return row;
    }

    private static (int Id, string Name) FinalOf(CraftPlan plan) => plan.Final is { } final ? (final.Id, final.Name) : (plan.Id, plan.Name);

    private Border BuildGearGoal(GearGoal gear, bool possible, bool ghostText)
    {
        string note = gear.Done ? "yours ✓" : gear.Ready ? "ready to craft ›" : possible ? "ready to trade ›" : gear.Steps == 1 ? "1 craft ›" : $"{gear.Steps} crafts ›";
        var row = BuildLine(gear.Name, note, NornPalette.White, gear.Done || gear.Ready || possible ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        row.ToolTip = $"{gear.Kind}, rank {gear.Rank}" + (gear.Done ? "" : $"\nNext craft: {gear.NextName}, materials {gear.DoneCount} of {gear.Total}");
        return Clickable(row, () => PlanCraft(gear.Done ? gear.Id : gear.NextId, gear.Id));
    }

    private Border BuildSkillGoal(SkillGoal skill, bool ghostText)
    {
        bool better = skill.Arc is { } a && a.Level > skill.Level, install = better && skill.Arc!.Worn != "";
        string note = install ? $"Install Lv{skill.Arc!.Level}" : skill.Level > 0 ? $"Lv{skill.Level} ✓" : better ? $"You have Lv{skill.Arc!.Level}" : "Missing";
        var row = BuildLine(skill.Name, $"{note} ›", NornPalette.White, install || skill.Level > 0 ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        row.ToolTip = skill.Text + (skill.Level > 0 ? $"\nOn {skill.Best}{(skill.Count > 1 ? $" and {skill.Count - 1} more" : "")}" : "") + "\nSee where to get it";
        return Clickable(row, () => OpenSkill(skill.Id));
    }
}
