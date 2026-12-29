using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// Hunts: the damage of past missions, each one next to the player's best in the same mission.
public partial class MainWindow
{
    private const int HuntPage = 12;
    private const double CurveStepSec = 5; // CURVE_STEP_SEC in dps_tracker.py

    private HuntsResponse? _hunts;
    private int? _huntOpen; // null: the newest, 0: none
    private bool _huntsHere;
    private int _huntLimit = HuntPage;
    private int _huntRequest;
    private int _huntSeq = -1;
    private int _lastHuntId;
    private int _huntToDelete;

    private async Task LoadHuntsAsync()
    {
        int request = ++_huntRequest;
        var result = await _client.GetHuntsAsync(_huntsHere, _huntOpen, _huntLimit);
        if (request != _huntRequest) return;
        _hunts = result;
        _huntOpen ??= result?.Open?.Id;
        RenderAll();
    }

    /// <summary>A hunt was saved or deleted; a new one shows up open.</summary>
    private void FollowLastHunt(TelemetryState st)
    {
        int seq = st.LastHunt?.Seq ?? 0;
        if (seq == _huntSeq) return;
        bool first = _huntSeq < 0;
        _huntSeq = seq;
        if (seq > 0 && st.LastHunt!.Id > _lastHuntId) _huntOpen = _lastHuntId = st.LastHunt.Id;
        if (!first && st.PrepTab == "hunts") _ = LoadHuntsAsync();
    }

