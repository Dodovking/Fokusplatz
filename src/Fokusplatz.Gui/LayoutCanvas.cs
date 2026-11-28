using System.Drawing.Drawing2D;
using Fokusplatz.Core;

namespace Fokusplatz.Gui;

/// <summary>Miniature of one screen; arranged items are rectangles that can be moved and resized with the mouse.</summary>
public sealed class LayoutCanvas : Control, IThemed
{
    private enum Grip { None, Move, Left, Right, Top, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }

    private Workspace? _ws;
    private ScreenInfo? _screen;
    private WorkspaceItem? _drag;
    private Grip _grip;
    private Point _dragStart;
    private RelRect _startRect = RelRect.Full;

    public WorkspaceItem? Selected { get; private set; }
    public event Action? Changed;
    public event Action<WorkspaceItem?>? SelectionChanged;
    public event Action<WorkspaceItem, Point>? ContextRequested;

    public LayoutCanvas()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Font = Ui.Small;
    }

    public void Bind(Workspace ws, ScreenInfo screen)
    {
        _ws = ws;
        _screen = screen;
        Invalidate();
    }

    public void Select(WorkspaceItem? item)
    {
        Selected = item;
        Invalidate();
    }

    private bool OnThisScreen(WorkspaceItem i, bool primary) =>
        i.Enabled && i.Layout != null && (string.IsNullOrEmpty(i.Layout.Monitor) ? primary : string.Equals(i.Layout.Monitor, _screen?.DeviceName, StringComparison.OrdinalIgnoreCase));

    private IEnumerable<WorkspaceItem> Shown()
    {
        if (_ws == null || _screen == null) return [];
        var screens = WindowTools.Screens();
        bool primary = _screen.Primary;
        // Items saved for a screen that is not connected right now are shown on the main screen.
        return _ws.Items.Where(i => OnThisScreen(i, primary) ||
            primary && i.Enabled && i.Layout?.Monitor is { } m && !screens.Any(s => string.Equals(s.DeviceName, m, StringComparison.OrdinalIgnoreCase)));
    }

    private Rectangle ScreenArea()
    {
        double aspect = _screen == null || _screen.WorkArea.H == 0 ? 16.0 / 9 : (double)_screen.WorkArea.W / _screen.WorkArea.H;
        int pad = Ui.S(6);
        int w = Width - 2 * pad, h = (int)(w / aspect);
        if (h > Height - 2 * pad) { h = Height - 2 * pad; w = (int)(h * aspect); }
        return new Rectangle((Width - w) / 2, (Height - h) / 2, w, h);
    }

    private static Rectangle ToView(RelRect r, Rectangle area) =>
        new(area.X + (int)(r.X * area.Width), area.Y + (int)(r.Y * area.Height), Math.Max(4, (int)(r.W * area.Width)), Math.Max(4, (int)(r.H * area.Height)));

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = Theme.P;
        var g = e.Graphics;
        g.Clear(Ui.EffectiveBack(this));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var area = ScreenArea();
        using (var path = Ui.Rounded(area, Ui.S(6)))
        using (var b = new SolidBrush(p.Dark ? Color.FromArgb(12, 14, 18) : Color.FromArgb(229, 231, 235)))
        using (var pen = new Pen(p.Border, 2))
        {
            g.FillPath(b, path);
            g.DrawPath(pen, path);
        }
        // faint grid
        using (var grid = new Pen(Color.FromArgb(p.Dark ? 18 : 30, p.Muted)))
        {
            for (int i = 1; i < 4; i++)
            {
                int x = area.X + area.Width * i / 4, y = area.Y + area.Height * i / 4;
                g.DrawLine(grid, x, area.Y, x, area.Bottom);
                g.DrawLine(grid, area.X, y, area.Right, y);
            }
        }
        var color = _ws == null ? p.Accent : Ui.ParseColor(_ws.Color);
        var list = Shown().ToList();
        if (list.Count == 0)
        {
            TextRenderer.DrawText(g, "Noch keine Fenster angeordnet.\nWähle unten eine Vorlage oder übernimm die aktuellen Fensterpositionen.", Ui.Small, area, p.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak);
            return;
        }
        // selected last so it is on top
        foreach (var it in list.OrderBy(i => i == Selected))
        {
            var r = ToView(it.Layout!.Maximized ? RelRect.Full : it.Layout.Rect, area);
            r.Inflate(-Ui.S(2), -Ui.S(2));
            bool sel = it == Selected;
            using var path = Ui.Rounded(r, Ui.S(5));
            using var b = new SolidBrush(Ui.Blend(p.Surface, color, sel ? (p.Dark ? 0.45f : 0.30f) : (p.Dark ? 0.22f : 0.12f)));
            using var pen = new Pen(sel ? color : Ui.Blend(p.Border, color, 0.5f), sel ? 2f : 1f);
            g.FillPath(b, path);
            g.DrawPath(pen, path);
            var titleBar = new Rectangle(r.X + Ui.S(6), r.Y + Ui.S(4), r.Width - Ui.S(12), Ui.S(18));
            using (var gf = Ui.IconFont(8f))
                TextRenderer.DrawText(g, KindIcons.Glyph(it.Kind), gf, new Rectangle(titleBar.X, titleBar.Y, Ui.S(16), titleBar.Height), p.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, it.DisplayName + (it.Layout.Maximized ? " (maximiert)" : ""), Ui.Small,
                new Rectangle(titleBar.X + Ui.S(18), titleBar.Y, titleBar.Width - Ui.S(18), titleBar.Height), p.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (sel && !it.Layout.Maximized)
            {
                using var gb = new SolidBrush(color);
                foreach (var pt in new[] { new Point(r.Right, r.Bottom), new Point(r.Left, r.Top), new Point(r.Right, r.Top), new Point(r.Left, r.Bottom) })
                    g.FillEllipse(gb, pt.X - Ui.S(4), pt.Y - Ui.S(4), Ui.S(8), Ui.S(8));
            }
        }
    }

    private (WorkspaceItem? item, Grip grip) HitTest(Point pt)
    {
        var area = ScreenArea();
        int t = Ui.S(7);
        foreach (var it in Shown().OrderByDescending(i => i == Selected))
        {
            var r = ToView(it.Layout!.Maximized ? RelRect.Full : it.Layout.Rect, area);
            var outer = Rectangle.Inflate(r, t, t);
            if (!outer.Contains(pt)) continue;
            if (it.Layout.Maximized) return (it, Grip.Move);
            bool l = Math.Abs(pt.X - r.Left) <= t, ri = Math.Abs(pt.X - r.Right) <= t, tp = Math.Abs(pt.Y - r.Top) <= t, b = Math.Abs(pt.Y - r.Bottom) <= t;
            var grip = (l, ri, tp, b) switch
            {
                (true, _, true, _) => Grip.TopLeft,
                (_, true, true, _) => Grip.TopRight,
                (true, _, _, true) => Grip.BottomLeft,
                (_, true, _, true) => Grip.BottomRight,
                (true, _, _, _) => Grip.Left,
                (_, true, _, _) => Grip.Right,
                (_, _, true, _) => Grip.Top,
                (_, _, _, true) => Grip.Bottom,
                _ => Grip.Move,
            };
            if (grip != Grip.Move || r.Contains(pt)) return (it, grip);
        }
        return (null, Grip.None);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var (item, grip) = HitTest(e.Location);
        if (item != Selected) { Selected = item; SelectionChanged?.Invoke(item); Invalidate(); }
        if (item == null) return;
        if (e.Button == MouseButtons.Right) { ContextRequested?.Invoke(item, e.Location); return; }
        _drag = item;
        _grip = grip;
        _dragStart = e.Location;
        _startRect = item.Layout!.Rect;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_drag == null)
        {
            var (_, grip) = HitTest(e.Location);
            Cursor = grip switch
            {
                Grip.Left or Grip.Right => Cursors.SizeWE,
                Grip.Top or Grip.Bottom => Cursors.SizeNS,
                Grip.TopLeft or Grip.BottomRight => Cursors.SizeNWSE,
                Grip.TopRight or Grip.BottomLeft => Cursors.SizeNESW,
                Grip.Move => Cursors.SizeAll,
                _ => Cursors.Default,
            };
            return;
        }
        var area = ScreenArea();
        double dx = (double)(e.X - _dragStart.X) / area.Width, dy = (double)(e.Y - _dragStart.Y) / area.Height;
        var s = _startRect;
        double x = s.X, y = s.Y, w = s.W, h = s.H;
        if (_drag.Layout!.Maximized)
        {
            if (Math.Abs(e.X - _dragStart.X) + Math.Abs(e.Y - _dragStart.Y) < Ui.S(8)) return;
            _drag.Layout.Maximized = false;
            _startRect = s = new RelRect(0.1, 0.1, 0.8, 0.8);
            x = s.X; y = s.Y; w = s.W; h = s.H;
        }
        switch (_grip)
        {
            case Grip.Move: x += dx; y += dy; break;
            case Grip.Left: x += dx; w -= dx; break;
            case Grip.Right: w += dx; break;
            case Grip.Top: y += dy; h -= dy; break;
            case Grip.Bottom: h += dy; break;
            case Grip.TopLeft: x += dx; w -= dx; y += dy; h -= dy; break;
            case Grip.TopRight: w += dx; y += dy; h -= dy; break;
            case Grip.BottomLeft: x += dx; w -= dx; h += dy; break;
            case Grip.BottomRight: w += dx; h += dy; break;
        }
        var r = new RelRect(x, y, w, h);
        _drag.Layout.Rect = (ModifierKeys.HasFlag(Keys.Alt) ? r.Clamp() : r.Snap(0.025));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag != null)
        {
            _drag = null;
            Changed?.Invoke();
        }
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        var (item, _) = HitTest(e.Location);
        if (item?.Layout == null) return;
        item.Layout.Maximized = !item.Layout.Maximized;
        Invalidate();
        Changed?.Invoke();
    }
}
