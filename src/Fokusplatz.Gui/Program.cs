using Fokusplatz.Core;

namespace Fokusplatz.Gui;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Contains(Updater.SelfTestArg, StringComparer.OrdinalIgnoreCase))
        {
            _ = typeof(Store).Assembly.GetName();
            using (new Label()) { }
            Environment.Exit(Updater.SelfTestExitCode);
        }
        bool afterUpdate = Updater.WaitForPreviousInstance(args);
        bool minimized = args.Contains("--minimiert", StringComparer.OrdinalIgnoreCase);
        string? dataDir = ArgValue(args, "--daten");
        string? design = ArgValue(args, "--design");
        string? startName = ArgValue(args, "--starten");

        var instanceKey = "Fokusplatz_" + (dataDir == null ? "standard" : Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(dataDir.ToLowerInvariant())))[..12]);
        using var mutex = new Mutex(true, @"Local\" + instanceKey, out bool firstInstance);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + instanceKey + "_Zeigen");
        var startFile = Path.Combine(Path.GetTempPath(), instanceKey + "_starten.txt");
        if (!firstInstance)
        {
            if (startName != null) try { File.WriteAllText(startFile, startName); } catch { }
            showEvent.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        Launching.ResolveProgram = AppCatalog.ResolveProgram;
        var store = new Store(dataDir);
        bool firstRun = !store.Exists;
        store.Load();
        var log = new ActivityLog(store.Dir);
        log.Load();
        Updater.CleanupLeftovers();

        Application.ThreadException += (_, e) =>
            MessageBox.Show("Ein unerwarteter Fehler ist aufgetreten:\n\n" + e.Exception.Message, "Fokusplatz", MessageBoxButtons.OK, MessageBoxIcon.Error);

        Theme.Set(design?.ToLowerInvariant() switch
        {
            "hell" => ThemeChoice.Hell,
            "dunkel" => ThemeChoice.Dunkel,
            _ => store.Data.Settings.Theme,
        });

        if (firstRun) store.Save();
        if (store.Data.Settings.StartWithWindows) Autostart.Set(true, dataDir);

        using var form = new MainForm(store, log, dataDir, Updater.SourceUrl(args)) { StartArgs = args };
        _ = form.Handle;
        var waiter = new Thread(() =>
        {
            while (true)
            {
                showEvent.WaitOne();
                string? name = null;
                try { if (File.Exists(startFile)) { name = File.ReadAllText(startFile); File.Delete(startFile); } } catch { }
                try { form.BeginInvoke(() => { if (name != null) form.StartByName(name); else form.ShowWindow(); }); } catch (ObjectDisposedException) { return; } catch (InvalidOperationException) { }
            }
        }) { IsBackground = true };
        waiter.Start();

        if (!minimized || startName == null && !minimized) form.Show();
        if (startName != null) form.StartByName(startName);
        if (afterUpdate) form.ShowUpdatedHint();
        if (store.LoadWarning != null) form.BeginInvoke(() => MessageBox.Show(form, store.LoadWarning, "Fokusplatz", MessageBoxButtons.OK, MessageBoxIcon.Warning));
        Application.Run();
    }

    private static string? ArgValue(string[] args, string name)
    {
        int i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