    private void RenderHuntsBody(TelemetryState st, bool ghostText)
    {
        BodyScroll.Padding = new Thickness(11, 8, 11, 8);
        BodyStack.Children.Clear();
        var r = _hunts;
        if (r == null)
        {
            if (_huntRequest == 0) _ = LoadHuntsAsync(); // The overlay can start on this tab
            return;
        }
        var muted = NornPalette.Muted(ghostText);

        var filters = new WrapPanel();
        AddScope("ALL HUNTS", false, "Every mission");
        AddScope("THIS MISSION", true, "Only the mission shown in the MISSION tab");
        BodyStack.Children.Add(filters);

        if (r.Total == 0)
        {
            BodyStack.Children.Add(PlannerText(
                !st.DpsEnabled ? "The DPS meter is off. Turn it on in ⚙ → MODULES to save your hunts."
                    : _huntsHere ? "No hunts saved in this mission yet."
                    : "No hunts saved yet. Finish a mission with the DPS meter on and it will show up here.",
                NornPalette.Slate100, ghostText, wrap: true));
            return;
        }

        double inner = Width / st.Scale - 8 - 22;
        foreach (var h in r.Hunts)
        {
            bool open = r.Open?.Id == h.Id;
            BodyStack.Children.Add(open ? HuntCard(r.Open!, inner - 24, ghostText) : HuntRow(h, ghostText));
        }
        if (r.Total > r.Hunts.Count)
        {
            var more = NornPalette.MakeClickablePill($"SHOW MORE ({r.Total - r.Hunts.Count})", NornPalette.Sky200,
                NornPalette.SubtlePillBg(ghostText), ghostText, () =>
                {
                    _huntLimit += HuntPage * 2;
                    _ = LoadHuntsAsync();
                });
            more.HorizontalAlignment = HorizontalAlignment.Center;
            more.Margin = new Thickness(0, 3, 0, 0);
            BodyStack.Children.Add(more);
        }

        if (r.Weapons.Count == 0) return;
        AddPlannerTitle("YOUR DPS BY BLADE", "average", ghostText);
        double top = r.Weapons.Max(w => w.Average);
        foreach (var w in r.Weapons)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 7), ToolTip = $"Best {Math.Round(w.Best)}/s" };
            var icon = NornIcons.Make(w.Blade, NornPalette.Slate200, 20);
            icon.Margin = new Thickness(0, 0, 8, 0);
            row.Children.Add(icon);
            var text = new StackPanel();
            var line = new DockPanel();
            var value = PlannerText($"{Math.Round(w.Average)}/s", NornPalette.White, ghostText, NornType.Small, true, true);
            DockPanel.SetDock(value, Dock.Right);
            line.Children.Add(value);
            line.Children.Add(PlannerText(w.Blade, NornPalette.Slate100, ghostText));
            var count = PlannerText(w.Hunts == 1 ? "1 hunt" : $"{w.Hunts} hunts", muted, ghostText, NornType.Small);
            count.Margin = new Thickness(7, 0, 0, 0);
            line.Children.Add(count);
            text.Children.Add(line);
            text.Children.Add(DpsShareBar(w.Average / top));
            row.Children.Add(text);
            BodyStack.Children.Add(row);
        }

        void AddScope(string label, bool here, string tip)
        {
            bool on = _huntsHere == here;
            var pill = NornPalette.MakeClickablePill(label, on ? NornPalette.Sky200 : NornPalette.Slate200,
                on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText), ghostText, () =>
                {
                    _huntsHere = here;
                    _huntLimit = HuntPage;
                    BodyScroll.ScrollToTop();
                    _ = LoadHuntsAsync();
                }, tip);
            pill.Margin = new Thickness(0, 0, 4, 6);
            filters.Children.Add(pill);
        }
    }

    private static Grid DpsShareBar(double share)
    {
        var bar = ProgressBar((int)Math.Round(share * 100), 100);
        ((Border)bar.Children[1]).Background = NornPalette.Sky400;
        bar.Margin = new Thickness(0, 2, 0, 0);
        return bar;
    }

    private void ToggleHunt(int id)
    {
        _huntOpen = _huntOpen == id ? 0 : id;
        _huntToDelete = 0;
        _ = LoadHuntsAsync();
    }

    // One line per hunt: weapon, mission, your DPS and how it compares
    private Border HuntRow(HuntRecord h, bool ghostText)
    {
        var line = new DockPanel();
        var icon = NornIcons.Make(HuntIcon(h), ElementBrush(h.BladeElements), 20);
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.ToolTip = $"{h.BladeName} · {h.GunName}";
        line.Children.Add(icon);

        var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var dps = PlannerText($"{Math.Round(h.Dps)}/s", NornPalette.White, ghostText, bold: true, mono: true);
        dps.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(dps);
        var versus = HuntVersus(h, ghostText);
        versus.HorizontalAlignment = HorizontalAlignment.Right;
        right.Children.Add(versus);
        right.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(right);

        var text = new StackPanel();
        text.Children.Add(PlannerText(h.Mission, NornPalette.Slate100, ghostText, bold: true));
        text.Children.Add(PlannerText(HuntFacts(h), NornPalette.Muted(ghostText), ghostText, NornType.Small));
        line.Children.Add(text);
        return PlannerRow(line, ghostText, () => ToggleHunt(h.Id), "Show the damage of this hunt");
    }

    private Border HuntCard(HuntRecord h, double width, bool ghostText)
    {
        var muted = NornPalette.Muted(ghostText);
        var card = new StackPanel();

        var head = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = "Fold" };
        head.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ToggleHunt(h.Id);
        };
        head.Children.Add(GearTile(HuntIcon(h), h.BladeElements, 44, ghostText));
        var title = new StackPanel();
        title.Children.Add(PlannerText(h.Mission, NornPalette.White, ghostText, NornType.Title, true, wrap: true));
        title.Children.Add(PlannerText(HuntFacts(h), muted, ghostText, NornType.Small));
        title.Children.Add(PlannerText($"{h.BladeName} · {h.GunName}".Trim(' ', '·'), muted, ghostText, NornType.Small));
        head.Children.Add(title);
        card.Children.Add(head);

        var result = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
        var big = PlannerText($"{Math.Round(h.Dps)}/s", NornPalette.White, ghostText, NornType.Hero, true);
        big.FontFamily = NornPalette.FontDisplay;
        big.Margin = new Thickness(0, 0, 8, 0);
        big.ToolTip = "Your damage per second";
        result.Children.Add(big);
        result.Children.Add(PlannerText(
            !h.Counts ? "Not compared: only part of the hunt"
                : h.VsBest == null ? "Nothing to compare it with yet"
                : h.Best ? $"Your best, {h.VsBest}% over the next one"
                : h.VsBest == 0 ? $"Level with your best, {Math.Round(h.RivalDps)}/s"
                : $"{-h.VsBest}% under your best, {Math.Round(h.RivalDps)}/s",
            h.Best ? NornPalette.Emerald300 : NornPalette.Slate200, ghostText));
        if (!h.Counts)
            result.ToolTip = "The overlay or the meter started late, the meter was reset, the game closed or the enemies were left alive";
        card.Children.Add(result);

        if (h.Curve.Count > 1) card.Children.Add(HuntChart(h, width, ghostText));

        long max = Math.Max(1, h.Members.Select(m => m.TotalDamage).DefaultIfEmpty(1).Max());
        var party = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        for (int i = 0; i < h.Members.Count; i++)
        {
            var m = h.Members[i];
            party.Children.Add(BuildDpsRow(m, i + 1, width * Math.Max(0.04, (double)m.TotalDamage / max), detailed: true, width < 300, ghostText, width < 267));
        }
        card.Children.Add(party);

        bool sure = _huntToDelete == h.Id;
        var delete = NornPalette.MakeClickablePill(sure ? "DELETE? CLICK AGAIN" : "DELETE", sure ? NornPalette.Rose300 : NornPalette.Slate300,
            NornPalette.SubtlePillBg(ghostText), ghostText, () =>
            {
                if (!sure)
                {
                    _huntToDelete = h.Id;
                    RenderAll();
                    return;
                }
                _huntToDelete = 0;
                _huntOpen = 0;
                _ = _client.DeleteHuntAsync(h.Id);
            }, "Remove this hunt from the history");
        delete.HorizontalAlignment = HorizontalAlignment.Right;
        delete.Margin = new Thickness(0, 3, 0, 0);
        card.Children.Add(delete);
        return PortraitCard(card, "", new(), ghostText, null);
    }

    private static string HuntIcon(HuntRecord h) => BladeOptions.Contains(h.Blade) ? h.Blade : "melee";

    private static NornText HuntVersus(HuntRecord h, bool ghostText)
    {
        var (text, brush, tip) = !h.Counts ? ("partial", NornPalette.Muted(ghostText), "Only part of the hunt was measured, so it is not compared")
            : h.VsBest == null ? ("first", NornPalette.Muted(ghostText), "Nothing to compare it with yet in this mission")
            : h.Best ? ($"BEST +{h.VsBest}%", NornPalette.Emerald300, $"Your best in this mission; the next one is {Math.Round(h.RivalDps)}/s")
            : (h.VsBest == 0 ? "= best" : $"−{-h.VsBest}%", NornPalette.Muted(ghostText), $"Your best in this mission is {Math.Round(h.RivalDps)}/s");
        var label = PlannerText(text, brush, ghostText, NornType.Small, h.Best, true);
        label.ToolTip = tip;
        return label;
    }

    private static string HuntFacts(HuntRecord h)
    {
        var at = DateTimeOffset.FromUnixTimeSeconds(h.At).LocalDateTime;
        var en = CultureInfo.InvariantCulture;
        string day = at.Date == DateTime.Today ? "Today" : at.Date == DateTime.Today.AddDays(-1) ? "Yesterday"
            : at.ToString(at.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy", en);
        return $"{(h.Rank > 0 ? $"R{h.Rank} · " : "")}{day} {at.ToString("HH:mm", en)} · {NornPalette.FormatTimer(h.ElapsedSec)}";
    }

    // Your damage as it added up, over the same line of your best hunt in this mission
    private static StackPanel HuntChart(HuntRecord h, double width, bool ghostText)
    {
        const double height = 66;
        bool versus = h.RivalCurve.Count > 1;
        double seconds = Math.Max(h.ElapsedSec, versus ? h.RivalSec : 0);
        var mine = AddUp(h.Curve, h.ElapsedSec);
        var rival = versus ? AddUp(h.RivalCurve, h.RivalSec) : new List<Point>();
        double top = Math.Max(mine[^1].Y, versus ? rival[^1].Y : 0);
        if (top <= 0 || seconds <= 0) return new StackPanel();
        var gray = NornPalette.Slate400;

        var chart = new StackPanel { Margin = new Thickness(0, 7, 0, 0) };
        var legend = new WrapPanel { Margin = new Thickness(0, 0, 0, 3) };
        var mineValue = Key("This hunt", NornPalette.Sky400, null);
        var rivalValue = versus ? Key(h.Best ? "Next best" : "Your best", gray, new DoubleCollection { 3, 2 }) : null;
        chart.Children.Add(legend);

        var plot = new Canvas { Width = width, Height = height, Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 110 : 40), 0, 0, 0)), ClipToBounds = true };
        foreach (double level in new[] { 0.0, 0.5 })
            plot.Children.Add(new Line
            {
                X2 = width, Y1 = Y(top * level) - 0.5, Y2 = Y(top * level) - 0.5,
                Stroke = NornPalette.Freeze(Color.FromArgb(38, 255, 255, 255)), StrokeThickness = 1,
            });
        if (versus) plot.Children.Add(Trace(rival, gray, new DoubleCollection { 3, 2 }));
        plot.Children.Add(Trace(mine, NornPalette.Sky400, null));
        var cursor = new Line { Y2 = height, Stroke = NornPalette.Slate300, StrokeThickness = 1, Visibility = Visibility.Collapsed };
        plot.Children.Add(cursor);
        chart.Children.Add(plot);

        var axis = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
        var end = PlannerText(NornPalette.FormatTimer(seconds), NornPalette.Muted(ghostText), ghostText, NornType.Small, mono: true);
        DockPanel.SetDock(end, Dock.Right);
        axis.Children.Add(end);
        var start = PlannerText("", NornPalette.Muted(ghostText), ghostText, NornType.Small, mono: true);
        axis.Children.Add(start);
        chart.Children.Add(axis);

        ShowAt(null);
        plot.MouseMove += (_, e) => ShowAt(Math.Clamp(e.GetPosition(plot).X / width, 0, 1) * seconds);
        plot.MouseLeave += (_, _) => ShowAt(null);
        return chart;

        // The totals, or both hunts at the same moment while the cursor is over the chart
        void ShowAt(double? at)
        {
            cursor.Visibility = at == null ? Visibility.Collapsed : Visibility.Visible;
            cursor.X1 = cursor.X2 = X(at ?? 0);
            start.Text = at == null ? "damage over time" : $"at {NornPalette.FormatTimer(at.Value)}";
            mineValue.Text = NornPalette.FormatCompactNum(ValueAt(mine, at ?? seconds));
            if (rivalValue != null) rivalValue.Text = NornPalette.FormatCompactNum(ValueAt(rival, at ?? seconds));
        }

        double X(double sec) => sec / seconds * width;
        double Y(double damage) => height - 1 - damage / top * (height - 5);

        Polyline Trace(List<Point> points, Brush color, DoubleCollection? dash) => new()
        {
            Points = new PointCollection(points.Select(p => new Point(X(p.X), Y(p.Y)))),
            Stroke = color, StrokeThickness = 2, StrokeDashArray = dash, StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false,
        };

        NornText Key(string name, Brush color, DoubleCollection? dash)
        {
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 0) };
            item.Children.Add(new Line { X2 = 14, Stroke = color, StrokeThickness = 2, StrokeDashArray = dash, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            var label = PlannerText(name, NornPalette.Slate200, ghostText, NornType.Small);
            label.Margin = new Thickness(0, 0, 5, 0);
            item.Children.Add(label);
            var value = PlannerText("", NornPalette.White, ghostText, NornType.Small, true, true);
            item.Children.Add(value);
            legend.Children.Add(item);
            return value;
        }

        static List<Point> AddUp(List<long> curve, double end)
        {
            var points = new List<Point> { new(0, 0) };
            double sum = 0;
            for (int i = 0; i < curve.Count; i++)
                points.Add(new Point(Math.Min(end, (i + 1) * CurveStepSec), sum += curve[i]));
            if (points[^1].X < end) points.Add(new Point(end, sum));
            return points;
        }

        static double ValueAt(List<Point> points, double at)
        {
            int i = points.FindIndex(p => p.X >= at);
            if (i < 0) return points[^1].Y;
            if (i == 0) return points[0].Y;
            var (a, b) = (points[i - 1], points[i]);
            return b.X > a.X ? a.Y + (b.Y - a.Y) * (at - a.X) / (b.X - a.X) : b.Y;
        }
    }
}
