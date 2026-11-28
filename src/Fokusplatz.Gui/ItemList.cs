using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Scrollable list of the items of a workspace with toggle, move, edit and remove.</summary>
public sealed class ItemList : Panel, IThemed
{
    private Workspace? _ws;
    private WorkspaceItem? _selected;
    public event Action<WorkspaceItem>? EditRequested;
    public event Action? Changed;
    public event Action<WorkspaceItem?>? SelectionChanged;

    public ItemList()
    {
        AutoScroll = true;
        Tag = "surface";
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
        Padding = new Padding(1);
    }

    public void Bind(Workspace ws)
    {
        _ws = ws;
        SuspendLayout();
        foreach (Control c in Controls.Cast<Control>().ToList()) { Controls.Remove(c); c.Dispose(); }
        foreach (var it in ws.Items)
        {
            var row = new ItemRow(it, ws, () => it == _selected);
            row.Toggle += () => { it.Enabled = !it.Enabled; Changed?.Invoke(); Invalidate(true); };
            row.Edit += () => EditRequested?.Invoke(it);
            row.Remove += () => RemoveItem(it);
            row.MoveUp += () => MoveItem(it, -1);
            row.MoveDown += () => MoveItem(it, 1);
            row.Picked += () => { Select(it); SelectionChanged?.Invoke(it); };
            Controls.Add(row);
        }
        if (ws.Items.Count == 0)
        {
            var l = Make.Label("Noch keine Elemente. Klicke auf „+ Hinzufügen“.", Ui.Base, muted: true);
            l.Location = new Point(Ui.S(14), Ui.S(14));
            Controls.Add(l);
        }
        ResumeLayout();
        PerformLayout();
        Theme.Apply(this);
    }

    public void Select(WorkspaceItem? item)
    {
        _selected = item;
        Invalidate(true);
        var row = Controls.OfType<ItemRow>().FirstOrDefault(r => r.Item == item);
        if (row != null) ScrollControlIntoView(row);
    }

