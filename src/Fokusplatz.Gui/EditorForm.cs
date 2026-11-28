using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Creates or edits a workspace: general settings, items and the window arrangement.</summary>
public sealed class EditorForm : DialogBase
{
    private readonly Store _store;
    private readonly Workspace _ws;
    private readonly bool _isNew;
    private readonly Func<string, Guid, string?> _hotkeyInUse;
    private readonly InputBox _name = new();
    private readonly InputBox _desc = new();
    private readonly ColorPicker _color;
    private readonly SymbolPicker _symbol;
    private readonly HotkeyBox _hotkey = new();
    private readonly ToggleSwitch _arrange = new("Fenster automatisch anordnen");
    private readonly ToggleSwitch _reuse = new("Bereits offene Fenster wiederverwenden");
    private readonly ItemList _items = new();
    private readonly FlatButton _add = new("+ Hinzufügen", ButtonKind.Primary);
    private readonly LayoutCanvas _canvas = new();
    private readonly Segmented? _screenTabs;
    private readonly List<ScreenInfo> _screens;
    private readonly Label _unarranged = Make.Label("", Ui.Small, muted: true);
    private readonly Panel _left = new() { Dock = DockStyle.Left };
    private readonly Panel _right = new() { Dock = DockStyle.Fill };

    public Workspace Result => _ws;

    public EditorForm(Store store, Workspace ws, bool isNew, Func<string, Guid, string?> hotkeyInUse)
        : base(isNew ? "Neuer Arbeitsplatz" : "Arbeitsplatz bearbeiten", isNew ? "Arbeitsplatz anlegen" : "Speichern", 1060, 740)
    {
        _store = store;
        _ws = ws;
        _isNew = isNew;
        _hotkeyInUse = hotkeyInUse;
        FormBorderStyle = FormBorderStyle.Sizable;
        MaximizeBox = true;
        MinimumSize = new Size(Ui.S(900), Ui.S(620));
        _screens = WindowTools.Screens();
        _color = new ColorPicker(ws.Color);
        _symbol = new SymbolPicker(ws.Symbol, () => _color.Value);
        _color.Changed += () => { _symbol.Invalidate(); _canvas.Invalidate(); _items.Invalidate(true); };
        if (_screens.Count > 1)
        {
            _screenTabs = new Segmented(_screens.Select((s, i) => $"Bildschirm {i + 1}" + (s.Primary ? " ★" : "")).ToArray());
            _screenTabs.SelectedIndexChanged += (_, _) => BindCanvas();
        }

        Body.AutoScroll = false;
        _left.Width = Ui.S(360);
        _left.AutoScroll = true;
        _right.Padding = new Padding(Ui.S(8), Ui.S(18), Ui.S(24), Ui.S(10));
        Body.Controls.Add(_right);
        Body.Controls.Add(_left);
        BuildLeft();
        BuildRight();
        _items.Bind(ws);
        BindCanvas();
        RefreshUnarranged();
        OkButton.Click += (_, _) => Save();
        Shown += (_, _) => { if (_isNew) { _name.Box.Focus(); _name.Box.SelectAll(); } };
    }

