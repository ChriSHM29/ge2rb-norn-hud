using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NornOverlayHost;

/// <summary>
/// Zero-shader, hardware glyph-cached text element with crisp 4-way 1px solid black edge outline
/// for ultra-transparent Ghost Glass (&lt;30% opacity) readability over bright GE2RB VFX.
/// </summary>
public sealed class NornText : FrameworkElement
{
    public string Text { get; set; } = "";
    public FontFamily FontFamily { get; set; } = NornPalette.FontUi;
    public double FontSize { get; set; } = 12;
    public FontWeight FontWeight { get; set; } = FontWeights.Normal;
    public Brush Foreground { get; set; } = NornPalette.White;
    public bool GhostOutline { get; set; }
    public bool StrikeThrough { get; set; }
    public bool Wrap { get; set; }
    public TextAlignment TextAlignment { get; set; } = TextAlignment.Left;

    private FormattedText BuildFormatted(Brush brush, double maxWidth)
    {
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var tf = new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal);
        var ft = new FormattedText(
            Text ?? "",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            tf,
            FontSize,
            brush,
            dpi);

        if (maxWidth > 0 && !double.IsInfinity(maxWidth))
        {
            ft.MaxTextWidth = Math.Max(4, maxWidth);
        }
        ft.TextAlignment = TextAlignment;
        if (!Wrap)
        {
            ft.MaxLineCount = 1;
            ft.Trimming = TextTrimming.CharacterEllipsis;
        }
        if (StrikeThrough)
        {
            ft.SetTextDecorations(TextDecorations.Strikethrough);
        }
        return ft;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (string.IsNullOrEmpty(Text)) return new Size(0, FontSize * 1.15);
        double maxW = double.IsInfinity(availableSize.Width) ? 0 : Math.Max(4, availableSize.Width - 2);
        var ft = BuildFormatted(Foreground, maxW);
        double w = Math.Min(availableSize.Width, Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + 2);
        double h = Math.Ceiling(ft.Height) + 2;
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Text)) return;
        double maxW = ActualWidth > 2 ? ActualWidth - 2 : 0;
        var fg = BuildFormatted(Foreground, maxW);

        if (GhostOutline)
        {
            var outline = BuildFormatted(NornPalette.OutlineBlack, maxW);
            dc.DrawText(outline, new Point(0, 0));
            dc.DrawText(outline, new Point(2, 0));
            dc.DrawText(outline, new Point(0, 2));
            dc.DrawText(outline, new Point(2, 2));
            dc.DrawText(outline, new Point(1, 2.2));
        }
        else
        {
            var shadow = BuildFormatted(NornPalette.SoftShadow, maxW);
            dc.DrawText(shadow, new Point(1, 2));
        }

        dc.DrawText(fg, new Point(1, 1));
    }
}

// The only four text sizes used by both windows
public static class NornType
{
    public const double Small = 11;
    public const double Body = 12;
    public const double Title = 14;
    public const double Hero = 18;
}

// One meaning per color: sky = controls and you, gold = best place to hit, red = danger,
// emerald = healthy or on, slate = plain data. Elements and status timers keep the game's own colors.
public static class NornPalette
{
    public static readonly FontFamily FontDisplay = new("Bahnschrift, Segoe UI Semibold, Segoe UI");
    public static readonly FontFamily FontUi = new("Segoe UI");
    public static readonly FontFamily FontMono = new("Cascadia Code, Consolas, Courier New");

    public static readonly SolidColorBrush OutlineBlack = Freeze(Color.FromArgb(245, 0, 0, 0));
    public static readonly SolidColorBrush SoftShadow = Freeze(Color.FromArgb(210, 0, 0, 0));
    public static readonly SolidColorBrush White = Freeze(Color.FromRgb(244, 246, 249));
    public static readonly SolidColorBrush Slate100 = Freeze(Color.FromRgb(241, 245, 249));
    public static readonly SolidColorBrush Slate200 = Freeze(Color.FromRgb(226, 232, 240));
    public static readonly SolidColorBrush Slate300 = Freeze(Color.FromRgb(203, 213, 225));
    public static readonly SolidColorBrush Slate400 = Freeze(Color.FromRgb(148, 163, 184));
    public static readonly SolidColorBrush Slate500 = Freeze(Color.FromRgb(100, 116, 139));
    public static readonly SolidColorBrush Slate600 = Freeze(Color.FromRgb(71, 85, 105));

    public static readonly SolidColorBrush Crimson = Freeze(Color.FromRgb(230, 57, 70));
    public static readonly SolidColorBrush Rose200 = Freeze(Color.FromRgb(254, 205, 211));
    public static readonly SolidColorBrush Rose300 = Freeze(Color.FromRgb(253, 164, 175));
    public static readonly SolidColorBrush Rose500 = Freeze(Color.FromRgb(244, 63, 94));

    public static readonly SolidColorBrush Gold = Freeze(Color.FromRgb(242, 183, 5));
    public static readonly SolidColorBrush CritGold = Freeze(Color.FromRgb(255, 229, 143));
    public static readonly SolidColorBrush Amber200 = Freeze(Color.FromRgb(253, 230, 138));
    public static readonly SolidColorBrush Amber300 = Freeze(Color.FromRgb(252, 211, 77));
    public static readonly SolidColorBrush Amber400 = Freeze(Color.FromRgb(251, 191, 36));

