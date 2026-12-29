using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace NornOverlayHost;

// Visual pieces shared by the planner and the builds: class icons, Aragami portraits, chips and bars.
public partial class MainWindow
{
    private static Brush ElementBrush(List<string> elements)
    {
        if (elements.Count == 0) return NornPalette.Slate100;
        if (elements.Count == 1) return NornPalette.Freeze(NornPalette.ElementStyle(elements[0]).color);
        var mix = new LinearGradientBrush(NornPalette.ElementStyle(elements[0]).color, NornPalette.ElementStyle(elements[1]).color, 45);
        mix.Freeze();
        return mix;
    }

    // Class silhouette in the color of its element
    private static Border GearTile(string kind, List<string> elements, double size, bool ghostText)
    {
        var tint = elements.Count > 0 ? NornPalette.ElementStyle(elements[0]).color : Color.FromRgb(148, 163, 184);
        return new Border
        {
            Width = size,
            Height = size,
            CornerRadius = new CornerRadius(5),
            Background = NornPalette.Freeze(ghostText ? Color.FromArgb(190, 8, 12, 20) : Color.FromArgb(34, tint.R, tint.G, tint.B)),
            BorderBrush = NornPalette.Freeze(Color.FromArgb(120, tint.R, tint.G, tint.B)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 8, 0),
            Child = NornIcons.Make(kind, ElementBrush(elements), size * 0.68),
            ToolTip = elements.Count > 0 ? $"{kind} · {string.Join(" + ", elements)}" : kind,
        };
    }

    // Part of the picture around the Aragami's head, for a box of the given shape
    private static ImageBrush? AragamiBrush(string image, List<double> focus, double aspect, double zoom)
    {
        var bmp = NornPalette.LoadCachedImage(image);
        if (bmp == null) return null;
        double x = 0.5, y = 0.5, w = 1;
        if (focus.Count == 3) (x, y, w) = (focus[0], focus[1], Math.Min(1, focus[2] * zoom));
        double h = w * bmp.PixelWidth / bmp.PixelHeight / aspect;
        if (h > 1) (w, h) = (w / h, 1);
        var view = new Rect(Math.Clamp(x - w / 2, 0, 1 - w), Math.Clamp(y - h / 2, 0, 1 - h), w, h);
        return new ImageBrush(bmp) { Viewbox = view, Stretch = Stretch.UniformToFill };
    }

    // Round portrait of the Aragami something comes from, or a plain icon when there is none
    private static Grid Portrait(string image, List<double> focus, string aragami, string fallback, double size, bool ghostText)
    {
        var face = AragamiBrush(image, focus, 1, 1);
        var g = new Grid
        {
            Width = size,
            Height = size,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = aragami == "" ? null : aragami,
        };
        g.Children.Add(new Ellipse
        {
            Fill = NornPalette.Freeze(ghostText ? Color.FromArgb(190, 8, 12, 20) : face != null ? Color.FromRgb(40, 50, 66) : Color.FromArgb(30, 255, 255, 255)),
            Stroke = NornPalette.Freeze(Color.FromArgb(110, 148, 163, 184)),
            StrokeThickness = 1,
        });
        if (face != null) g.Children.Add(new Ellipse { Fill = face, Margin = new Thickness(1) });
        else g.Children.Add(NornIcons.Make(fallback, NornPalette.Slate300, size * 0.55));
        return g;
    }

    // Card with the Aragami's portrait fading in from the right
    private Border PortraitCard(UIElement child, string image, List<double> focus, bool ghostText, Action? onClick, string? tip = null)
    {
        var card = PlannerRow(child, ghostText, onClick, tip);
        card.CornerRadius = new CornerRadius(6);
        card.Margin = new Thickness(0, 0, 0, 6);
        card.Padding = new Thickness(0);
        if (ghostText) card.Background = NornPalette.Freeze(Color.FromArgb(175, 4, 7, 13));
        var layers = new Grid { ClipToBounds = true };
        card.Child = layers;
        var scene = AragamiBrush(image, focus, 150.0 / 96, 1.5);
        if (scene != null)
        {
            var fade = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Color.FromArgb(190, 0, 0, 0), 0);
            fade.Freeze();
            layers.Children.Add(new Border
            {
                Width = 150,
                Height = 96,
                CornerRadius = new CornerRadius(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Background = scene,
                OpacityMask = fade,
                IsHitTestVisible = false,
            });
        }
        layers.Children.Add(new Border { Padding = new Thickness(8, 7, 8, 7), Child = child });
        return card;
    }

