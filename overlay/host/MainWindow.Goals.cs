using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Goals: gear and skills the player marked, listed in the planner tab with how far each one is.
public partial class MainWindow
{
    private bool _onGoals; // the planner shows the goals instead of its target

    private bool ShowingGoals(TelemetryState st) => _onGoals && st.Goals.Count > 0;

    // "final" is the piece it leads to, so the planner can show the whole line
    private void PlanCraft(int id, int? final = null)
    {
        (_onGoals, _pickingCraft) = (false, false);
        BodyScroll.ScrollToTop();
        _ = _client.PostConfigAsync(new { prepTab = "planner", plannerTarget = id, plannerFor = final });
    }

    private Border TogglePill(string label, bool on, string tip, bool ghostText, Action onClick)
    {
        var pill = NornPalette.MakeClickablePill(label, on ? NornPalette.Sky200 : NornPalette.Slate200,
            on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText), ghostText, onClick, tip);
        pill.Margin = new Thickness(0, 0, 4, 5);
        return pill;
    }

    // Marks everything listed as a goal, or removes it when all of it is one already
    private bool IsGoal(string kind, List<int> ids)
    {
        var marked = kind == "gear" ? _state.Goals.Gear.Select(g => g.Id) : _state.Goals.Skills.Select(s => s.Id);
        return ids.Count > 0 && ids.All(marked.Contains);
    }

    private Border GoalPill(string kind, List<int> ids, string tip, bool ghostText, string label = "SET AS GOAL")
    {
        bool on = IsGoal(kind, ids);
        return NornPalette.MakeClickablePill(on ? "GOAL ✓" : $"+ {label}", on ? NornPalette.Emerald300 : NornPalette.Sky200,
            on ? NornPalette.Freeze(Color.FromArgb(70, 52, 211, 153)) : NornPalette.SubtlePillBg(ghostText), ghostText,
            () => MarkGoal(kind, ids, !on), on ? "Remove it from your goals" : tip);
    }

    private void MarkGoal(string kind, List<int> ids, bool on) => _ = _client.PostConfigAsync(new { goal = new { kind, ids, on } });

    private void RenderPlannerSwitch(TelemetryState st, bool ghostText)
    {
        bool goals = ShowingGoals(st);
        var bar = new WrapPanel();
        if (st.Goals.Count > 0)
        {
            bar.Children.Add(TogglePill("TARGET", !goals, "What you are farming now", ghostText, () => Show(false)));
            bar.Children.Add(TogglePill($"GOALS {st.Goals.Count}", goals, "Gear and skills you marked", ghostText, () => Show(true)));
        }
        if (!goals && !_pickingCraft && st.Planner != null)
        {
            var keep = GoalPill("gear", new() { st.Planner.Final?.Id ?? st.Planner.Id },
                $"Keeps {st.Planner.Final?.Name ?? st.Planner.Name} in your goals when you change the target", ghostText);
            keep.Margin = new Thickness(0, 0, 4, 5);
            bar.Children.Add(keep);
        }
        if (bar.Children.Count > 0) BodyStack.Children.Add(bar);

        void Show(bool on)
        {
            _onGoals = on;
            BodyScroll.ScrollToTop();
            RenderAll();
        }
    }

    private void RenderGoals(GoalsInfo goals, bool ghostText)
    {
        if (!goals.Synced)
        {
            var wait = PlannerText("Load your save in the game to check your goals.", NornPalette.Slate200, ghostText, wrap: true);
            wait.Margin = new Thickness(0, 0, 0, 6);
            BodyStack.Children.Add(wait);
        }
        var muted = NornPalette.Muted(ghostText);
        if (goals.Gear.Count > 0)
        {
            AddPlannerTitle("GEAR", $"{goals.Gear.Count(g => g.Done)}/{goals.Gear.Count} yours", ghostText);
            foreach (var gear in goals.Gear.OrderBy(g => g.Done).ThenBy(g => !g.Ready))
            {
                string state = gear.Done ? "Yours ✓"
                    : gear.Ready ? (gear.NextId == gear.Id ? "Ready to craft" : $"Ready to craft: {(gear.Line?.Fresh == true ? "a new " : "")}{gear.NextName}")
                    : (gear.Steps > 1 ? $"{gear.Steps} crafts left" : "Last craft") + $" · materials {gear.DoneCount}/{gear.Total}";
                var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(PlannerText(gear.Name, NornPalette.Slate100, ghostText, bold: true));
                sp.Children.Add(PlannerText($"{gear.Kind} · R{gear.Rank}", muted, ghostText, NornType.Small));
                sp.Children.Add(PlannerText(state, gear.Done || gear.Ready ? NornPalette.Emerald300 : NornPalette.Slate200, ghostText, NornType.Small, wrap: true));
                if (!gear.Done) sp.Children.Add(ProgressBar(gear.DoneCount, gear.Total));
                AddShortLine(sp, gear.Line, ghostText);
                AddGoal("gear", gear.Id, GearTile(gear.Kind, gear.Elements, 34, ghostText), sp,
                    gear.Done ? null : () => PlanCraft(gear.NextId, gear.Id), gear.Done ? null : "See its next craft and where to farm it");
            }
        }
        if (goals.Skills.Count == 0) return;
        AddPlannerTitle("SKILLS", $"{goals.Skills.Count(s => s.Level > 0)}/{goals.Skills.Count} on your gear", ghostText);
        foreach (var skill in goals.Skills.OrderBy(s => s.Level > 0).ThenBy(s => s.Arc == null))
        {
            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText, bold: true));
            sp.Children.Add(PlannerText(skill.Level == 0 ? "Not on your gear yet"
                    : $"Lv{skill.Level} on {skill.Best}" + (skill.Count > 1 ? $" and {skill.Count - 1} more" : ""),
                skill.Level > 0 ? NornPalette.Emerald300 : NornPalette.Slate200, ghostText, NornType.Small, wrap: true));
            if (skill.Arc is { } arc && arc.Level > skill.Level)
                sp.Children.Add(PlannerText($"{ArcText(arc, skill.Name)}. {(arc.Worn == "" ? "Not what you wear" : $"Fits your {arc.Worn}")}",
                    arc.Worn == "" ? NornPalette.Slate200 : NornPalette.Emerald300, ghostText, NornType.Small, arc.Worn != "", wrap: true));
            AddGoal("skills", skill.Id, null, sp, !_state.ShowSkills ? null : () => OpenSkill(skill.Id), _state.ShowSkills ? "See which God Arcs have it and where to get it" : skill.Text);
        }

        void AddGoal(string kind, int id, UIElement? tile, UIElement text, Action? open, string? tip)
        {
            var row = new DockPanel();
            var remove = NornPalette.MakeClickablePill("✕", muted, NornPalette.SubtlePillBg(ghostText), ghostText,
                () => MarkGoal(kind, new() { id }, false), "Remove this goal");
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(remove, Dock.Right);
            row.Children.Add(remove);
            if (tile != null) row.Children.Add(tile);
            row.Children.Add(text);
            BodyStack.Children.Add(PlannerRow(row, ghostText, open, tip));
        }
    }
}