    public static readonly SolidColorBrush Emerald200 = Freeze(Color.FromRgb(167, 243, 208));
    public static readonly SolidColorBrush Emerald300 = Freeze(Color.FromRgb(110, 231, 183));
    public static readonly SolidColorBrush Emerald400 = Freeze(Color.FromRgb(52, 211, 153));

    public static readonly SolidColorBrush Sky100 = Freeze(Color.FromRgb(224, 242, 254));
    public static readonly SolidColorBrush Sky200 = Freeze(Color.FromRgb(186, 230, 253));
    public static readonly SolidColorBrush Sky300 = Freeze(Color.FromRgb(125, 211, 252));
    public static readonly SolidColorBrush Sky400 = Freeze(Color.FromRgb(56, 189, 248));
    public static readonly SolidColorBrush Cyan300 = Freeze(Color.FromRgb(103, 232, 249));

    public static readonly SolidColorBrush AccentFill = Freeze(Color.FromRgb(2, 132, 199));

    public static readonly SolidColorBrush Divider = Freeze(Color.FromArgb(26, 255, 255, 255));
    public static readonly SolidColorBrush BorderGhost = Freeze(Color.FromArgb(0, 0, 0, 0));
    public static readonly SolidColorBrush BorderGlass = Freeze(Color.FromArgb(22, 255, 255, 255));
    public static readonly SolidColorBrush BorderLock = Freeze(Color.FromArgb(145, 56, 189, 248));
    public static readonly SolidColorBrush BorderEnraged = Freeze(Color.FromArgb(135, 244, 63, 94));

    private static readonly Dictionary<string, BitmapImage?> ImageCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ImagePending = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HttpClient ImageHttp = CreateImageHttp();

