using System.Text.Json.Serialization;

namespace Fokusplatz.Core;

public enum ThemeChoice { System, Hell, Dunkel }

public enum ItemKind { Programm, Datei, Ordner, Webseite }

/// <summary>Rectangle as fractions (0..1) of a screen's work area, so it survives resolution changes.</summary>
public sealed record RelRect(double X, double Y, double W, double H)
{
    public static readonly RelRect Full = new(0, 0, 1, 1);

    public RelRect Clamp()
    {
        double w = Math.Clamp(W, 0.05, 1), h = Math.Clamp(H, 0.05, 1);
        return new RelRect(Math.Clamp(X, 0, 1 - w), Math.Clamp(Y, 0, 1 - h), w, h);
    }

    public RelRect Snap(double step = 0.025)
    {
        static double R(double v, double s) => Math.Round(v / s) * s;
        return new RelRect(R(X, step), R(Y, step), R(W, step), R(H, step)).Clamp();
    }

    public PixelRect ToPixels(PixelRect area) => new(
        area.X + (int)Math.Round(X * area.W), area.Y + (int)Math.Round(Y * area.H),
        (int)Math.Round(W * area.W), (int)Math.Round(H * area.H));

    public static RelRect FromPixels(PixelRect r, PixelRect area) => area.W <= 0 || area.H <= 0
        ? Full
        : new RelRect((double)(r.X - area.X) / area.W, (double)(r.Y - area.Y) / area.H, (double)r.W / area.W, (double)r.H / area.H).Clamp();
}

public readonly record struct PixelRect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
    public bool Contains(int x, int y) => x >= X && x < Right && y >= Y && y < Bottom;

    public int IntersectionArea(PixelRect o)
    {
        int w = Math.Min(Right, o.Right) - Math.Max(X, o.X);
        int h = Math.Min(Bottom, o.Bottom) - Math.Max(Y, o.Y);
        return w > 0 && h > 0 ? w * h : 0;
    }
}

public sealed class WindowLayout
{
    public RelRect Rect { get; set; } = RelRect.Full;
    public bool Maximized { get; set; }
    /// <summary>Device name of the screen (e.g. \\.\DISPLAY2); null = main screen.</summary>
    public string? Monitor { get; set; }

    public WindowLayout Clone() => new() { Rect = Rect, Maximized = Maximized, Monitor = Monitor };
}

public sealed class WorkspaceItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public ItemKind Kind { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Program path, shortcut, "shell:AppsFolder\…", file or folder. Unused for websites.</summary>
    public string Target { get; set; } = "";
    public string Arguments { get; set; } = "";
    public List<string> Urls { get; set; } = [];
    /// <summary>Browser EXE for websites; null = default browser.</summary>
    public string? Browser { get; set; }
    /// <summary>Optional: only windows whose title contains this text belong to this item.</summary>
    public string? WindowTitle { get; set; }
    /// <summary>Null = the window is not arranged.</summary>
    public WindowLayout? Layout { get; set; }
    public bool AskBeforeStart { get; set; }
    public bool Enabled { get; set; } = true;

    [JsonIgnore]
    public string DisplayName => Name.Trim().Length > 0 ? Name.Trim() : DefaultName(this);

