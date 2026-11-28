using System.Diagnostics;
using System.Text;
using Fokusplatz.Core;
using static Fokusplatz.Gui.Native;

namespace Fokusplatz.Gui;

/// <summary>Finds, measures and moves top-level windows of other programs.</summary>
internal static class WindowTools
{
    private static readonly int OwnPid = Environment.ProcessId;
    private static readonly Dictionary<uint, (string name, string? path)> ProcCache = new();

    private static readonly HashSet<string> IgnoredClasses = new(StringComparer.Ordinal)
    {
        "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "Windows.UI.Core.CoreWindow", "NotifyIconOverflowWindow",
        "TopLevelWindowForOverflowXamlIsland", "Xaml_WindowedPopupClass",
    };

    /// <summary>All visible, normal application windows (no tool windows, no cloaked UWP shells, not Fokusplatz itself).</summary>
    public static List<WindowInfo> List()
    {
        using var dpi = new DpiScope();
        var result = new List<WindowInfo>();
        EnumWindows((h, _) =>
        {
            try
            {
                if (!IsWindowVisible(h) || GetWindow(h, GW_OWNER) != IntPtr.Zero) return true;
                long ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
                if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
                if ((ex & WS_EX_NOACTIVATE) != 0 && (ex & WS_EX_APPWINDOW) == 0) return true;
                if (DwmGetWindowAttribute(h, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0) return true;
                int len = GetWindowTextLength(h);
                if (len == 0) return true;
                var sb = new StringBuilder(len + 2);
                GetWindowText(h, sb, sb.Capacity);
                var cls = new StringBuilder(256);
                GetClassName(h, cls, cls.Capacity);
                if (IgnoredClasses.Contains(cls.ToString())) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == OwnPid) return true;
                var (name, path) = Proc(pid);
                result.Add(new WindowInfo(h.ToInt64(), sb.ToString(), cls.ToString(), name, path, (int)pid));
            }
            catch { }
            return true;
        }, IntPtr.Zero);
        return result;
    }

    private static (string name, string? path) Proc(uint pid)
    {
        lock (ProcCache)
        {
            if (ProcCache.TryGetValue(pid, out var c)) return c;
        }
        string? path = Native.ProcessPath(pid);
        string name;
        if (path != null) name = WindowMatcher.ProcessName(path);
        else
        {
            try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName.ToLowerInvariant(); }
            catch { name = ""; }
        }
        lock (ProcCache)
        {
            if (ProcCache.Count > 500) ProcCache.Clear();
            ProcCache[pid] = (name, path);
        }
        return (name, path);
    }

    public static List<ScreenInfo> Screens()
    {
        using var dpi = new DpiScope();
        var list = new List<ScreenInfo>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr hdc, ref RECT r, IntPtr d) =>
        {
            var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(m, ref mi))
                list.Add(new ScreenInfo(mi.szDevice, ToPx(mi.rcMonitor), ToPx(mi.rcWork), (mi.dwFlags & 1) != 0));
            return true;
        }, IntPtr.Zero);
        if (list.Count == 0)
            list.AddRange(Screen.AllScreens.Select(s => new ScreenInfo(s.DeviceName,
                new PixelRect(s.Bounds.X, s.Bounds.Y, s.Bounds.Width, s.Bounds.Height),
                new PixelRect(s.WorkingArea.X, s.WorkingArea.Y, s.WorkingArea.Width, s.WorkingArea.Height), s.Primary)));
        return list.OrderByDescending(s => s.Primary).ThenBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToList();
    }

    private static PixelRect ToPx(RECT r) => new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);

    public static bool Exists(long handle) => IsWindow(new IntPtr(handle)) && IsWindowVisible(new IntPtr(handle));

    /// <summary>The visible frame (without the invisible resize border of Windows 10/11).</summary>
    public static PixelRect VisibleRect(IntPtr h)
    {
        if (DwmGetWindowAttribute(h, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT r, System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0) return ToPx(r);
        GetWindowRect(h, out r);
        return ToPx(r);
    }

    /// <summary>Reads where the window currently is, relative to its screen.</summary>
    public static WindowLayout? Capture(long handle, IReadOnlyList<ScreenInfo> screens)
    {
        using var dpi = new DpiScope();
        var h = new IntPtr(handle);
        if (!IsWindow(h)) return null;
        bool max = IsZoomed(h);
        PixelRect rect;
        if (IsIconic(h) || max)
        {
            var wp = new WINDOWPLACEMENT { length = System.Runtime.InteropServices.Marshal.SizeOf<WINDOWPLACEMENT>() };
            GetWindowPlacement(h, ref wp);
            // rcNormalPosition is in workspace coordinates; close enough for the main screen and corrected by ForRect below.
            rect = ToPx(wp.rcNormalPosition);
            if (max) rect = VisibleRect(h);
        }
        else rect = VisibleRect(h);
        var screen = Core.Screens.ForRect(screens, rect);
        var rel = max ? RelRect.Full : RelRect.FromPixels(rect, screen.WorkArea);
        return new WindowLayout { Rect = rel, Maximized = max, Monitor = screen.Primary ? null : screen.DeviceName };
    }

    /// <summary>Moves the window to the saved place. Returns false if the window is gone.</summary>
    public static bool Place(long handle, WindowLayout layout, IReadOnlyList<ScreenInfo> screens, out bool monitorMissing)
    {
        using var dpi = new DpiScope();
        var h = new IntPtr(handle);
        var screen = Core.Screens.Pick(screens, layout.Monitor, out monitorMissing);
        if (!IsWindow(h)) return false;
        if (IsIconic(h) || IsZoomed(h)) ShowWindow(h, SW_RESTORE);
        var target = layout.Rect.Clamp().ToPixels(screen.WorkArea);
        // Compensate the invisible borders so the visible frame lands exactly on the target.
        GetWindowRect(h, out RECT outer);
        var vis = VisibleRect(h);
        int l = vis.X - outer.Left, t = vis.Y - outer.Top, r = outer.Right - vis.Right, b = outer.Bottom - vis.Bottom;
        if (l < 0 || l > 20) l = t = r = b = 0;
        SetWindowPos(h, IntPtr.Zero, target.X - l, target.Y - t, target.W + l + r, target.H + t + b, SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS);
        if (layout.Maximized) ShowWindow(h, SW_MAXIMIZE);
        return true;
    }

    /// <summary>True if the visible frame is more than a few pixels away from the saved place (some apps resize themselves after start).</summary>
    public static bool Drifted(long handle, WindowLayout layout, IReadOnlyList<ScreenInfo> screens)
    {
        using var dpi = new DpiScope();
        var h = new IntPtr(handle);
        if (!IsWindow(h) || layout.Maximized) return layout.Maximized && IsWindow(h) && !IsZoomed(h);
        var screen = Core.Screens.Pick(screens, layout.Monitor, out _);
        var target = layout.Rect.Clamp().ToPixels(screen.WorkArea);
        var vis = VisibleRect(h);
        return Math.Abs(vis.X - target.X) > 8 || Math.Abs(vis.Y - target.Y) > 8 || Math.Abs(vis.W - target.W) > 12 || Math.Abs(vis.H - target.H) > 12;
    }

    public static void Activate(long handle)
    {
        var h = new IntPtr(handle);
        if (IsIconic(h)) ShowWindow(h, SW_RESTORE);
        SetForegroundWindow(h);
    }
}
