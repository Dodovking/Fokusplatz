using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Preview before the start, live status while starting and help for anything that went wrong.</summary>
public sealed class RunForm : Form
{
    private readonly Store _store;
    private readonly ActivityLog _log;
    private readonly Workspace _ws;
    private readonly PickList _list = new();
    private readonly Label _title = Make.Label("", Ui.CardTitle);
    private readonly Label _summary = Make.Label("", Ui.Small, muted: true);
    private readonly Label _notes = Make.Label("", Ui.Small);
    private readonly FlatButton _primary = new("▶  Jetzt starten", ButtonKind.Primary);
    private readonly FlatButton _secondary = new("Abbrechen");
    private readonly Panel _footer = new() { Dock = DockStyle.Bottom };
    private readonly List<WorkspaceItem> _items;
    private readonly Dictionary<Guid, ItemResult> _results = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly System.Windows.Forms.Timer _closeTimer = new() { Interval = 4500 };
    private bool _preview, _running, _done;

    public event Action<RunRecord>? Finished;

    public RunForm(Store store, ActivityLog log, Workspace ws, bool preview)
    {
        _store = store;
        _log = log;
        _ws = ws;
        _preview = preview;
        _items = ws.Items.Where(i => i.Enabled).ToList();
        Text = "Fokusplatz – " + ws.Name;
        Icon = Ui.AppIcon();
        Font = Ui.Base;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.Manual;
        int h = Math.Min(Ui.S(640), Ui.S(190) + _items.Count * Ui.S(46));
        ClientSize = new Size(Ui.S(520), h);
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 800);
        Location = preview ? new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2) : new Point(wa.Right - Width - Ui.S(16), wa.Bottom - Height - Ui.S(16));

        _list.Checkable = preview;
        for (int i = 0; i < _items.Count; i++)
        {
            _list.Items.Add(_items[i]);
            if (preview && !_items[i].AskBeforeStart) _list.Checked.Add(i);
        }
        _list.Describe = Describe;
        _list.BorderStyle = BorderStyle.None;
        _list.DoubleClick += (_, _) => { if (_done && _list.SelectedItem is WorkspaceItem it) ShowFixMenu(it); };
        _list.MouseUp += (_, e) =>
        {
            if (!_done || e.Button != MouseButtons.Right) return;
            int i = _list.IndexFromPoint(e.Location);
            if (i >= 0) { _list.SelectedIndex = i; ShowFixMenu(_items[i]); }
        };
        _title.Text = ws.Name;
        _summary.Text = preview ? "Vorschau: Häkchen = wird geöffnet. Klicke ein Element an, um es diesmal zu überspringen." : "Wird gestartet …";
        _notes.Tag = "keepcolor";
        var missing = MissingScreenNote();
        _notes.Text = missing ?? "";

        _footer.Height = Ui.S(60);
        _footer.Controls.AddRange([_primary, _secondary]);
        _footer.Layout += (_, _) =>
        {
            _primary.Location = new Point(_footer.Width - Ui.S(20) - _primary.Width, Ui.S(13));
            _secondary.Location = new Point(_primary.Left - Ui.S(8) - _secondary.Width, Ui.S(13));
        };
        _primary.Click += (_, _) => PrimaryClicked();
        _secondary.Click += (_, _) => SecondaryClicked();
        _primary.Visible = preview;
        var head = new Panel { Dock = DockStyle.Top, Height = Ui.S(86) };
        head.Controls.AddRange([_title, _summary, _notes]);
        head.Layout += (_, _) =>
        {
            _title.Location = new Point(Ui.S(20), Ui.S(14));
            _summary.Location = new Point(Ui.S(20), _title.Bottom + Ui.S(2));
            _summary.MaximumSize = new Size(head.Width - Ui.S(40), 0);
            _notes.Location = new Point(Ui.S(20), _summary.Bottom + Ui.S(4));
            _notes.MaximumSize = new Size(head.Width - Ui.S(40), 0);
        };
        var listHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(Ui.S(12), 0, Ui.S(12), Ui.S(4)) };
        _list.Dock = DockStyle.Fill;
        listHost.Controls.Add(_list);
        Controls.Add(listHost);
        Controls.Add(_footer);
        Controls.Add(head);
        _closeTimer.Tick += (_, _) => { _closeTimer.Stop(); if (!ContainsFocus) Close(); else _closeTimer.Start(); };
        Shown += (_, _) => { if (!_preview) StartRun(); };
        FormClosing += (_, e) => { if (_running) _cts.Cancel(); };
    }

    private string? MissingScreenNote()
    {
        if (!_ws.ArrangeWindows) return null;
        var screens = WindowTools.Screens();
        bool missing = _items.Any(i => i.Layout?.Monitor is { } m && !screens.Any(s => string.Equals(s.DeviceName, m, StringComparison.OrdinalIgnoreCase)));
        return missing ? "ⓘ  Ein gespeicherter Bildschirm ist nicht angeschlossen – diese Fenster kommen auf den Hauptbildschirm." : null;
    }

    private (string, string, string) Describe(object o)
    {
        if (o is not WorkspaceItem it) return (o.ToString() ?? "", "", "");
        string sub;
        if (_results.TryGetValue(it.Id, out var r))
            sub = ItemResult.StatusText(r.Status) + (r.Message.Length > 0 ? " – " + r.Message : "");
        else
        {
            var p = Launching.Check(it);
            sub = p != null ? "⚠ " + p.Title + " – " + p.Hint
                : Texts.KindName(it.Kind) + (it.Layout != null && _ws.ArrangeWindows ? " · wird angeordnet" : "") + (it.AskBeforeStart ? " · optional" : "");
        }
        string glyph = r == null ? KindIcons.Glyph(it.Kind) : r.Status switch
        {
            ItemStatus.Geoeffnet or ItemStatus.Angeordnet or ItemStatus.Wiederverwendet => "\uE73E",
            ItemStatus.WirdGeoeffnet => "\uE895",
            ItemStatus.Uebersprungen => "\uE711",
            ItemStatus.Bereit => KindIcons.Glyph(it.Kind),
            _ => "\uE7BA",
        };
        return (it.DisplayName, sub, glyph);
    }

    private void PrimaryClicked()
    {
        if (_preview && !_running && !_done) { StartRun(); return; }
        if (_done) RetryProblems();
    }

    private void SecondaryClicked()
    {
        if (_running) { _cts.Cancel(); _secondary.Enabled = false; return; }
        Close();
    }

    private void StartRun(IReadOnlyList<WorkspaceItem>? only = null)
    {
        var selected = only ?? (_preview ? _list.Checked.OrderBy(i => i).Select(i => _items[i]).ToList() : _items);
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "Es ist nichts ausgewählt.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        bool fromPreview = _preview;
        _preview = false;
        _list.Checkable = false;
        _running = true;
        _done = false;
        _closeTimer.Stop();
        _primary.Visible = false;
        _secondary.Text = "Abbrechen";
        _secondary.FitWidth();
        _secondary.Enabled = true;
        _summary.Text = "Wird gestartet …";
        TopMost = true;
        if (only == null)
        {
            _results.Clear();
            if (fromPreview)
                foreach (var it in _items.Except(selected))
                    _results[it.Id] = new ItemResult { ItemId = it.Id, Name = it.DisplayName, Kind = it.Kind, Status = ItemStatus.Uebersprungen, Message = "In der Vorschau abgewählt." };
        }
        _list.Invalidate();
        _footer.PerformLayout();

        var launcher = new Launcher();
        launcher.Changed += r => BeginInvoke(() => { _results[r.ItemId] = r; _list.Invalidate(); });
        launcher.Confirm = it => (bool)Invoke(() => MessageBox.Show(this, $"„{it.DisplayName}“ auch öffnen?", _ws.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes);
        var settings = _store.Data.Settings;
        Task.Run(() => launcher.Run(_ws, selected, settings, _cts.Token)).ContinueWith(t =>
        {
            if (IsDisposed) return;
            BeginInvoke(() => OnFinished(t.IsFaulted ? null : t.Result, t.Exception?.GetBaseException()));
        });
    }

    private void OnFinished(RunRecord? record, Exception? error)
    {
        _running = false;
        _done = true;
        TopMost = false;
        record ??= new RunRecord { WorkspaceId = _ws.Id, WorkspaceName = _ws.Name, Finished = DateTime.Now, Notes = { "Fehler: " + error?.Message } };
        foreach (var r in record.Items) _results[r.ItemId] = r;
        // Merge with skipped/earlier results so the log shows the whole workspace.
        var full = new RunRecord { WorkspaceId = _ws.Id, WorkspaceName = _ws.Name, Started = record.Started, Finished = DateTime.Now, Notes = record.Notes };
        foreach (var it in _items) if (_results.TryGetValue(it.Id, out var r)) full.Items.Add(r);
        _log.Add(full);
        _log.Save();
        var live = _store.Find(_ws.Id);
        if (live != null) _store.MarkUsed(live);
        _summary.Text = full.Summary + (full.Problems > 0 ? " · Doppelklick auf ein Element zeigt Lösungen." : "");
        _summary.ForeColor = full.Problems > 0 ? Theme.P.Warning : Theme.P.Success;
        _summary.Tag = "keepcolor";
        if (record.Notes.Count > 0) { _notes.Text = string.Join("\n", record.Notes.Select(n => "ⓘ  " + n)); _notes.ForeColor = Theme.P.Warning; }
        _secondary.Text = "Schließen";
        _secondary.FitWidth();
        _secondary.Enabled = true;
        _primary.Text = "Erneut versuchen";
        _primary.FitWidth();
        _primary.Visible = full.Problems > 0;
        _footer.PerformLayout();
        _list.Invalidate();
        Finished?.Invoke(full);
        if (full.Problems == 0) _closeTimer.Start();
        else { Activate(); FlashTitle(); }
    }

    private void FlashTitle() => Text = "⚠ " + "Fokusplatz – " + _ws.Name;

    private void RetryProblems()
    {
        var again = _items.Where(i => _results.TryGetValue(i.Id, out var r) && r.NeedsAttention).ToList();
        if (again.Count > 0) StartRun(again);
    }

    private void ShowFixMenu(WorkspaceItem it)
    {
        var m = new ContextMenuStrip { Font = Ui.Base };
        bool pathItem = it.Kind != ItemKind.Webseite && !Launching.IsShellTarget(it.Target);
        bool failed = _results.TryGetValue(it.Id, out var res) && res.Status is ItemStatus.NichtGefunden or ItemStatus.Fehler;
        if (pathItem && (failed || Launching.Check(it) != null))
        {
            m.Items.Add("Automatisch suchen …", null, (_, _) => Relocate(it, search: true));
            m.Items.Add("Speicherort selbst wählen …", null, (_, _) => Relocate(it, search: false));
        }
        m.Items.Add("Nochmal öffnen", null, (_, _) => StartRun([it]));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Bei künftigen Starts überspringen", null, (_, _) => UpdateStored(it, x => x.Enabled = false, "wird künftig übersprungen"));
        m.Items.Add("Optional machen (vor dem Start fragen)", null, (_, _) => UpdateStored(it, x => x.AskBeforeStart = true, "fragt künftig vor dem Start"));
        m.Items.Add("Aus dem Arbeitsplatz entfernen", null, (_, _) =>
        {
            var live = _store.Find(_ws.Id);
            var stored = live?.Items.FirstOrDefault(x => x.Id == it.Id);
            if (live == null || stored == null) return;
            live.Items.Remove(stored);
            _store.Save();
            SetResult(it, ItemStatus.Uebersprungen, "Aus dem Arbeitsplatz entfernt.");
        });
        MainForm.StyleMenu(m);
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(MousePosition);
    }

    private void UpdateStored(WorkspaceItem it, Action<WorkspaceItem> change, string message)
    {
        var stored = _store.Find(_ws.Id)?.Items.FirstOrDefault(x => x.Id == it.Id);
        if (stored == null) return;
        change(stored);
        change(it);
        _store.Save();
        SetResult(it, _results.TryGetValue(it.Id, out var r) ? r.Status : ItemStatus.Bereit, "Gespeichert: " + message + ".");
    }

    private void SetResult(WorkspaceItem it, ItemStatus s, string msg)
    {
        _results[it.Id] = new ItemResult { ItemId = it.Id, Name = it.DisplayName, Kind = it.Kind, Status = s, Message = msg };
        _list.Invalidate();
    }

    private void Relocate(WorkspaceItem it, bool search)
    {
        _closeTimer.Stop();
        string? path = null;
        if (search)
        {
            using var d = new RelocateDialog(it);
            if (d.ShowDialog(this) == DialogResult.OK) path = d.Result;
        }
        else if (it.Kind == ItemKind.Ordner)
        {
            using var d = new FolderBrowserDialog { Description = "Neuen Speicherort wählen", UseDescriptionForTitle = true };
            if (d.ShowDialog(this) == DialogResult.OK) path = d.SelectedPath;
        }
        else
        {
            using var d = new OpenFileDialog { Title = "Neuen Speicherort wählen", Filter = it.Kind == ItemKind.Programm ? "Programme (*.exe;*.lnk)|*.exe;*.lnk" : "Alle Dateien (*.*)|*.*" };
            if (d.ShowDialog(this) == DialogResult.OK) path = d.FileName;
        }
        if (path == null) return;
        UpdateStored(it, x => x.Target = path, "neuer Speicherort " + path);
        if (MessageBox.Show(this, $"„{it.DisplayName}“ jetzt öffnen?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
            StartRun([it]);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.Apply(this);
        _footer.BackColor = Theme.P.Surface;
        _list.BackColor = Theme.P.Surface;
        if (_notes.Text.Length > 0) _notes.ForeColor = Theme.P.Warning;
        Theme.ApplyTitleBar(this);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _closeTimer.Dispose(); _cts.Dispose(); }
        base.Dispose(disposing);
    }
}
