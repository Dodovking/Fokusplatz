using System.Text.Json;

namespace Fokusplatz.Core;

public enum ItemStatus { Bereit, WirdGeoeffnet, Geoeffnet, Angeordnet, Wiederverwendet, FensterNichtErkannt, NichtGefunden, Fehler, Uebersprungen }

public sealed class ItemResult
{
    public Guid ItemId { get; set; }
    public string Name { get; set; } = "";
    public ItemKind Kind { get; set; }
    public ItemStatus Status { get; set; }
    public string Message { get; set; } = "";

    public bool NeedsAttention => Status is ItemStatus.NichtGefunden or ItemStatus.Fehler or ItemStatus.FensterNichtErkannt;

    public static string StatusText(ItemStatus s) => s switch
    {
        ItemStatus.Bereit => "Bereit",
        ItemStatus.WirdGeoeffnet => "Wird geöffnet",
        ItemStatus.Geoeffnet => "Geöffnet",
        ItemStatus.Angeordnet => "Geöffnet und angeordnet",
        ItemStatus.Wiederverwendet => "War schon offen",
        ItemStatus.FensterNichtErkannt => "Fenster nicht erkannt",
        ItemStatus.NichtGefunden => "Nicht gefunden",
        ItemStatus.Fehler => "Fehler",
        _ => "Übersprungen",
    };
}

public sealed class RunRecord
{
    public Guid WorkspaceId { get; set; }
    public string WorkspaceName { get; set; } = "";
    public DateTime Started { get; set; } = DateTime.Now;
    public DateTime? Finished { get; set; }
    public List<ItemResult> Items { get; set; } = [];
    public List<string> Notes { get; set; } = [];

    public int Problems => Items.Count(i => i.NeedsAttention);

    public string Summary
    {
        get
        {
            if (Finished == null) return "Wird gestartet …";
            int ok = Items.Count(i => i.Status is ItemStatus.Geoeffnet or ItemStatus.Angeordnet or ItemStatus.Wiederverwendet);
            var s = $"{ok} von {Items.Count(i => i.Status != ItemStatus.Uebersprungen)} geöffnet";
            if (Problems > 0) s += Problems == 1 ? " · 1 braucht Aufmerksamkeit" : $" · {Problems} brauchen Aufmerksamkeit";
            return s;
        }
    }
}

/// <summary>The last starts (kept locally, newest first).</summary>
public sealed class ActivityLog
{
    public const int Keep = 40;
    private readonly string _file;
    public List<RunRecord> Runs { get; private set; } = [];

    public static string FileIn(string dir) => Path.Combine(dir, "aktivitaet.json");

    public ActivityLog(string dir) { _file = FileIn(dir); }

    public void Load()
    {
        try { Runs = File.Exists(_file) ? JsonSerializer.Deserialize<List<RunRecord>>(File.ReadAllText(_file), Store.Json) ?? [] : []; }
        catch { Runs = []; }
    }

    public void Add(RunRecord r)
    {
        Runs.Insert(0, r);
        if (Runs.Count > Keep) Runs.RemoveRange(Keep, Runs.Count - Keep);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(Runs, Store.Json));
        }
        catch { }
    }

    public void Clear()
    {
        Runs.Clear();
        try { if (File.Exists(_file)) File.Delete(_file); } catch { }
    }
}
