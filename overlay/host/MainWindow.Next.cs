using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Next: one list with what to install and craft before leaving, the hunt that helps the most, and the goals behind it.
public partial class MainWindow
{
    private const int MaxNext = 4;

    // SkillId is 0 for a craft
    private sealed record NextStep(int SkillId, Func<Border> Build);

    /// <summary>What can be done right now: what takes nothing away, the crafts, and then the installs over another skill.</summary>
    private List<NextStep> NextSteps(bool ghostText)
    {
        var r = _state.ShowBuilds ? _build : null;
        var goals = _state.ShowPlanner ? _state.Goals.Now : new();
        var installs = r?.Installs ?? new();
        // Installing on a piece that a craft will replace is the last thing to do
        bool Replaced(SkillInstall i) => r!.Slots.Any(s => s.Slot == i.Slot && s.Goal?.Plan != null);
        bool Free(SkillInstall i) => i.Arc!.Over == "" && i.Adds.All(a => a.Level >= 0);
        NextStep Install(SkillInstall i) => new(i.SkillId, () => BuildInstallStep(i, Replaced(i), ghostText));

        var steps = installs.Where(i => Free(i) && !Replaced(i)).Select(Install).ToList();
        steps.AddRange(goals.Select(craft => new NextStep(0, () => BuildGoalCraft(craft, ghostText))));
        if (r != null) steps.AddRange(SetCrafts(r, true).Where(s => goals.All(g => g.Id != s.Goal!.Id)).Select(s => new NextStep(0, () => BuildCraftStep(s, ghostText))));
        steps.AddRange(installs.Where(i => !Free(i) && !Replaced(i)).Select(Install));
        steps.AddRange(installs.Where(Replaced).Select(Install));
        return steps;
    }

    // The installs come from the set of BUILDS, which takes a moment to work out
    private bool WaitingForBuild()
    {
        if (!_state.ShowBuilds || _build != null) return false;
        if (_buildRequest == 0) _ = LoadBuildAsync();
        return true;
    }

    private void OpenNext()
    {
        (_planOpen, _pickingCraft) = (false, false);
        OpenPrepTab("planner");
    }

    private void RenderNext(TelemetryState st, bool ghostText)
    {
        var goals = st.Goals;
        void Say(string text) => BodyStack.Children.Add(PlannerText(text, NornPalette.Slate200, ghostText, wrap: true));

        bool waiting = WaitingForBuild();
        if (!goals.Synced) Say("Load your save in the game to see what you can do.");
        else
        {
            var steps = NextSteps(ghostText);
            AddBuildTitle("Before you leave", steps.Count > 0 ? $"{steps.Count}, best first" : "", ghostText);
            if (waiting) Say("Looking at your God Arcs…");
            else if (steps.Count == 0) Say("Nothing to install or craft right now.");
            AddList("next", steps, MaxNext, s => s.Build(), ghostText);
            if (steps.Any(s => s.SkillId != 0)) AddInGameHelp(ghostText);
            AddNextHunt(goals, ghostText);
        }
        AddGoals(st, goals, ghostText);
    }

    private Border BuildGoalCraft(CraftNow craft, bool ghostText)
    {
        string cost = string.Join(" and ", craft.Trades.SelectMany(t => t.Cost).GroupBy(c => c.Name).Select(c => $"{c.Sum(x => x.N)} {c.Key}"));
        string care = string.Join("\n", craft.Shared.GroupBy(s => s.Name).Select(s => $"{s.Key} is also useful for {s.First().Goal}{(s.Count() > 1 ? $" and {s.Count() - 1} more" : "")}"));
        return BuildStep("craft", $"Craft {craft.Name}", craft.Id == craft.GoalId ? "your goal" : $"for {craft.Goal}", cost == "" ? "You have every material" : $"Trade {cost} first", true,
            () => PlanCraft(craft.Id, craft.GoalId), "See its materials", ghostText, care: care);
    }

