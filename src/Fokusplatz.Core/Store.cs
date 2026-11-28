using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fokusplatz.Core;

/// <summary>Keeps all workspaces and settings in one local JSON file (%APPDATA%\Fokusplatz\daten.json).</summary>
public sealed class Store
{
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public string Dir { get; }
    public string DataFile => Path.Combine(Dir, "daten.json");
    public string BackupFile => DataFile + ".bak";
    public FokusData Data { get; private set; } = new();
    public string? LoadWarning { get; private set; }
    public event Action? Changed;

    public Store(string? dir = null)
    {
        Dir = dir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Fokusplatz");
    }

    public bool Exists => File.Exists(DataFile);

    public void Load()
    {
        LoadWarning = null;
        if (!File.Exists(DataFile)) { Data = new FokusData(); return; }
        try
        {
            Data = Parse(File.ReadAllText(DataFile));
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidDataException)
        {
            if (File.Exists(BackupFile))
            {
                try
                {
                    Data = Parse(File.ReadAllText(BackupFile));
                    LoadWarning = "Die Datendatei war beschädigt. Fokusplatz hat die letzte Sicherungskopie geladen.";
                    return;
                }
                catch { }
            }
            var broken = DataFile + ".defekt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { File.Copy(DataFile, broken, true); } catch { }
            Data = new FokusData();
            LoadWarning = $"Die Datendatei war beschädigt und wurde beiseitegelegt:\n{broken}";
        }
    }

    private static FokusData Parse(string json)
    {
        var d = JsonSerializer.Deserialize<FokusData>(json, Json) ?? throw new InvalidDataException("leer");
        d.Workspaces ??= [];
        d.Settings ??= new AppSettings();
        d.Workspaces.RemoveAll(w => w == null);
        foreach (var w in d.Workspaces) Normalize(w);
        return d;
    }

    /// <summary>Replaces nulls from hand-edited or foreign JSON with defaults so later code can rely on them.</summary>
    private static void Normalize(Workspace w)
    {
        w.Name ??= "";
        w.Description ??= "";
        w.Color ??= WorkspaceColors.All[0];
        w.Symbol ??= WorkspaceSymbols.All[0].Glyph;
        w.Items ??= [];
        w.Items.RemoveAll(i => i == null);
        foreach (var i in w.Items)
        {
            i.Name ??= "";
            i.Target ??= "";
            i.Arguments ??= "";
            i.Urls ??= [];
            i.Urls.RemoveAll(u => u == null);
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Dir);
        var json = JsonSerializer.Serialize(Data, Json);
        var tmp = DataFile + ".tmp";
        File.WriteAllText(tmp, json);
        if (File.Exists(DataFile))
        {
            try { File.Copy(DataFile, BackupFile, true); } catch { }
            File.Move(tmp, DataFile, true);
        }
        else File.Move(tmp, DataFile);
        Changed?.Invoke();
    }

    public Workspace? Find(Guid id) => Data.Workspaces.FirstOrDefault(w => w.Id == id);

    public Workspace? FindByName(string name) =>
        Data.Workspaces.FirstOrDefault(w => string.Equals(w.Name.Trim(), name.Trim(), StringComparison.CurrentCultureIgnoreCase));

    public string UniqueName(string wanted, Guid? except = null)
    {
        wanted = wanted.Trim();
        if (wanted.Length == 0) wanted = "Arbeitsplatz";
        bool Taken(string n) => Data.Workspaces.Any(w => w.Id != except && string.Equals(w.Name.Trim(), n, StringComparison.CurrentCultureIgnoreCase));
        if (!Taken(wanted)) return wanted;
        for (int i = 2; ; i++)
            if (!Taken($"{wanted} ({i})")) return $"{wanted} ({i})";
    }

    public Workspace Add(Workspace ws)
    {
        ws.Name = UniqueName(ws.Name, ws.Id);
        Data.Workspaces.Add(ws);
        Save();
        return ws;
    }

