using Fokusplatz.Core;

namespace Fokusplatz.Gui;

public sealed class SettingsForm : DialogBase
{
    private readonly Store _store;
    private readonly string? _dataDir;
    private readonly InputBox _name = new();
    private readonly Segmented _theme = new("System", "Hell", "Dunkel");
    private readonly ToggleSwitch _autostart = new("Mit Windows starten (im Infobereich)");
    private readonly ToggleSwitch _tray = new("Beim Schließen im Infobereich weiterlaufen");
    private readonly ToggleSwitch _preview = new("Vor dem Start eine Vorschau zeigen");
    private readonly ToggleSwitch _updates = new("Automatisch nach Updates suchen");
    private readonly NumberBox _wait = new(5, 120);

    public SettingsForm(Store store, string? dataDir, MainForm main) : base("Einstellungen", "Speichern", 600, 720)
    {
        _store = store;
        _dataDir = dataDir;
        var s = store.Data.Settings;
        AddHeading("Allgemein");
        AddLine("Dein Vorname (für die Begrüßung)");
        _name.Text = s.UserName ?? "";
        AddRow(_name);
        AddLine("Design", _theme);
        _theme.SelectedIndex = (int)s.Theme;
        _theme.SelectedIndexChanged += (_, _) => Theme.Set((ThemeChoice)_theme.SelectedIndex);
        _autostart.Checked = s.StartWithWindows;
        _tray.Checked = s.CloseToTray;
        _updates.Checked = s.CheckForUpdates;
        Place(_autostart, _autostart.Height, 4);
        Place(_tray, _tray.Height, 4);
        AddHint("Dann funktionieren die Tastenkürzel auch, wenn das Fenster geschlossen ist.");
        Place(_updates, _updates.Height, 8);

        AddHeading("Starten");
        _preview.Checked = s.ShowPreview;
        Place(_preview, _preview.Height, 4);
        AddHint("Zeigt vor dem Öffnen, was gestartet wird und was fehlt. Über Tastenkürzel, Infobereich und Desktop-Verknüpfungen wird immer direkt gestartet.");
        _wait.Value = s.WaitSeconds;
        AddLine("Auf Fenster warten bis zu", _wait, "Sekunden");
        AddHint("Langsame Programme brauchen etwas, bis ihr Fenster erscheint.");

        AddHeading("Daten");
        var export = new FlatButton("Alle exportieren …");
        var import = new FlatButton("Importieren …");
        var open = new FlatButton("Datenordner öffnen", ButtonKind.Ghost);
        export.Click += (_, _) => main.ExportToFile(store.Data.Workspaces, "Fokusplatz-Arbeitsplätze");
        import.Click += (_, _) => main.ImportFromFile();
        open.Click += (_, _) => Ui.OpenInExplorer(store.Dir);
        AddLine(export, import, open);
        var delete = new FlatButton("Alle Arbeitsplätze löschen …", ButtonKind.Danger);
        delete.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Wirklich alle gespeicherten Arbeitsplätze und den Verlauf löschen? Deine Programme und Dateien bleiben unverändert.",
                    "Alles löschen", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            store.DeleteAll();
            store.Save();
            new ActivityLog(store.Dir).Clear();
        };
        AddLine(delete);

        AddHeading("Datenschutz");
        AddHint("Fokusplatz speichert nur Namen, Pfade, Webadressen, Fensterpositionen und deine Einstellungen – lokal in " + store.Dir +
                ". Inhalte deiner Dateien, Webseiten oder Fenster werden weder gelesen noch gespeichert. Es werden keine Daten ins Internet geschickt; nur die Update-Prüfung fragt bei GitHub nach einer neuen Version.");

        AddHeading("Tastenkürzel im Fenster");
        AddHint("Strg+N neuer Arbeitsplatz · Strg+F suchen · Strg+1 … 9 Arbeitsplatz starten · Strg+, Einstellungen");
        AddHeading("Über");
        AddHint($"Fokusplatz {Updater.CurrentVersion.ToString(3)} · github.com/{UpdateChecker.Repository}");
        FinishLayout();
        OkButton.Click += (_, _) => Save();
        CancelBtn.Click += (_, _) => Theme.Set(_store.Data.Settings.Theme);
    }

    private void Save()
    {
        var s = _store.Data.Settings;
        s.UserName = _name.Text.Trim().Length > 0 ? _name.Text.Trim() : null;
        s.Theme = (ThemeChoice)_theme.SelectedIndex;
        s.StartWithWindows = _autostart.Checked;
        s.CloseToTray = _tray.Checked;
        s.ShowPreview = _preview.Checked;
        s.CheckForUpdates = _updates.Checked;
        s.WaitSeconds = _wait.Value;
        Autostart.Set(s.StartWithWindows, _dataDir);
        _store.Save();
        DialogResult = DialogResult.OK;
        Close();
    }
}