    private static HttpClient CreateImageHttp()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        c.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64)");
        return c;
    }

    public static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    public static SolidColorBrush FromHex(string hex, byte alpha = 255)
    {
        try
        {
            var c = (Color)ColorConverter.ConvertFromString(hex);
            return Freeze(Color.FromArgb(alpha, c.R, c.G, c.B));
        }
        catch
        {
            return Crimson;
        }
    }

    // The best part to hit is the only gold number; other solid hits are white
    public static SolidColorBrush HitColor(int pct, int bestPct) =>
        pct > 0 && pct == bestPct ? CritGold : (pct >= 50 ? White : Slate300);

    public static SolidColorBrush HitFill(int pct, int bestPct, bool ghostText) =>
        pct > 0 && pct == bestPct ? Freeze(Color.FromArgb(62, 242, 183, 5)) : SubtlePillBg(ghostText);

    public static SolidColorBrush Muted(bool ghostText) => ghostText ? Slate200 : Slate400;
    public static SolidColorBrush Faint(bool ghostText) => ghostText ? Slate300 : Slate500;
    public static SolidColorBrush SubtlePillBg(bool ghostText) =>
        ghostText ? Freeze(Color.FromArgb(145, 0, 0, 0)) : Freeze(Color.FromArgb(20, 255, 255, 255));

    public static (string shortCode, Color color, SolidColorBrush fg, SolidColorBrush bg) ElementStyle(string el)
    {
        return el.ToLowerInvariant() switch
        {
            "blaze" => ("BLZ", Color.FromRgb(249, 115, 22), Freeze(Color.FromRgb(253, 186, 116)), Freeze(Color.FromArgb(56, 249, 115, 22))),
            "freeze" => ("FRZ", Color.FromRgb(56, 189, 248), Freeze(Color.FromRgb(186, 230, 253)), Freeze(Color.FromArgb(56, 56, 189, 248))),
            "spark" => ("SPK", Color.FromRgb(250, 204, 21), Freeze(Color.FromRgb(254, 240, 138)), Freeze(Color.FromArgb(54, 250, 204, 21))),
            "divine" => ("DIV", Color.FromRgb(192, 132, 252), Freeze(Color.FromRgb(233, 213, 255)), Freeze(Color.FromArgb(58, 192, 132, 252))),
            _ => ("NON", Color.FromRgb(148, 163, 184), Slate200, Freeze(Color.FromArgb(40, 148, 163, 184))),
        };
    }

    public static (string label, SolidColorBrush fg, SolidColorBrush bg) PhysicalStyle(string phys)
    {
        return phys.ToLowerInvariant() switch
        {
            "crush" => ("CRUSH", Slate200, Freeze(Color.FromArgb(40, 148, 163, 184))),
            "pierce" => ("PIERCE", Slate200, Freeze(Color.FromArgb(40, 148, 163, 184))),
            _ => ("SLASH", Slate200, Freeze(Color.FromArgb(40, 148, 163, 184))),
        };
    }

    public static (SolidColorBrush fg, SolidColorBrush bg, Color bar) StatusStyle(string id)
    {
        return id.ToLowerInvariant() switch
        {
            "hold" => (Freeze(Color.FromRgb(254, 240, 138)), Freeze(Color.FromArgb(72, 234, 179, 8)), Color.FromRgb(250, 204, 21)),
            "bind" => (Freeze(Color.FromRgb(199, 210, 254)), Freeze(Color.FromArgb(72, 99, 102, 241)), Color.FromRgb(129, 140, 248)),
            "def_down" => (Freeze(Color.FromRgb(165, 243, 252)), Freeze(Color.FromArgb(72, 6, 182, 212)), Color.FromRgb(34, 211, 238)),
            "jammed" => (Freeze(Color.FromRgb(153, 246, 228)), Freeze(Color.FromArgb(72, 20, 184, 166)), Color.FromRgb(45, 212, 191)),
            _ => (Freeze(Color.FromRgb(233, 213, 255)), Freeze(Color.FromArgb(72, 168, 85, 247)), Color.FromRgb(192, 132, 252)),
        };
    }

    public static (LinearGradientBrush bar, SolidColorBrush text, Color rail) HpPalette(double pct, bool lowHp)
    {
        if (lowHp || pct <= 25)
        {
            var g = new LinearGradientBrush(Color.FromRgb(185, 28, 28), Color.FromRgb(251, 113, 133), 0);
            g.Freeze();
            return (g, Rose300, Color.FromRgb(230, 57, 70));
        }
        var ok = new LinearGradientBrush(Color.FromRgb(4, 120, 87), Color.FromRgb(52, 211, 153), 0);
        ok.Freeze();
        return (ok, Emerald300, Color.FromRgb(52, 211, 153));
    }

    public static string FormatCompactNum(double n)
    {
        if (n >= 1_000_000) return $"{n / 1_000_000.0:0.00}M";
        if (n >= 10_000) return $"{n / 1_000.0:0.0}k";
        return Math.Round(n).ToString("N0", CultureInfo.InvariantCulture);
    }

    public static string FormatCompactHp(int n)
    {
        if (n >= 100_000) return $"{n / 1000.0:0}k";
        if (n >= 1_000)
        {
            var s = (n / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);
            return $"{(s.EndsWith(".0") ? s[..^2] : s)}k";
        }
        return n.ToString(CultureInfo.InvariantCulture);
    }

    public static string FormatTimer(double sec)
    {
        int s = Math.Max(0, (int)Math.Floor(sec));
        return $"{s / 60:00}:{s % 60:00}";
    }

    public static Border MakePill(
        string text,
        Brush fg,
        Brush bg,
        bool ghostText,
        double fontSize = NornType.Small,
        FontWeight? weight = null,
        FontFamily? font = null,
        Thickness? padding = null,
        Brush? border = null)
    {
        return new Border
        {
            Background = bg,
            BorderBrush = border,
            BorderThickness = border != null ? new Thickness(1) : new Thickness(0),
            CornerRadius = new CornerRadius(3),
            Padding = padding ?? new Thickness(5, 1.5, 5, 1.5),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new NornText
            {
                Text = text,
                Foreground = fg,
                FontSize = fontSize,
                FontWeight = weight ?? FontWeights.Bold,
                FontFamily = font ?? FontMono,
                GhostOutline = ghostText,
            },
        };
    }

    public static Border MakeClickablePill(
        string text,
        Brush fg,
        Brush bg,
        bool ghostText,
        Action onClick,
        string? tooltip = null,
        double fontSize = NornType.Small,
        Thickness? padding = null)
    {
        var border = MakePill(text, fg, bg, ghostText, fontSize, FontWeights.Bold, FontMono, padding ?? new Thickness(6, 2.5, 6, 2.5));
        border.Cursor = Cursors.Hand;
        if (!string.IsNullOrEmpty(tooltip)) border.ToolTip = tooltip;
        // Stop the press here: a draggable parent would call DragMove, which swallows the release
        border.MouseLeftButtonDown += (_, e) => e.Handled = true;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            onClick();
        };
        return border;
    }

    public static BitmapImage? LoadCachedImage(string? localPath, string? remoteUrl = null, Action? onRemoteLoaded = null)
    {
        string key = !string.IsNullOrEmpty(localPath) ? localPath : (remoteUrl ?? "");
        if (string.IsNullOrEmpty(key)) return null;
        if (ImageCache.TryGetValue(key, out var cached)) return cached;

        try
        {
            if (!string.IsNullOrEmpty(localPath) && File.Exists(localPath))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 220;
                bmp.UriSource = new Uri(localPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                ImageCache[key] = bmp;
                return bmp;
            }
            if (!string.IsNullOrEmpty(remoteUrl) &&
                remoteUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                ImagePending.Add(key))
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        var bytes = await ImageHttp.GetByteArrayAsync(remoteUrl);
                        using var ms = new MemoryStream(bytes);
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 220;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        ImageCache[key] = bmp;
                        if (onRemoteLoaded != null)
                        {
                            Application.Current?.Dispatcher.BeginInvoke(onRemoteLoaded);
                        }
                    }
                    catch
                    {
                        ImageCache[key] = null;
                    }
                });
            }
        }
        catch
        {
            ImageCache[key] = null;
        }
        return null;
    }
}
