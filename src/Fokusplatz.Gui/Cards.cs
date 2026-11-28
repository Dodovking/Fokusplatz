using System.Drawing.Drawing2D;
using Fokusplatz.Core;

namespace Fokusplatz.Gui;

internal static class KindIcons
{
    public static string Glyph(ItemKind k) => k switch
    {
        ItemKind.Programm => "\uE7C4",
        ItemKind.Datei => "\uE8A5",
        ItemKind.Ordner => "\uE8B7",
        _ => "\uE774",
    };
}

/// <summary>One workspace in the overview: symbol, name, items and the start button.</summary>
public sealed class WorkspaceCard : Card
{
    private readonly Workspace _ws;
    private readonly int _missing;
    private readonly bool _hotkeyFailed;
    private readonly FlatButton _start = new("\uE768  Starten", ButtonKind.Primary);
    private readonly FlatButton _edit = new("Bearbeiten");
    private readonly FlatButton _more = new("\uE712", ButtonKind.Ghost);

    public event Action? StartClicked;
    public event Action? EditClicked;
    public event Action<Point>? MenuClicked;

    public WorkspaceCard(Workspace ws, bool hotkeyFailed)
    {
        _ws = ws;
        _hotkeyFailed = hotkeyFailed;
        _missing = ws.Items.Count(i => i.Enabled && Launching.Check(i) != null);
        Height = Ui.S(124);
        Cursor = Cursors.Hand;
        _start.Font = new Font("Segoe UI", 9.75f);
        _start.Text = "▶  Starten";
        _start.FitWidth(Ui.S(110));
        _more.Font = Ui.IconFont(10f);
        _more.Width = Ui.S(36);
        _start.Click += (_, _) => StartClicked?.Invoke();
        _edit.Click += (_, _) => EditClicked?.Invoke();
        _more.Click += (_, _) => MenuClicked?.Invoke(new Point(_more.Left, _more.Bottom));
        Controls.AddRange([_start, _edit, _more]);
        DoubleClick += (_, _) => StartClicked?.Invoke();
        MouseUp += (_, e) => { if (e.Button == MouseButtons.Right) MenuClicked?.Invoke(e.Location); else if (e.Button == MouseButtons.Left && e.Clicks == 1) EditClicked?.Invoke(); };
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        int y = Ui.S(22);
        _more.Location = new Point(Width - Ui.S(18) - _more.Width, y);
        _edit.Location = new Point(_more.Left - Ui.S(6) - _edit.Width, y);
        _start.Location = new Point(_edit.Left - Ui.S(8) - _start.Width, y);
    }