    private void RemoveItem(WorkspaceItem it)
    {
        if (_ws == null) return;
        if (MessageBox.Show(FindForm(), $"„{it.DisplayName}“ aus diesem Arbeitsplatz entfernen?\n\nDas Programm bzw. die Datei selbst bleibt unverändert.", "Entfernen",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        _ws.Items.Remove(it);
        if (_selected == it) _selected = null;
        Bind(_ws);
        Changed?.Invoke();
    }

    private void MoveItem(WorkspaceItem it, int delta)
    {
        if (_ws == null) return;
        int i = _ws.Items.IndexOf(it), j = i + delta;
        if (i < 0 || j < 0 || j >= _ws.Items.Count) return;
        (_ws.Items[i], _ws.Items[j]) = (_ws.Items[j], _ws.Items[i]);
        Bind(_ws);
        Changed?.Invoke();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        int y = AutoScrollPosition.Y + 1;
        foreach (var r in Controls.OfType<ItemRow>())
        {
            r.SetBounds(1, y, ClientSize.Width - 2, Ui.S(54));
            y += r.Height;
        }
        AutoScrollMinSize = new Size(0, y - AutoScrollPosition.Y);
        base.OnLayout(levent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        BackColor = Theme.P.Surface;
        base.OnPaint(e);
        using var pen = new Pen(Theme.P.Border);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }
}

internal sealed class ItemRow : Control
{
    public WorkspaceItem Item { get; }
    private readonly Workspace _ws;
    private readonly Func<bool> _isSelected;
    private int _hoverZone = -1;
    public event Action? Toggle, Edit, Remove, MoveUp, MoveDown, Picked;

    public ItemRow(WorkspaceItem item, Workspace ws, Func<bool> isSelected)
    {
        Item = item;
        _ws = ws;
        _isSelected = isSelected;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    // zones: 0 toggle, 1 up, 2 down, 3 edit, 4 remove
    private Rectangle Zone(int i)
    {
        int s = Ui.S(30), y = (Height - s) / 2;
        if (i == 0) return new Rectangle(Ui.S(10), (Height - Ui.S(20)) / 2, Ui.S(36), Ui.S(20));
        return new Rectangle(Width - Ui.S(10) - (5 - i) * (s + Ui.S(2)), y, s, s);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var g = e.Graphics;
        bool sel = _isSelected();
        g.Clear(sel ? p.Selection : _hoverZone >= -1 && ClientRectangle.Contains(PointToClient(MousePosition)) ? p.SurfaceHover : p.Surface);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        // toggle
        var t = Zone(0);
        using (var path = Ui.Rounded(t, t.Height / 2))
        using (var b = new SolidBrush(Item.Enabled ? p.Accent : Ui.Blend(p.Border, p.Muted, 0.35f)))
            g.FillPath(b, path);
        int k = t.Height - Ui.S(6);
        using (var kb = new SolidBrush(Color.White))
            g.FillEllipse(kb, Item.Enabled ? t.Right - k - Ui.S(3) : t.X + Ui.S(3), t.Y + Ui.S(3), k, k);

        var problem = Launching.Check(Item);
        var fg = Item.Enabled ? p.Text : p.Muted;
        int x = Ui.S(58);
        using (var gf = Ui.IconFont(12f))
            TextRenderer.DrawText(g, KindIcons.Glyph(Item.Kind), gf, new Rectangle(x, 0, Ui.S(24), Height), problem != null ? p.Danger : Ui.ParseColor(_ws.Color), TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        x += Ui.S(32);
        int right = Zone(1).Left - Ui.S(8);
        TextRenderer.DrawText(g, Item.DisplayName, Ui.Bold, new Rectangle(x, Ui.S(8), right - x, Ui.S(20)), fg, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        string sub = problem != null ? problem.Title + " – " + problem.Hint
            : Texts.KindName(Item.Kind) + "  ·  " + (Item.Kind == ItemKind.Webseite ? string.Join(", ", Item.Urls) : Item.Target)
              + (Item.Layout == null ? "  ·  nicht angeordnet" : Item.Layout.Maximized ? "  ·  maximiert" : "")
              + (Item.AskBeforeStart ? "  ·  fragt vor dem Start" : "");
        TextRenderer.DrawText(g, sub, Ui.Small, new Rectangle(x, Ui.S(29), right - x, Ui.S(18)), problem != null ? p.Danger : p.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PathEllipsis);

        string[] glyphs = ["", "\uE70E", "\uE70D", "\uE70F", "\uE74D"];
        using var icf = Ui.IconFont(10f);
        for (int i = 1; i <= 4; i++)
        {
            var z = Zone(i);
            if (_hoverZone == i)
            {
                using var path = Ui.Rounded(z, Ui.S(6));
                using var hb = new SolidBrush(Ui.Blend(p.Surface, p.Text, 0.08f));
                g.FillPath(hb, path);
            }
            TextRenderer.DrawText(g, glyphs[i], icf, z, i == 4 ? p.Danger : p.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
        using var pen = new Pen(p.Border);
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    private int HitZone(Point pt)
    {
        for (int i = 0; i <= 4; i++) if (Zone(i).Contains(pt)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int z = HitZone(e.Location);
        Cursor = z >= 0 ? Cursors.Hand : Cursors.Default;
        if (z != _hoverZone) { _hoverZone = z; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hoverZone = -2; Invalidate(); }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        switch (HitZone(e.Location))
        {
            case 0: Toggle?.Invoke(); break;
            case 1: MoveUp?.Invoke(); break;
            case 2: MoveDown?.Invoke(); break;
            case 3: Edit?.Invoke(); break;
            case 4: Remove?.Invoke(); break;
            default: Picked?.Invoke(); break;
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (HitZone(e.Location) < 0) Edit?.Invoke();
    }
}
