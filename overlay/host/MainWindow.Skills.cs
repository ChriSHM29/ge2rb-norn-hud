using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// Skill finder: pick one or more skills and see which God Arcs in the storage have them, alone or inside a bundle.
public partial class MainWindow
{
    private static readonly string[] SkillKindNames = { "Blade", "Gun", "Shield", "Unit" };

    private readonly List<int> _wantedSkills = new();
    private GearSkillResponse? _skillResult;
    private CancellationTokenSource? _skillSearchCts;
    private string _skillKind = "";
    private string _skillClass = "";

    private static string[] ClassesOf(string kind) => kind switch
    {
        "Blade" => BladeOptions,
        "Gun" => GunOptions,
        "Shield" => new[] { "Buckler", "Shield", "Tower Shield" },
        _ => Array.Empty<string>(),
    };

    private void RenderSkillKinds(bool ghostText)
    {
        RenderKindPills(SkillKinds, SkillKindNames, _skillKind, ghostText, kind =>
        {
            (_skillKind, _skillClass) = (kind, "");
            _ = SearchSkillsAsync();
        }, icons: true);
        RenderKindPills(SkillClasses, ClassesOf(_skillKind), _skillClass, ghostText, cls =>
        {
            _skillClass = cls;
            _ = SearchSkillsAsync();
        }, icons: true);
    }

    private async void SkillSearchBox_TextChanged(object sender, TextChangedEventArgs e) => await SearchSkillsAsync();