    protected override void PaintContent(Graphics g)
    {
        var p = Theme.P;
        var color = Ui.ParseColor(_ws.Color);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        // color strip
        using (var path = Ui.Rounded(new Rectangle(0, 0, Ui.S(10), Height - 1), Ui.S(5)))
        using (var b = new SolidBrush(color))
        {
            g.SetClip(new Rectangle(0, 0, Ui.S(5), Height));
            g.FillPath(b, path);
            g.ResetClip();
        }
        // symbol bubble
        var bubble = new Rectangle(Ui.S(22), Ui.S(20), Ui.S(44), Ui.S(44));
        using (var b = new SolidBrush(Ui.Blend(p.Surface, color, p.Dark ? 0.35f : 0.16f))) g.FillEllipse(b, bubble);
        using (var f = Ui.IconFont(15f))
            TextRenderer.DrawText(g, _ws.Symbol, f, bubble, color, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

        int x = Ui.S(80), right = _start.Left - Ui.S(12);
        TextRenderer.DrawText(g, _ws.Name, Ui.CardTitle, new Rectangle(x, Ui.S(18), right - x, Ui.S(24)), p.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var sub = _ws.Summary;
        if (!string.IsNullOrWhiteSpace(_ws.Description)) sub = _ws.Description.Trim().Replace("\r", " ").Replace("\n", " ") + "  ·  " + sub;
        TextRenderer.DrawText(g, sub, Ui.Small, new Rectangle(x, Ui.S(44), right - x, Ui.S(20)), p.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // item chips
        int cx = x, cy = Ui.S(78), maxX = Width - Ui.S(18);
        using var chipFont = Ui.Small;
        using var glyphFont = Ui.IconFont(8.5f);
        var items = _ws.Items.Where(i => i.Enabled).ToList();
        for (int i = 0; i < items.Count; i++)
        {
            var it = items[i];
            bool bad = Launching.Check(it) != null;
            var name = it.DisplayName;
            if (name.Length > 28) name = name[..27] + "…";
            int tw = TextRenderer.MeasureText(name, chipFont, Size.Empty, TextFormatFlags.NoPrefix).Width;
            int w = tw + Ui.S(34);
            int restW = Ui.S(70);
            if (cx + w > maxX - (i < items.Count - 1 ? restW : 0))
            {
                DrawChip(g, $"+{items.Count - i} weitere", null, chipFont, glyphFont, cx, cy, false);
                break;
            }
            DrawChip(g, name, KindIcons.Glyph(it.Kind), chipFont, glyphFont, cx, cy, bad);
            cx += w + Ui.S(6);
        }
        if (items.Count == 0)
            TextRenderer.DrawText(g, "Noch leer – klicke auf „Bearbeiten“, um Programme, Dateien oder Webseiten hinzuzufügen.", chipFont, new Point(x, cy + Ui.S(4)), p.Muted);

        // badges on the right of the title line
        var badges = new List<(string text, Color color)>();
        if (_missing > 0) badges.Add((_missing == 1 ? "1 Element fehlt" : $"{_missing} Elemente fehlen", p.Danger));
        if (!string.IsNullOrEmpty(_ws.Hotkey)) badges.Add((_ws.Hotkey + (_hotkeyFailed ? " (belegt)" : ""), _hotkeyFailed ? p.Warning : p.Muted));
        int bx = x + Math.Min(TextRenderer.MeasureText(_ws.Name, Ui.CardTitle).Width, right - x - Ui.S(200)) + Ui.S(10);
        foreach (var (text, c) in badges)
        {
            int bw = TextRenderer.MeasureText(text, chipFont).Width + Ui.S(14);
            if (bx + bw > right) break;
            var r = new Rectangle(bx, Ui.S(21), bw, Ui.S(20));
            using var path = Ui.Rounded(r, Ui.S(10));
            using var b = new SolidBrush(Ui.Blend(p.Surface, c, p.Dark ? 0.25f : 0.12f));
            g.FillPath(b, path);
            TextRenderer.DrawText(g, text, chipFont, r, c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            bx += bw + Ui.S(6);
        }
    }

    private static void DrawChip(Graphics g, string text, string? glyph, Font f, Font gf, int x, int y, bool bad)
    {
        var p = Theme.P;
        int tw = TextRenderer.MeasureText(text, f, Size.Empty, TextFormatFlags.NoPrefix).Width;
        int w = tw + (glyph == null ? Ui.S(16) : Ui.S(34));
        var r = new Rectangle(x, y, w, Ui.S(26));
        using var path = Ui.Rounded(r, Ui.S(13));
        using var b = new SolidBrush(bad ? Ui.Blend(p.Surface, p.Danger, p.Dark ? 0.22f : 0.08f) : p.Back);
        g.FillPath(b, path);
        using var pen = new Pen(bad ? Ui.Blend(p.Border, p.Danger, 0.6f) : p.Border);
        g.DrawPath(pen, path);
        int tx = x + Ui.S(8);
        if (glyph != null)
        {
            TextRenderer.DrawText(g, glyph, gf, new Rectangle(tx, y, Ui.S(18), r.Height), bad ? p.Danger : p.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
            tx += Ui.S(20);
        }
        TextRenderer.DrawText(g, text, f, new Rectangle(tx, y, tw + Ui.S(4), r.Height), bad ? p.Danger : p.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }
}

/// <summary>One start in the activity list.</summary>
public sealed class RunCard : Card
{
    private readonly RunRecord _run;
    private int LineH => Ui.S(24);

    public RunCard(RunRecord run)
    {
        _run = run;
        int lines = run.Items.Count + run.Notes.Count;
        Height = Ui.S(64) + lines * LineH + Ui.S(10);
    }

    protected override void PaintContent(Graphics g)
    {
        var p = Theme.P;
        int x = Ui.S(20), w = Width - Ui.S(40);
        TextRenderer.DrawText(g, _run.WorkspaceName, Ui.Section, new Point(x, Ui.S(14)), p.Text, TextFormatFlags.NoPrefix);
        var when = Ui.Relative(_run.Started);
        var tw = TextRenderer.MeasureText(when, Ui.Small).Width;
        TextRenderer.DrawText(g, when, Ui.Small, new Point(Width - Ui.S(20) - tw, Ui.S(16)), p.Muted);
        TextRenderer.DrawText(g, _run.Summary, Ui.Small, new Point(x, Ui.S(36)), _run.Problems > 0 ? p.Warning : p.Success);
        int y = Ui.S(62);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        foreach (var it in _run.Items)
        {
            using (var b = new SolidBrush(Ui.StatusColor(it.Status))) g.FillEllipse(b, x, y + Ui.S(7), Ui.S(8), Ui.S(8));
            TextRenderer.DrawText(g, it.Name, Ui.Base, new Rectangle(x + Ui.S(16), y, Ui.S(240), LineH), p.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            var status = ItemResult.StatusText(it.Status) + (it.Message.Length > 0 ? " – " + it.Message : "");
            TextRenderer.DrawText(g, status, Ui.Small, new Rectangle(x + Ui.S(264), y, w - Ui.S(264), LineH), p.Muted, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter);
            y += LineH;
        }
        foreach (var n in _run.Notes)
        {
            TextRenderer.DrawText(g, "ⓘ  " + n, Ui.Small, new Rectangle(x, y, w, LineH), p.Warning, TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter);
            y += LineH;
        }
    }
}
