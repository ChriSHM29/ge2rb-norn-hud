using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Back from a hunt, over the briefing: how it went, what it brought for the goals and what to do next.
public partial class MainWindow
{
    private void AddHuntReport(TelemetryState st, HuntReport report, bool ghostText)
    {
        var head = new DockPanel();
        var close = BuildButton("✕", false, "Close it. Accepting a mission closes it too", ghostText, () => _ = _client.PostConfigAsync(new { closeReport = true }));
        close.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var title = PlannerText($"Back from {report.Mission}", NornPalette.White, ghostText, NornType.Title, true, wrap: true);
        head.Children.Add(title);
        BodyStack.Children.Add(head);

        if (report.Result is { } result)
        {
            var line = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            var dps = PlannerText($"{Math.Round(result.Dps)}/s", NornPalette.White, ghostText, NornType.Hero, true);
            dps.FontFamily = NornPalette.FontDisplay;
            dps.Margin = new Thickness(0, 0, 8, 0);
            line.Children.Add(dps);
            line.Children.Add(HuntComparison(result, ghostText));
            BodyStack.Children.Add(line);
        }
        var facts = new[] { report.Rank > 0 ? $"Rank {report.Rank}" : "", report.Result is { } r ? NornPalette.FormatTimer(r.ElapsedSec) : "", Brought(report) };
        BodyStack.Children.Add(PlannerText(string.Join(", ", facts.Where(f => f != "")), NornPalette.Muted(ghostText), ghostText, wrap: true));

        if (st.ShowPlanner && st.Goals.Gear.Any(g => !g.Done)) AddGains(report, ghostText);
        if (report.Skills.Count > 0)
        {
            AddBuildTitle("New skills to install", "", ghostText);
            foreach (var install in report.Skills)
            {
                var arc = install.Arc!;
                BodyStack.Children.Add(BuildPlace($"{arc.Name} Lv{arc.Level}", "", (arc.Over == "" ? $"Fits your {arc.Piece}, free slot. {ArcWhere(arc)}" : $"Fits your {arc.Piece}, over {arc.Over}. {ArcWhere(arc)}") + (ArcClash(arc) is { Length: > 0 } clash ? $"\n{clash}" : ""),
                    new(), true, st.ShowSkills ? () => OpenSkill(install.SkillId) : null, "Better than what you had for your set", ghostText));
            }
        }
        if (st.ShowPlanner) AddDoNext(st.Goals, ghostText);
        BodyStack.Children.Add(new Border { Height = 1, Background = NornPalette.Divider, Margin = new Thickness(0, 12, 0, 10) });

        static string Brought(HuntReport report)
        {
            string materials = report.Materials == 0 ? "" : report.Materials == 1 ? "1 material" : $"{report.Materials} materials";
            string arcs = report.Arcs == 0 ? "" : report.Arcs == 1 ? "1 God Arc" : $"{report.Arcs} God Arcs";
            return string.Join(" and ", new[] { materials, arcs }.Where(s => s != ""));
        }
    }

    private void AddGains(HuntReport report, bool ghostText)
    {
        AddBuildTitle("For your goals", "", ghostText);
        if (report.Gains.Count == 0)
        {
            string why = report.Waiting ? "Waiting for the rewards" : report.Helps ? "Nothing they need this time" : "Nothing: this mission is not one of the best for what they need";
            BodyStack.Children.Add(PlannerText(why, NornPalette.Slate200, ghostText, wrap: true));
            return;
        }
        AddList("gains", report.Gains, MaxPlaces, gain =>
        {
            var ready = gain.Ready;
            string use = ready != null ? $"{ready.Name} is ready to {(ready.Trades ? "trade and craft" : "craft")}"
                : $"For {string.Join(gain.Goals.Count > 2 ? ", " : " and ", gain.Goals.Take(2))}{(gain.Goals.Count > 2 ? $" and {gain.Goals.Count - 2} more" : "")}";
            return BuildPlace(gain.Name, $"+{gain.N}", use, new(), ready != null, ready == null ? null : () => PlanCraft(ready.Id, ready.GoalId), null, ghostText);
        }, ghostText);
    }

    // The first thing of the planner: a craft that is possible now, and the next hunt
    private void AddDoNext(GoalsInfo goals, bool ghostText)
    {
        if (goals.Now.Count + goals.Hunts.Count == 0) return;
        AddBuildTitle("Do this next", "", ghostText);
        if (goals.Now.FirstOrDefault() is { } craft)
            BodyStack.Children.Add(BuildPlace($"Craft {craft.Name}", "›", craft.Trades.Count == 0 ? "You have every material" : "With a trade first", new(), true, () => PlanCraft(craft.Id, craft.GoalId), null, ghostText));
        if (goals.Hunts.FirstOrDefault() is { } hunt)
            BodyStack.Children.Add(BuildPlace($"Hunt {hunt.Name}", "›", $"Rank {hunt.Rank}{(hunt.Above ? ", above the ones you have played" : "")}. Helps {(hunt.Goals.Count == 1 ? hunt.Goals[0] : $"{hunt.Goals.Count} goals")}", new(), false, () =>
            {
                (_planOpen, _pickingCraft) = (false, false);
                OpenPrepTab("planner");
            }, "See what it gives", ghostText));
    }
}
