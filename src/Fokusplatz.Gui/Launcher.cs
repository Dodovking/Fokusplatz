using System.Diagnostics;
using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Starts all items of a workspace, waits for their windows and puts them in place.</summary>
internal sealed class Launcher
{
    private sealed class Pending
    {
        public required WorkspaceItem Item;
        public required ItemResult Result;
        public required WindowRule Rule;
        public DateTime StartedAt;
        public long Handle;
    }

    public event Action<ItemResult>? Changed;

    /// <summary>Asked (on a worker thread) for items with "Vor dem Start fragen"; return false to skip.</summary>
    public Func<WorkspaceItem, bool>? Confirm { get; set; }

    public static string? HandlerFor(WorkspaceItem item) => item.Kind switch
    {
        ItemKind.Programm => ProgramPath(item.Target),
        ItemKind.Datei => Native.AssocExecutable(Path.GetExtension(item.Target)),
        ItemKind.Ordner => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"),
        ItemKind.Webseite => item.Browser ?? DefaultBrowser(),
        _ => null,
    };

    public static string? DefaultBrowser() => Native.AssocExecutable("http") ?? Native.AssocExecutable(".html");

    /// <summary>Real EXE behind a program target (resolves shortcuts and bare names), null for shell apps.</summary>
    public static string? ProgramPath(string target)
    {
        var t = target.Trim().Trim('"');
        if (t.Length == 0 || Launching.IsShellTarget(t)) return null;
        if (!Path.IsPathRooted(t)) return AppCatalog.ResolveProgram(t);
        if (t.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return AppCatalog.ShortcutTarget(t) ?? t;
        return t;
    }

    public RunRecord Run(Workspace ws, IReadOnlyList<WorkspaceItem> items, AppSettings settings, CancellationToken ct)
    {
        var record = new RunRecord { WorkspaceId = ws.Id, WorkspaceName = ws.Name };
        var screens = WindowTools.Screens();
        var claimed = new HashSet<long>();
        var pending = new List<Pending>();
        var before = WindowTools.List();
        var beforeSet = new HashSet<long>(before.Select(w => w.Handle));

        foreach (var item in items)
        {
            var r = new ItemResult { ItemId = item.Id, Name = item.DisplayName, Kind = item.Kind, Status = ItemStatus.Bereit };
            record.Items.Add(r);
        }

        for (int i = 0; i < items.Count; i++)
        {
            if (ct.IsCancellationRequested) break;
            var item = items[i];
            var r = record.Items[i];
            var problem = Launching.Check(item);
            if (problem != null) { Set(r, ItemStatus.NichtGefunden, problem.Title + " – " + problem.Hint); continue; }
            if (item.AskBeforeStart && Confirm != null && !Confirm(item)) { Set(r, ItemStatus.Uebersprungen, "Beim Start übersprungen."); continue; }

            string? handler = HandlerFor(item);
            var rule = WindowMatcher.Build(item, handler);
            bool wantWindow = ws.ArrangeWindows && item.Layout != null;

            if (ws.ReuseOpenWindows)
            {
                var candidates = before.Where(w => WindowTools.Exists(w.Handle));
                if (item.Kind == ItemKind.Ordner)
                {
                    // Explorer titles only show the folder name; only reuse a window that really shows this path.
                    var folders = WindowCapture.ExplorerFolders();
                    var want = FolderKey(item.Target);
                    candidates = candidates.Where(w => folders.TryGetValue(w.Handle, out var path) && string.Equals(FolderKey(path), want, StringComparison.OrdinalIgnoreCase));
                }
                var existing = WindowMatcher.FindExisting(rule, candidates, claimed);
                if (existing != null)
                {
                    claimed.Add(existing.Handle);
                    if (wantWindow) PlaceWithNote(existing.Handle, item, screens, record);
                    else WindowTools.Activate(existing.Handle);
                    Set(r, ItemStatus.Wiederverwendet, wantWindow ? "Bereits geöffnetes Fenster verwendet und angeordnet." : "Bereits geöffnetes Fenster verwendet.");
                    continue;
                }
            }

            Set(r, ItemStatus.WirdGeoeffnet, "");
            try
            {
                Start(item, handler);
            }
            catch (Exception ex)
            {
                Set(r, ItemStatus.Fehler, "Konnte nicht gestartet werden: " + ex.Message);
                continue;
            }
            if (wantWindow) pending.Add(new Pending { Item = item, Result = r, Rule = rule, StartedAt = DateTime.Now });
            else Set(r, ItemStatus.Geoeffnet, "");
            Thread.Sleep(250);
        }

        WaitAndPlace(pending, beforeSet, before.ToDictionary(w => w.Handle, w => w.Title), claimed, screens, record, TimeSpan.FromSeconds(Math.Clamp(settings.WaitSeconds, 5, 120)), ct);
        record.Finished = DateTime.Now;
        return record;
    }

    private void WaitAndPlace(List<Pending> pending, HashSet<long> before, Dictionary<long, string> beforeTitles, HashSet<long> claimed, List<ScreenInfo> screens, RunRecord record, TimeSpan limit, CancellationToken ct)
    {
        var deadline = DateTime.Now + limit;
        var placed = new List<Pending>();
        while (pending.Count > 0 && DateTime.Now < deadline && !ct.IsCancellationRequested)
        {
            Thread.Sleep(350);
            var windows = WindowTools.List();
            // Exact matches first so a fallback never steals a window that clearly belongs to another item.
            foreach (bool fallback in new[] { false, true })
            {
                foreach (var p in pending.ToList())
                {
                    bool allowFallback = fallback && DateTime.Now - p.StartedAt > TimeSpan.FromSeconds(3);
                    if (fallback && !allowFallback) continue;
                    var w = WindowMatcher.FindNew(p.Rule, windows, before, claimed, allowFallback, beforeTitles);
                    if (w == null) continue;
                    claimed.Add(w.Handle);
                    p.Handle = w.Handle;
                    pending.Remove(p);
                    placed.Add(p);
                    Thread.Sleep(150);
                    PlaceWithNote(w.Handle, p.Item, screens, record);
                    Set(p.Result, ItemStatus.Angeordnet, "");
                }
            }
        }
        foreach (var p in pending)
            Set(p.Result, ItemStatus.FensterNichtErkannt, "Gestartet, aber das Fenster wurde nicht rechtzeitig gefunden. Tipp: Fenstertitel in den Elementeinstellungen eintragen.");

        // Some programs resize themselves after showing their window – put them back a couple of times.
        for (int round = 0; round < 3 && placed.Count > 0 && !ct.IsCancellationRequested; round++)
        {
            Thread.Sleep(round == 0 ? 900 : 1500);
            foreach (var p in placed)
                if (p.Item.Layout != null && WindowTools.Drifted(p.Handle, p.Item.Layout, screens))
                    WindowTools.Place(p.Handle, p.Item.Layout, screens, out _);
        }
    }

    private static string FolderKey(string path) => path.Trim().Trim('"').Replace('/', '\\').TrimEnd('\\');

    private static void PlaceWithNote(long handle, WorkspaceItem item, List<ScreenInfo> screens, RunRecord record)
    {
        if (item.Layout == null) return;
        WindowTools.Place(handle, item.Layout, screens, out bool missing);
        if (missing)
        {
            var note = "Ein gespeicherter Bildschirm ist nicht angeschlossen – Fenster wurden auf den Hauptbildschirm gelegt.";
            if (!record.Notes.Contains(note)) record.Notes.Add(note);
        }
    }

    private void Set(ItemResult r, ItemStatus s, string msg)
    {
        r.Status = s;
        r.Message = msg;
        Changed?.Invoke(r);
    }

    private static void Start(WorkspaceItem item, string? handler)
    {
        switch (item.Kind)
        {
            case ItemKind.Webseite:
                var urls = item.Urls.Where(u => u.Trim().Length > 0).Select(Urls.Normalize).ToList();
                var args = handler != null ? Launching.BrowserArguments(handler, urls) : null;
                if (handler != null && args != null)
                {
                    var psi = new ProcessStartInfo(handler) { UseShellExecute = false };
                    foreach (var a in args) psi.ArgumentList.Add(a);
                    Process.Start(psi)?.Dispose();
                }
                else if (handler != null && item.Browser != null)
                {
                    var psi = new ProcessStartInfo(handler) { UseShellExecute = false };
                    foreach (var u in urls) psi.ArgumentList.Add(u);
                    Process.Start(psi)?.Dispose();
                }
                else
                    foreach (var u in urls) { Shell(u, ""); Thread.Sleep(300); }
                break;
            case ItemKind.Ordner:
                Shell("explorer.exe", "\"" + item.Target.TrimEnd('\\') + (item.Target.EndsWith(":\\") ? "\\" : "") + "\"");
                break;
            case ItemKind.Datei:
                Shell(item.Target, "", Path.GetDirectoryName(item.Target));
                break;
            default:
                var t = item.Target.Trim().Trim('"');
                if (Launching.IsShellTarget(t)) Shell("explorer.exe", t);
                else Shell(Path.IsPathRooted(t) ? t : (AppCatalog.ResolveProgram(t) ?? t), item.Arguments, Path.IsPathRooted(t) ? Path.GetDirectoryName(t) : null);
                break;
        }
    }

    private static void Shell(string file, string args, string? dir = null)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = true, Arguments = args ?? "" };
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) psi.WorkingDirectory = dir;
        Process.Start(psi)?.Dispose();
    }
}
