using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// Build Planner: pick a piece of gear, see which materials are in the storage and where to farm the rest.
public partial class MainWindow
{
    private static readonly string[] PlannerKindNames = { "Blade", "Gun", "Shield", "Unit", "Top", "Bottom" };

    private List<CraftHit> _craftHits = new();
    private CancellationTokenSource? _craftSearchCts;
    private string _craftKind = "";
    private bool _pickingCraft;
    private int _craftAlertSeq;
    private int _storageVersion;
    private CraftToastWindow? _craftToast;

    private void ShowCraftAlert(TelemetryState st)
    {
        int seq = st.PlannerAlert?.Seq ?? 0;
        if (seq > _craftAlertSeq && !_isHidden && st.ShowPlanner && st.CraftAlerts)
        {
            _craftToast ??= new CraftToastWindow();
            _craftToast.Announce(st.PlannerAlert!, st.GameRect, st.Scale);
        }
        _craftAlertSeq = seq;
    }

    // Installing a skill or crafting changes what the open tab has to say
    private void FollowStorage(TelemetryState st)
    {
        if (st.StorageVersion == _storageVersion) return;
        _storageVersion = st.StorageVersion;
        if (st.PrepTab == "builds" && _build != null) _ = LoadBuildAsync();
        if (st.PrepTab == "skills" && _skillResult != null) _ = SearchSkillsAsync(keepPlace: true);
    }

    private void OpenPrepTab(string prepTab)
    {
        BodyScroll.ScrollToTop();
        _ = _client.PostConfigAsync(new { prepTab });
        if (prepTab == "skills") _ = SearchSkillsAsync();
        if (prepTab == "builds") _ = LoadBuildAsync();
        if (prepTab == "hunts") _ = LoadHuntsAsync();
    }

    private void SetCraftTarget(int? plannerTarget)
    {
        _onGoals = false;
        _pickingCraft = false;
        _craftKind = "";
        _craftHits.Clear();
        PlannerSearchBox.Text = "";
        BodyScroll.ScrollToTop();
        _ = _client.PostConfigAsync(new { plannerTarget });
    }

