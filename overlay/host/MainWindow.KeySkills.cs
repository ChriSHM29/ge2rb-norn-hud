using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Key skills of a build, by what is left to do: what changes, what is missing and what is already at Lv10.
public partial class MainWindow
{
    private void OpenSkill(int id)
    {
        // From the results of a search, the way back is those results
        string text = SearchBox.Text.Trim();
        _backToSearch = _searchOpen && text.Length >= 2 ? text : "";
        _searchOpen = true;
        _openParts.Remove("skills:add");
        SearchBox.Text = "";
        (_skillKind, _skillClass) = ("", "");
        _wantedSkills.Clear();
        _wantedSkills.Add(id);
        BodyScroll.ScrollToTop();
        _ = SearchSkillsAsync();
    }

    private void RenderKeySkills(List<BuildSkill> skills, Func<BuildSkill, int> from, Func<BuildSkill, int> to, bool endGame, bool ghostText)
    {
        var changes = skills.Where(s => from(s) != to(s)).OrderBy(s => to(s) < from(s)).ToList();
        var same = skills.Where(s => from(s) == to(s)).ToList();
        // The Abandoned God Arcs are matched to the set you can wear now
        SkillArc? Ready(BuildSkill s) => !endGame && s.Arc?.Piece is { Length: > 0 } ? s.Arc : null;
        var missing = same.Where(s => to(s) <= 0).OrderBy(s => Ready(s) == null).ToList();
        int ready = missing.Count(s => Ready(s) != null);
        var partly = same.Where(s => to(s) is > 0 and < 10).ToList();
        var full = same.Where(s => to(s) >= 10).ToList();
        string Of(int n) => $"{n} of {skills.Count} key skills";

        if (changes.Count > 0) AddBuildTitle("What changes", endGame ? "now → end game" : "after crafting", ghostText);
        foreach (var skill in changes) BodyStack.Children.Add(BuildSkillLevel(skill, from(skill), to(skill), ghostText, Ready(skill)));

        if (missing.Count > 0) AddBuildTitle("Still missing", ready > 0 ? $"{ready} of {missing.Count} ready to install" : Of(missing.Count), ghostText);
        if (ready > 0)
        {
            var help = PlannerText($"In green, the ones on your Abandoned God Arcs. {InGame}", NornPalette.Slate200, ghostText, wrap: true);
            help.Margin = new Thickness(0, 0, 0, 6);
            BodyStack.Children.Add(help);
        }
        foreach (var skill in missing) BodyStack.Children.Add(BuildMissingSkill(skill, skills, endGame, ghostText));

        if (partly.Count > 0) AddBuildTitle("Below Lv10", Of(partly.Count), ghostText);
        foreach (var skill in partly) BodyStack.Children.Add(BuildSkillLevel(skill, to(skill), to(skill), ghostText, Ready(skill)));

        if (full.Count == 0) return;
        AddBuildTitle("At Lv10", Of(full.Count), ghostText);
        var chips = new WrapPanel();
        foreach (var skill in full)
            chips.Children.Add(Chip($"✓ {skill.Name}", NornPalette.Emerald300, Color.FromRgb(52, 211, 153), ghostText, skill.Text));
        BodyStack.Children.Add(chips);
    }

    private static string ArcText(SkillArc arc, string skill) =>
        $"You have it{(arc.Name == skill ? "" : $" inside {arc.Name}")}: Lv{arc.Level}";

    private const string InGame = "In the game: Craft, Install Skill, sorted By Acquisition";

    private static string ArcWhere(SkillArc arc) => arc.Place == 0 ? "" : $"{arc.List} list, {arc.Place} of {arc.PlaceTotal} ({arc.Kind})";

    // Installing uses up the God Arc: the same one cannot go to the set you wear and to the end-game set
    private static string ArcClash(SkillArc arc) =>
        arc.WantedFor != "" ? $"Your only Lv{arc.Level}. End game wants it for {arc.WantedFor}, rank {arc.WantedRank}"
        : arc.UsedOn != "" ? $"Your only Lv{arc.Level}. Now uses it on {arc.UsedOn}" : "";

