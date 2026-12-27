using System.Runtime.InteropServices;

namespace NornOverlayHost;

/// <summary>
/// Magnetic edges for a window being dragged: pulls it to the borders and horizontal center of the
/// GE2RB window, or of the monitor's work area when the game is not under it.
/// </summary>
internal sealed class EdgeSnap
{
    private const int WM_MOVING = 0x0216;
    private const int WM_ENTERSIZEMOVE = 0x0231;
    private const int WM_EXITSIZEMOVE = 0x0232;
    private const double Inset = 12;
    private const double Reach = 10;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect r);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromRect(ref Rect r, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo info);

    private Point? _grab;

    /// <summary>Returns true when the message was WM_MOVING and its rectangle has been adjusted.</summary>
    public bool Handle(IntPtr hwnd, int msg, IntPtr lParam, int[]? gameRect)
    {
        switch (msg)
        {
            case WM_ENTERSIZEMOVE:
                if (GetCursorPos(out var start) && GetWindowRect(hwnd, out var win))
                    _grab = new Point { X = start.X - win.Left, Y = start.Y - win.Top };
                return false;
            case WM_EXITSIZEMOVE:
                _grab = null;
                return false;
            case WM_MOVING:
                var rect = Marshal.PtrToStructure<Rect>(lParam);
                int w = rect.Right - rect.Left, h = rect.Bottom - rect.Top;
                // Follow the cursor rather than the last snapped spot, otherwise the window could never leave it
                if (_grab is { } grab && GetCursorPos(out var cur))
                {
                    rect.Left = cur.X - grab.X;
                    rect.Top = cur.Y - grab.Y;
                }
                rect.Right = rect.Left + w;
                rect.Bottom = rect.Top + h;

                double dpi = Math.Max(96u, GetDpiForWindow(hwnd)) / 96.0;
                int inset = (int)Math.Round(Inset * dpi), reach = (int)Math.Round(Reach * dpi);
                var area = AreaFor(rect, gameRect);
                rect.Left = Nearest(rect.Left, reach,
                    area.Left + inset, area.Right - inset - w, (area.Left + area.Right - w) / 2);
                rect.Top = Nearest(rect.Top, reach, area.Top + inset, area.Bottom - inset - h);
                rect.Right = rect.Left + w;
                rect.Bottom = rect.Top + h;
                Marshal.StructureToPtr(rect, lParam, false);
                return true;
            default:
                return false;
        }
    }

    private static int Nearest(int value, int reach, params int[] lines)
    {
        int best = lines.MinBy(l => Math.Abs(l - value));
        return Math.Abs(best - value) <= reach ? best : value;
    }

    private static Rect AreaFor(Rect win, int[]? game)
    {
        int cx = (win.Left + win.Right) / 2, cy = (win.Top + win.Bottom) / 2;
        if (game is { Length: 4 } && cx >= game[0] && cx <= game[2] && cy >= game[1] && cy <= game[3])
            return new Rect { Left = game[0], Top = game[1], Right = game[2], Bottom = game[3] };
        return MonitorArea(win);
    }

    private static Rect MonitorArea(Rect win)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return GetMonitorInfo(MonitorFromRect(ref win, 2), ref info) ? info.Work : win;
    }

    /// <summary>Center of the monitor the window is on, in device pixels.</summary>
    public static (double x, double y) MonitorCenter(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var win);
        var a = MonitorArea(win);
        return ((a.Left + a.Right) / 2.0, (a.Top + a.Bottom) / 2.0);
    }
}
