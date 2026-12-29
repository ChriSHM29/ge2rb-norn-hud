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
        foreach (var pill in SkillKinds.Children.OfType<Border>().Concat(SkillClasses.Children.OfType<Border>()))
            pill.Padding = new Thickness(8, 5, 8, 5);
    }

    private async void SkillSearchBox_TextChanged(object sender, TextChangedEventArgs e) => await SearchSkillsAsync();

    private void SkillSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) SkillSearchBox.Text = "";
        else if (e.Key == Key.Enter && _skillResult != null && SkillSearchBox.Text.Trim() != "" && SkillMatches(_skillResult).FirstOrDefault() is { } first)
            ToggleWantedSkill(first.Id);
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
            if (!keepPlace)
            {
                _openParts.RemoveWhere(k => k.StartsWith("skills:"));
                BodyScroll.ScrollToTop();
            }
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

        bool typing = SkillSearchBox.Text.Trim() != "";
        if (r.Wanted.Count > 0) AddWantedSkills(r.Wanted, ghostText);
        if (typing)
        {
            // What you type is what you see; the answer comes back once you pick one
            var matches = SkillMatches(r);
            AddBuildTitle(r.Wanted.Count > 0 ? "Add a skill" : "Results", matches.Count > 0 ? $"{matches.Count}" : "", ghostText);
            if (matches.Count == 0) BodyStack.Children.Add(PlannerText("No skill is called like that.", muted, ghostText, wrap: true));
            AddList("results", matches, MaxSkills, s => BuildSkillRow(s, true, ghostText), ghostText);
            return;
        }
        if (r.Wanted.Count > 0) AddWantedAnswer(r, ghostText);
        else if (_skillKind != "")
        {
            AddBuildTitle(_skillClass != "" ? $"Your {_skillClass}s" : $"Your {_skillKind.ToLowerInvariant()}s", r.Gear.Count > 0 ? $"{r.Gear.Count}, in the game's order" : "", ghostText);
            if (r.Gear.Count == 0) BodyStack.Children.Add(PlannerText("You have none of this type.", muted, ghostText, wrap: true));
            AddList("gear", r.Gear, MaxSkills, g => BuildSkillGear(g, 0, ghostText), ghostText);
        }
        else if (_state.ShowPlanner && _state.Goals.Skills.Count > 0)
        {
            var goals = _state.Goals.Skills.OrderBy(s => s.Level > 0).ThenBy(s => s.Arc == null).ToList();
            AddBuildTitle("Your goals", $"{goals.Count(s => s.Level > 0)} of {goals.Count} on your gear", ghostText);
            AddList("goals", goals, MaxSkills, s => BuildSkillGoal(s, ghostText), ghostText);
        }

        if (r.Skills.Count == 0) return;
        if (r.Wanted.Count > 0)
        {
            if (!AddFold("skills:add", "Add another skill", $"{r.Skills.Count}", ghostText)) return;
        }
        else AddBuildTitle(_skillKind == "" ? "Your skills" : "Their skills", $"{r.Skills.Count}, most common first", ghostText);
        AddList("have", r.Skills, MaxSkills, s => BuildSkillRow(s, false, ghostText), ghostText);
    }

    private const int MaxSkills = 8, MaxPlaces = 3;

    // Yours and the rest in one list: first the ones whose name starts with the text
    private List<GearSkill> SkillMatches(GearSkillResponse r)
    {
        string text = SkillSearchBox.Text.Trim();
        int Rank(GearSkill s) => s.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) ? 0 : s.Name.Contains(text, StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        return r.Skills.Concat(r.Others).OrderBy(Rank).ToList();
    }

    // The first rows, and a button for the rest
    private void AddList<T>(string name, List<T> rows, int max, Func<T, Border> build, bool ghostText)
    {
        string key = $"skills:{name}";
        bool all = _openParts.Contains(key);
        foreach (var row in all ? rows : rows.Take(max)) BodyStack.Children.Add(build(row));
        if (rows.Count > max)
            BodyStack.Children.Add(BuildButton(all ? "Show less" : $"Show all {rows.Count}", false, all ? "Back to the short list" : "The whole list", ghostText, () => ToggleOpen(key)));
    }

    private void AddWantedSkills(List<GearSkill> wanted, bool ghostText)
    {
        var chips = new WrapPanel();
        foreach (var skill in wanted)
        {
            int id = skill.Id;
            chips.Children.Add(BuildButton($"{skill.Name}  ✕", true, $"{skill.Text}\nClick to remove it", ghostText, () => ToggleWantedSkill(id)));
        }
        if (_state.ShowPlanner)
        {
            var goal = GoalButton("skills", wanted.Select(s => s.Id).ToList(), "Tells you over the game when you find it on an Abandoned God Arc, and when your gear gets it", ghostText);
            goal.Margin = new Thickness(0, 0, 4, 4);
            chips.Children.Add(goal);
        }
        BodyStack.Children.Add(chips);
    }

    // Where the chosen skills are: ready to install, on your gear, or on gear you can craft
    private void AddWantedAnswer(GearSkillResponse r, bool ghostText)
    {
        if (r.Arcs.Count > 0)
        {
            int fit = r.Arcs.Where(a => a.Worn != "").Sum(a => a.Count);
            AddBuildTitle("Abandoned God Arcs", fit > 0 ? $"{fit} for what you wear" : "none for what you wear", ghostText);
            AddList("arcs", r.Arcs, MaxPlaces, a => BuildSkillArc(a, ghostText), ghostText);
        }
        if (r.Gear.Count > 0)
        {
            AddBuildTitle("On your gear", r.Wanted.Count > 1 ? $"{r.Gear.Count(g => g.Missing.Count == 0)} with all of them" : $"{r.Gear.Count}", ghostText);
            AddList("gear", r.Gear, MaxPlaces, g => BuildSkillGear(g, r.Wanted.Count, ghostText), ghostText);
        }
        if (r.Craft.Count > 0)
        {
            AddBuildTitle("Craft it", "closest first", ghostText);
            AddList("craft", r.Craft, MaxPlaces, c => BuildSkillSource(c, ghostText), ghostText);
        }
        if (r.Arcs.Count + r.Gear.Count + r.Craft.Count > 0) return;
        var none = PlannerText("You do not have it, and no gear you can craft does. Look for it on Abandoned God Arcs.", NornPalette.Slate200, ghostText, wrap: true);
        none.Margin = new Thickness(0, 6, 0, 0);
        BodyStack.Children.Add(none);
    }

    // Skill name and how many pieces have it. What a compound includes shows while typing, to explain the match
    private Border BuildSkillRow(GearSkill skill, bool typing, bool ghostText)
    {
        int id = skill.Id;
        string on = string.Join(", ", SkillKindNames.Where(k => skill.On.ContainsKey(k)).Select(k => $"{skill.On[k]} {k.ToLowerInvariant()}{(skill.On[k] == 1 ? "" : "s")}"));
        var row = BuildLine(skill.Name, skill.Count > 0 ? skill.Count == 1 ? "1 piece" : $"{skill.Count} pieces" : "not on your gear", NornPalette.White,
            NornPalette.Muted(ghostText), null, null, null, ghostText);
        if (typing && skill.Contains.Count > 0)
            ((StackPanel)row.Child).Children.Add(PlannerText(string.Join(" + ", skill.Contains), NornPalette.Muted(ghostText), ghostText, wrap: true));
        row.ToolTip = string.Join("\n", new[] { skill.Text, skill.Contains.Count > 0 ? $"Includes {string.Join(", ", skill.Contains)}" : "",
            skill.Lowers.Count > 0 ? $"Lowers {string.Join(", ", skill.Lowers)}" : "", on == "" ? "" : $"On {on}" }.Where(s => s != ""));
        return Clickable(row, () => ToggleWantedSkill(id));
    }

    private Border BuildSkillGoal(SkillGoal skill, bool ghostText)
    {
        bool better = skill.Arc is { } a && a.Level > skill.Level, install = better && skill.Arc!.Worn != "";
        string note = install ? $"Install Lv{skill.Arc!.Level}" : skill.Level > 0 ? $"Lv{skill.Level} ✓" : better ? $"Lv{skill.Arc!.Level}, for {skill.Arc.Kind}" : "Missing";
        var row = BuildLine(skill.Name, $"{note} ›", NornPalette.White, install || skill.Level > 0 ? NornPalette.Emerald300 : NornPalette.Slate200, null, null, null, ghostText);
        row.ToolTip = $"{skill.Text}\nSee where to get it";
        return Clickable(row, () => OpenSkill(skill.Id));
    }

    // Name and note, a second line, and what it makes worse
    private Border BuildPlace(string name, string note, string detail, List<string> lowers, bool ready, Action? open, string? tip, bool ghostText)
    {
        var row = BuildLine(name, note, NornPalette.White, NornPalette.Slate200, null, null, null, ghostText);
        var sp = (StackPanel)row.Child;
        sp.Children.Add(PlannerText(detail, ready ? NornPalette.Emerald300 : NornPalette.Slate300, ghostText, wrap: true));
        if (lowers.Count > 0) sp.Children.Add(PlannerText($"Lowers {string.Join(", ", lowers)}", NornPalette.Rose300, ghostText, wrap: true));
        row.ToolTip = tip;
        if (ready)
        {
            row.BorderThickness = new Thickness(1);
            row.BorderBrush = NornPalette.Freeze(Color.FromArgb(90, 52, 211, 153));
            if (!ghostText) row.Background = NornPalette.Freeze(Color.FromArgb(26, 52, 211, 153));
        }
        return open == null ? row : Clickable(row, open);
    }

    // An Abandoned God Arc with the wanted skill. It only fits gear of its own class
    private Border BuildSkillArc(SkillArc arc, bool ghostText) => BuildPlace(
        arc.Name, $"{(arc.Count > 1 ? $"{arc.Count} × " : "")}Lv{arc.Level}", arc.Worn == "" ? $"For {arc.Kind}" : $"For {arc.Kind}, fits your {arc.Worn}",
        arc.Lowers, arc.Worn != "", null,
        (arc.Contains.Count > 0 ? $"Includes {string.Join(", ", arc.Contains)}\n" : "") + $"In the game: Craft, Install Skill, a {arc.Kind}, and pick {arc.Name}", ghostText);

    // Craftable gear that comes with the wanted skills
    private Border BuildSkillSource(SkillSource source, bool ghostText)
    {
        string gives = source.Gives.Count == 1 ? $"Lv{source.Gives[0].Level}" : string.Join(", ", source.Gives.Select(g => $"{g.Name} {g.Level}"));
        return BuildPlace(source.Name, source.Ready ? "ready ›" : source.Steps == 1 ? "1 craft ›" : $"{source.Steps} crafts ›", $"{source.Kind}, rank {source.Rank}, {gives}",
            new(), source.Ready, _state.ShowPlanner ? () => PlanCraft(source.NextId, source.Id) : null,
            _state.ShowPlanner ? "Open the first craft in the planner" : null, ghostText);
    }

    // A God Arc or unit of yours in one line. A click shows its place in the game's list and every skill
    private Border BuildSkillGear(SkillGear gear, int wanted, bool ghostText)
    {
        string key = $"skills:{gear.Kind}{gear.Place}{gear.Name}";
        int level = gear.Skills.Where(s => s.Match).Select(s => s.Level).DefaultIfEmpty(0).Max();
        string note = wanted == 0 ? $"{(_skillClass == "" && gear.Kind != "Unit" ? $"{gear.Kind} " : "")}#{gear.Place} of {gear.PlaceTotal}" : wanted == 1 ? $"{gear.Kind} · Lv{level}" : $"{gear.Kind} · {gear.Has} of {wanted}";
        StackPanel? details = null;
        if (_openParts.Contains(key))
        {
            details = new StackPanel { Margin = new Thickness(0, 0, 0, 3) };
            details.Children.Add(FactChips(gear.Rank, gear.Place, gear.PlaceTotal, gear.Kind, gear.Elements, ghostText));
            foreach (var skill in gear.Skills.OrderByDescending(s => s.Match))
            {
                details.Children.Add(BuildSkillLine(skill, ghostText));
                AddSkillContents(details, skill, 19, ghostText);
            }
            if (gear.Missing.Count > 0) details.Children.Add(PlannerText($"Missing {string.Join(", ", gear.Missing)}", NornPalette.Slate200, ghostText, wrap: true));
        }
        return BuildLine(gear.Name, gear.Equipped ? $"{note} · equipped" : note, NornPalette.White, gear.Equipped ? NornPalette.Emerald300 : NornPalette.Muted(ghostText),
            details, () => ToggleOpen(key), "Its skills and where it is in the game", ghostText);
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
