using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NornOverlayHost;

// ⌕: one search over God Arcs, gear, materials, crafts, missions and Aragami. The game has none.
public partial class MainWindow
{
    private void RenderFind(bool ghostText)
    {
        BodyStack.Children.Clear();
        void Say(string text) => BodyStack.Children.Add(PlannerText(text, NornPalette.Slate200, ghostText, wrap: true));

        if (SearchBox.Text.Trim().Length < 2)
        {
            Say("Type a name: a skill, a weapon, a material, a mission or an Aragami.");
            return;
        }
        if (_found is not { } r) return;
        if (!r.Known) Say("Load your save in the game to see what you own.");

        AddFound("Abandoned God Arcs", "arcs", r.Arcs, a => BuildSkillArc(a, ghostText, _state.ShowSkills ? () => OpenSkill(a.Id) : null));
        if (r.Arcs.Count > 0 && (!r.Partial.Contains("arcs") || _openParts.Contains("find:partial"))) BodyStack.Children.Add(PlannerText(InGame, NornPalette.Muted(ghostText), ghostText, wrap: true));
        AddFound("Your gear", "gear", r.Gear, g => BuildFoundGear(g, ghostText));
        AddFound("Materials", "materials", r.Materials, m => BuildFoundMaterial(m, r.Known, ghostText), r.Known ? $"{r.MaterialsYours} of {r.Totals.GetValueOrDefault("materials")} yours" : null);
        AddFound("Craft it", "craft", r.Craft, c => BuildFoundCraft(c, ghostText));
        AddFound(r.Known ? "Skills you do not have" : "Skills", "skills", r.Skills, s =>
        {
            var row = BuildLine(s.Name, _state.ShowSkills ? "›" : "", NornPalette.White, NornPalette.Slate200, null, null, s.Text, ghostText);
            return _state.ShowSkills ? Clickable(row, () => OpenSkill(s.Id)) : row;
        });
        AddFound("Missions", "missions", r.Missions, m => BuildFoundMission(m, ghostText));
        if (r.Partial.Count > 0 && !_openParts.Contains("find:partial"))
        {
            int more = r.Partial.Sum(k => r.Totals.GetValueOrDefault(k));
            var button = BuildButton($"{more} more with longer words", false, $"Names where \"{r.Query}\" is only the start of a word", ghostText, () => ToggleOpen("find:partial"));
            button.Margin = new Thickness(0, 8, 0, 4);
            BodyStack.Children.Add(button);
        }
        if (r.Totals.Values.Sum() == 0) Say($"Nothing in the game is called \"{r.Query}\".");

        void AddFound<T>(string title, string key, List<T> rows, Func<T, Border> build, string? note = null)
        {
            if (rows.Count == 0 || (r.Partial.Contains(key) && !_openParts.Contains("find:partial"))) return;
            int total = r.Totals.GetValueOrDefault(key);
            AddBuildTitle(title, note ?? $"{total}", ghostText);
            AddList($"find:{key}", rows, MaxPlaces, build, ghostText);
            if (total > rows.Count && _openParts.Contains($"list:find:{key}")) Say($"And {total - rows.Count} more. Type a longer name to see them.");
        }
    }

    private Border BuildFoundGear(FoundGear gear, bool ghostText)
    {
        string key = $"find:{gear.Kind}{gear.Place}{gear.Name}";
        bool open = _openParts.Contains(key);
        var row = BuildLine(gear.Name, gear.Equipped ? "equipped" : gear.BySkill ? gear.Kind : "", NornPalette.White, gear.Equipped ? NornPalette.Emerald300 : NornPalette.Muted(ghostText),
            open ? GearDetails(gear, ghostText) : null, () => ToggleOpen(key), "Its skills and where it is in the game", ghostText);
        ((StackPanel)row.Child).Children.Insert(1, PlannerText(gear.Why, NornPalette.Slate300, ghostText, wrap: true));
        return row;
    }