    private void SkillSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) SkillSearchBox.Text = "";
        else if (e.Key == Key.Enter && _skillResult?.Skills.Count > 0 && SkillSearchBox.Text.Trim() != "")
            ToggleWantedSkill(_skillResult.Skills[0].Id);
    }

    private void ToggleWantedSkill(int id)
    {
        if (!_wantedSkills.Remove(id)) _wantedSkills.Add(id);
        if (SkillSearchBox.Text != "") SkillSearchBox.Text = ""; // also searches again
        else _ = SearchSkillsAsync();
    }

    private async Task SearchSkillsAsync(bool keepPlace = false)
    {
        _skillSearchCts?.Cancel();
        _skillSearchCts = new CancellationTokenSource();
        var ct = _skillSearchCts.Token;
        try
        {
            await Task.Delay(120, ct);
            var result = await _client.SearchGearSkillsAsync(_wantedSkills, SkillSearchBox.Text.Trim(), _skillKind, _skillClass);
            if (ct.IsCancellationRequested) return;
            _skillResult = result;
            if (!keepPlace) BodyScroll.ScrollToTop();
            RenderAll();
        }
        catch (OperationCanceledException)
        {
            // A newer search replaced this one
        }
    }

    private void RenderSkillsBody(bool ghostText)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();
        var r = _skillResult;
        if (r == null)
        {
            // The overlay can start on this tab
            if (_skillSearchCts == null) _ = SearchSkillsAsync();
            return;
        }
        var muted = NornPalette.Muted(ghostText);
        if (r.GearTotal == 0 && _skillKind == "")
        {
            BodyStack.Children.Add(PlannerText("Load your save in the game to read your God Arcs.", muted, ghostText, wrap: true));
            return;
        }

        if (r.Wanted.Count > 0)
        {
            var chips = new WrapPanel();
            foreach (var skill in r.Wanted)
            {
                int id = skill.Id;
                var chip = NornPalette.MakeClickablePill($"{skill.Name} ✕", NornPalette.Sky200,
                    NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)), ghostText, () => ToggleWantedSkill(id), "Remove this skill");
                chip.Margin = new Thickness(0, 0, 4, 3);
                chips.Children.Add(chip);
            }
            if (_state.ShowPlanner)
            {
                var ids = r.Wanted.Select(s => s.Id).ToList();
                var goal = GoalPill("skills", ids, "Tells you over the game when you find it on an Abandoned God Arc, and when your gear gets it", ghostText);
                goal.Margin = new Thickness(0, 0, 4, 3);
                chips.Children.Add(goal);
            }
            BodyStack.Children.Add(chips);
        }
        if (r.Arcs.Count > 0)
        {
            AddPlannerTitle("ABANDONED GOD ARCS", $"{r.Arcs.Sum(a => a.Count)} with it", ghostText);
            foreach (var arc in r.Arcs.Take(MaxArcs)) BodyStack.Children.Add(BuildSkillArc(arc, ghostText));
            if (r.Arcs.Count > MaxArcs)
                BodyStack.Children.Add(PlannerText($"And {r.Arcs.Skip(MaxArcs).Sum(a => a.Count)} more, of lower level or for gear you do not wear", muted, ghostText, wrap: true));
        }
        if (r.Wanted.Count > 0 || _skillKind != "")
        {
            AddPlannerTitle("YOUR GOD ARCS", $"{r.Gear.Count(g => g.Missing.Count == 0)} match", ghostText);
            foreach (var gear in r.Gear) BodyStack.Children.Add(BuildSkillGear(gear, r.Wanted.Count, ghostText));
            if (r.Gear.Count == 0)
                BodyStack.Children.Add(PlannerText(r.Wanted.Count > 0 ? "None of your God Arcs has it." : "You have none of this type.", muted, ghostText, wrap: true));
            if (r.Wanted.Count == 1 && r.Craft.Count == 0 && r.Gear.Count == 0 && r.Arcs.Count == 0)
                BodyStack.Children.Add(PlannerText("No gear you can craft has it either. Look for it on Abandoned God Arcs.", NornPalette.Slate200, ghostText, wrap: true));
        }

        if (r.Craft.Count > 0)
        {
            AddPlannerTitle("WHERE TO GET IT", "closest to craft", ghostText);
            foreach (var source in r.Craft) BodyStack.Children.Add(BuildSkillSource(source, ghostText));
        }

        bool typing = SkillSearchBox.Text.Trim() != "";
        AddPlannerTitle(r.Wanted.Count > 0 ? "ADD ANOTHER SKILL" : "SKILLS YOU HAVE", "how many have it", ghostText);
        foreach (var skill in r.Skills)
        {
            var sp = new StackPanel();
            var line = new DockPanel();
            var count = SkillCounts(skill, ghostText);
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
            line.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText, bold: true));
            sp.Children.Add(line);
            AddSkillContents(sp, skill, 0, ghostText);
            int id = skill.Id;
            BodyStack.Children.Add(PlannerRow(sp, ghostText, () => ToggleWantedSkill(id), skill.Text));
        }
        if (r.Others.Count > 0)
        {
            AddPlannerTitle("NOT ON YOUR GOD ARCS", "pick one to see where it comes from", ghostText);
            foreach (var skill in r.Others)
            {
                var sp = new StackPanel();
                sp.Children.Add(PlannerText(skill.Name, NornPalette.Slate200, ghostText, bold: true));
                AddSkillContents(sp, skill, 0, ghostText);
                int id = skill.Id;
                BodyStack.Children.Add(PlannerRow(sp, ghostText, () => ToggleWantedSkill(id), skill.Text));
            }
        }
        else if (r.Skills.Count == 0)
            BodyStack.Children.Add(PlannerText(typing ? "No skill is called like that." : "No more skills.",
                muted, ghostText, wrap: true));
    }

    private const int MaxArcs = 8;

    // An Abandoned God Arc with the wanted skill. It only fits gear of its own class
    private Border BuildSkillArc(SkillArc arc, bool ghostText)
    {
        var sp = new StackPanel();
        var line = new DockPanel();
        var level = PlannerText($"{(arc.Count > 1 ? $"×{arc.Count} · " : "")}Lv{arc.Level}", NornPalette.White, ghostText, NornType.Small, true, true);
        level.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(level, Dock.Right);
        line.Children.Add(level);
        line.Children.Add(PlannerText(arc.Name, NornPalette.Slate100, ghostText, bold: true));
        sp.Children.Add(line);
        AddSkillContents(sp, new GearSkill { Contains = arc.Contains, Lowers = arc.Lowers }, 0, ghostText);
        sp.Children.Add(PlannerText(arc.Worn == "" ? $"For {arc.Kind}" : $"For {arc.Kind}: fits your {arc.Worn}",
            arc.Worn == "" ? NornPalette.Slate200 : NornPalette.Emerald300, ghostText, NornType.Small, wrap: true));
        var row = PlannerRow(sp, ghostText, null, $"In the game: Craft, Install Skill, a {arc.Kind}, and pick {arc.Name}");
        if (arc.Worn != "")
        {
            row.BorderBrush = NornPalette.Emerald300;
            row.BorderThickness = new Thickness(3, 0, 0, 0);
            row.Padding = new Thickness(5, 4, 8, 4);
        }
        return row;
    }

    // Craftable gear that comes with the wanted skills
    private Border BuildSkillSource(SkillSource source, bool ghostText)
    {
        var dp = new DockPanel();
        dp.Children.Add(GearTile(source.Kind, source.Elements, 34, ghostText));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var line = new DockPanel();
        var note = PlannerText(source.Ready ? "READY" : source.Steps == 1 ? "1 CRAFT" : $"{source.Steps} CRAFTS",
            source.Ready ? NornPalette.Emerald300 : NornPalette.Muted(ghostText), ghostText, NornType.Small, true, true);
        note.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(note, Dock.Right);
        line.Children.Add(note);
        line.Children.Add(PlannerText(source.Name, NornPalette.Slate100, ghostText, bold: true));
        text.Children.Add(line);
        text.Children.Add(PlannerText($"{source.Kind} · R{source.Rank} · {string.Join(", ", source.Gives.Select(g => $"{g.Name} {g.Level}"))}",
            NornPalette.Slate200, ghostText, NornType.Small, wrap: true));
        AddShortLine(text, source.Line, ghostText);
        dp.Children.Add(text);
        return PlannerRow(dp, ghostText, !_state.ShowPlanner ? null : () => PlanCraft(source.NextId, source.Id),
            _state.ShowPlanner ? "Open the first craft in the planner" : null);
    }

    // How many of your blades, guns, shields and units have the skill
    private StackPanel SkillCounts(GearSkill skill, bool ghostText)
    {
        var counts = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        // One column per type, unless the panel is so narrow that the names need the room
        bool columns = _skillKind == "" && Width / UiScale >= 360;
        foreach (var kind in SkillKindNames)
        {
            int n = skill.On.GetValueOrDefault(kind);
            var slot = new StackPanel { Orientation = Orientation.Horizontal };
            if (columns) slot.Width = 38;
            counts.Children.Add(slot);
            if (n == 0) continue;
            var icon = NornIcons.Make(kind, NornPalette.Slate300, 13);
            icon.Margin = new Thickness(8, 0, 3, 0);
            slot.Children.Add(icon);
            slot.Children.Add(PlannerText($"{n}", NornPalette.White, ghostText, NornType.Small, true, true));
        }
        counts.ToolTip = "On " + string.Join(", ", SkillKindNames.Where(k => skill.On.ContainsKey(k))
            .Select(k => $"{skill.On[k]} {k.ToLowerInvariant()}{(skill.On[k] == 1 ? "" : "s")}"));
        return counts;
    }

    private Border BuildSkillGear(SkillGear gear, int wanted, bool ghostText)
    {
        var corner = new StackPanel { Orientation = Orientation.Horizontal };
        if (gear.Equipped)
            corner.Children.Add(PlannerText("EQUIPPED", NornPalette.Emerald300, ghostText, NornType.Small, true, true));
        if (wanted > 1)
        {
            var score = NornPalette.MakePill($"{gear.Has}/{wanted}", gear.Has == wanted ? NornPalette.Emerald300 : NornPalette.White,
                NornPalette.Freeze(Color.FromArgb(200, 8, 12, 20)), ghostText);
            score.Margin = new Thickness(8, 0, 0, 0);
            corner.Children.Add(score);
        }
        var card = new StackPanel();
        card.Children.Add(GearHead(gear.Kind, gear.Kind, gear.Name, gear.Rank, gear.Place, gear.PlaceTotal, gear.Elements, corner, ghostText));

        // The skills you asked for go first, in green
        var chips = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
        foreach (var skill in gear.Skills.OrderByDescending(s => s.Match))
            chips.Children.Add(skill.Match
                ? Chip($"{skill.Name} {skill.Level}", NornPalette.Emerald300, Color.FromRgb(52, 211, 153), ghostText, skill.Text)
                : Chip($"{skill.Name} {skill.Level}", NornPalette.Slate200, Color.FromRgb(148, 163, 184), ghostText, skill.Text));
        card.Children.Add(chips);
        foreach (var skill in gear.Skills.Where(s => s.Match || wanted == 0)) AddSkillContents(card, skill, 0, ghostText, skill.Name + " ");
        if (gear.Missing.Count > 0)
        {
            var missing = PlannerText($"Missing {string.Join(", ", gear.Missing)}", NornPalette.Muted(ghostText), ghostText, NornType.Small, wrap: true);
            missing.Margin = new Thickness(0, 3, 0, 0);
            card.Children.Add(missing);
        }
        return PortraitCard(card, gear.Image, gear.Focus, ghostText, null);
    }

    private DockPanel BuildSkillLine(GearSkill skill, bool ghostText)
    {
        var line = BuildCheckLine(skill.Name, $"Lv{skill.Level}", skill.Match, false, ghostText);
        if (skill.Match) ((NornText)line.Children[^1]).Foreground = NornPalette.Slate100;
        else
        {
            var muted = NornPalette.Muted(ghostText);
            ((NornText)line.Children[0]).Text = "·";
            ((NornText)line.Children[^1]).Foreground = muted;
            ((NornText)line.Children[1]).Foreground = muted;
        }
        line.Margin = new Thickness(0, 2, 0, 0);
        line.ToolTip = skill.Text;
        return line;
    }

    private void AddSkillContents(StackPanel host, GearSkill skill, double indent, bool ghostText, string name = "")
    {
        void Add(string text, Brush color)
        {
            var line = PlannerText(text, color, ghostText, NornType.Small, wrap: true);
            line.Margin = new Thickness(indent, 1, 0, 0);
            host.Children.Add(line);
        }
        if (skill.Contains.Count > 0) Add(name + "= " + string.Join(" + ", skill.Contains), NornPalette.Muted(ghostText));
        if (skill.Lowers.Count > 0) Add((name == "" ? "Lowers " : name + "lowers ") + string.Join(", ", skill.Lowers), NornPalette.Rose300);
    }
}