    private void BuildLeft()
    {
        int x = Ui.S(28), w = _left.Width - Ui.S(52), y = Ui.S(20);
        void Add(Control c, int gap = 8) { c.Location = new Point(x, y); _left.Controls.Add(c); y += c.Height + Ui.S(gap); }
        void Head(string t) { var l = Make.Label(t, Ui.Section); y += Ui.S(4); Add(l, 4); }
        void Hint(string t) { var l = Make.Label(t, Ui.Small, muted: true, width: w); Add(l, 6); }

        Head("Name");
        _name.Text = _ws.Name;
        _name.Width = w;
        Add(_name);
        Head("Beschreibung (optional)");
        _desc.Text = _ws.Description;
        _desc.Width = w;
        _desc.Box.PlaceholderText = "z. B. Hausarbeit Kapitel 3";
        Add(_desc, 14);
        Head("Farbe");
        _color.Width = w;
        Add(_color, 12);
        Head("Symbol");
        _symbol.Width = w;
        Add(_symbol, 14);
        Head("Tastenkürzel (optional)");
        _hotkey.Width = w;
        _hotkey.Text = _ws.Hotkey ?? "";
        Add(_hotkey, 4);
        Hint("Klicke ins Feld und drücke z. B. Strg+Alt+1. Entf löscht das Kürzel. Funktioniert überall, solange Fokusplatz läuft.");
        y += Ui.S(8);
        Head("Beim Starten");
        _arrange.Checked = _ws.ArrangeWindows;
        _reuse.Checked = _ws.ReuseOpenWindows;
        Add(_arrange, 4);
        Hint("Legt die Fenster an die gespeicherten Positionen.");
        Add(_reuse, 4);
        Hint("Ist ein Programm, eine Datei oder ein Ordner schon offen, wird das vorhandene Fenster benutzt statt ein zweites zu öffnen.");
        _arrange.CheckedChanged += (_, _) => _canvas.Enabled = _arrange.Checked;
        _left.Controls.Add(new Panel { Location = new Point(0, y), Size = new Size(1, Ui.S(12)) });
        _left.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.P.Border);
            e.Graphics.DrawLine(pen, _left.Width - 1, 0, _left.Width - 1, _left.Height);
        };
    }

    private void BuildRight()
    {
        var itemsHead = Make.Label("Elemente", Ui.Section);
        var itemsHint = Make.Label("Programme, Dateien, Ordner und Webseiten, die zusammen geöffnet werden.", Ui.Small, muted: true);
        _add.Click += (_, _) => ShowAddMenu();
        _items.EditRequested += EditItem;
        _items.Changed += () => { _canvas.Invalidate(); RefreshUnarranged(); };
        _items.SelectionChanged += i => _canvas.Select(i);
        _canvas.SelectionChanged += i => _items.Select(i);
        _canvas.Changed += () => _items.Invalidate(true);
        _canvas.ContextRequested += ShowCanvasMenu;

        var layoutHead = Make.Label("Fensteranordnung", Ui.Section);
        var layoutHint = Make.Label("Ziehen zum Verschieben, Ränder zum Ändern der Größe, Doppelklick = maximieren. Rechtsklick für mehr.", Ui.Small, muted: true);
        var templates = Enum.GetValues<LayoutTemplate>().Select(t =>
        {
            var b = new FlatButton(Layouts.Name(t), ButtonKind.Ghost);
            b.Click += (_, _) => ApplyTemplate(t);
            return (Control)b;
        }).ToList();
        var capture = new FlatButton("Aktuelle Fensterpositionen übernehmen");
        capture.Click += (_, _) => CaptureCurrent();
        var tryIt = new FlatButton("Offene Fenster jetzt so anordnen", ButtonKind.Ghost);
        tryIt.Click += (_, _) => ArrangeOpenNow();

        _right.Controls.AddRange([itemsHead, itemsHint, _add, _items, layoutHead, layoutHint, _canvas, _unarranged, capture, tryIt]);
        _right.Controls.AddRange(templates.ToArray());
        if (_screenTabs != null) _right.Controls.Add(_screenTabs);
        _right.Layout += (_, _) =>
        {
            int x = _right.Padding.Left, w = _right.ClientSize.Width - _right.Padding.Horizontal, y = _right.Padding.Top;
            itemsHead.Location = new Point(x, y);
            _add.Location = new Point(x + w - _add.Width, y - Ui.S(4));
            itemsHint.Location = new Point(x, itemsHead.Bottom + Ui.S(2));
            y = itemsHint.Bottom + Ui.S(8);
            int avail = _right.ClientSize.Height - y - _right.Padding.Bottom;
            int itemsH = Math.Max(Ui.S(130), (int)(avail * 0.34));
            _items.SetBounds(x, y, w, itemsH);
            y = _items.Bottom + Ui.S(16);
            layoutHead.Location = new Point(x, y);
            if (_screenTabs != null) _screenTabs.Location = new Point(x + w - _screenTabs.Width, y - Ui.S(6));
            layoutHint.Location = new Point(x, layoutHead.Bottom + Ui.S(2));
            y = layoutHint.Bottom + Ui.S(6);
            int tx = x;
            foreach (var t in templates)
            {
                t.Height = Ui.S(30);
                if (tx + t.Width > x + w) break;
                t.Location = new Point(tx, y);
                tx += t.Width + Ui.S(4);
            }
            y += Ui.S(36);
            int bottomRow = capture.Height + Ui.S(8) + _unarranged.Height + Ui.S(6);
            _canvas.SetBounds(x, y, w, Math.Max(Ui.S(120), _right.ClientSize.Height - y - bottomRow - _right.Padding.Bottom));
            _unarranged.Location = new Point(x, _canvas.Bottom + Ui.S(4));
            _unarranged.MaximumSize = new Size(w, 0);
            capture.Location = new Point(x, _unarranged.Bottom + Ui.S(6));
            tryIt.Location = new Point(capture.Right + Ui.S(8), capture.Top);
        };
    }

    private ScreenInfo CurrentScreen => _screens[_screenTabs?.SelectedIndex ?? 0];
    private string? CurrentMonitor => CurrentScreen.Primary ? null : CurrentScreen.DeviceName;

    private void BindCanvas()
    {
        _canvas.Bind(_ws, CurrentScreen);
        _canvas.Enabled = _arrange.Checked;
    }

    private void RefreshUnarranged()
    {
        var list = _ws.Items.Where(i => i.Enabled && i.Layout == null).Select(i => i.DisplayName).ToList();
        _unarranged.Text = list.Count == 0 ? "" : "Nicht angeordnet (öffnen sich, wo Windows will): " + string.Join(", ", list);
        _right.PerformLayout();
    }

    private void ShowAddMenu()
    {
        var m = new ContextMenuStrip { Font = Ui.Base };
        m.Items.Add("Programm …", null, (_, _) => AddItem(ItemKind.Programm));
        m.Items.Add("Datei …", null, (_, _) => AddItem(ItemKind.Datei));
        m.Items.Add("Ordner …", null, (_, _) => AddItem(ItemKind.Ordner));
        m.Items.Add("Webseite …", null, (_, _) => AddItem(ItemKind.Webseite));
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Aus offenen Fenstern …", null, (_, _) => AddFromOpen());
        MainForm.StyleMenu(m);
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(_add, new Point(0, _add.Height));
    }

    private void AddItem(ItemKind kind)
    {
        var item = new WorkspaceItem { Kind = kind };
        using var d = new ItemDialog(item, isNew: true);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        if (d.Item.Layout == null && _arrange.Checked) d.Item.Layout = FreeSlot();
        _ws.Items.Add(d.Item);
        _items.Bind(_ws);
        _items.Select(d.Item);
        _canvas.Select(d.Item);
        RefreshUnarranged();
    }

    private WindowLayout FreeSlot()
    {
        int n = _ws.Items.Count(i => i.Layout != null) + 1;
        var rects = Layouts.Compute(LayoutTemplate.Raster, n);
        return new WindowLayout { Rect = rects[^1], Monitor = CurrentMonitor };
    }

    private void AddFromOpen()
    {
        using var d = new WindowPickerDialog();
        if (d.ShowDialog(this) != DialogResult.OK) return;
        _ws.Items.AddRange(d.Result);
        _items.Bind(_ws);
        BindCanvas();
        RefreshUnarranged();
    }

    private void EditItem(WorkspaceItem item)
    {
        using var d = new ItemDialog(item.Clone(), isNew: false);
        if (d.ShowDialog(this) != DialogResult.OK) return;
        int i = _ws.Items.IndexOf(item);
        if (i < 0) return;
        if (d.Item.Layout == null && d.WantsLayout) d.Item.Layout = FreeSlot();
        _ws.Items[i] = d.Item;
        _items.Bind(_ws);
        _items.Select(d.Item);
        _canvas.Select(d.Item);
        RefreshUnarranged();
    }

    private void ShowCanvasMenu(WorkspaceItem item, Point p)
    {
        var m = new ContextMenuStrip { Font = Ui.Base };
        m.Items.Add(item.Layout!.Maximized ? "Nicht maximieren" : "Maximieren", null, (_, _) => { item.Layout.Maximized = !item.Layout.Maximized; Refresh(); });
        m.Items.Add("Linke Hälfte", null, (_, _) => { item.Layout = new WindowLayout { Rect = new RelRect(0, 0, 0.5, 1), Monitor = CurrentMonitor }; Refresh(); });
        m.Items.Add("Rechte Hälfte", null, (_, _) => { item.Layout = new WindowLayout { Rect = new RelRect(0.5, 0, 0.5, 1), Monitor = CurrentMonitor }; Refresh(); });
        if (_screens.Count > 1)
        {
            var move = new ToolStripMenuItem("Auf Bildschirm");
            for (int i = 0; i < _screens.Count; i++)
            {
                var s = _screens[i];
                move.DropDownItems.Add(Screens.Label(_screens, s), null, (_, _) => { item.Layout.Monitor = s.Primary ? null : s.DeviceName; Refresh(); });
            }
            m.Items.Add(move);
        }
        m.Items.Add(new ToolStripSeparator());
        m.Items.Add("Nicht anordnen", null, (_, _) => { item.Layout = null; Refresh(); });
        m.Items.Add("Bearbeiten …", null, (_, _) => EditItem(item));
        MainForm.StyleMenu(m);
        m.Closed += (_, _) => BeginInvoke(m.Dispose);
        m.Show(_canvas, p);
        void Refresh() { _canvas.Invalidate(); _items.Invalidate(true); RefreshUnarranged(); }
    }

    private void ApplyTemplate(LayoutTemplate t)
    {
        if (_ws.Items.Count(i => i.Enabled) == 0)
        {
            MessageBox.Show(this, "Füge zuerst Elemente hinzu.", "Vorlage", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        Layouts.Apply(_ws, t, CurrentMonitor);
        _arrange.Checked = true;
        _canvas.Invalidate();
        _items.Invalidate(true);
        RefreshUnarranged();
    }

    private void CaptureCurrent()
    {
        int n = WindowCapture.CaptureOpen(_ws, out var missing);
        _canvas.Invalidate();
        _items.Invalidate(true);
        RefreshUnarranged();
        var msg = n == 0 ? "Es wurde kein passendes offenes Fenster gefunden. Öffne die Programme, Dateien und Ordner und lege sie dorthin, wo du sie haben möchtest."
            : (n == 1 ? "1 Fensterposition übernommen." : $"{n} Fensterpositionen übernommen.") + (missing.Count > 0 ? "\n\nNicht offen: " + string.Join(", ", missing) : "");
        if (n > 0) _arrange.Checked = true;
        MessageBox.Show(this, msg, "Fensterpositionen", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ArrangeOpenNow()
    {
        var screens = WindowTools.Screens();
        var windows = WindowTools.List();
        var claimed = new HashSet<long>();
        int n = 0;
        foreach (var item in _ws.Items.Where(i => i.Enabled && i.Layout != null))
        {
            var rule = WindowMatcher.Build(item, Launcher.HandlerFor(item));
            var w = windows.FirstOrDefault(x => !claimed.Contains(x.Handle) && rule.Matches(x));
            if (w == null) continue;
            claimed.Add(w.Handle);
            if (WindowTools.Place(w.Handle, item.Layout!, screens, out _)) n++;
        }
        if (n == 0) MessageBox.Show(this, "Keins der Elemente ist gerade offen. Starte den Arbeitsplatz, um alles zu öffnen und anzuordnen.", "Anordnen", MessageBoxButtons.OK, MessageBoxIcon.Information);
        Activate();
    }

    private void Save()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0)
        {
            MessageBox.Show(this, "Bitte gib dem Arbeitsplatz einen Namen.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _name.Box.Focus();
            return;
        }
        var other = _store.FindByName(name);
        if (other != null && other.Id != _ws.Id)
        {
            MessageBox.Show(this, $"Es gibt schon einen Arbeitsplatz „{name}“. Bitte wähle einen anderen Namen.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            _name.Box.Focus();
            return;
        }
        var hk = _hotkey.Text.Trim();
        if (hk.Length > 0)
        {
            var norm = Hotkeys.Normalize(hk);
            if (norm == null)
            {
                MessageBox.Show(this, "Das Tastenkürzel ist ungültig. Klicke ins Feld und drücke die gewünschte Kombination.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var used = _hotkeyInUse(norm, _ws.Id);
            if (used != null)
            {
                MessageBox.Show(this, $"{norm} ist schon für „{used}“ vergeben.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            hk = norm;
        }
        _ws.Name = name;
        _ws.Description = _desc.Text.Trim();
        _ws.Color = _color.Value;
        _ws.Symbol = _symbol.Value;
        _ws.Hotkey = hk.Length > 0 ? hk : null;
        _ws.ArrangeWindows = _arrange.Checked;
        _ws.ReuseOpenWindows = _reuse.Checked;
        DialogResult = DialogResult.OK;
        Close();
    }
}

/// <summary>Row of colour dots.</summary>
public sealed class ColorPicker : Control, IThemed
{
    public string Value { get; private set; }
    public event Action? Changed;

    public ColorPicker(string value)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Value = value;
        Height = Ui.S(30);
        Cursor = Cursors.Hand;
    }

    private Rectangle Dot(int i) => new(i * Ui.S(30), Ui.S(2), Ui.S(26), Ui.S(26));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.EffectiveBack(this));
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        for (int i = 0; i < WorkspaceColors.All.Length; i++)
        {
            var r = Dot(i);
            using var b = new SolidBrush(Ui.ParseColor(WorkspaceColors.All[i]));
            g.FillEllipse(b, Rectangle.Inflate(r, -Ui.S(3), -Ui.S(3)));
            if (string.Equals(WorkspaceColors.All[i], Value, StringComparison.OrdinalIgnoreCase))
            {
                using var pen = new Pen(Theme.P.Text, 2);
                g.DrawEllipse(pen, Rectangle.Inflate(r, -1, -1));
            }
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        for (int i = 0; i < WorkspaceColors.All.Length; i++)
            if (Dot(i).Contains(e.Location)) { Value = WorkspaceColors.All[i]; Invalidate(); Changed?.Invoke(); }
    }
}

/// <summary>Grid of symbols.</summary>
public sealed class SymbolPicker : Control, IThemed
{
    private readonly Func<string> _color;
    public string Value { get; private set; }

    public SymbolPicker(string value, Func<string> color)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Value = value;
        _color = color;
        Height = Ui.S(80);
        Cursor = Cursors.Hand;
    }

    private Rectangle Cell(int i) => new((i % 8) * Ui.S(38), (i / 8) * Ui.S(40), Ui.S(34), Ui.S(34));

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var g = e.Graphics;
        g.Clear(Ui.EffectiveBack(this));
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var c = Ui.ParseColor(_color());
        using var f = Ui.IconFont(12f);
        for (int i = 0; i < WorkspaceSymbols.All.Length; i++)
        {
            var r = Cell(i);
            bool sel = WorkspaceSymbols.All[i].Glyph == Value;
            using var path = Ui.Rounded(r, Ui.S(8));
            using var b = new SolidBrush(sel ? Ui.Blend(p.Surface, c, p.Dark ? 0.4f : 0.18f) : p.Surface);
            g.FillPath(b, path);
            using var pen = new Pen(sel ? c : p.Border, sel ? 2 : 1);
            g.DrawPath(pen, path);
            TextRenderer.DrawText(g, WorkspaceSymbols.All[i].Glyph, f, r, sel ? c : p.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        for (int i = 0; i < WorkspaceSymbols.All.Length; i++)
            if (Cell(i).Contains(e.Location)) { Value = WorkspaceSymbols.All[i].Glyph; Invalidate(); }
    }
}

/// <summary>Records a key combination like "Strg+Alt+1".</summary>
public sealed class HotkeyBox : InputBox
{
    public HotkeyBox()
    {
        Box.ReadOnly = true;
        Box.PlaceholderText = "Kein Tastenkürzel";
        Box.ShortcutsEnabled = false;
        Box.KeyDown += (_, e) =>
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
            var key = e.KeyCode;
            if (key is Keys.Back or Keys.Delete or Keys.Escape) { Text = ""; return; }
            if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return;
            var mods = HotkeyMods.None;
            if (e.Control) mods |= HotkeyMods.Strg;
            if (e.Alt) mods |= HotkeyMods.Alt;
            if (e.Shift) mods |= HotkeyMods.Umschalt;
            if ((Control.ModifierKeys & Keys.LWin) != 0 || (Control.ModifierKeys & Keys.RWin) != 0) mods |= HotkeyMods.Win;
            bool fkey = key >= Keys.F1 && key <= Keys.F24;
            if (mods == HotkeyMods.None && !fkey) return;
            if (mods == HotkeyMods.Umschalt && !fkey) return;
            Text = Hotkeys.Format(mods, (int)key);
        };
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) => Box.Focused && keyData != Keys.Tab ? false : base.ProcessCmdKey(ref msg, keyData);
}
