using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Adds or edits one program, file, folder or website.</summary>
public sealed class ItemDialog : DialogBase
{
    private readonly WorkspaceItem _item;
    private readonly InputBox _target = new();
    private readonly InputBox _args = new();
    private readonly InputBox _urls = new(multiline: true);
    private readonly Segmented _browserMode = new("Standardbrowser", "Bestimmter Browser");
    private readonly InputBox _browser = new();
    private readonly InputBox _name = new();
    private readonly InputBox _title = new();
    private readonly ToggleSwitch _arrange = new("Fenster anordnen");
    private readonly ToggleSwitch _ask = new("Vor dem Start nachfragen (optional öffnen)");
    private readonly ToggleSwitch _enabled = new("Aktiv – wird beim Start geöffnet");
    private readonly Label _problem = Make.Label("", Ui.Small);

    public WorkspaceItem Item => _item;
    public bool WantsLayout => _arrange.Checked;

    public ItemDialog(WorkspaceItem item, bool isNew)
        : base((isNew ? "Hinzufügen: " : "Bearbeiten: ") + Texts.KindName(item.Kind), isNew ? "Hinzufügen" : "Übernehmen", 600, item.Kind == ItemKind.Webseite ? 700 : 620)
    {
        _item = item;
        switch (item.Kind)
        {
            case ItemKind.Programm:
                AddHeading("Programm");
                _target.Text = item.Target;
                _target.Box.PlaceholderText = @"z. B. C:\Program Files\…\programm.exe";
                var browse = new FlatButton("Durchsuchen …");
                browse.Click += (_, _) => BrowseFile("Programme (*.exe;*.lnk)|*.exe;*.lnk|Alle Dateien (*.*)|*.*");
                var list = new FlatButton("Aus Liste …", ButtonKind.Primary);
                list.Click += (_, _) => PickApp();
                AddRow(_target, browse, list);
                AddHint("Tipp: „Aus Liste“ zeigt alle installierten Programme inklusive Apps aus dem Microsoft Store.");
                AddHeading("Startparameter (optional)");
                _args.Text = item.Arguments;
                _args.Box.PlaceholderText = "z. B. --profile Arbeit";
                AddRow(_args);
                break;
            case ItemKind.Datei:
                AddHeading("Datei");
                _target.Text = item.Target;
                var bf = new FlatButton("Durchsuchen …", ButtonKind.Primary);
                bf.Click += (_, _) => BrowseFile("Alle Dateien (*.*)|*.*");
                AddRow(_target, bf);
                AddHint("Die Datei wird mit dem Programm geöffnet, das Windows dafür vorsieht. Fokusplatz liest den Inhalt nicht.");
                break;
            case ItemKind.Ordner:
                AddHeading("Ordner");
                _target.Text = item.Target;
                var bd = new FlatButton("Durchsuchen …", ButtonKind.Primary);
                bd.Click += (_, _) => BrowseFolder();
                AddRow(_target, bd);
                break;
            default:
                AddHeading("Webadressen");
                _urls.Text = string.Join(Environment.NewLine, item.Urls);
                _urls.Width = ContentWidth;
                Place(_urls, _urls.Height);
                AddHint("Eine Adresse pro Zeile, z. B. „trello.com“. Mehrere Adressen öffnen sich als Tabs in einem Browserfenster.");
                AddHeading("Browser");
                _browserMode.SelectedIndex = item.Browser == null ? 0 : 1;
                Place(_browserMode, _browserMode.Height);
                _browser.Text = item.Browser ?? "";
                _browser.Box.PlaceholderText = "Pfad zur Browser-EXE";
                var bb = new FlatButton("Durchsuchen …");
                bb.Click += (_, _) =>
                {
                    using var d = new OpenFileDialog { Filter = "Programme (*.exe)|*.exe", Title = "Browser wählen" };
                    if (d.ShowDialog(this) == DialogResult.OK) { _browser.Text = d.FileName; _browserMode.SelectedIndex = 1; }
                };
                AddRow(_browser, bb);
                break;
        }
        _target.Box.TextChanged += (_, _) => UpdateProblem();
        _urls.Box.TextChanged += (_, _) => UpdateProblem();

        AddHeading("Anzeigename (optional)");
        _name.Text = item.Name;
        AddRow(_name);
        AddHeading("Fenstertitel enthält (optional)");
        _title.Text = item.WindowTitle ?? "";
        _title.Box.PlaceholderText = item.Kind == ItemKind.Webseite ? "z. B. Trello" : "Leer lassen = automatisch erkennen";
        AddRow(_title);
        AddHint(item.Kind == ItemKind.Webseite
            ? "Damit erkennt Fokusplatz das Browserfenster wieder, wenn es schon offen ist."
            : "Nur nötig, wenn das falsche Fenster angeordnet wird – z. B. wenn ein Programm mehrere Fenster öffnet.");
        AddHeading("Optionen");
        _arrange.Checked = item.Layout != null || isNew;
        _ask.Checked = item.AskBeforeStart;
        _enabled.Checked = item.Enabled;
        Place(_arrange, _arrange.Height, 4);
        Place(_ask, _ask.Height, 4);
        Place(_enabled, _enabled.Height, 8);
        _problem.ForeColor = Theme.P.Danger;
        _problem.Tag = "keepcolor";
        _problem.MaximumSize = new Size(ContentWidth, 0);
        Place(_problem, Ui.S(36));
        FinishLayout();
        UpdateProblem();
        OkButton.Click += (_, _) => Accept();
        Shown += (_, _) =>
        {
            if (isNew && item.Kind == ItemKind.Programm && item.Target.Length == 0) PickApp();
            else if (isNew && item.Kind == ItemKind.Datei && item.Target.Length == 0) BrowseFile("Alle Dateien (*.*)|*.*");
            else if (isNew && item.Kind == ItemKind.Ordner && item.Target.Length == 0) BrowseFolder();
        };
    }