    // The mission that helps the goals the most, and the rest behind buttons. The ones above the ranks you play may be locked
    private void AddNextHunt(GoalsInfo goals, bool ghostText)
    {
        if (goals.Hunts.Count == 0 && goals.Skipped.Count == 0) return;
        List<NextHunt> near = goals.Hunts.Where(h => !h.Above).ToList(), above = goals.Hunts.Where(h => h.Above).ToList();
        AddBuildTitle("Then hunt", near.Count == 0 ? "" : near[0].Goals.Count == 1 ? "helps 1 goal" : $"helps {near[0].Goals.Count} goals", ghostText);
        if (goals.Hunts.Count == 0) BodyStack.Children.Add(PlannerText("No other mission gives what your goals need.", NornPalette.Slate200, ghostText, wrap: true));
        else if (near.Count == 0) BodyStack.Children.Add(PlannerText($"Nothing up to rank {goals.TopRank}, the highest you have played, gives what your goals need.", NornPalette.Slate200, ghostText, wrap: true));
        else BodyStack.Children.Add(BuildNextHunt(near[0], true, false, ghostText));

        var buttons = new WrapPanel();
        bool Group(string key, int count, string text, string tip)
        {
            if (count == 0) return false;
            bool open = _openParts.Contains(key);
            buttons.Children.Add(BuildButton(text, open, tip, ghostText, () => ToggleOpen(key)));
            return open;
        }
        bool more = Group("hunts:more", near.Count - 1 < 0 ? 0 : near.Count - 1, $"{near.Count - 1} more", "Other missions that help your goals");
        bool far = Group("hunts:above", above.Count, $"{above.Count} above rank {goals.TopRank}", $"You have not played above rank {goals.TopRank} with the overlay open, so they may be locked");
        if (goals.Skipped.Count > 0)
            buttons.Children.Add(BuildButton($"Bring back {goals.Skipped.Count} hidden", false, "Suggest again the missions you hid", ghostText, () => MarkGoal("skip", goals.Skipped, false)));
        BodyStack.Children.Add(buttons);
        foreach (var hunt in (more ? near.Skip(1) : Enumerable.Empty<NextHunt>()).Concat(far ? above : Enumerable.Empty<NextHunt>()))
            BodyStack.Children.Add(BuildNextHunt(hunt, _openParts.Contains($"hunt:{hunt.MissionId}"), true, ghostText));
    }

    // Gear and skills in one list: what is left to do, then what the list above already has, then what is done
    private void AddGoals(TelemetryState st, GoalsInfo goals, bool ghostText)
    {
        bool Possible(GearGoal g) => goals.Now.Any(n => n.GoalId == g.Id);
        bool Install(SkillGoal s) => s.Arc is { } a && a.Level > s.Level && a.Worn != "";
        var gear = goals.Gear.OrderBy(g => !g.Ready).ThenBy(g => g.Steps).ThenBy(g => g.Total - g.DoneCount)
            .Select(g => (at: g.Done ? 2 : Possible(g) ? 1 : 0, build: (Func<Border>)(() => BuildGearGoal(g, Possible(g), ghostText))));
        var skills = goals.Skills.Select(s => (at: s.Level > 0 ? 2 : Install(s) ? 1 : 0, build: (Func<Border>)(() => BuildSkillGoal(s, ghostText))));
        var rows = gear.Concat(skills).OrderBy(g => g.at).ToList();

        AddBuildTitle("Your goals", rows.Count > 0 ? $"{rows.Count(g => g.at == 2)} of {rows.Count} done" : "", ghostText);
        if (rows.Count == 0) BodyStack.Children.Add(PlannerText("None yet. Add the gear you want to craft.", NornPalette.Slate200, ghostText, wrap: true));
        AddList("goals", rows, goals.Now.Count + goals.Hunts.Count > 0 ? MaxPlaces : MaxGoals, g => g.build(), ghostText);
        BodyStack.Children.Add(BuildButton("+ Add a goal", false, "Search gear to craft", ghostText, () =>
        {
            _pickingCraft = true;
            BodyScroll.ScrollToTop();
            RenderAll();
            Dispatcher.BeginInvoke(() => PlannerSearchBox.Focus());
        }));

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

    // Back from a hunt: the first thing of the list that the report does not already say, and the next hunt
    private void AddDoNext(TelemetryState st, HuntReport report, bool ghostText)
    {
        bool waiting = WaitingForBuild();
        var steps = NextSteps(ghostText).Where(s => s.SkillId == 0 || report.Skills.All(i => i.SkillId != s.SkillId)).ToList();
        var hunt = st.ShowPlanner ? st.Goals.Hunts.FirstOrDefault() : null;
        if (steps.Count == 0 && hunt == null) return;
        AddBuildTitle("Do this next", "", ghostText);
        if (!waiting && steps.Count > 0) BodyStack.Children.Add(steps[0].Build());
        if (hunt != null)
            BodyStack.Children.Add(BuildStep("hunt", $"Hunt {hunt.Name}", $"rank {hunt.Rank}",
                $"Helps {(hunt.Goals.Count == 1 ? hunt.Goals[0] : $"{hunt.Goals.Count} goals")}{(hunt.Above ? ". Above the ranks you have played" : "")}", false, OpenNext, "See what it gives", ghostText));
        if (st.ShowPlanner && steps.Count > 1) BodyStack.Children.Add(BuildButton($"All {steps.Count} in Next ›", false, "What to install, craft and hunt", ghostText, OpenNext));
    }
}