    private static Border Chip(string text, Brush fg, Color tint, bool ghostText, string? tip = null)
    {
        var chip = NornPalette.MakePill(text, fg,
            NornPalette.Freeze(ghostText ? Color.FromArgb(190, 8, 12, 20) : Color.FromArgb(40, tint.R, tint.G, tint.B)), ghostText,
            font: NornPalette.FontUi, border: NornPalette.Freeze(Color.FromArgb(90, tint.R, tint.G, tint.B)));
        chip.Margin = new Thickness(0, 3, 4, 0);
        chip.ToolTip = tip;
        return chip;
    }

    // Top of a gear card: big class icon, what it is, its name and where to find it in the game
    private static DockPanel GearHead(string kind, string label, string name, int rank, int place, int total, List<string> elements,
        UIElement? corner, bool ghostText)
    {
        var head = new DockPanel();
        head.Children.Add(GearTile(kind, elements, 44, ghostText));
        var text = new StackPanel();
        var top = new DockPanel();
        if (corner != null)
        {
            DockPanel.SetDock(corner, Dock.Right);
            top.Children.Add(corner);
        }
        top.Children.Add(PlannerText(label, NornPalette.Muted(ghostText), ghostText, NornType.Small, true));
        text.Children.Add(top);
        text.Children.Add(PlannerText(name, NornPalette.White, ghostText, NornType.Title, true, wrap: true));
        text.Children.Add(FactChips(rank, place, total, kind, elements, ghostText));
        head.Children.Add(text);
        return head;
    }

    // Rank, place in the game's list, elements
    private static WrapPanel FactChips(int rank, int place, int total, string kind, List<string> elements, bool ghostText)
    {
        var line = new WrapPanel();
        var plain = Color.FromRgb(148, 163, 184);
        if (rank > 0) line.Children.Add(Chip($"R{rank}", NornPalette.White, plain, ghostText, $"Rank {rank}"));
        if (place > 0)
            line.Children.Add(Chip($"#{place} of {total}", NornPalette.White, plain, ghostText,
                $"Position {place} of {total} among your {kind}s, from the lowest rank to the highest"));
        foreach (var el in elements)
        {
            var (_, color, fg, _) = NornPalette.ElementStyle(el);
            line.Children.Add(Chip(el, fg, color, ghostText));
        }
        return line;
    }

    // Ten steps: what you have, and what the change adds or takes away
    private static UniformGrid LevelBar(int now, int goal)
    {
        var bar = new UniformGrid { Rows = 1, Height = 5, Margin = new Thickness(0, 2, 0, 0) };
        for (int i = 1; i <= 10; i++)
        {
            var color = i <= Math.Min(now, goal) ? Color.FromRgb(52, 211, 153)
                : i <= goal ? Color.FromArgb(120, 110, 231, 183)
                : i <= now ? Color.FromArgb(150, 244, 63, 94)
                : Color.FromArgb(70, 148, 163, 184);
            bar.Children.Add(new Border
            {
                Background = NornPalette.Freeze(color),
                CornerRadius = new CornerRadius(1.5),
                Margin = new Thickness(0, 0, i == 10 ? 0 : 2, 0),
            });
        }
        return bar;
    }

    private static Grid ProgressBar(int done, int total)
    {
        var g = new Grid { Height = 5, Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(done, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0, total - done), GridUnitType.Star) });
        var rail = new Border { Background = NornPalette.Freeze(Color.FromArgb(70, 148, 163, 184)), CornerRadius = new CornerRadius(2.5) };
        Grid.SetColumnSpan(rail, 2);
        g.Children.Add(rail);
        g.Children.Add(new Border { Background = NornPalette.Emerald400, CornerRadius = new CornerRadius(2.5) });
        return g;
    }

    // Big button with an icon over its label
    private static Border IconButton(string icon, string label, bool on, string tip, bool ghostText, Action onClick)
    {
        var fg = on ? NornPalette.Sky200 : NornPalette.Slate200;
        var sp = new StackPanel();
        sp.Children.Add(NornIcons.Make(icon, fg, 20));
        sp.Children.Add(new NornText
        {
            Text = label,
            Foreground = fg,
            FontSize = NornType.Small,
            FontWeight = FontWeights.Bold,
            FontFamily = NornPalette.FontMono,
            GhostOutline = ghostText,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 3, 0, 0),
        });
        return Clickable(new Border
        {
            Child = sp,
            Padding = new Thickness(2, 6, 2, 4),
            Margin = new Thickness(0, 0, 4, 4),
            CornerRadius = new CornerRadius(5),
            Background = on ? NornPalette.Freeze(Color.FromArgb(95, 56, 189, 248)) : NornPalette.SubtlePillBg(ghostText),
            BorderBrush = NornPalette.Freeze(on ? Color.FromArgb(190, 56, 189, 248) : Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(1),
            ToolTip = tip,
        }, onClick);
    }

    private static Border Clickable(Border b, Action onClick)
    {
        b.Cursor = Cursors.Hand;
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return b;
    }
}
