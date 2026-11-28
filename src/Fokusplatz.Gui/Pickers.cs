using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Owner-drawn list with two lines per row and optional check marks.</summary>
public sealed class PickList : ListBox
{
    public bool Checkable { get; set; }
    public HashSet<int> Checked { get; } = new();
    public Func<object, (string title, string sub, string glyph)> Describe { get; set; } = o => (o.ToString() ?? "", "", "");

    public PickList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = Ui.S(46);
        BorderStyle = BorderStyle.FixedSingle;
        IntegralHeight = false;
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var p = Theme.P;
        bool sel = (e.State & DrawItemState.Selected) != 0;
        using (var b = new SolidBrush(sel ? p.Selection : p.Surface)) e.Graphics.FillRectangle(b, e.Bounds);
        var (title, sub, glyph) = Describe(Items[e.Index]);
        int x = e.Bounds.X + Ui.S(10);
        if (Checkable)
        {
            var box = new Rectangle(x, e.Bounds.Y + (e.Bounds.Height - Ui.S(18)) / 2, Ui.S(18), Ui.S(18));
            bool on = Checked.Contains(e.Index);
            using (var bb = new SolidBrush(on ? p.Accent : p.Input)) e.Graphics.FillRectangle(bb, box);
            using (var pen = new Pen(on ? p.Accent : p.Border)) e.Graphics.DrawRectangle(pen, box);
            if (on) TextRenderer.DrawText(e.Graphics, "\uE73E", Ui.IconFont(9f), box, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += Ui.S(28);
        }
        if (glyph.Length > 0)
        {
            TextRenderer.DrawText(e.Graphics, glyph, Ui.IconFont(12f), new Rectangle(x, e.Bounds.Y, Ui.S(24), e.Bounds.Height), p.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            x += Ui.S(32);
        }
        var w = e.Bounds.Right - x - Ui.S(8);
        TextRenderer.DrawText(e.Graphics, title, Ui.Bold, new Rectangle(x, e.Bounds.Y + Ui.S(5), w, Ui.S(20)), p.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(e.Graphics, sub, Ui.Small, new Rectangle(x, e.Bounds.Y + Ui.S(24), w, Ui.S(18)), p.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PathEllipsis);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (!Checkable) return;
        int i = IndexFromPoint(e.Location);
        if (i < 0) return;
        if (!Checked.Add(i)) Checked.Remove(i);
        Invalidate(GetItemRectangle(i));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Checkable && e.KeyCode == Keys.Space && SelectedIndex >= 0)
        {
            if (!Checked.Add(SelectedIndex)) Checked.Remove(SelectedIndex);
            Invalidate();
            e.Handled = true;
        }
    }
}

/// <summary>Choose an installed program or Store app.</summary>
public sealed class AppPickerDialog : DialogBase
{
    private readonly InputBox _search = new();
    private readonly PickList _list = new();
    private List<InstalledApp> _all = [];
    public InstalledApp? Result { get; private set; }

    public AppPickerDialog() : base("Programm auswählen", "Auswählen", 560, 600)
    {
        _search.Box.PlaceholderText = "Programm suchen …";
        AddRow(_search);
        _list.Size = new Size(ContentWidth, ClientSize.Height - Footer.Height - Y - Ui.S(20));
        _list.Describe = o => o is InstalledApp a ? (a.Name, a.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) ? "App" : a.Target, "\uE7C4") : ("Wird geladen …", "", "");
        Place(_list, _list.Height);
        _list.Items.Add("…");
        _search.Box.TextChanged += (_, _) => Fill();
        _search.Box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Down && _list.Items.Count > 0) { _list.Focus(); _list.SelectedIndex = 0; e.Handled = true; } };
        _list.DoubleClick += (_, _) => Accept();
        OkButton.Click += (_, _) => Accept();
        Shown += async (_, _) =>
        {
            _search.Box.Focus();
            _all = await Task.Run(() => AppCatalog.Load());
            Fill();
        };
    }

    private void Fill()
    {
        var q = _search.Text.Trim();
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var a in _all.Where(a => q.Length == 0 || a.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase))) _list.Items.Add(a);
        _list.EndUpdate();
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void Accept()
    {
        if (_list.SelectedItem is not InstalledApp a) return;
        Result = a;
        DialogResult = DialogResult.OK;
        Close();
    }
}

