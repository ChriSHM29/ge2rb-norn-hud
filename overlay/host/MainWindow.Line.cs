using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NornOverlayHost;

// Craft line: where a piece comes from, from the first one you craft to the one you want.
public partial class MainWindow
{
    private static string BranchNote(CraftLine line) =>
        $"Your {string.Join(" and ", line.Branch)} went another way and cannot become {line.Pieces[^1].Name}";

    // The line in one flowing text; opened, one row per piece. A click on a piece opens that craft without losing the line
    private void RenderCraftLine(CraftPlan plan, bool ghostText)
    {
        if (plan.Line is not { } line || line.Pieces.Count == 0) return;
        if (line.Pieces.Count == 1)
        {
            if (plan.Kind is "Unit" or "Top" or "Bottom") return;
            BodyStack.Children.Add(PlannerText("Crafted new. It does not come from another piece.", NornPalette.Slate200, ghostText, wrap: true));
            return;
        }
        if (!AddFold("line", "Craft line", line.Left == 0 ? "complete" : line.Left == 1 ? "1 craft left" : $"{line.Left} crafts left", ghostText))
        {
            var flow = new StackPanel();
            AddShortLine(flow, line, ghostText);
            BodyStack.Children.Add(flow);
            return;
        }
        int final = line.Pieces[^1].Id;
        foreach (var piece in line.Pieces)
        {
            bool here = piece.Id == plan.Id, owned = piece.State is "past" or "yours", open = !here && piece.State is "next" or "todo";
            var (note, tip) = piece.State switch
            {
                "past" => ("", "An earlier version, already upgraded"),
                "yours" => ("YOURS", "In your storage"),
                "given" => ("NOT CRAFTED", "The game gives you this one, it has no recipe"),
                "next" when line.Fresh => ("CRAFT NEW", "Nothing you own leads to it, so craft this one from zero"),
                "next" => ("UPGRADE", "Upgrade the piece above"),
                _ => ("", "Upgrade the piece above"),
            };
            var row = new DockPanel();
            var mark = PlannerText(owned ? "✓" : piece.State == "next" ? "●" : "○",
                owned ? NornPalette.Emerald400 : piece.State == "next" ? NornPalette.Sky400 : NornPalette.Muted(ghostText), ghostText, bold: true);
            mark.Width = 19;
            row.Children.Add(mark);
            if (note != "")
            {
                var right = PlannerText(note, piece.State == "yours" ? NornPalette.Emerald300 : piece.State == "given" ? NornPalette.White : NornPalette.Sky200,
                    ghostText, NornType.Small, true, true);
                right.Margin = new Thickness(6, 0, 0, 0);
                DockPanel.SetDock(right, Dock.Right);
                row.Children.Add(right);
            }
            var name = PlannerText(piece.Rank > 0 ? $"{piece.Name} · R{piece.Rank}" : piece.Name,
                here ? NornPalette.White : piece.State == "past" ? NornPalette.Muted(ghostText) : NornPalette.Slate100, ghostText, bold: here, wrap: true);
            row.Children.Add(name);
            var card = PlannerRow(row, ghostText, open ? () => PlanCraft(piece.Id, final) : null, open ? $"{tip}. Click to see its materials" : tip);
            if (here) card.Background = NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248));
            BodyStack.Children.Add(card);
        }
        if (line.Branch.Count == 0) return;
        var branch = PlannerText(BranchNote(line), NornPalette.Slate200, ghostText, NornType.Small, wrap: true);
        branch.Margin = new Thickness(0, 3, 0, 0);
        BodyStack.Children.Add(branch);
    }

    // The same in one flowing line for the cards, starting at the piece you own
    private static void AddShortLine(StackPanel host, CraftLine? line, bool ghostText)
    {
        if (line == null || line.Left == 0) return;
        var pieces = line.Pieces.Where(p => p.State != "past").ToList();
        if (pieces.Count < 2) return;
        var flow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), ToolTip = "Craft line: each piece is upgraded into the next one" };
        foreach (var piece in pieces)
        {
            string name = piece.State == "yours" ? $"✓ {piece.Name}" : piece.State == "next" && line.Fresh ? $"New {piece.Name}" : piece.Name;
            var text = PlannerText(piece == pieces[^1] ? name : $"{name} ›", piece.State switch
            {
                "yours" => NornPalette.Emerald300,
                "next" => NornPalette.White,
                _ => NornPalette.Muted(ghostText),
            }, ghostText, NornType.Body, piece.State == "next");
            text.Margin = new Thickness(0, 0, 5, 0);
            flow.Children.Add(text);
        }
        host.Children.Add(flow);
        if (line.Branch.Count > 0)
            host.Children.Add(PlannerText(BranchNote(line), NornPalette.Slate200, ghostText, NornType.Small, wrap: true));
    }
}
