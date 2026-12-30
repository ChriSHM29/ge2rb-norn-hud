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
    }

    private void RenderGoals(TelemetryState st, bool ghostText)
    {
        var goals = st.Goals;
        if (!goals.Synced) BodyStack.Children.Add(PlannerText("Load your save in the game to check your goals.", NornPalette.Slate200, ghostText, wrap: true));

        AddCraftNow(goals, ghostText);
        AddNextHunt(goals, ghostText);

        // The closest to being crafted go first, after the ones already listed above
        bool Possible(GearGoal g) => goals.Now.Any(n => n.GoalId == g.Id);
        var gear = goals.Gear.OrderBy(g => g.Done).ThenBy(Possible).ThenBy(g => !g.Ready).ThenBy(g => g.Steps).ThenBy(g => g.Total - g.DoneCount).ToList();
        AddBuildTitle("Gear goals", gear.Count > 0 ? $"{gear.Count(g => g.Done)} of {gear.Count} yours" : "", ghostText);
        if (gear.Count == 0) BodyStack.Children.Add(PlannerText("None yet. Add the gear you want to craft.", NornPalette.Slate200, ghostText, wrap: true));
        AddList("geargoals", gear, goals.Now.Count + goals.Hunts.Count > 0 ? MaxPlaces : MaxGoals, g => BuildGearGoal(g, Possible(g), ghostText), ghostText);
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

    // Next crafts that need no hunt, with what to trade first
    private void AddCraftNow(GoalsInfo goals, bool ghostText)
    {
        if (goals.Now.Count == 0) return;
        AddBuildTitle("Craft now", $"{goals.Now.Count}, no hunt needed", ghostText);
        AddList("now", goals.Now, MaxPlaces, craft =>
        {
            string cost = string.Join(" and ", craft.Trades.SelectMany(t => t.Cost).GroupBy(c => c.Name).Select(c => $"{c.Sum(x => x.N)} {c.Key}"));
            var row = BuildPlace(craft.Name, craft.Id == craft.GoalId ? "your goal" : $"for {craft.Goal}", cost == "" ? "You have every material" : $"Trade {cost} first",
                new(), true, () => PlanCraft(craft.Id, craft.GoalId), "See its materials", ghostText);
            foreach (var shared in craft.Shared.GroupBy(s => s.Name))
                ((StackPanel)row.Child).Children.Add(PlannerText($"{shared.Key} is also useful for {shared.First().Goal}{(shared.Count() > 1 ? $" and {shared.Count() - 1} more" : "")}",
                    NornPalette.CritGold, ghostText, wrap: true));
            return row;
        }, ghostText);
    }

    // The mission that helps the goals the most, and two more. The ones above the ranks you play are apart: they may be locked
    private void AddNextHunt(GoalsInfo goals, bool ghostText)
    {
        if (goals.Hunts.Count == 0 && goals.Skipped.Count == 0) return;
        AddBuildTitle("Next hunt", goals.Hunts.Count > 0 ? "helps your goals the most" : "", ghostText);
        if (goals.Hunts.Count == 0) BodyStack.Children.Add(PlannerText("No other mission gives what your goals need.", NornPalette.Slate200, ghostText, wrap: true));
        List<NextHunt> hunts = goals.Hunts.Where(h => !h.Above).ToList(), above = goals.Hunts.Where(h => h.Above).ToList();
        string first = hunts.FirstOrDefault()?.MissionId ?? "";
        void Add(NextHunt hunt) => BodyStack.Children.Add(BuildNextHunt(hunt, hunt.MissionId == first || _openParts.Contains($"hunt:{hunt.MissionId}"), hunt.MissionId != first, ghostText));
        hunts.ForEach(Add);
        if (above.Count > 0)
        {
            if (hunts.Count == 0) BodyStack.Children.Add(PlannerText($"Nothing up to rank {goals.TopRank}, the highest you have played, gives what your goals need.", NornPalette.Slate200, ghostText, wrap: true));
            bool open = _openParts.Contains("hunts:above");
            BodyStack.Children.Add(BuildButton(open ? $"Hide above rank {goals.TopRank}" : $"{above.Count} above rank {goals.TopRank}", open,
                $"You have not played above rank {goals.TopRank} with the overlay open, so they may be locked", ghostText, () => ToggleOpen("hunts:above")));
            if (open) above.ForEach(Add);
        }
        if (goals.Skipped.Count > 0)
            BodyStack.Children.Add(BuildButton($"Bring back {goals.Skipped.Count} hidden", false, "Suggest again the missions you hid", ghostText, () => MarkGoal("skip", goals.Skipped, false)));
    }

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
        var row = BuildLine(skill.Name, _state.ShowSkills ? $"{note} ›" : note, NornPalette.White, install || skill.Level > 0 ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        row.ToolTip = skill.Text + (skill.Level > 0 ? $"\nOn {skill.Best}{(skill.Count > 1 ? $" and {skill.Count - 1} more" : "")}" : "") + (_state.ShowSkills ? "\nSee where to get it" : "");
        return _state.ShowSkills ? Clickable(row, () => OpenSkill(skill.Id)) : row;
    }
}