    // How many you have and what for. A click tells where to get more
    private Border BuildFoundMaterial(FoundMaterial material, bool known, bool ghostText)
    {
        string key = $"find:material{material.Id}";
        StackPanel? details = null;
        if (_openParts.Contains(key))
        {
            details = new StackPanel { Margin = new Thickness(0, 4, 0, 2) };
            void Line(string text, Brush color) => details.Children.Add(PlannerText(text, color, ghostText, wrap: true));
            if (material.Goals.Count > 0) Line($"For {string.Join(", ", material.Goals)}", NornPalette.Slate200);
            foreach (string way in material.Other) Line(way, way.EndsWith("(you have it)") ? NornPalette.Emerald300 : NornPalette.Slate200);
            foreach (var m in material.Missions) Line($"{m.Name}, rank {m.Rank}, {m.Rate}%", NornPalette.Slate200);
            if (material.Other.Count + material.Missions.Count == 0) Line("No mission or trade gives it", NornPalette.Slate200);
        }
        bool lacks = known && material.Have < material.Need;
        string use = material.Goals.Count > 0 ? $"{(material.Goals.Count == 1 ? "1 goal needs" : $"{material.Goals.Count} goals need")} {material.Need}"
            : material.Uses > 0 ? $"In {material.Uses} craft{(material.Uses == 1 ? "" : "s")}" : "";
        var row = BuildLine(material.Name, known ? $"{material.Have}" : "", NornPalette.White, material.Have > 0 ? NornPalette.White : NornPalette.Muted(ghostText), details, () => ToggleOpen(key),
            "Where to get it", ghostText);
        if (use != "") ((StackPanel)row.Child).Children.Insert(1, PlannerText(use, lacks ? NornPalette.CritGold : NornPalette.Slate300, ghostText, wrap: true));
        return row;
    }

    private Border BuildFoundCraft(FoundCraft craft, bool ghostText)
    {
        string note = craft.Ready ? "ready" : craft.Goal ? "your goal" : craft.Rank > 0 ? $"rank {craft.Rank}" : "";
        return BuildPlace(craft.Name, _state.ShowPlanner ? $"{note} ›".TrimStart() : note, $"{craft.Kind}. {craft.Note}", new(), craft.Ready,
            _state.ShowPlanner ? () => PlanCraft(craft.NextId, craft.Id) : null, _state.ShowPlanner ? "Open it in the planner" : null, ghostText);
    }

    private Border BuildFoundMission(FoundMission mission, bool ghostText) =>
        BuildPlace(mission.Name, mission.Rank > 0 ? $"rank {mission.Rank} ›" : "›", mission.Who == "" ? mission.Field : $"{mission.Who}, {mission.Field}", new(), false,
            () => OpenMission(mission.Id), "See its briefing: what to take and where to hit", ghostText);

    private async void OpenMission(string id)
    {
        await _client.SelectMissionAsync(id);
        OpenPrepTab("mission");
    }

    private async void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _openParts.RemoveWhere(k => k.StartsWith("find:") || k.StartsWith("list:find:"));
        await FindAsync();
    }

    private async Task FindAsync(bool keepPlace = false)
    {
        string q = SearchBox.Text.Trim();
        _searchCts?.Cancel();
        if (q.Length < 2)
        {
            _found = null;
            if (_searchOpen) RenderAll();
            return;
        }
        var ct = (_searchCts = new CancellationTokenSource()).Token;
        try
        {
            await Task.Delay(120, ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var found = await _client.FindAsync(q);
        if (ct.IsCancellationRequested || found == null) return;
        _found = found;
        if (!_searchOpen) return;
        if (!keepPlace) BodyScroll.ScrollToTop();
        RenderAll();
    }

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _searchOpen = false;
            RenderAll();
        }
        // Only a search of missions: any other result would change the mission by accident
        else if (e.Key == Key.Enter && _found is { Missions.Count: > 0 } r && r.Totals.Values.Sum() == r.Totals["missions"]) OpenMission(r.Missions[0].Id);
    }
}