    private void RenderPrepTabs(TelemetryState st, bool ghostText)
    {
        PrepTabsBar.Visibility = st.ShowPlanner || st.ShowSkills || st.ShowBuilds || st.ShowHunts ? Visibility.Visible : Visibility.Collapsed;
        PrepTabs.Children.Clear();
        PrepTabs.ColumnDefinitions.Clear();
        bool planning = st.PrepTab == "planner", onSkills = st.PrepTab == "skills";
        AddTab("MISSION", "mission", !planning && !onSkills && st.PrepTab is not ("builds" or "hunts"), "Weak points and loadout for the current mission");
        if (st.ShowPlanner) AddTab(st.Planner?.Ready == true ? "PLANNER ✓" : "PLANNER", "planner", planning,
            "Pick gear to craft: what you have, what is missing and where to farm it");
        if (st.ShowSkills) AddTab("SKILLS", "skills", onSkills, "Find which of your God Arcs have the skills you want");
        if (st.ShowBuilds) AddTab("BUILDS", "builds", st.PrepTab == "builds", "Best set for a play style: what to wear now and what to craft next");
        if (st.ShowHunts) AddTab("HUNTS", "hunts", st.PrepTab == "hunts", "Damage of your past hunts, compared with your best");
        SkillSearchPanel.Visibility = onSkills ? Visibility.Visible : Visibility.Collapsed;
        if (onSkills) RenderSkillKinds(ghostText);

        bool picking = planning && !ShowingGoals(st) && (_pickingCraft || st.Planner == null);
        PlannerSearchPanel.Visibility = picking ? Visibility.Visible : Visibility.Collapsed;
        if (!picking) return;
        RenderKindPills(PlannerKinds, PlannerKindNames, _craftKind, ghostText, kind =>
        {
            _craftKind = kind;
            _ = SearchCraftAsync();
        });

        void AddTab(string label, string id, bool on, string tip)
        {
            var tab = NornPalette.MakeClickablePill(
                label,
                on ? NornPalette.Sky200 : NornPalette.Muted(ghostText),
                on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () => OpenPrepTab(id),
                tip);
            ((NornText)tab.Child).HorizontalAlignment = HorizontalAlignment.Center;
            tab.Margin = new Thickness(2, 0, 2, 0);
            tab.Padding = new Thickness(2, 2.5, 2, 2.5);
            // As wide as their text needs, so five fit in the narrowest panel
            Grid.SetColumn(tab, PrepTabs.Children.Count);
            PrepTabs.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(label.Length + 2, GridUnitType.Star) });
            PrepTabs.Children.Add(tab);
        }
    }

    private void RenderKindPills(WrapPanel host, string[] kinds, string current, bool ghostText, Action<string> pick, bool icons = false)
    {
        host.Children.Clear();
        foreach (var kind in kinds)
        {
            bool on = current == kind;
            var pill = NornPalette.MakeClickablePill(
                kind.ToUpperInvariant(),
                on ? NornPalette.Sky200 : NornPalette.Slate200,
                on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
                ghostText,
                () =>
                {
                    pick(on ? "" : kind);
                    RenderAll();
                });
            if (icons)
            {
                var text = pill.Child;
                pill.Child = null;
                var icon = NornIcons.Make(kind, on ? NornPalette.Sky200 : NornPalette.Slate200, 13);
                icon.Margin = new Thickness(0, 0, 4, 0);
                pill.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, text } };
            }
            pill.Margin = new Thickness(0, 0, 4, 3);
            host.Children.Add(pill);
        }
    }

    private async void PlannerSearchBox_TextChanged(object sender, TextChangedEventArgs e) => await SearchCraftAsync();

    private void PlannerSearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _pickingCraft = false;
            RenderAll();
        }
        else if (e.Key == Key.Enter && _craftHits.Count > 0)
        {
            SetCraftTarget(_craftHits[0].Id);
        }
    }

    private async Task SearchCraftAsync()
    {
        _craftSearchCts?.Cancel();
        _craftSearchCts = new CancellationTokenSource();
        var ct = _craftSearchCts.Token;
        string query = PlannerSearchBox.Text.Trim(), kind = _craftKind;
        try
        {
            await Task.Delay(120, ct);
            var hits = query.Length < 2 && kind == "" ? new List<CraftHit>() : await _client.SearchCraftableAsync(query, kind);
            if (ct.IsCancellationRequested) return;
            _craftHits = hits;
            BodyScroll.ScrollToTop();
            RenderAll();
        }
        catch (OperationCanceledException)
        {
            // A newer search replaced this one
        }
    }

    private void RenderPlannerBody(TelemetryState st, bool ghostText)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();
        RenderPlannerSwitch(st, ghostText);
        if (ShowingGoals(st)) RenderGoals(st.Goals, ghostText);
        else if (_pickingCraft || st.Planner == null)
            RenderCraftHits(st, ghostText);
        else
            RenderCraftPlan(st.Planner, ghostText);
    }

    private static NornText PlannerText(string text, Brush fg, bool ghostText, double size = NornType.Body, bool bold = false,
        bool mono = false, bool wrap = false) => new()
        {
            Text = text,
            Foreground = fg,
            GhostOutline = ghostText,
            FontSize = size,
            FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
            FontFamily = mono ? NornPalette.FontMono : NornPalette.FontUi,
            Wrap = wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };

    private Border PlannerRow(UIElement child, bool ghostText, Action? onClick, string? tip = null)
    {
        var row = new Border
        {
            Background = NornPalette.SubtlePillBg(ghostText),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(8, 4, 8, 4),
            Margin = new Thickness(0, 0, 0, 3),
            Child = child,
            ToolTip = tip,
        };
        if (onClick == null) return row;
        row.Cursor = Cursors.Hand;
        row.MouseLeftButtonDown += (_, e) => e.Handled = true;
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return row;
    }

    private void RenderCraftHits(TelemetryState st, bool ghostText)
    {
        if (st.Planner != null)
        {
            var back = NornPalette.MakeClickablePill($"← {st.Planner.Name}", NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText), ghostText, () => { _pickingCraft = false; RenderAll(); }, "Back to your current target");
            back.HorizontalAlignment = HorizontalAlignment.Left;
            back.Margin = new Thickness(0, 0, 0, 6);
            BodyStack.Children.Add(back);
        }
        if (_craftHits.Count == 0)
        {
            bool asked = PlannerSearchBox.Text.Trim().Length >= 2 || _craftKind != "";
            BodyStack.Children.Add(PlannerText(
                asked ? "No craftable gear matches." : "What do you want to craft? Type a name or pick a type above.",
                NornPalette.Muted(ghostText), ghostText, wrap: true));
            return;
        }
        foreach (var hit in _craftHits)
        {
            var dp = new DockPanel();
            string note = hit.Owned > 0 ? "✓ OWNED" : hit.Ready ? "READY" : "";
            if (note != "")
            {
                var tag = PlannerText(note, hit.Owned > 0 ? NornPalette.Emerald300 : NornPalette.Slate100, ghostText, NornType.Small, true, true);
                tag.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(tag, Dock.Right);
                dp.Children.Add(tag);
            }
            dp.Children.Add(GearTile(hit.Kind, hit.Elements, 34, ghostText));
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(PlannerText(hit.Name, NornPalette.Slate100, ghostText, bold: true));
            var facts = new WrapPanel();
            facts.Children.Add(PlannerText(hit.Rank > 0 ? $"{hit.Kind} · R{hit.Rank}" : hit.Kind, NornPalette.Muted(ghostText), ghostText, NornType.Small));
            foreach (var el in hit.Elements)
            {
                var name = PlannerText(el, NornPalette.ElementStyle(el).fg, ghostText, NornType.Small, true);
                name.Margin = new Thickness(7, 0, 0, 0);
                facts.Children.Add(name);
            }
            text.Children.Add(facts);
            dp.Children.Add(text);
            int id = hit.Id;
            BodyStack.Children.Add(PlannerRow(dp, ghostText, () => SetCraftTarget(id)));
        }
    }

    private void RenderCraftPlan(CraftPlan plan, bool ghostText)
    {
        var muted = NornPalette.Muted(ghostText);

        // Target
        var hero = new StackPanel();
        var head = new DockPanel();
        var change = NornPalette.MakeClickablePill("CHANGE", NornPalette.Sky200, NornPalette.SubtlePillBg(ghostText), ghostText,
            () =>
            {
                _pickingCraft = true;
                RenderAll();
                Dispatcher.BeginInvoke(() => PlannerSearchBox.Focus());
            }, "Pick another piece of gear");
        change.VerticalAlignment = VerticalAlignment.Top;
        DockPanel.SetDock(change, Dock.Right);
        head.Children.Add(change);
        head.Children.Add(GearTile(plan.Kind, plan.Elements, 52, ghostText));
        var title = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
        title.Children.Add(PlannerText(plan.Kind, muted, ghostText, NornType.Small, true));
        var name = PlannerText(plan.Name, NornPalette.White, ghostText, NornType.Hero, true, wrap: true);
        name.FontFamily = NornPalette.FontDisplay;
        title.Children.Add(name);
        head.Children.Add(title);
        hero.Children.Add(head);
        var facts = FactChips(plan.Rank, 0, 0, plan.Kind, plan.Elements, ghostText);
        if (plan.Aragami != "")
            facts.Children.Add(Chip($"from {plan.Aragami}", NornPalette.Slate200, Color.FromRgb(148, 163, 184), ghostText,
                "The Aragami that gives most of its materials"));
        hero.Children.Add(facts);
        BodyStack.Children.Add(PortraitCard(hero, plan.Image, plan.Focus, ghostText, null));

        if (plan.Owned > 0 || plan.OwnedUpgrade != null)
        {
            string count = plan.Owned > 1 ? $"You have {plan.Owned} in your storage" : "It is in your storage";
            BodyStack.Children.Add(CraftToastWindow.BuildCard(
                plan.Owned > 0 ? "ALREADY YOURS" : "ALREADY UPGRADED",
                (plan.Owned > 0 ? count : $"You own its upgrade: {plan.OwnedUpgrade}")
                    + (plan.Ready ? ". You can craft another one" : ""),
                ghostText));
        }
        else if (plan.Ready)
        {
            BodyStack.Children.Add(CraftToastWindow.BuildCard("READY TO CRAFT", "You have every material", ghostText));
        }
        else if (!plan.Synced)
        {
            var wait = PlannerText("Load your save in the game to check your materials.", NornPalette.Slate200, ghostText, wrap: true);
            wait.Margin = new Thickness(0, 0, 0, 7);
            BodyStack.Children.Add(wait);
        }

        RenderCraftLine(plan, ghostText);

        // Base weapon to upgrade, when the line above does not show it
        if (plan.Base != null && plan.Line?.Pieces.Any(p => p.Id == plan.Base.Id) != true)
        {
            var b = plan.Base;
            AddPlannerTitle("UPGRADE FROM", "", ghostText);
            Action? plan1 = b.Owned || !b.Craftable ? null : () => SetCraftTarget(b.Id);
            BodyStack.Children.Add(PlannerRow(
                BuildCheckLine(b.Name, b.Owned ? "" : plan1 != null ? "PLAN IT" : "MISSING", b.Owned, plan1 != null, ghostText),
                ghostText, plan1, plan1 != null ? "Make this your target first" : null));
        }

        // Materials
        AddPlannerTitle("MATERIALS", $"{plan.DoneCount}/{plan.Materials.Count}", ghostText);
        BodyStack.Children.Add(ProgressBar(plan.DoneCount, plan.Materials.Count));
        foreach (var mat in plan.Materials.OrderBy(m => m.Done))
            BodyStack.Children.Add(PlannerRow(BuildMaterial(mat, mat.Other, 30, ghostText), ghostText, null));
        var cost = PlannerText($"Cost {plan.Price:N0} fc", muted, ghostText, NornType.Small);
        cost.Margin = new Thickness(0, 2, 0, 0);
        BodyStack.Children.Add(cost);

        // Where to farm what is missing
        if (plan.Missions.Count == 0) return;
        AddPlannerTitle("WHERE TO FARM", "chance per reward", ghostText);
        foreach (var fm in plan.Missions)
        {
            var sp = new StackPanel();
            var line = new DockPanel();
            var rank = PlannerText(fm.RankLabel, NornPalette.Sky400, ghostText, NornType.Small, true, true);
            rank.Margin = new Thickness(0, 0, 6, 0);
            line.Children.Add(rank);
            line.Children.Add(PlannerText(fm.Name, NornPalette.Slate100, ghostText, bold: true));
            sp.Children.Add(line);
            string about = string.Join(" · ", new[] { fm.Aragami, fm.Field }.Where(s => s != ""));
            if (about != "") sp.Children.Add(PlannerText(about, muted, ghostText, NornType.Small));
            foreach (var drop in fm.Gives)
            {
                var dl = new DockPanel { Margin = new Thickness(0, 1, 0, 0) };
                var rate = PlannerText($"{drop.Rate}%", NornPalette.White, ghostText, NornType.Small, true, true);
                DockPanel.SetDock(rate, Dock.Right);
                dl.Children.Add(rate);
                dl.Children.Add(PlannerText(drop.Name, NornPalette.Slate200, ghostText, NornType.Small));
                sp.Children.Add(dl);
            }
            var row = new DockPanel();
            var face = Portrait(fm.Image, fm.Focus, fm.Aragami, "gun", 34, ghostText);
            face.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(face);
            row.Children.Add(sp);
            string missionId = fm.MissionId;
            BodyStack.Children.Add(PlannerRow(row, ghostText, missionId == "" ? null : async () =>
            {
                await _client.SelectMissionAsync(missionId);
                OpenPrepTab("mission");
            }, missionId == "" ? null : "Open this mission's briefing"));
        }
    }

    private void AddPlannerTitle(string text, string note, bool ghostText)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 9, 0, 5) };
        if (note != "")
        {
            var n = PlannerText(note, NornPalette.Muted(ghostText), ghostText, NornType.Small, mono: true);
            DockPanel.SetDock(n, Dock.Right);
            dp.Children.Add(n);
        }
        dp.Children.Add(PlannerText(text, NornPalette.White, ghostText, NornType.Small, true, true));
        dp.Children.Add(new Border
        {
            Height = 1,
            Background = NornPalette.Freeze(Color.FromArgb(70, 148, 163, 184)),
            Margin = new Thickness(8, 0, note != "" ? 8 : 0, 0),
        });
        BodyStack.Children.Add(dp);
    }

    // Portrait of the Aragami that gives it, where to get it and how many you have
    private DockPanel BuildMaterial(CraftMaterial mat, List<string> where, double size, bool ghostText)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(Portrait(mat.Image, mat.Focus, mat.Aragami, mat.Aragami != "" ? "claw" : "material", size, ghostText));
        var count = PlannerText($"{(mat.Done ? "✓ " : "")}{mat.Have}/{mat.Need}", mat.Done ? NornPalette.Emerald300 : NornPalette.White,
            ghostText, bold: true, mono: true);
        count.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(count, Dock.Right);
        row.Children.Add(count);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(PlannerText(mat.Name, mat.Done ? NornPalette.Muted(ghostText) : NornPalette.Slate100, ghostText, bold: !mat.Done));
        if (mat.Aragami != "" && mat.Image == "" && !mat.Done)
            text.Children.Add(PlannerText($"from {mat.Aragami}", NornPalette.Muted(ghostText), ghostText, NornType.Small));
        foreach (var line in where)
            text.Children.Add(PlannerText(line, NornPalette.Muted(ghostText), ghostText, NornType.Small, wrap: true));
        row.Children.Add(text);
        return row;
    }

    private DockPanel BuildCheckLine(string name, string note, bool done, bool link, bool ghostText)
    {
        var dp = new DockPanel();
        var mark = PlannerText(done ? "✓" : "○", done ? NornPalette.Emerald400 : NornPalette.Muted(ghostText), ghostText, bold: true);
        mark.Width = 19;
        dp.Children.Add(mark);
        if (note != "")
        {
            var n = PlannerText(note, link ? NornPalette.Sky200 : done ? NornPalette.Emerald300 : NornPalette.White, ghostText, bold: true, mono: true);
            n.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(n, Dock.Right);
            dp.Children.Add(n);
        }
        dp.Children.Add(PlannerText(name, done ? NornPalette.Muted(ghostText) : NornPalette.Slate100, ghostText));
        return dp;
    }
}
