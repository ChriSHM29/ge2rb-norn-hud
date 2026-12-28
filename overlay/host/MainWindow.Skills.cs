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
        });
        RenderKindPills(SkillClasses, ClassesOf(_skillKind), _skillClass, ghostText, cls =>
        {
            _skillClass = cls;
            _ = SearchSkillsAsync();
        });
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

    private async Task SearchSkillsAsync()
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
            BodyScroll.ScrollToTop();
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
            BodyStack.Children.Add(chips);
        }
        if (r.Wanted.Count > 0 || _skillKind != "")
        {
            AddPlannerTitle("YOUR GOD ARCS", $"{r.Gear.Count(g => g.Missing.Count == 0)} match", ghostText);
            foreach (var gear in r.Gear) BodyStack.Children.Add(BuildSkillGear(gear, r.Wanted.Count, ghostText));
            if (r.Gear.Count == 0)
                BodyStack.Children.Add(PlannerText(r.Wanted.Count > 0 ? "None of your God Arcs has it." : "You have none of this type.", muted, ghostText, wrap: true));
        }

        bool typing = SkillSearchBox.Text.Trim() != "";
        AddPlannerTitle(r.Wanted.Count > 0 ? "ADD ANOTHER SKILL" : "SKILLS YOU HAVE", "God Arcs", ghostText);
        foreach (var skill in r.Skills)
        {
            var sp = new StackPanel();
            var line = new DockPanel();
            var count = PlannerText($"×{skill.Count}", NornPalette.Slate100, ghostText, bold: true, mono: true);
            count.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
            line.Children.Add(PlannerText(skill.Name, NornPalette.Slate100, ghostText, bold: true));
            sp.Children.Add(line);
            AddSkillContents(sp, skill, 0, ghostText);
            int id = skill.Id;
            BodyStack.Children.Add(PlannerRow(sp, ghostText, () => ToggleWantedSkill(id), skill.Text));
        }
        if (r.Skills.Count == 0)
            BodyStack.Children.Add(PlannerText(typing ? "None of your God Arcs has a skill like that." : "No more skills.",
                muted, ghostText, wrap: true));
    }

    private Border BuildSkillGear(SkillGear gear, int wanted, bool ghostText)
    {
        var muted = NornPalette.Muted(ghostText);
        var sp = new StackPanel();
        var head = new DockPanel();
        if (wanted > 1)
        {
            var score = PlannerText($"{gear.Has}/{wanted}", gear.Has == wanted ? NornPalette.Emerald300 : NornPalette.White, ghostText, bold: true, mono: true);
            score.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(score, Dock.Right);
            head.Children.Add(score);
        }
        head.Children.Add(PlannerText(gear.Name, NornPalette.White, ghostText, bold: true));
        sp.Children.Add(head);
        AddLocation(sp, gear.Kind, gear.Rank, gear.Place, gear.PlaceTotal, gear.Equipped, gear.Elements, 0, ghostText);
        foreach (var skill in gear.Skills)
        {
            sp.Children.Add(BuildSkillLine(skill, ghostText));
            if (skill.Match || wanted == 0) AddSkillContents(sp, skill, 19, ghostText);
        }
        if (gear.Missing.Count > 0)
        {
            var missing = PlannerText($"Missing {string.Join(", ", gear.Missing)}", muted, ghostText, NornType.Small, wrap: true);
            missing.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(missing);
        }
        return PlannerRow(sp, ghostText, null);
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

    // Where to find a part in the game's lists: its class, and its position there (the game sorts them by rank)
    private void AddLocation(StackPanel host, string kind, int rank, int place, int total, bool equipped, List<string> elements,
        double indent, bool ghostText)
    {
        var line = new WrapPanel { Margin = new Thickness(indent, 1, 0, 1) };
        void Add(string text, Brush color, bool bold)
        {
            var t = PlannerText(text, color, ghostText, NornType.Small, bold);
            t.Margin = new Thickness(0, 0, 7, 0);
            line.Children.Add(t);
        }
        Add(kind, NornPalette.Muted(ghostText), false);
        Add($"Rank {rank}", NornPalette.Slate100, true);
        if (place > 0) Add($"#{place} of {total}", NornPalette.Slate100, true);
        foreach (var el in elements) Add(el, NornPalette.ElementStyle(el).fg, true);
        if (equipped) Add("EQUIPPED", NornPalette.Emerald300, true);
        if (place > 0) line.ToolTip = $"Position {place} of {total} among your {kind}s, from the lowest rank to the highest";
        host.Children.Add(line);
    }

    private void AddSkillContents(StackPanel host, GearSkill skill, double indent, bool ghostText)
    {
        void Add(string text, Brush color)
        {
            var line = PlannerText(text, color, ghostText, NornType.Small, wrap: true);
            line.Margin = new Thickness(indent, 1, 0, 0);
            host.Children.Add(line);
        }
        if (skill.Contains.Count > 0) Add("= " + string.Join(" + ", skill.Contains), NornPalette.Muted(ghostText));
        if (skill.Lowers.Count > 0) Add("Lowers " + string.Join(", ", skill.Lowers), NornPalette.Rose300);
    }
}