    private const string ClashTip = "Installing uses up the God Arc. Install it now if you will keep using the piece you wear, or keep it if you will craft the other one soon";

    private static string ArcPlace(SkillArc arc) => arc.Over == "" ? $"Install it on {arc.Piece}, in a free slot" : $"Install it on {arc.Piece}, over {arc.Over}";

    // A skill the set lacks: the Abandoned God Arc you can install right now, or how the end-game set gets it
    private Border BuildMissingSkill(BuildSkill skill, List<BuildSkill> all, bool endGame, bool ghostText)
    {
        var source = endGame ? null : skill.Source;
        var arc = endGame ? null : skill.Arc;
        bool ready = arc is { Piece.Length: > 0 };
        bool plan = !ready && source?.Kind == "craft" && _state.ShowPlanner, search = !plan;
        string how = source?.Kind switch
        {
            "own" => $"On your {source.Name}, in the end-game set",
            "craft" => $"Comes with {source.Name}",
            "install" when source.Name == skill.Name => $"Look for an Abandoned God Arc with it, for the {source.Slot.ToLowerInvariant()}",
            "install" => $"Look for {source.Name} on an Abandoned God Arc, for the {source.Slot.ToLowerInvariant()}: it includes this skill",
            _ => endGame ? "This set does not reach it" : "The end-game set does not use it either",
        };
        string note = ready ? "INSTALL NOW"
            : source?.Kind == "craft" ? source.Steps == 1 ? "1 CRAFT" : $"{source.Steps} CRAFTS"
            : source?.Kind == "install" || search ? "FIND" : "";

        var card = new StackPanel();
        var head = new DockPanel();
        if (note != "")
        {
            var right = PlannerText(plan || search ? $"{note} ›" : note, ready ? NornPalette.Emerald300 : NornPalette.Sky200, ghostText, NornType.Small, true, true);
            right.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
        }
        head.Children.Add(PlannerText(skill.Name, NornPalette.White, ghostText, bold: true, wrap: true));
        card.Children.Add(head);
        void Line(string text, Brush brush, bool bold = false)
        {
            var line = PlannerText(text, brush, ghostText, bold: bold, wrap: true);
            line.Margin = new Thickness(0, 2, 0, 0);
            card.Children.Add(line);
        }
        if (ready)
        {
            Line(ArcText(arc!, skill.Name), NornPalette.Emerald300, true);
            Line(ArcPlace(arc!), NornPalette.Slate100);
            Line(ArcWhere(arc!), NornPalette.Sky200);
            if (ArcClash(arc!) is { Length: > 0 } clash) Line(clash, NornPalette.CritGold);
        }
        else
        {
            Line(how, NornPalette.Slate200);
            if (arc != null) Line($"{(arc.Name == skill.Name ? "Yours" : $"Your {arc.Name}")} (Lv{arc.Level}) goes on a {(arc.List == "Melee Weapon" ? "blade" : arc.List.ToLowerInvariant())}, and this set has none", NornPalette.Slate200);
        }
        // "Burst: Combo Master" and "Combo Master" are easy to mix up
        string plain = skill.Name.StartsWith("Burst: ") ? skill.Name[7..] : "";
        if (all.Any(s => s.Name == plain)) Line($"Not the same as {plain}: this one only works in Burst", NornPalette.Slate200);

        string tip = plan ? "See its next craft" : ready && search ? "See all your Abandoned God Arcs with it"
            : search ? "See which God Arcs have it and where to get it" : "";
        int id = !ready && source?.Kind == "install" ? source.Id : skill.Id;
        var row = PlannerRow(card, ghostText, plan ? () => PlanCraft(source!.NextId, source.Id) : search ? () => OpenSkill(id) : null,
            tip == "" ? skill.Text : $"{skill.Text}\n{tip}");
        row.Margin = new Thickness(0, 0, 0, 5);
        row.Padding = new Thickness(9, 6, 9, 7);
        if (ready)
        {
            row.BorderBrush = NornPalette.Emerald300;
            row.BorderThickness = new Thickness(3, 0, 0, 0);
            row.Padding = new Thickness(6, 6, 9, 7);
        }
        return row;
    }
}
