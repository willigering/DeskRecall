namespace DeskRecall.Conversion;

/// <summary>Einfaches Rechteck in geräteunabhängigen Pixeln (DIP).</summary>
public readonly record struct RectD(double X, double Y, double Width, double Height)
{
    public double Left => X;
    public double Top => Y;
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public double CenterX => X + Width / 2.0;
    public double CenterY => Y + Height / 2.0;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static RectD FromCenter(double centerX, double centerY, double width, double height)
        => new(centerX - width / 2.0, centerY - height / 2.0, width, height);

    public static RectD FromLtrb(double left, double top, double right, double bottom)
        => new(left, top, Math.Max(0, right - left), Math.Max(0, bottom - top));

    public RectD Offset(double dx, double dy) => new(X + dx, Y + dy, Width, Height);

    public RectD Inflate(double padding) => Inflate(padding, padding, padding, padding);

    public RectD Inflate(double left, double top, double right, double bottom)
        => new(X - left, Y - top, Width + left + right, Height + top + bottom);

    public bool Contains(double x, double y)
        => x >= Left && x <= Right && y >= Top && y <= Bottom;

    public bool Intersects(RectD other)
        => Left < other.Right && Right > other.Left && Top < other.Bottom && Bottom > other.Top;

    public bool IsFullyInside(RectD bounds)
        => Left >= bounds.Left && Top >= bounds.Top && Right <= bounds.Right && Bottom <= bounds.Bottom;

    /// <summary>Verschiebt das Rechteck, damit es vollständig in <paramref name="bounds"/> liegt. Schrumpft nur, wenn es größer als der Bereich ist.</summary>
    public RectD ClampInside(RectD bounds)
    {
        var w = Math.Min(Width, bounds.Width);
        var h = Math.Min(Height, bounds.Height);
        var x = X;
        var y = Y;
        if (x < bounds.Left) x = bounds.Left;
        if (y < bounds.Top) y = bounds.Top;
        if (x + w > bounds.Right) x = bounds.Right - w;
        if (y + h > bounds.Bottom) y = bounds.Bottom - h;
        return new RectD(x, y, w, h);
    }

    public static RectD Union(params RectD[] rects) => Union((IEnumerable<RectD>)rects);

    public static RectD Union(IEnumerable<RectD> rects)
    {
        var any = false;
        double l = 0, t = 0, r = 0, b = 0;
        foreach (var rect in rects)
        {
            if (rect.IsEmpty) continue;
            if (!any)
            {
                l = rect.Left; t = rect.Top; r = rect.Right; b = rect.Bottom;
                any = true;
            }
            else
            {
                l = Math.Min(l, rect.Left);
                t = Math.Min(t, rect.Top);
                r = Math.Max(r, rect.Right);
                b = Math.Max(b, rect.Bottom);
            }
        }
        return any ? FromLtrb(l, t, r, b) : default;
    }
}

public enum Slot { Top, Right, Bottom, Left }

public enum ExpandDirection { Right, Left, Down, Up }

public readonly record struct TileRect(string Id, RectD Bounds, bool IsActive);