    public static string DefaultName(WorkspaceItem item)
    {
        try
        {
            switch (item.Kind)
            {
                case ItemKind.Webseite:
                    var u = item.Urls.FirstOrDefault(s => s.Trim().Length > 0);
                    if (u == null) return "Webseite";
                    return Uri.TryCreate(Core.Urls.Normalize(u), UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.Host.Replace("www.", "") : u;
                case ItemKind.Ordner:
                    return WinPath.FolderName(item.Target);
                default:
                    if (item.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return "App";
                    return item.Kind == ItemKind.Programm ? WinPath.Stem(item.Target) : WinPath.FileName(item.Target);
            }
        }
        catch { return item.Target; }
    }

    public WorkspaceItem Clone(bool newId = false) => new()
    {
        Id = newId ? Guid.NewGuid() : Id,
        Kind = Kind, Name = Name, Target = Target, Arguments = Arguments, Urls = [.. Urls], Browser = Browser,
        WindowTitle = WindowTitle, Layout = Layout?.Clone(), AskBeforeStart = AskBeforeStart, Enabled = Enabled,
    };
}

public sealed class Workspace
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Color { get; set; } = WorkspaceColors.All[0];
    public string Symbol { get; set; } = WorkspaceSymbols.All[0].Glyph;
    public List<WorkspaceItem> Items { get; set; } = [];
    public bool ArrangeWindows { get; set; } = true;
    /// <summary>Use already open windows instead of starting a second instance.</summary>
    public bool ReuseOpenWindows { get; set; } = true;
    public string? Hotkey { get; set; }
    public DateTime Created { get; set; } = DateTime.Now;
    public DateTime? LastUsed { get; set; }
    public int UseCount { get; set; }

    public Workspace Clone(bool newIds = false) => new()
    {
        Id = newIds ? Guid.NewGuid() : Id,
        Name = Name, Description = Description, Color = Color, Symbol = Symbol,
        Items = Items.Select(i => i.Clone(newIds)).ToList(),
        ArrangeWindows = ArrangeWindows, ReuseOpenWindows = ReuseOpenWindows,
        Hotkey = newIds ? null : Hotkey, Created = newIds ? DateTime.Now : Created,
        LastUsed = newIds ? null : LastUsed, UseCount = newIds ? 0 : UseCount,
    };

    [JsonIgnore]
    public string Summary
    {
        get
        {
            int n = Items.Count(i => i.Enabled);
            var s = n == 1 ? "1 Element" : $"{n} Elemente";
            return s + " · zuletzt " + Texts.LastUsed(LastUsed);
        }
    }
}

public sealed class AppSettings
{
    public ThemeChoice Theme { get; set; } = ThemeChoice.Hell;
    public bool StartWithWindows { get; set; }
    public bool CloseToTray { get; set; } = true;
    public bool ShowPreview { get; set; } = true;
    public int WaitSeconds { get; set; } = 20;
    public string? UserName { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public bool TrayHintShown { get; set; }
}

public sealed class FokusData
{
    public int Version { get; set; } = 1;
    public List<Workspace> Workspaces { get; set; } = [];
    public AppSettings Settings { get; set; } = new();
}

public static class WorkspaceColors
{
    public static readonly string[] All = ["#2563EB", "#0EA5E9", "#14B8A6", "#16A34A", "#CA8A04", "#EA580C", "#DC2626", "#DB2777", "#9333EA", "#475569"];
}

public sealed record WorkspaceSymbol(string Glyph, string Name);

public static class WorkspaceSymbols
{
    /// <summary>Glyphs of the "Segoe MDL2 Assets" font (Windows 10/11).</summary>
    public static readonly WorkspaceSymbol[] All =
    [
        new("\uE821", "Projekt"), new("\uE7BE", "Lernen"), new("\uE80F", "Zuhause"), new("\uE943", "Code"),
        new("\uE8A5", "Dokument"), new("\uE8BD", "Chat"), new("\uE91B", "Fotos"), new("\uE8D6", "Musik"),
        new("\uE7FC", "Spiele"), new("\uE774", "Web"), new("\uE787", "Kalender"), new("\uE8C7", "Finanzen"),
        new("\uE734", "Favorit"), new("\uE945", "Blitz"), new("\uE7C3", "Notizen"), new("\uE716", "Team"),
    ];
}

public static class Urls
{
    public static string Normalize(string url)
    {
        url = url.Trim();
        if (url.Length == 0) return url;
        if (url.Contains("://") || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) return url;
        return "https://" + url;
    }

    public static bool IsValid(string url) =>
        Uri.TryCreate(Normalize(url), UriKind.Absolute, out var u) && (u.Scheme is "http" or "https" or "file" || u.Scheme == "about") && (u.Scheme != "http" && u.Scheme != "https" || u.Host.Length > 0);
}

public static class Texts
{
    private static readonly string[] Weekdays = ["Sonntag", "Montag", "Dienstag", "Mittwoch", "Donnerstag", "Freitag", "Samstag"];
    private static readonly string[] Months = ["Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sep.", "Okt.", "Nov.", "Dez."];

    public static string LastUsed(DateTime? t, DateTime? now = null)
    {
        if (t == null) return "noch nie";
        var today = (now ?? DateTime.Now).Date;
        var d = t.Value.Date;
        if (d == today) return "heute";
        if (d == today.AddDays(-1)) return "gestern";
        if (d > today.AddDays(-7) && d < today) return Weekdays[(int)d.DayOfWeek];
        return d.Year == today.Year ? $"{d.Day}. {Months[d.Month - 1]}" : $"{d.Day}. {Months[d.Month - 1]} {d.Year}";
    }

    public static string Greeting(DateTime now) => now.Hour switch
    {
        < 5 => "Gute Nacht",
        < 11 => "Guten Morgen",
        < 18 => "Guten Tag",
        _ => "Guten Abend",
    };

    public static string KindName(ItemKind k) => k switch
    {
        ItemKind.Programm => "Programm",
        ItemKind.Datei => "Datei",
        ItemKind.Ordner => "Ordner",
        _ => "Webseite",
    };
}

/// <summary>Path helpers that understand Windows separators on every OS (the data always holds Windows paths).</summary>
public static class WinPath
{
    public static string FileName(string path)
    {
        path = path.Trim().Trim('"');
        int i = path.LastIndexOfAny(['\\', '/']);
        return i >= 0 ? path[(i + 1)..] : path;
    }

    public static string Stem(string path)
    {
        var n = FileName(path);
        int dot = n.LastIndexOf('.');
        return dot > 0 ? n[..dot] : n;
    }

    public static string FolderName(string path)
    {
        var t = path.Trim().TrimEnd('\\', '/');
        var n = FileName(t);
        return n.Length > 0 ? n : t;
    }
}