/// <summary>Pick open windows to turn into items (with their current positions).</summary>
public sealed class WindowPickerDialog : DialogBase
{
    private readonly PickList _list = new() { Checkable = true };
    private List<OpenWindow> _windows = [];
    public List<WorkspaceItem> Result { get; } = [];

    public WindowPickerDialog() : base("Aus offenen Fenstern übernehmen", "Übernehmen", 620, 620)
    {
        AddHint("Lege die Fenster zuerst so hin, wie du sie haben möchtest. Fokusplatz merkt sich Programm, Ordner und Position. Bei Browserfenstern trägst du danach die Webadresse nach.");
        var all = new FlatButton("Alle auswählen", ButtonKind.Ghost);
        var reload = new FlatButton("Neu laden", ButtonKind.Ghost);
        all.Click += (_, _) => { for (int i = 0; i < _list.Items.Count; i++) _list.Checked.Add(i); _list.Invalidate(); };
        reload.Click += (_, _) => Fill();
        AddLine(all, reload);
        _list.Size = new Size(ContentWidth, ClientSize.Height - Footer.Height - Y - Ui.S(20));
        _list.Describe = o => o is OpenWindow w
            ? (w.Window.Title, Texts.KindName(w.Item.Kind) + " · " + (w.Item.Kind == ItemKind.Webseite ? w.Hint : w.Item.Target), KindIcons.Glyph(w.Item.Kind))
            : (o.ToString() ?? "", "", "");
        Place(_list, _list.Height);
        OkButton.Click += (_, _) => Accept();
        Shown += (_, _) => Fill();
    }

    private void Fill()
    {
        Cursor = Cursors.WaitCursor;
        try { _windows = WindowCapture.Suggest(); }
        finally { Cursor = Cursors.Default; }
        _list.Items.Clear();
        _list.Checked.Clear();
        foreach (var w in _windows) _list.Items.Add(w);
        if (_windows.Count == 0) _list.Items.Add("Keine passenden Fenster offen.");
    }

    private void Accept()
    {
        foreach (var i in _list.Checked.OrderBy(i => i))
            if (i < _windows.Count) Result.Add(_windows[i].Item);
        if (Result.Count == 0)
        {
            MessageBox.Show(this, "Bitte wähle mindestens ein Fenster aus (anklicken).", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        DialogResult = DialogResult.OK;
        Close();
    }
}

/// <summary>Searches likely folders for a moved file, folder or program and lets the user pick a hit.</summary>
public sealed class RelocateDialog : DialogBase
{
    private readonly PickList _list = new();
    private readonly Label _status = Make.Label("Suche läuft …", Ui.Small, muted: true);
    private readonly CancellationTokenSource _cts = new();
    public string? Result { get; private set; }

    public RelocateDialog(WorkspaceItem item) : base("Neuen Speicherort suchen", "Diesen verwenden", 600, 520)
    {
        AddHint($"Gesucht wird „{WinPath.FileName(item.Target.TrimEnd('\\'))}“ in deinen üblichen Ordnern.");
        Place(_status, _status.PreferredHeight);
        _list.Size = new Size(ContentWidth, ClientSize.Height - Footer.Height - Y - Ui.S(20));
        _list.Describe = o => (WinPath.FileName(o.ToString()!.TrimEnd('\\')), o.ToString()!, item.Kind == ItemKind.Ordner ? "\uE8B7" : "\uE8A5");
        Place(_list, _list.Height);
        _list.DoubleClick += (_, _) => Accept();
        OkButton.Click += (_, _) => Accept();
        FormClosed += (_, _) => _cts.Cancel();
        Shown += async (_, _) =>
        {
            var name = WinPath.FileName(item.Target.Trim().Trim('"').TrimEnd('\\'));
            bool dir = item.Kind == ItemKind.Ordner;
            var roots = FileFinder.SearchRoots(item);
            var hits = await Task.Run(() => FileFinder.Find(name, dir, roots, limit: TimeSpan.FromSeconds(20), ct: _cts.Token));
            if (IsDisposed) return;
            foreach (var h in hits) _list.Items.Add(h);
            _status.Text = hits.Count == 0 ? "Nichts gefunden. Wähle den Speicherort über „Durchsuchen“ selbst." : $"{hits.Count} Treffer";
            if (hits.Count > 0) _list.SelectedIndex = 0;
        };
    }

    private void Accept()
    {
        if (_list.SelectedItem is not string s) return;
        Result = s;
        DialogResult = DialogResult.OK;
        Close();
    }
}
