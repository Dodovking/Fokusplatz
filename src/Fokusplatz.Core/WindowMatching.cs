namespace Fokusplatz.Core;

public sealed record WindowInfo(long Handle, string Title, string ClassName, string ProcessName, string? ProcessPath, int ProcessId);

/// <summary>Describes which top-level window belongs to an item.</summary>
public sealed record WindowRule(IReadOnlyCollection<string> ProcessNames, string? TitleContains, string? ClassName, string? FallbackTitle, bool ReuseAllowed)
{
    public bool Matches(WindowInfo w)
    {
        if (ProcessNames.Count > 0 && !ProcessNames.Any(p => string.Equals(p, w.ProcessName, StringComparison.OrdinalIgnoreCase))) return false;
        if (ProcessNames.Count == 0 && TitleContains == null) return false;
        if (TitleContains != null && !w.Title.Contains(TitleContains, StringComparison.OrdinalIgnoreCase)) return false;
        if (ClassName != null && !string.Equals(ClassName, w.ClassName, StringComparison.Ordinal)) return false;
        return true;
    }

    public bool MatchesFallback(WindowInfo w) =>
        FallbackTitle is { Length: >= 3 } f && w.Title.Contains(f, StringComparison.OrdinalIgnoreCase);
}

public static class WindowMatcher
{
    /// <summary>
    /// Builds the rule for an item. <paramref name="handlerExe"/> is the program that opens it:
    /// the program itself, the file's associated app, explorer for folders or the browser for websites.
    /// </summary>
    public static WindowRule Build(WorkspaceItem item, string? handlerExe)
    {
        var procs = new List<string>();
        string? handler = string.IsNullOrWhiteSpace(handlerExe) ? null : ProcessName(handlerExe);
        if (handler != null) procs.Add(handler);
        string? title = string.IsNullOrWhiteSpace(item.WindowTitle) ? null : item.WindowTitle.Trim();
        switch (item.Kind)
        {
            case ItemKind.Datei:
                title ??= SafeFileStem(item.Target);
                return new WindowRule(procs, title, null, SafeFileStem(item.Target), true);
            case ItemKind.Ordner:
                var folderName = WinPath.FolderName(item.Target);
                return new WindowRule(["explorer"], title ?? folderName, "CabinetWClass", null, true);
            case ItemKind.Webseite:
                return new WindowRule(procs, title, null, null, title != null);
            default:
                return new WindowRule(procs, title, null, item.DisplayName, true);
        }
    }

    public static string ProcessName(string exe)
    {
        var name = WinPath.FileName(exe);
        return (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name).ToLowerInvariant();
    }

    private static string SafeFileStem(string path) => WinPath.Stem(path);

    /// <summary>An already open window for the rule (not yet claimed), or null.</summary>
    public static WindowInfo? FindExisting(WindowRule rule, IEnumerable<WindowInfo> windows, ISet<long> claimed) =>
        rule.ReuseAllowed ? windows.FirstOrDefault(w => !claimed.Contains(w.Handle) && rule.Matches(w)) : null;

    /// <summary>
    /// A window that appeared after the launch (not in <paramref name="before"/>, not claimed).
    /// With <paramref name="allowFallback"/> also accepts new windows that only carry the item name in the title.
    /// </summary>
    /// <param name="beforeTitles">Titles of the windows in <paramref name="before"/> at launch time. A window whose title changed and now
    /// matches exactly counts as well – e.g. an editor that opened the file as a tab in its existing window.</param>
    public static WindowInfo? FindNew(WindowRule rule, IEnumerable<WindowInfo> windows, ISet<long> before, ISet<long> claimed, bool allowFallback,
        IReadOnlyDictionary<long, string>? beforeTitles = null)
    {
        var all = windows.Where(w => !claimed.Contains(w.Handle)).ToList();
        var fresh = all.Where(w => !before.Contains(w.Handle)).ToList();
        var hit = fresh.FirstOrDefault(rule.Matches);
        if (hit != null) return hit;
        if (beforeTitles != null && rule.TitleContains != null)
        {
            hit = all.FirstOrDefault(w => before.Contains(w.Handle) && beforeTitles.TryGetValue(w.Handle, out var old) && old != w.Title
                                          && rule.Matches(w) && !rule.Matches(w with { Title = old }));
            if (hit != null) return hit;
        }
        if (!allowFallback) return null;
        hit = fresh.FirstOrDefault(rule.MatchesFallback);
        if (hit != null) return hit;
        // Files: the app may show a different title (e.g. "Dokument1"), so take any new window of the handler.
        if (rule.ProcessNames.Count > 0 && rule.TitleContains != null && rule.ClassName == null)
            return fresh.FirstOrDefault(w => rule.ProcessNames.Contains(w.ProcessName, StringComparer.OrdinalIgnoreCase));
        return null;
    }

    /// <summary>Suggested title filter for a window: the part before the last " - " (e.g. "Briefing.docx - Word" → "Briefing.docx").</summary>
    public static string TitleHint(string title)
    {
        title = title.Trim();
        foreach (var sep in new[] { " - ", " – ", " — ", " | " })
        {
            int i = title.LastIndexOf(sep, StringComparison.Ordinal);
            if (i > 0) return title[..i].Trim();
        }
        return title;
    }
}
