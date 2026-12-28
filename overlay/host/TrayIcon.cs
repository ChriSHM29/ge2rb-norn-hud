using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace NornOverlayHost;

/// <summary>Icon next to the clock. Left click shows or hides the overlay, right click opens the menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    /// <summary>A null label draws a separator.</summary>
    public sealed record Item(string? Label, Action? Click = null, bool Checked = false);

    private const int WM_TRAY = 0x8000 + 71;
    private const int WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2;
    private const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 16;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct IconData
    {
        public int Size;
        public IntPtr Window;
        public int Id, Flags, Message;
        public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags;
        public Guid Guid;
        public IntPtr BalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(int action, ref IconData data);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, int count);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int RegisterWindowMessage(string name);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(IntPtr menu);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool AppendMenu(IntPtr menu, int flags, IntPtr id, string? text);
    [DllImport("user32.dll")] private static extern int TrackPopupMenu(IntPtr menu, int flags, int x, int y, int reserved, IntPtr window, IntPtr rect);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);

    private readonly HwndSource _window;
    private readonly int _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Action _click;
    private readonly Func<List<Item>> _menu;
    private IconData _data;

    public TrayIcon(string tip, Action click, Func<List<Item>> menu)
    {
        (_click, _menu) = (click, menu);
        const int popup = unchecked((int)0x80000000), toolWindow = 0x80;
        _window = new HwndSource(new HwndSourceParameters("NornTray", 0, 0) { WindowStyle = popup, ExtendedWindowStyle = toolWindow });
        _window.AddHook(WndProc);

        var small = new IntPtr[1];
        ExtractIconEx(Environment.ProcessPath ?? "", 0, null, small, 1);
        _data = new IconData
        {
            Size = Marshal.SizeOf<IconData>(),
            Window = _window.Handle,
            Id = 1,
            Flags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            Message = WM_TRAY,
            Icon = small[0],
            Tip = tip,
            Info = "",
            InfoTitle = "",
        };
        Shell_NotifyIcon(NIM_ADD, ref _data);
    }

    public void Notify(string title, string text)
    {
        var data = _data;
        (data.Flags, data.InfoTitle, data.Info) = (NIF_INFO, title, text);
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == _taskbarCreated)
        {
            Shell_NotifyIcon(NIM_ADD, ref _data); // Explorer restarted and forgot every icon
        }
        else if (msg == WM_TRAY)
        {
            handled = true;
            int mouse = (int)(lParam.ToInt64() & 0xFFFF);
            if (mouse == WM_LBUTTONUP) _click();
            else if (mouse == WM_RBUTTONUP) OpenMenu();
        }
        return IntPtr.Zero;
    }

    private void OpenMenu()
    {
        const int separator = 0x800, ticked = 8, returnCommand = 0x100, rightButton = 2;
        var items = _menu();
        IntPtr menu = CreatePopupMenu();
        for (int i = 0; i < items.Count; i++)
            AppendMenu(menu, items[i].Label == null ? separator : items[i].Checked ? ticked : 0, i + 1, items[i].Label);
        GetCursorPos(out var at);
        SetForegroundWindow(_window.Handle); // Otherwise the menu stays open when clicking elsewhere
        int picked = TrackPopupMenu(menu, returnCommand | rightButton, at.X, at.Y, 0, _window.Handle, IntPtr.Zero);
        DestroyMenu(menu);
        if (picked > 0) items[picked - 1].Click?.Invoke();
    }

    public void Dispose()
    {
        Shell_NotifyIcon(NIM_DELETE, ref _data);
        if (_data.Icon != IntPtr.Zero) DestroyIcon(_data.Icon);
        _window.Dispose();
    }
}