    private void UpdateProblem()
    {
        var probe = Build(_item.Clone());
        var p = Launching.Check(probe);
        _problem.Text = p == null ? "" : "⚠  " + p.Title + " – " + p.Hint;
        _name.Box.PlaceholderText = WorkspaceItem.DefaultName(probe);
    }

    private void BrowseFile(string filter)
    {
        using var d = new OpenFileDialog { Filter = filter, Title = Text, DereferenceLinks = false };
        if (_target.Text.Length > 0) try { d.InitialDirectory = Path.GetDirectoryName(_target.Text); } catch { }
        if (d.ShowDialog(this) == DialogResult.OK) _target.Text = d.FileName;
    }

    private void BrowseFolder()
    {
        using var d = new FolderBrowserDialog { Description = "Ordner wählen", UseDescriptionForTitle = true, SelectedPath = _target.Text };
        if (d.ShowDialog(this) == DialogResult.OK) _target.Text = d.SelectedPath;
    }

    private void PickApp()
    {
        using var d = new AppPickerDialog();
        if (d.ShowDialog(this) != DialogResult.OK || d.Result == null) return;
        _target.Text = d.Result.Target;
        if (_name.Text.Trim().Length == 0) _name.Text = d.Result.Name;
        if (d.Result.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && _title.Text.Trim().Length == 0) _title.Text = d.Result.Name;
    }

    private WorkspaceItem Build(WorkspaceItem it)
    {
        it.Name = _name.Text.Trim();
        it.WindowTitle = _title.Text.Trim().Length > 0 ? _title.Text.Trim() : null;
        if (it.Kind == ItemKind.Webseite)
        {
            it.Urls = _urls.Text.Split('\n').Select(u => u.Trim()).Where(u => u.Length > 0).ToList();
            it.Browser = _browserMode.SelectedIndex == 1 && _browser.Text.Trim().Length > 0 ? _browser.Text.Trim().Trim('"') : null;
        }
        else
        {
            it.Target = _target.Text.Trim().Trim('"');
            it.Arguments = it.Kind == ItemKind.Programm ? _args.Text.Trim() : "";
        }
        it.AskBeforeStart = _ask.Checked;
        it.Enabled = _enabled.Checked;
        if (!_arrange.Checked) it.Layout = null;
        return it;
    }

    private void Accept()
    {
        Build(_item);
        var p = Launching.Check(_item);
        if (p != null && MessageBox.Show(this, p.Title + ".\n\nTrotzdem speichern?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return;
        DialogResult = DialogResult.OK;
        Close();
    }
}
