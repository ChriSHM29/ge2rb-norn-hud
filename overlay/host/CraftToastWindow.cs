using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace NornOverlayHost;

/// <summary>Announcement over the game when a craft is ready or a goal is reached. Clicks go through it.</summary>
public sealed class CraftToastWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int ClickThroughNoActivate = 0x00080000 | 0x00000020 | 0x00000080 | 0x08000000;
    private readonly DispatcherTimer _hide = new() { Interval = TimeSpan.FromSeconds(8) };

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    public CraftToastWindow()
    {
        Title = "NORN CRAFT // GE2:RB";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        IsHitTestVisible = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | ClickThroughNoActivate);
        };
        _hide.Tick += (_, _) =>
        {
            _hide.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(400));
            fade.Completed += (_, _) =>
            {
                if (!_hide.IsEnabled) Hide();
            };
            BeginAnimation(OpacityProperty, fade);
        };
    }

    public void Announce(CraftAlert alert, int[]? gameRect, double scale)
    {
        var card = BuildCard(alert.Title, alert.Kind == "" ? alert.Name : $"{alert.Name} · {alert.Kind}", ghostText: false);
        card.Background = NornPalette.Freeze(Color.FromArgb(238, 8, 24, 20));
        card.MinWidth = 300;
        card.MaxWidth = 460;
        card.LayoutTransform = new ScaleTransform(scale, scale);
        Content = card;
        BeginAnimation(OpacityProperty, null);
        Opacity = 1;
        Show();
        UpdateLayout();
        PlaceOver(gameRect);
        _hide.Stop();
        _hide.Start();
    }

    private void PlaceOver(int[]? r)
    {
        var area = SystemParameters.WorkArea;
        // left, top, right, bottom in pixels; a minimised game reports a tiny rectangle off-screen
        if (r is { Length: >= 4 } && r[2] - r[0] > 400 && r[3] - r[1] > 300)
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            area = new Rect(r[0] / dpi.DpiScaleX, r[1] / dpi.DpiScaleY, (r[2] - r[0]) / dpi.DpiScaleX, (r[3] - r[1]) / dpi.DpiScaleY);
        }
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = area.Top + area.Height * 0.22;
    }

    /// <summary>Green card with a check mark, also used inside the planner.</summary>
    public static Border BuildCard(string title, string detail, bool ghostText)
    {
        var mark = new Grid { Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 0) };
        mark.Children.Add(new Ellipse { Fill = NornPalette.Freeze(Color.FromRgb(16, 185, 129)) });
        mark.Children.Add(new Polyline
        {
            Points = new PointCollection { new(10, 18), new(15, 23), new(25, 12) },
            Stroke = NornPalette.White,
            StrokeThickness = 3.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        });
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new NornText
        {
            Text = title,
            FontFamily = NornPalette.FontDisplay,
            FontSize = NornType.Hero,
            FontWeight = FontWeights.Bold,
            Foreground = NornPalette.Emerald300,
            GhostOutline = ghostText,
        });
        text.Children.Add(new NornText
        {
            Text = detail,
            FontSize = NornType.Body,
            Foreground = NornPalette.Slate100,
            GhostOutline = ghostText,
            Wrap = true,
        });
        var row = new DockPanel();
        row.Children.Add(mark);
        row.Children.Add(text);
        return new Border
        {
            Background = NornPalette.Freeze(Color.FromArgb((byte)(ghostText ? 120 : 60), 6, 78, 59)),
            BorderBrush = NornPalette.Emerald400,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 12, 8),
            Margin = new Thickness(0, 0, 0, 6),
            Child = row,
        };
    }
}
