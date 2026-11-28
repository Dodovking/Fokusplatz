using System.Diagnostics;
using Fokusplatz.Core;

namespace Fokusplatz.Gui;

public sealed record OpenWindow(WindowInfo Window, WorkspaceItem Item, string Hint);

/// <summary>Turns open windows into items and reads their current positions.</summary>
public static class WindowCapture
{
    /// <summary>Stores the current position of the matching open window for every enabled item. Returns how many were found.</summary>
    public static int CaptureOpen(Workspace ws, out List<string> missing)
    {
        missing = [];
        var screens = WindowTools.Screens();
        var windows = WindowTools.List();
        var claimed = new HashSet<long>();
        int n = 0;
        foreach (var item in ws.Items.Where(i => i.Enabled))
        {
            var rule = WindowMatcher.Build(item, Launcher.HandlerFor(item));
            var w = windows.FirstOrDefault(x => !claimed.Contains(x.Handle) && rule.Matches(x))
                    ?? windows.FirstOrDefault(x => !claimed.Contains(x.Handle) && rule.MatchesFallback(x));
            if (w == null) { missing.Add(item.DisplayName); continue; }
            claimed.Add(w.Handle);
            var layout = WindowTools.Capture(w.Handle, screens);
            if (layout == null) { missing.Add(item.DisplayName); continue; }
            item.Layout = layout;
            n++;
        }
        return n;
    }

    /// <summary>All open windows with a suggested item for each.</summary>
    public static List<OpenWindow> Suggest()
    {
        var screens = WindowTools.Screens();
        var folders = ExplorerFolders();
        var result = new List<OpenWindow>();
        foreach (var w in WindowTools.List())
        {
            var item = ToItem(w, folders, out var hint);
            if (item == null) continue;
            item.Layout = WindowTools.Capture(w.Handle, screens);
            result.Add(new OpenWindow(w, item, hint));
        }
        return result;
    }

    private static WorkspaceItem? ToItem(WindowInfo w, Dictionary<long, string> folders, out string hint)
    {
        hint = "";
        if (w.ProcessName == "explorer")
        {
            if (w.ClassName != "CabinetWClass") return null;
            if (folders.TryGetValue(w.Handle, out var folder))
                return new WorkspaceItem { Kind = ItemKind.Ordner, Target = folder };
            hint = "Ordner konnte nicht erkannt werden";
            return null;
        }
        if (w.ProcessName == "applicationframehost" || w.ProcessPath == null || w.ProcessPath.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        {
            var app = AppCatalog.Load().FirstOrDefault(a => w.Title.Contains(a.Name, StringComparison.OrdinalIgnoreCase) || a.Name.Contains(WindowMatcher.TitleHint(w.Title), StringComparison.OrdinalIgnoreCase));
            if (app == null) return null;
            return new WorkspaceItem { Kind = ItemKind.Programm, Target = app.Target, Name = app.Name, WindowTitle = app.Name };
        }
        if (Launching.Family(w.ProcessPath) != Launching.BrowserFamily.Unbekannt)
        {
            hint = "Webadresse bitte nachtragen";
            return new WorkspaceItem { Kind = ItemKind.Webseite, Browser = w.ProcessPath, Name = WindowMatcher.TitleHint(w.Title) };
        }
        string name;
        try
        {
            var desc = FileVersionInfo.GetVersionInfo(w.ProcessPath).FileDescription;
            name = string.IsNullOrWhiteSpace(desc) ? WinPath.Stem(w.ProcessPath) : desc.Trim();
        }
        catch { name = WinPath.Stem(w.ProcessPath); }
        return new WorkspaceItem { Kind = ItemKind.Programm, Target = w.ProcessPath, Name = name };
    }

    /// <summary>Folder path of each open Explorer window (by window handle).</summary>
    private static Dictionary<long, string> ExplorerFolders()
    {
        var map = new Dictionary<long, string>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return map;
            dynamic shell = Activator.CreateInstance(type)!;
            foreach (dynamic win in shell.Windows())
            {
                try
                {
                    long hwnd = Convert.ToInt64(win.HWND);
                    string path = win.Document.Folder.Self.Path;
                    if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) map[hwnd] = path;
                }
                catch { }
            }
        }
        catch { }
        return map;
    }
}
