namespace Fokusplatz.Core;

public sealed record ItemProblem(string Title, string Hint);

/// <summary>Pre-start checks and command lines; Windows-specific lookups are injected by the GUI.</summary>
public static class Launching
{
    /// <summary>Resolves bare program names ("notepad.exe") via PATH/App Paths; set by the GUI.</summary>
    public static Func<string, string?> ResolveProgram { get; set; } = _ => null;

    public static bool IsShellTarget(string target) =>
        target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) || target.StartsWith("ms-", StringComparison.OrdinalIgnoreCase) && target.Contains(':');

    /// <summary>Null when the item can be started, otherwise what is wrong and what to do.</summary>
    /// <summary>UNC paths (\\server\share). Probing them makes Windows contact – and possibly authenticate to – that server.</summary>
    public static bool IsNetworkPath(string? path)
    {
        var t = (path ?? "").Trim().Trim('"');
        return t.StartsWith(@"\\") || t.StartsWith("//");
    }

    /// <summary>Problems that prevent starting the item, or null. Network paths are not probed (see <see cref="IsNetworkPath"/>); they are reported when starting.</summary>
    public static ItemProblem? Check(WorkspaceItem item)
    {
        if (item.Kind != ItemKind.Webseite && IsNetworkPath(item.Target)) return null;
        switch (item.Kind)
        {
            case ItemKind.Webseite:
                var urls = item.Urls.Where(u => u.Trim().Length > 0).ToList();
                if (urls.Count == 0) return new("Keine Adresse eingetragen", "Webadresse eintragen, z. B. „trello.com“.");
                var bad = urls.FirstOrDefault(u => !Urls.IsValid(u));
                if (bad != null) return new($"Ungültige Adresse „{bad}“", "Adresse prüfen, z. B. „https://beispiel.de“.");
                if (item.Browser != null && !IsNetworkPath(item.Browser) && !File.Exists(item.Browser)) return new("Browser nicht gefunden", "Browser neu wählen oder den Standardbrowser verwenden.");
                return null;
            case ItemKind.Ordner:
                if (string.IsNullOrWhiteSpace(item.Target)) return new("Kein Ordner gewählt", "Ordner auswählen.");
                return Directory.Exists(item.Target) ? null : new("Ordner nicht gefunden", "Ordner verschoben? Speicherort neu wählen.");
            case ItemKind.Datei:
                if (string.IsNullOrWhiteSpace(item.Target)) return new("Keine Datei gewählt", "Datei auswählen.");
                return File.Exists(item.Target) ? null : new("Datei nicht gefunden", "Datei verschoben? Speicherort neu wählen.");
            default:
                var t = item.Target.Trim().Trim('"');
                if (t.Length == 0) return new("Kein Programm gewählt", "Programm auswählen.");
                if (IsShellTarget(t)) return null;
                if (Path.IsPathRooted(t)) return File.Exists(t) ? null : new("Programm nicht gefunden", "Deinstalliert oder verschoben? Programm neu suchen oder wählen.");
                return ResolveProgram(t) != null ? null : new("Programm nicht gefunden", "Programm neu suchen oder den Speicherort wählen.");
        }
    }

    public enum BrowserFamily { Unbekannt, Chromium, Firefox }

    public static BrowserFamily Family(string? browserExe)
    {
        var n = browserExe == null ? "" : WindowMatcher.ProcessName(browserExe);
        return n switch
        {
            "chrome" or "msedge" or "brave" or "vivaldi" or "opera" or "chromium" or "launcher" => BrowserFamily.Chromium,
            "firefox" or "librewolf" or "waterfox" or "floorp" => BrowserFamily.Firefox,
            _ => BrowserFamily.Unbekannt,
        };
    }

    /// <summary>Arguments that open all URLs together in a new browser window, or null if the browser is unknown.</summary>
    public static IReadOnlyList<string>? BrowserArguments(string browserExe, IEnumerable<string> urls)
    {
        var list = urls.Select(u => u.Trim()).Where(u => u.Length > 0).Select(Urls.Normalize).ToList();
        switch (Family(browserExe))
        {
            case BrowserFamily.Chromium:
                return ["--new-window", .. list];
            case BrowserFamily.Firefox:
                var args = new List<string>();
                for (int i = 0; i < list.Count; i++)
                {
                    args.Add(i == 0 ? "-new-window" : "-new-tab");
                    args.Add(list[i]);
                }
                return args;
            default:
                return null;
        }
    }

    /// <summary>Splits a command line like the Windows shell does (quotes group, no escapes inside paths).</summary>
    public static List<string> SplitArguments(string? args)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(args)) return result;
        var cur = new System.Text.StringBuilder();
        bool quoted = false, any = false;
        foreach (char c in args)
        {
            if (c == '"') { quoted = !quoted; any = true; continue; }
            if (char.IsWhiteSpace(c) && !quoted)
            {
                if (cur.Length > 0 || any) result.Add(cur.ToString());
                cur.Clear();
                any = false;
                continue;
            }
            cur.Append(c);
        }
        if (cur.Length > 0 || any) result.Add(cur.ToString());
        return result;
    }
}

/// <summary>Searches likely places for a moved file, folder or program by its name.</summary>
public static class FileFinder
{
    public static List<string> SearchRoots(WorkspaceItem item)
    {
        var roots = new List<string>();
        void Add(string? p) { if (!string.IsNullOrEmpty(p) && Directory.Exists(p) && !roots.Contains(p, StringComparer.OrdinalIgnoreCase)) roots.Add(p); }
        try
        {
            var dir = Path.GetDirectoryName(item.Target.TrimEnd('\\', '/'));
            for (int i = 0; i < 3 && !string.IsNullOrEmpty(dir); i++)
            {
                Add(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch { }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (item.Kind == ItemKind.Programm)
        {
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }
        else
        {
            Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            Add(Path.Combine(home, "Downloads"));
            Add(Environment.GetEnvironmentVariable("OneDrive"));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
            Add(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
            Add(home);
        }
        return roots;
    }

    /// <summary>Breadth-first search for entries named <paramref name="name"/>; stops after <paramref name="max"/> hits or the time limit.</summary>
    public static List<string> Find(string name, bool directory, IEnumerable<string> roots, int maxDepth = 5, int max = 10, TimeSpan? limit = null, CancellationToken ct = default)
    {
        var hits = new List<string>();
        if (string.IsNullOrWhiteSpace(name)) return hits;
        var deadline = DateTime.UtcNow + (limit ?? TimeSpan.FromSeconds(8));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(string dir, int depth)>(roots.Select(r => (r, 0)));
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        while (queue.Count > 0 && hits.Count < max && DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            var (dir, depth) = queue.Dequeue();
            if (!seen.Add(dir)) continue;
            try
            {
                var found = directory ? Directory.EnumerateDirectories(dir, name, opts) : Directory.EnumerateFiles(dir, name, opts);
                foreach (var f in found)
                    if (!hits.Contains(f, StringComparer.OrdinalIgnoreCase)) hits.Add(f);
                if (depth < maxDepth)
                    foreach (var sub in Directory.EnumerateDirectories(dir, "*", opts))
                    {
                        var n = Path.GetFileName(sub);
                        if (n.StartsWith('.') || n.StartsWith('$') || n is "node_modules" or "AppData" or "Windows") continue;
                        queue.Enqueue((sub, depth + 1));
                    }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        }
        return hits;
    }
}
