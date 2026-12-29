using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// First screen of a new install: is the game there, the keys, and the choices worth asking about
public partial class MainWindow
{
    private bool _welcomeOpen; // Opened again from the settings

    private void RenderWelcome(TelemetryState st, bool ghostText)
    {
        BodyScroll.Padding = new Thickness(12, 10, 12, 10);
        BodyStack.Children.Clear();
        var muted = NornPalette.Muted(ghostText);

        var title = PlannerText("Welcome to NORN HUD", NornPalette.White, ghostText, NornType.Hero, true, wrap: true);
        title.FontFamily = NornPalette.FontDisplay;
        BodyStack.Children.Add(title);
        BodyStack.Children.Add(PlannerText("Weak points, gear and damage for God Eater 2: Rage Burst, on top of the game.",
            NornPalette.Slate200, ghostText, wrap: true));

        AddPlannerTitle("THE GAME", "", ghostText);
        var found = new DockPanel();
        var mark = PlannerText(st.GameRunning ? "✓" : "…", st.GameRunning ? NornPalette.Emerald300 : NornPalette.Slate300, ghostText, NornType.Title, true);
        mark.Width = 20;
        found.Children.Add(mark);
        found.Children.Add(PlannerText(st.GameRunning ? "Found. NORN HUD follows it by itself." : "Open it whenever you like. NORN HUD finds it by itself.",
            NornPalette.White, ghostText, wrap: true));
        BodyStack.Children.Add(found);
        AddNote("Use Borderless or Windowed mode. In full screen the game covers the overlay.", 20);

        AddPlannerTitle("KEYS", "", ghostText);
        foreach (var (action, _, _, _, tip) in KeyActions)
        {
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
            var key = NornPalette.MakePill(KeyFor(action), NornPalette.Sky200, NornPalette.SubtlePillBg(ghostText), ghostText);
            key.MinWidth = 38;
            key.Margin = new Thickness(0, 0, 9, 0);
            key.VerticalAlignment = VerticalAlignment.Top;
            ((NornText)key.Child).HorizontalAlignment = HorizontalAlignment.Center;
            line.Children.Add(key);
            line.Children.Add(PlannerText(action == "combat" ? "Switch between the Combat and Prep panels" : tip, NornPalette.Slate100, ghostText, wrap: true));
            BodyStack.Children.Add(line);
        }

        AddPlannerTitle("YOUR CHOICE", "", ghostText);
        BodyStack.Children.Add(MakeSwitch("DPS meter and hunt history", st.DpsEnabled, v => new { dpsEnabled = v, showDps = v }, ghostText, null));
        AddNote("Loads a small observer into the game's memory to read the damage, and removes it when you turn it off. "
            + "Everything else only reads the game.", 0);
        BodyStack.Children.Add(MakeSwitch("Tell me about new versions", st.CheckUpdates, v => new { checkUpdates = v }, ghostText, null));
        AddNote("Asks GitHub once a day. It never downloads or installs anything.", 0);

        var start = NornPalette.MakeClickablePill(st.Welcomed ? "CLOSE" : "START", NornPalette.White, NornPalette.AccentFill, ghostText, () =>
        {
            _welcomeOpen = false;
            BodyScroll.ScrollToTop();
            if (st.Welcomed) RenderAll();
            else _ = _client.PostConfigAsync(new { welcomed = true });
        }, padding: new Thickness(10, 6, 10, 6));
        ((NornText)start.Child).HorizontalAlignment = HorizontalAlignment.Center;
        start.Margin = new Thickness(0, 10, 0, 0);
        BodyStack.Children.Add(start);
        var later = PlannerText("You can change all of this later in ⚙", muted, ghostText, NornType.Small);
        later.HorizontalAlignment = HorizontalAlignment.Center;
        later.Margin = new Thickness(0, 5, 0, 0);
        BodyStack.Children.Add(later);

        void AddNote(string text, double indent)
        {
            var note = PlannerText(text, muted, ghostText, NornType.Small, wrap: true);
            note.Margin = new Thickness(indent, 1, 0, 5);
            BodyStack.Children.Add(note);
        }
    }
}
