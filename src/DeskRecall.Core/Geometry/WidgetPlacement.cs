using DeskRecall.Core.Models;

namespace DeskRecall.Core.Geometry;

/// <summary>Arbeitsfläche in geräteunabhängigen Pixeln (Left/Top inklusiv, Right/Bottom exklusiv).</summary>
public readonly record struct WorkRect(double Left, double Top, double Right, double Bottom)
{
    public double Width => Right - Left;
    public double Height => Bottom - Top;

    public static WorkRect FromSize(double left, double top, double width, double height) =>
        new(left, top, left + width, top + height);
}

/// <summary>Linke obere Ecke des Widgets.</summary>
public readonly record struct WidgetSlot(double Left, double Top);

/// <summary>
/// Das Widget bleibt am Rand der Arbeitsfläche. <c>Along</c> ist die Lage der Mitte
/// entlang dieses Rands: 0 am Anfang (oben bzw. links), 1 am Ende, 0,5 in der Mitte.
/// </summary>
public static class WidgetPlacement
{
    public const double DefaultAlong = 0.5;

    public static bool IsVertical(WidgetDock edge) => edge is WidgetDock.Left or WidgetDock.Right;

    public static double NormalizeAlong(double along)
    {
        if (double.IsNaN(along) || double.IsInfinity(along)) return DefaultAlong;
        return Math.Clamp(along, 0, 1);
    }

    /// <summary>
    /// Kante, an der das frei gezogene Rechteck am nächsten liegt.
    /// Liegt die aktuelle Kante höchstens <paramref name="hysteresis"/> weiter weg, bleibt sie.
    /// </summary>
    public static WidgetDock NearestEdge(WorkRect work, double left, double top, double width, double height, WidgetDock current, double hysteresis = 36)
    {
        var right = left + width;
        var bottom = top + height;
        return Choose(current, hysteresis, edge => edge switch
        {
            WidgetDock.Left => left - work.Left,
            WidgetDock.Right => work.Right - right,
            WidgetDock.Top => top - work.Top,
            _ => work.Bottom - bottom,
        });
    }

    /// <summary>
    /// Kante, der der Zeiger am nächsten ist. Die Entscheidung hängt nur vom Zeiger ab:
    /// in der Ecke würde sonst der Seitenwechsel die Widget-Größe drehen und die Kante
    /// im nächsten Schritt wieder umspringen. Die aktuelle Kante bleibt, solange sie
    /// höchstens <paramref name="hysteresis"/> weiter weg ist. Bei gleichem Abstand
    /// gewinnt die aktuelle Kante, sonst links vor rechts vor oben vor unten.
    /// </summary>
    public static WidgetDock NearestEdge(WorkRect work, double x, double y, WidgetDock current, double hysteresis = 36) =>
        Choose(current, hysteresis, edge => edge switch
        {
            WidgetDock.Left => x - work.Left,
            WidgetDock.Right => work.Right - x,
            WidgetDock.Top => y - work.Top,
            _ => work.Bottom - y,
        });

    static WidgetDock Choose(WidgetDock current, double hysteresis, Func<WidgetDock, double> distance)
    {
        var best = current;
        var bestDistance = double.MaxValue;
        foreach (var edge in new[] { WidgetDock.Left, WidgetDock.Right, WidgetDock.Top, WidgetDock.Bottom })
        {
            var value = distance(edge);
            if (value < bestDistance)
            {
                bestDistance = value;
                best = edge;
            }
        }
        return distance(current) <= bestDistance + hysteresis ? current : best;
    }

    /// <summary>Lage der Mitte entlang der Kante, 0…1.</summary>
    public static double AlongFromCenter(WorkRect work, WidgetDock edge, double centerX, double centerY)
    {
        if (IsVertical(edge))
            return work.Height <= 0 ? DefaultAlong : NormalizeAlong((centerY - work.Top) / work.Height);
        return work.Width <= 0 ? DefaultAlong : NormalizeAlong((centerX - work.Left) / work.Width);
    }

    /// <summary>Setzt das Widget bündig an die Kante und schiebt es so weit, wie <paramref name="along"/> sagt. Es bleibt in der Arbeitsfläche.</summary>
    public static WidgetSlot Place(WorkRect work, WidgetDock edge, double along, double width, double height, double margin)
    {
        along = NormalizeAlong(along);
        width = Math.Max(0, width);
        height = Math.Max(0, height);
        margin = Math.Max(0, margin);

        if (IsVertical(edge))
        {
            var travel = Math.Max(0, work.Height - height);
            var center = work.Top + along * work.Height;
            var top = Clamp(center - height / 2, work.Top, work.Top + travel);
            var inset = edge == WidgetDock.Right ? work.Right - width - margin : work.Left + margin;
            var left = Clamp(inset, work.Left, Math.Max(work.Left, work.Right - width));
            return new WidgetSlot(left, top);
        }

        var travelX = Math.Max(0, work.Width - width);
        var centerX = work.Left + along * work.Width;
        var x = Clamp(centerX - width / 2, work.Left, work.Left + travelX);
        var insetY = edge == WidgetDock.Bottom ? work.Bottom - height - margin : work.Top + margin;
        var y = Clamp(insetY, work.Top, Math.Max(work.Top, work.Bottom - height));
        return new WidgetSlot(x, y);
    }

    /// <summary>Zieht das Rechteck an die nächste Kante und merkt sich die Lage entlang dieser Kante.</summary>
    public static (WidgetDock Edge, double Along, WidgetSlot Slot) Snap(
        WorkRect work, WidgetDock current, double desiredLeft, double desiredTop, double width, double height, double margin, double hysteresis = 36)
    {
        var edge = NearestEdge(work, desiredLeft, desiredTop, width, height, current, hysteresis);
        var along = AlongFromCenter(work, edge, desiredLeft + width / 2, desiredTop + height / 2);
        return (edge, along, Place(work, edge, along, width, height, margin));
    }

    static double Clamp(double value, double min, double max) => min > max ? min : Math.Clamp(value, min, max);
}
