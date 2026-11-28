namespace Fokusplatz.Core;

public enum LayoutTemplate { Nebeneinander, HauptUndSeite, DreiSpalten, Raster, Vollbild }

public static class Layouts
{
    public static string Name(LayoutTemplate t) => t switch
    {
        LayoutTemplate.Nebeneinander => "Zwei nebeneinander",
        LayoutTemplate.HauptUndSeite => "Hauptfenster + Seite",
        LayoutTemplate.DreiSpalten => "Drei Spalten",
        LayoutTemplate.Raster => "Raster",
        _ => "Alle maximiert",
    };

    /// <summary>Rectangles for <paramref name="count"/> windows; templates with fewer slots than windows reuse the last column/row.</summary>
    public static IReadOnlyList<RelRect> Compute(LayoutTemplate t, int count)
    {
        if (count <= 0) return [];
        var list = new List<RelRect>(count);
        switch (t)
        {
            case LayoutTemplate.Nebeneinander:
                if (count == 1) { list.Add(RelRect.Full); break; }
                list.Add(new RelRect(0, 0, 0.5, 1));
                list.AddRange(Stack(0.5, 0.5, count - 1));
                break;
            case LayoutTemplate.HauptUndSeite:
                if (count == 1) { list.Add(RelRect.Full); break; }
                list.Add(new RelRect(0, 0, 2.0 / 3, 1));
                list.AddRange(Stack(2.0 / 3, 1.0 / 3, count - 1));
                break;
            case LayoutTemplate.DreiSpalten:
                int cols = Math.Min(3, count);
                for (int c = 0; c < cols; c++)
                {
                    int inCol = c < cols - 1 ? 1 : count - (cols - 1);
                    list.AddRange(Stack((double)c / cols, 1.0 / cols, inCol));
                }
                break;
            case LayoutTemplate.Raster:
                int gc = (int)Math.Ceiling(Math.Sqrt(count));
                int gr = (int)Math.Ceiling((double)count / gc);
                for (int i = 0; i < count; i++)
                {
                    int r = i / gc, c = i % gc;
                    int inRow = r < gr - 1 ? gc : count - gc * (gr - 1);
                    list.Add(new RelRect((double)c / inRow, (double)r / gr, 1.0 / inRow, 1.0 / gr));
                }
                break;
            default:
                for (int i = 0; i < count; i++) list.Add(RelRect.Full);
                break;
        }
        return list;
    }

    private static IEnumerable<RelRect> Stack(double x, double w, int n)
    {
        for (int i = 0; i < n; i++) yield return new RelRect(x, (double)i / n, w, 1.0 / n);
    }

    /// <summary>Applies a template to all enabled items that are arranged (or all enabled items if none is arranged yet).</summary>
    public static void Apply(Workspace ws, LayoutTemplate t, string? monitor)
    {
        var items = ws.Items.Where(i => i.Enabled && i.Layout != null).ToList();
        if (items.Count == 0) items = ws.Items.Where(i => i.Enabled).ToList();
        var rects = Compute(t, items.Count);
        for (int i = 0; i < items.Count; i++)
            items[i].Layout = new WindowLayout { Rect = rects[i], Maximized = t == LayoutTemplate.Vollbild, Monitor = monitor };
    }
}

public sealed record ScreenInfo(string DeviceName, PixelRect Bounds, PixelRect WorkArea, bool Primary);

public static class Screens
{
    /// <summary>Picks the saved screen; falls back to the main screen. <paramref name="fallback"/> is true when the saved screen is missing.</summary>
    public static ScreenInfo Pick(IReadOnlyList<ScreenInfo> screens, string? monitor, out bool fallback)
    {
        fallback = false;
        if (screens.Count == 0) throw new InvalidOperationException("Kein Bildschirm gefunden.");
        var primary = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        if (string.IsNullOrEmpty(monitor)) return primary;
        var hit = screens.FirstOrDefault(s => string.Equals(s.DeviceName, monitor, StringComparison.OrdinalIgnoreCase));
        if (hit != null) return hit;
        fallback = true;
        return primary;
    }

    /// <summary>The screen that contains most of <paramref name="r"/>.</summary>
    public static ScreenInfo ForRect(IReadOnlyList<ScreenInfo> screens, PixelRect r)
    {
        var best = screens.OrderByDescending(s => s.Bounds.IntersectionArea(r)).First();
        if (best.Bounds.IntersectionArea(r) > 0) return best;
        int cx = r.X + r.W / 2, cy = r.Y + r.H / 2;
        return screens.FirstOrDefault(s => s.Bounds.Contains(cx, cy)) ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
    }

    public static string Label(IReadOnlyList<ScreenInfo> screens, ScreenInfo s)
    {
        int i = screens.ToList().FindIndex(x => x.DeviceName == s.DeviceName) + 1;
        return $"Bildschirm {i}" + (s.Primary ? " (Hauptbildschirm)" : "") + $" – {s.Bounds.W}×{s.Bounds.H}";
    }
}
