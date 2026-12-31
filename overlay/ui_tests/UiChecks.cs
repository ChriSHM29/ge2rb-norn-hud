using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// Click checks of the real window. run_ui_checks.py adds this file to a copy of the host; the product never has it.
internal static class UiChecksStart
{
    [ModuleInitializer]
    internal static void Hook()
    {
        // It does not take the focus from what the user is doing
        Window.ShowActivatedProperty.OverrideMetadata(typeof(MainWindow), new FrameworkPropertyMetadata(false));
        EventManager.RegisterClassHandler(typeof(MainWindow), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((window, _) => ((MainWindow)window).RunUiChecks()));
    }
}

public partial class MainWindow
{
    private const int ApegaII = 5455, ApegaPlatinum = 8905;
    private const string Scotch = "m-230-scotch-opening";

    private readonly List<object> _checks = new();
    private readonly HttpClient _test = new() { BaseAddress = new Uri($"http://127.0.0.1:{Port}/test/") };
    private string _group = "";

    internal async void RunUiChecks()
    {
        string output = Environment.GetEnvironmentVariable("NORN_UI_CHECKS")!;
        string only = Environment.GetEnvironmentVariable("NORN_UI_ONLY") ?? "";
        await Until(() => _client.Connected && _state.Goals.Synced, 15000);
        foreach (var (name, group) in new (string, Func<Task>)[]
        {
            ("Next", CheckNext), ("BUILDS", CheckBuilds), ("Key skills", CheckKeySkills), ("Goals", CheckGoals), ("Craft line", CheckCraftLine), ("Next hunt", CheckNextHunt),
            ("SKILLS", CheckSkills), ("Notices", CheckNotices), ("MISSION", CheckMission), ("Combat", CheckCombat), ("Search", CheckFind), ("Failed clicks", CheckFailedClicks),
        })
        {
            if (only != "" && !name.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            _group = name;
            try
            {
                await StartGroup();
                await group();
            }
            catch (Exception ex)
            {
                Record("stopped halfway", false, $"{ex.Message} {ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("UiChecks.cs"))?.Trim()}");
            }
        }
        File.WriteAllText(output, JsonSerializer.Serialize(_checks), Encoding.UTF8);
        Close();
    }

    // ------------------------------------------------------------------ tools
    private void Record(string name, bool ok, object? detail) =>
        _checks.Add(new { group = _group, name, ok, detail = ok ? "" : $"{detail}{(_isHidden ? " (the window was minimized)" : "")}" });

    /// <summary>Waits for something to become true, so a slow computer does not fail and a fast one does not wait.</summary>
    private async Task<bool> Until(Func<bool> done, int ms = 6000)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; await Task.Delay(40))
        {
            UpdateLayout();
            if (done()) return true;
        }
        return false;
    }

    private async Task Expect(string name, Func<bool> done, Func<object?>? detail = null) => Record(name, await Until(done), detail?.Invoke());

    private async Task Press(string what, Func<Border?> find)
    {
        if (!await Until(() => find() != null)) throw new InvalidOperationException($"Not on screen: {what}");
        var border = find()!;
        foreach (var ev in new[] { MouseLeftButtonDownEvent, MouseLeftButtonUpEvent })
            border.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = ev });
        UpdateLayout();
    }

    private Task PressButton(string text) => Press(text, () => ButtonOf(text));
    private Task PressRow(string text) => Press(text, () => RowOf(text));

    private static IEnumerable<T> Inside<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T found) yield return found;
            foreach (var deeper in Inside<T>(child)) yield return deeper;
        }
    }

    private Border? ButtonOf(string start) => Inside<Border>(OuterGrid).FirstOrDefault(b => b.Child is NornText t && t.Text.StartsWith(start));
    private Border? RowOf(string text) => BodyStack.Children.OfType<Border>().FirstOrDefault(b => b.Child is not NornText && Inside<NornText>(b).Any(t => t.Text == text));
    private bool Shows(string part) => Inside<NornText>(BodyStack).Any(t => t.Text.Contains(part));
    private double HeightOf(string row) => RowOf(row)?.ActualHeight ?? 0;

    private async Task Test(string path, object body) =>
        (await _test.PostAsync(path, new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json"))).EnsureSuccessStatusCode();

    private async Task StartGroup()
    {
        (_searchOpen, _settingsOpen, _planOpen, _pickingCraft, _buildFinal, _gearOverrideOpen) = (false, false, false, false, false, false);
        _openParts.Clear();
        _wantedSkills.Clear();
        SearchBox.Text = "";
        _skillResult = null;
        await _client.PostConfigAsync(new { compact = false, uiStyle = "tactical", opacity = .94, uiScale = 1.0, prepWidth = 436, prepMaxHeight = 900, prepTab = "mission" });
        RenderAll();
    }

    private async Task OpenBuild(string id)
    {
        OpenPrepTab("builds");
        await Until(() => _state.PrepTab == "builds");
        _buildFinal = false;
        ChangeBuild(() => _buildId = id);
        if (!await Until(() => _build?.Build == id, 15000)) throw new InvalidOperationException($"The {id} build did not load");
    }

    private async Task<GearSkill> SkillNamed(string name)
    {
        var found = await _client.SearchGearSkillsAsync(Array.Empty<int>(), name, "", "");
        return found!.Skills.Concat(found.Others).First(s => s.Name == name);
    }

    private void AddGearGoal(int id) => MarkGoal("gear", new List<int> { id }, true);

    private async Task ClearGoals()
    {
        MarkGoal("gear", _state.Goals.Gear.Select(g => g.Id).ToList(), false);
        MarkGoal("skills", _state.Goals.Skills.Select(s => s.Id).ToList(), false);
        await Until(() => _state.Goals.Count == 0);
    }

    // ----------------------------------------------------------------- checks
    private async Task CheckNext()
    {
        var craft = (await _client.SearchCraftableAsync("", "Shield")).First(c => c.Ready && c.Owned == 0);
        AddGearGoal(craft.Id);
        await OpenBuild("melee");
        await Until(() => _state.Goals.Now.Count > 0);
        int upgrades = _build!.Installs.Count + SetCrafts(_build, true).Count;
        await Expect("BUILDS says how many upgrades there are", () => RowOf($"{upgrades} upgrades") != null && !Shows("Do this now"), () => upgrades);
        await PressRow($"{upgrades} upgrades");
        await Expect("and opens Next", () => _state.PrepTab == "planner" && Shows("Before you leave") && Shows("Your goals"));

        var steps = NextSteps(false);
        await PressButton($"Show all {steps.Count}");
        var titles = Inside<NornText>(BodyStack).Select(t => t.Text).Where(t => t.StartsWith("Install ") || t.StartsWith("Craft ")).ToList();
        var first = _build.Installs.Where(i => i.Arc!.Over == "").Select(i => $"Install {i.Arc!.Name}").ToHashSet();
        int firstCraft = titles.FindIndex(t => t.StartsWith("Craft "));
        await Expect("every step is listed", () => titles.Count == steps.Count && titles.Contains($"Craft {craft.Name}"), () => string.Join(", ", titles));
        await Expect("what takes nothing away goes before the crafts, and the rest after", () => firstCraft >= 0 && titles.Take(firstCraft).All(first.Contains)
            && titles.Skip(firstCraft).SkipWhile(t => t.StartsWith("Craft ")).All(t => t.StartsWith("Install ")), () => string.Join(", ", titles));
        var arc = _build.Installs[0].Arc!;
        await Expect("an install says where the God Arc is", () => Shows($"{arc.List} list, {arc.Place} of {arc.PlaceTotal}"), () => arc.Name);

        await PressRow($"Craft {craft.Name}");
        await Expect("a craft opens its materials", () => _planOpen && _state.Planner?.Id == craft.Id);
        await PressButton("‹ Next");
        await PressRow($"Install {arc.Name}");
        await Expect("an install opens its skill", () => _searchOpen && _wantedSkills.SequenceEqual(new[] { _build.Installs[0].SkillId }));

        await PressButton("‹ Next");
        await Expect("and the way back is Next", () => !_searchOpen && Shows("Before you leave"));

        await Test("report", new { mission = Scotch });
        await Expect("the hunt report shows the first step", () => _state.PrepTab == "mission" && Shows("Do this next") && Inside<NornText>(BodyStack).Any(t => titles.Contains(t.Text)));
        await PressButton("All ");
        await Expect("and leads to the list", () => _state.PrepTab == "planner" && Shows("Before you leave"));
        await _client.PostConfigAsync(new { closeReport = true });

        await _client.PostConfigAsync(new { showPlanner = false });
        await OpenBuild("melee");
        await Expect("without the Next module BUILDS keeps the list", () => ButtonOf("Next") == null && Shows("Do this now") && Shows($"{arc.List} list, {arc.Place} of {arc.PlaceTotal}"));
        await _client.PostConfigAsync(new { showPlanner = true });
        await ClearGoals();
    }

    private async Task CheckBuilds()
    {
        await OpenBuild("melee");
        int closed = BodyStack.Children.Count;
        await PressRow("Key skills");
        await Expect("Key skills opens", () => BodyStack.Children.Count > closed + 3);
        await PressRow("Key skills");
        await Expect("Key skills closes", () => BodyStack.Children.Count == closed);

        string piece = _build.Slots[0].Now!.Name;
        double low = HeightOf(piece);
        await PressRow(piece);
        await Expect("a piece opens", () => HeightOf(piece) > low + 20);

        await PressButton("End game");
        await PressButton("Set as goal");
        await Expect("the end-game set becomes your goals", () => _state.Goals.Gear.Count == _build.Final!.Total && ButtonOf("✓ In your goals") != null, () => _state.Goals.Gear.Count);

        await Press("the styles", () => BodyStack.Children.OfType<WrapPanel>().FirstOrDefault()?.Children.OfType<Border>().First());
        await Press("a style", () => Inside<UniformGrid>(BodyStack).FirstOrDefault()?.Children.OfType<Border>().ElementAt(1));
        await Expect("picking a style closes the list", () => _buildId == "gun" && !Inside<UniformGrid>(BodyStack).Any(), () => _buildId);

        await OpenBuild("melee");
        BodyScroll.ScrollToVerticalOffset(60);
        UpdateLayout();
        double place = BodyScroll.VerticalOffset;
        int Level() => _build!.Skills.First(s => s.Name == "Burst: Combo Master").Now;
        int before = Level();
        await Test("install", new { name = "Burst: Combo Master" });
        await Expect("BUILDS follows what you install", () => before == 0 && Level() == 10, () => $"{before} -> {Level()}");
        await Expect("without moving the list", () => Math.Abs(BodyScroll.VerticalOffset - place) < 1);
        await ClearGoals();
    }

    private async Task CheckKeySkills()
    {
        List<string> Labels() => Inside<NornText>(BodyStack).Select(t => t.Text).Where(t => t == "INSTALL NOW ›" || t == "FIND ›" || t.EndsWith("CRAFT ›") || t.EndsWith("CRAFTS ›")).ToList();
        Border? Missing(string label) => BodyStack.Children.OfType<Border>().FirstOrDefault(b => Inside<NornText>(b).Any(t => t.Text.Contains(label)) && b.Child is StackPanel);

        await OpenBuild("gun");
        _openParts.Add("keys");
        RenderAll();
        await Expect("missing skills say what to do", () => Labels().Count > 0);
        await Expect("the ones you can install go first", () => Labels().SkipWhile(l => l == "INSTALL NOW ›").All(l => l != "INSTALL NOW ›"), () => string.Join(", ", Labels()));

        await Press("INSTALL NOW", () => Missing("INSTALL NOW"));
        await Expect("INSTALL NOW opens your God Arcs with it", () => _searchOpen && _wantedSkills.Count == 1 && _skillResult?.Arcs.Count > 0);

        // Not every style has one with this save
        foreach (string style in new[] { "gun", "melee", "status", "tank", "support", "loot" })
        {
            await OpenBuild(style);
            if (Labels().Any(l => l.Contains("CRAFT"))) break;
        }
        await Press("CRAFT", () => Missing("CRAFT"));
        await Expect("CRAFT opens the planner", () => _state.PrepTab == "planner" && _state.Planner != null && _planOpen);
    }

    private async Task CheckGoals()
    {
        AddGearGoal(ApegaPlatinum);
        PlanCraft(ApegaII, ApegaPlatinum);
        await Expect("a goal opens on its next craft", () => _state.PrepTab == "planner" && _state.Planner?.Id == ApegaII && ButtonOf("✓ In your goals") != null);

        await PressButton("✓ In your goals");
        await Expect("it can be removed", () => _state.Goals.Count == 0);
        await PressButton("‹ Next");
        await Expect("and stays under Last opened", () => !_planOpen && RowOf("Apega Platinum") != null);

        await PressButton("+ Add a goal");
        PlannerSearchBox.Text = "lykarion w";
        await PressRow("Lykarion W");
        await Expect("a search adds a goal and opens it", () => _state.Goals.Gear.Any(g => g.Name == "Lykarion W") && _planOpen && FinalOf(_state.Planner!).Name == "Lykarion W");
        await PressButton("‹ Next");
        var goal = _state.Goals.Gear.First();
        await PressRow(goal.Name);
        await Expect("a goal of the list opens", () => _planOpen && _state.Planner?.Id == goal.NextId);
        await ClearGoals();
    }

    private async Task CheckCraftLine()
    {
        _openParts.Add("line");
        PlanCraft(ApegaII, ApegaPlatinum);
        await Until(() => _state.Planner?.Id == ApegaII);
        await Press("Apega Silver", () => Inside<Border>(BodyStack).FirstOrDefault(b => b.Child is DockPanel d && d.Children.OfType<NornText>().Any(t => t.Text.StartsWith("Apega Silver"))));
        await Expect("a piece of the line opens", () => _state.Planner is { Name: "Apega Silver", Final.Id: ApegaPlatinum }, () => _state.Planner?.Name);
        await PressButton("Set as goal");
        await Expect("the goal is the last piece", () => _state.Goals.Gear.Any(g => g.Id == ApegaPlatinum));
        PlanCraft(ApegaII);
        await Expect("a step of a goal remembers it", () => _state.Planner?.Id == ApegaII && _state.Planner.Final?.Id == ApegaPlatinum);
        await ClearGoals();
    }

    private async Task CheckNextHunt()
    {
        var found = await _client.SearchCraftableAsync("marchosias w", "");
        AddGearGoal(found.First(f => f.Name == "Marchosias W").Id);
        OpenPrepTab("planner");
        await Expect("hunts of the ranks you play go first", () => _state.Goals.Hunts.Any(h => !h.Above) && _state.Goals.Hunts.TakeWhile(h => !h.Above).All(h => h.Rank <= _state.Goals.TopRank),
            () => string.Join(", ", _state.Goals.Hunts.Select(h => $"{h.Name} {h.Rank}")));
        var far = _state.Goals.Hunts.FirstOrDefault(h => h.Above);
        string button = $"{_state.Goals.Hunts.Count(h => h.Above)} above rank {_state.Goals.TopRank}";
        await Expect("higher ones wait behind a button", () => far != null && !Shows(far.Name) && ButtonOf(button) != null);
        await PressButton(button);
        await Expect("and it shows them", () => Shows(far!.Name));
        var second = _state.Goals.Hunts.Where(h => !h.Above).ElementAt(1);
        bool hidden = !Shows(second.Name);
        await PressButton($"{_state.Goals.Hunts.Count(h => !h.Above) - 1} more");
        await Expect("the other hunts open too", () => hidden && Shows(second.Name));

        string first = _state.Goals.Hunts[0].MissionId;
        await PressButton("Not this one");
        await Expect("Not this one hides it", () => _state.Goals.Skipped.Contains(first) && _state.Goals.Hunts.All(h => h.MissionId != first));
        await PressButton("Bring back");
        await Expect("and it can come back", () => _state.Goals.Hunts.Any(h => h.MissionId == first));
        await PressButton("See mission");
        await Expect("See mission opens its briefing", () => _state.PrepTab == "mission" && _state.Briefing?.Mission?.Id == first);
        await ClearGoals();
    }

    private async Task CheckSkills()
    {
        await PressButton("⌕");
        await Expect("with nothing typed it lists your skills", () => Shows("Your skills") && SkillKinds.IsVisible && !PrepTabsBar.IsVisible && ButtonOf("Show all") != null);
        int few = BodyStack.Children.Count;
        await PressButton("Show all");
        await Expect("Show all opens the list", () => BodyStack.Children.Count > few + 10);
        await PressButton("Show less");
        await Expect("Show less closes it", () => BodyStack.Children.Count == few);

        await PressRow(_skillResult!.Skills[0].Name);
        await Expect("a skill of the list opens", () => _wantedSkills.Count == 1 && _skillResult!.Wanted.Count == 1);
        OpenSkill((await SkillNamed("Athlete")).Id);
        await Until(() => _skillResult?.Wanted.FirstOrDefault()?.Name == "Athlete");
        int worn = _skillResult!.Arcs.Count(a => a.Worn != "");
        await Expect("the count is the one of the list", () => worn > 0 && Shows($"{worn} for what you wear"), () => worn);

        await PressRow("Add another skill");
        SearchBox.Text = "medic";
        await Expect("while adding, typing looks for skills only", () => Shows("Add a skill") && _skillResult != null && SkillMatches(_skillResult).FirstOrDefault()?.Name == "Medic");
        await PressRow("Medic");
        await Expect("another one is added", () => _wantedSkills.Count == 2 && SearchBox.Text == "" && _skillResult!.Wanted.Count == 2);
        await PressButton("Medic");
        await Expect("and removed", () => _wantedSkills.Count == 1 && _skillResult!.Wanted.Count == 1);
        await PressButton("Athlete");
        await Expect("without any it lists your skills again", () => _wantedSkills.Count == 0 && Shows("Your skills"));

        await Press("Blade", () => SkillKinds.Children.OfType<Border>().FirstOrDefault());
        await Expect("a type lists your gear", () => _skillKind == "Blade" && _skillResult!.Gear.Count > 0);
        string piece = _skillResult!.Gear[0].Name;
        double low = HeightOf(piece);
        await PressRow(piece);
        await Expect("a piece opens", () => HeightOf(piece) > low + 15);
        await Press("Blade", () => SkillKinds.Children.OfType<Border>().FirstOrDefault());
        await Until(() => _skillKind == "");
        await PressButton("‹ Mission");
        await Expect("and it goes back to the tab", () => !_searchOpen && PrepTabsBar.IsVisible && ButtonOf("Skills") == null);
    }

    private async Task CheckNotices()
    {
        OpenSkill((await SkillNamed("Burst: DEF")).Id);
        await PressButton("Set as goal");
        await Expect("a skill becomes a goal", () => _state.Goals.Skills.Count == 1);
        await Until(() => _skillResult?.Craft.Count > 0);
        int seq = _state.PlannerAlert?.Seq ?? 0;
        await Test("give", new { name = _skillResult!.Craft[0].Name });
        await Expect("crafting it is announced", () => _state.PlannerAlert?.Seq > seq && _state.PlannerAlert.Title == "SKILL OBTAINED", () => _state.PlannerAlert?.Title);
        await Expect("over the game", () => _craftToast?.IsVisible == true);

        MarkGoal("skills", new List<int> { (await SkillNamed("Melee Attack Speed")).Id }, true);
        await Until(() => _state.Goals.Skills.Count == 2);
        await Task.Delay(1700); // the storage is read every 1.5 s, and what you already had is not news
        seq = _state.PlannerAlert!.Seq;
        await Test("arc", new { name = "Melee Attack Speed", level = 9 });
        await Expect("finding one is announced", () => _state.PlannerAlert!.Seq > seq && _state.PlannerAlert.Title == "SKILL FOUND", () => _state.PlannerAlert?.Title);
        await ClearGoals();
    }

    private async Task CheckMission()
    {
        await _client.SelectMissionAsync(Scotch);
        await Expect("it says what to take", () => _state.Briefing?.Mission?.Id == Scotch && _state.Briefing.Take != null && RowOf("Where to hit") != null && GearSection.Visibility != Visibility.Visible);
        var best = _state.Briefing!.Take!.Blade!.Best;
        await Expect("the blade with the most damage is told first", () => RowOf($"{(best.Equipped ? "Keep" : "Take")} {best.Name}") != null && best.Damage > 0 && Shows("damage here"), () => best.Name);
        await PressRow($"{(best.Equipped ? "Keep" : "Take")} {best.Name}");
        await Expect("a click tells how it was chosen", () => Shows("damage formula"));
        await PressRow($"{(best.Equipped ? "Keep" : "Take")} {best.Name}");
        int few = BodyStack.Children.Count, enemies = _state.Briefing!.Targets.Count;
        await PressButton("Show all");
        await Expect("every enemy is listed", () => BodyStack.Children.Count == few + enemies - 3, () => enemies);
        double low = HeightOf("Quadriga");
        await PressRow("Quadriga");
        await Expect("an enemy opens", () => HeightOf("Quadriga") > low + 30);
        await PressRow("Elements");
        await Expect("Elements opens", () => Shows("They attack with"));
        await PressRow("Where to hit");
        await Expect("other weapons can be picked", () => GearSection.IsVisible && GearOverrideDrawer.IsVisible);
        _gearOverrideOpen = false;
        await _client.PostConfigAsync(new { blade = "Long Blade", autoEquip = false });
        await Expect("weapons picked by hand are told", () => GearSection.IsVisible && _state.Blade == "Long Blade");
        await _client.PostConfigAsync(new { blade = "Short Blade", autoEquip = true });
    }

    private async Task CheckCombat()
    {
        await _client.SelectMissionAsync(Scotch);
        await Until(() => _state.Briefing?.Mission?.Id == Scotch);
        foreach (string style in new[] { "ghost", "tactical" })
        {
            await _client.PostConfigAsync(new { compact = true, uiStyle = style, combatWidth = 352, combatMaxHeight = 430 });
            await Expect($"{style}: every enemy fits", () => _isCompact && _activeStyle == style && _state.Briefing!.Targets.All(t => Shows(t.Name)) && BodyScroll.ExtentHeight <= BodyScroll.ViewportHeight + 1,
                () => $"{BodyScroll.ExtentHeight} in {BodyScroll.ViewportHeight}");
            await Expect($"{style}: no text under 12", () => Inside<NornText>(BodyStack).All(t => t.FontSize >= 12), () => Inside<NornText>(BodyStack).Min(t => t.FontSize));
        }
        int Numbers() => Inside<NornText>(BodyStack).Count(t => t.Text.Contains("crit 21%"));
        await _client.PostConfigAsync(new { uiStyle = "ghost", dpsEnabled = true });
        await Expect("with many enemies only you have more numbers", () => _state.DpsEnabled && Numbers() == 1 && Shows("max 1,617") && Shows("372 hits"), () => Numbers());
        await Expect("in the free strip of the game", () => ActualHeight <= FreeStrip() + 2, () => $"{ActualHeight} in {FreeStrip()}");
        await _client.PostConfigAsync(new { uiStyle = "tactical" });
        await Expect("tactical, with many enemies: only you have them", () => _activeStyle == "tactical" && Numbers() == 1, () => Numbers());
        await Expect("and nothing is cut", () => BodyScroll.ExtentHeight <= BodyScroll.ViewportHeight + 1, () => $"{BodyScroll.ExtentHeight} in {BodyScroll.ViewportHeight}");
        await _client.PostConfigAsync(new { dpsOnly = true });
        await Expect("with only the meter everyone has them", () => _isDpsOnly && Numbers() == 3, () => Numbers());
        await Expect("the poison of a player is with his numbers", () => Inside<NornText>(BodyStack).Any(t => t.Text.Contains("poison 1,200") || t.Text.Contains("poison 1.2k")), () => string.Join(" | ", Inside<NornText>(BodyStack).Select(t => t.Text).Where(t => t.Contains("crit"))));
        await Expect("poison has its own line", () => Shows("Poison") && !Shows("Poison and traps") && Shows("5,000 · 5%"));
        foreach (string style in new[] { "tactical", "perimeter" })
        {
            await _client.PostConfigAsync(new { uiStyle = style });
            await Expect($"{style}: also", () => _activeStyle == style && Numbers() == 3, () => Numbers());
        }
        // In the room of another, the damage of the others is not known, and that is what it says
        int Unknown() => Inside<NornText>(BodyStack).Count(t => t.Text == "—");
        await Test("guest", new { on = true });
        foreach (string style in new[] { "ghost", "tactical", "perimeter" })
        {
            await _client.PostConfigAsync(new { uiStyle = style });
            await Expect($"{style}: a guest only sees your damage and the rest", () => _activeStyle == style && Unknown() == 2 && Numbers() == 1
                && Shows("Rest of the party") && Shows("70.0k · 67%") && !Shows("Poison") && !Inside<NornText>(BodyStack).Any(t => t.Text is "1" or "2" or "3"), () => $"{Unknown()} unknown, {Numbers()} with numbers: {string.Join(" | ", Inside<NornText>(BodyStack).Select(t => t.Text))}");
        }
        await Test("guest", new { on = false });
        await _client.PostConfigAsync(new { compact = false, uiStyle = "ghost", dpsOnly = false, dpsEnabled = false });
        await Until(() => !_isCompact && _activeStyle == "ghost");

        // The lobby panel on top of where the game has its clock during a mission
        bool Free() => !CoversGameHud(_dock, Width, GameArea(_state.GameRect, VisualTreeHelperDpiScale()));
        _docks.Clear();
        _dock = new PanelDock(true, 1900, false, 30);
        PlaceFromDock();
        bool covers = !Free();
        await _client.PostConfigAsync(new { compact = true });
        await Expect("the combat panel leaves the HUD of the game free", () => _isCompact && covers && Free(), () => _dock);
        await _client.PostConfigAsync(new { compact = false });
        await Expect("and the other one stays where you put it", () => !_isCompact && _dock == new PanelDock(true, 1900, false, 30), () => _dock);
        _docks.Clear();
        _dock = new PanelDock(false, 40, false, 500);
        await _client.PostConfigAsync(new { compact = true });
        await Expect("a place that covers nothing is kept", () => _isCompact && _dock == new PanelDock(false, 40, false, 500), () => _dock);
        await _client.PostConfigAsync(new { compact = false });
        await Until(() => !_isCompact);
    }

    private async Task Find(string text)
    {
        SearchBox.Text = text;
        if (!await Until(() => _found?.Query == text)) throw new InvalidOperationException($"No answer for {text}");
        UpdateLayout();
    }

    private void Type(Key key) =>
        SearchBox.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });

    private async Task CheckFind()
    {
        await PressButton("⌕");
        await Expect("it takes the place of the tabs", () => SearchDrawer.IsVisible && !PrepTabsBar.IsVisible && SearchBack.Child is Border { Child: NornText { Text: "‹ Mission" } });

        await Find("athlete");
        var arc = _found!.Arcs.First();
        await Expect("a God Arc says where it is", () => Shows($"{arc.List} list, {arc.Place} of {arc.PlaceTotal}"));
        await PressRow("Athlete");
        await Expect("and opens its skill", () => _searchOpen && SearchBox.Text == "" && _skillResult?.Wanted.FirstOrDefault()?.Name == "Athlete" && Shows("Abandoned God Arcs"));
        await PressButton("‹ Results");
        await Expect("the way back is the search", () => SearchBox.Text == "athlete" && _wantedSkills.Count == 0 && _found?.Query == "athlete" && Shows("Athlete"));
        await PressButton("‹ Mission");
        await PressButton("⌕");
        await Expect("it remembers the text", () => SearchBox.Text == "athlete" && Shows("Athlete"));
        await Find("mars");
        string material = _found!.Materials[0].Name;
        double low = HeightOf(material);
        await PressRow(material);
        await Expect("a material says where to get it", () => HeightOf(material) > low + 15);
        await Expect("longer words wait behind a button", () => !Shows("Marsh") && ButtonOf("2 more with longer words") != null);
        await PressButton("2 more with longer words");
        await Expect("and it shows them", () => Shows("Antiwear Marsh Top"));

        await Find("apega");
        await Expect("crafts from your gear go first", () => _found!.Craft[0].Note == "From your Apega Plasma", () => _found!.Craft[0].Note);
        await PressRow("Apega Solar");
        await Expect("a craft opens in PLANNER", () => !_searchOpen && _state.PrepTab == "planner" && _state.Planner?.Name == "Apega Solar");

        await PressButton("⌕");
        await Find("hannibal");
        string mission = _found!.Missions[0].Id;
        await PressRow(_found.Missions[0].Name);
        await Expect("a mission opens its briefing", () => !_searchOpen && _state.PrepTab == "mission" && _state.Briefing?.Mission?.Id == mission);

        await PressButton("⌕");
        await Find("zzzz");
        await Expect("it says when there is nothing", () => Shows("Nothing in the game is called"));
        await Find("scythe");
        await PressButton("Show all");
        await Expect("a very long list says how many are left", () => Shows("more. Type a longer name"));
        _found!.Known = false;
        await Find("mars");
        _found!.Known = false;
        RenderAll();
        await Expect("without a save it does not say what is yours", () => Shows("Load your save") && !Shows(" yours"));

        await Find("burst");
        Type(Key.Enter);
        await Task.Delay(300);
        await Expect("Enter does not change the mission by accident", () => _searchOpen && _state.Briefing?.Mission?.Id == mission);
        await Find("scotch opening");
        Type(Key.Enter);
        await Expect("Enter opens the only mission", () => !_searchOpen && _state.Briefing?.Mission?.Id == Scotch);
        await PressButton("⌕");
        Type(Key.Escape);
        await Expect("Esc closes it", () => !_searchOpen && PrepTabsBar.IsVisible);
    }

    private async Task CheckFailedClicks()
    {
        await Test("refuse", new { times = 1 });
        await PressButton("Hunts");
        await Expect("one failure is tried again", () => _state.PrepTab == "hunts" && !UpdateBar.IsVisible);
        await Test("refuse", new { times = 2 });
        await PressButton("Mission");
        await Expect("a click that did nothing is told", () => UpdateBar.IsVisible && Inside<NornText>(PrepRoot()).Any(t => t.Text.StartsWith("That did not go through")));
        await Expect("and written in the log", () => File.ReadAllText(Path.Combine(HostLog.Folder, "norn_window.log")).Contains("Could not send /api/config"));
        await Test("refuse", new { times = 0 });
        await PressButton("Mission");
        await Expect("the next one works", () => _state.PrepTab == "mission");

        DependencyObject PrepRoot() => OuterGrid;
    }
}