    public Workspace Duplicate(Workspace ws)
    {
        var copy = ws.Clone(newIds: true);
        copy.Name = UniqueName(ws.Name + " (Kopie)");
        int i = Data.Workspaces.IndexOf(ws);
        Data.Workspaces.Insert(i < 0 ? Data.Workspaces.Count : i + 1, copy);
        Save();
        return copy;
    }

    public void Remove(Workspace ws)
    {
        Data.Workspaces.Remove(ws);
        Save();
    }

    public void Move(Workspace ws, int delta)
    {
        int i = Data.Workspaces.IndexOf(ws), j = i + delta;
        if (i < 0 || j < 0 || j >= Data.Workspaces.Count) return;
        Data.Workspaces.RemoveAt(i);
        Data.Workspaces.Insert(j, ws);
        Save();
    }

    public void MarkUsed(Workspace ws, DateTime? when = null)
    {
        ws.LastUsed = when ?? DateTime.Now;
        ws.UseCount++;
        Save();
    }

    /// <summary>Deletes all workspaces, settings and the activity log.</summary>
    public void DeleteAll()
    {
        Data = new FokusData();
        foreach (var f in new[] { DataFile, BackupFile, ActivityLog.FileIn(Dir) })
            try { if (File.Exists(f)) File.Delete(f); } catch { }
        Changed?.Invoke();
    }

    // ---- Export / Import ----

    public const string ExportFormat = "fokusplatz-export";

    private sealed class ExportFile
    {
        public string Format { get; set; } = ExportFormat;
        public int Version { get; set; } = 1;
        public DateTime Exported { get; set; } = DateTime.Now;
        public List<Workspace> Workspaces { get; set; } = [];
    }

    public static string Export(IEnumerable<Workspace> workspaces) =>
        JsonSerializer.Serialize(new ExportFile { Workspaces = workspaces.Select(w => w.Clone()).ToList() }, Json);

    /// <summary>Reads an export file. Accepts a full export, a single workspace or the raw data file.</summary>
    public static List<Workspace> ParseImport(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new InvalidDataException("Die Datei ist keine gültige Fokusplatz-Exportdatei.", e); }
        using (doc)
        {
            var root = doc.RootElement;
            List<Workspace>? list = null;
            try
            {
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("workspaces", out var ws) && ws.ValueKind == JsonValueKind.Array)
                list = ws.Deserialize<List<Workspace>>(Json);
            else if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out _))
                list = [root.Deserialize<Workspace>(Json)!];
            else if (root.ValueKind == JsonValueKind.Array)
                list = root.Deserialize<List<Workspace>>(Json);
            }
            catch (JsonException e) { throw new InvalidDataException("Die Datei ist keine gültige Fokusplatz-Exportdatei.", e); }
            if (list == null || list.Count == 0 || list.Any(w => w == null))
                throw new InvalidDataException("In der Datei wurden keine Arbeitsplätze gefunden.");
            foreach (var w in list)
            {
                Normalize(w);
                w.Name = w.Name.Trim();
                if (w.Name.Length == 0) w.Name = "Importierter Arbeitsplatz";
            }
            return list;
        }
    }

    /// <summary>Adds imported workspaces. With <paramref name="replace"/>, a workspace with the same name is overwritten; otherwise it gets a new name.</summary>
    public List<Workspace> Import(IEnumerable<Workspace> imported, bool replace)
    {
        var added = new List<Workspace>();
        foreach (var src in imported)
        {
            var existing = FindByName(src.Name);
            if (replace && existing != null)
            {
                var copy = src.Clone(newIds: true);
                copy.Id = existing.Id;
                copy.Name = existing.Name;
                copy.Hotkey = null;
                copy.LastUsed = existing.LastUsed;
                copy.UseCount = existing.UseCount;
                Data.Workspaces[Data.Workspaces.IndexOf(existing)] = copy;
                added.Add(copy);
            }
            else
            {
                var copy = src.Clone(newIds: true);
                copy.Name = UniqueName(src.Name);
                copy.Hotkey = null;
                Data.Workspaces.Add(copy);
                added.Add(copy);
            }
        }
        Save();
        return added;
    }
}
