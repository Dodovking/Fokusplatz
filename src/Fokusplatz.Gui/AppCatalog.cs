using Microsoft.Win32;

namespace Fokusplatz.Gui;

public sealed record InstalledApp(string Name, string Target, string? IconPath);

/// <summary>Installed programs from the start menu (incl. Store apps) and lookups for program names.</summary>
public static class AppCatalog
{
    private static List<InstalledApp>? _cache;

    public static List<InstalledApp> Load(bool refresh = false)
    {
        if (_cache != null && !refresh) return _cache;
        var list = new List<InstalledApp>();
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type != null)
            {
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic item in folder.Items())
                {
                    string name = item.Name;
                    string path = item.Path;
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                    if (name.Contains("deinstall", StringComparison.OrdinalIgnoreCase) || name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
                    if (path.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
                    bool isFile = path.Length > 2 && path[1] == ':' && File.Exists(path);
                    if (isFile && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) path = ShortcutTarget(path) ?? path;
                    if (isFile && !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new InstalledApp(name, isFile ? path : "shell:AppsFolder\\" + path, isFile ? path : null));
                }
            }
        }
        catch { }
        _cache = list.GroupBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return _cache;
    }

    public static string? ShortcutTarget(string lnk)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic sc = shell.CreateShortcut(lnk);
            string t = sc.TargetPath;
            return string.IsNullOrWhiteSpace(t) || !File.Exists(t) ? null : t;
        }
        catch { return null; }
    }

    /// <summary>Finds "notepad" / "excel.exe" via PATH and the App Paths registry.</summary>
    public static string? ResolveProgram(string name)
    {
        name = name.Trim().Trim('"');
        if (name.Length == 0) return null;
        var exe = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + exe);
                if (k?.GetValue(null) is string p && File.Exists(p.Trim('"'))) return p.Trim('"');
            }
            catch { }
        }
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Prepend(Environment.GetFolderPath(Environment.SpecialFolder.System))
            .Prepend(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        foreach (var d in dirs)
        {
            try
            {
                var p = Path.Combine(d.Trim(), exe);
                if (File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }
}
