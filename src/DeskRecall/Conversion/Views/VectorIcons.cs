using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using DeskRecall.Conversion;

namespace DeskRecall.Conversion.Ui.Views;

internal static class VectorIcons
{
    public static FrameworkElement ForCategory(CategoryKind kind, double size = 34)
        => kind switch
        {
            CategoryKind.Video => Video(size),
            CategoryKind.Audio => Audio(size),
            CategoryKind.Image => Image(size),
            _ => More(size)
        };

    public static FrameworkElement Video(double size)
    {
        var c = Box();
        c.Children.Add(RoundRect(3.2, 4.2, 17.6, 15.6, 2.2, stroke: 1.7));
        // Perforation links und rechts
        for (var i = 0; i < 5; i++)
        {
            var y = 6.0 + i * 2.6;
            c.Children.Add(RoundRect(5.0, y, 1.5, 1.5, 0.3, fill: true));
            c.Children.Add(RoundRect(17.5, y, 1.5, 1.5, 0.3, fill: true));
        }
        c.Children.Add(Triangle(11.2, 8.4, 11.2, 15.6, 16.4, 12.0));
        return Wrap(c, size);
    }

    public static FrameworkElement Audio(double size)
    {
        var c = Box();
        // Wellenform: sieben Balken
        double[] heights = [6, 11, 16, 20, 13, 8, 5];
        const double barW = 1.8;
        const double gap = 1.35;
        var total = heights.Length * barW + (heights.Length - 1) * gap;
        var x0 = (24 - total) / 2;
        for (var i = 0; i < heights.Length; i++)
        {
            var h = heights[i] * 0.72;
            var x = x0 + i * (barW + gap);
            var y = 12 - h / 2;
            c.Children.Add(RoundRect(x, y, barW, h, 0.85, fill: true));
        }
        return Wrap(c, size);
    }

    public static FrameworkElement Image(double size)
    {
        var c = Box();
        c.Children.Add(RoundRect(3.2, 4.4, 17.6, 15.2, 2.0, stroke: 1.7));
        // Sonne
        var sun = new Ellipse
        {
            Width = 3.6,
            Height = 3.6,
            Fill = Brushes.White
        };
        Canvas.SetLeft(sun, 14.6);
        Canvas.SetTop(sun, 7.0);
        c.Children.Add(sun);
        // Berge
        var mountains = new Path
        {
            Fill = Brushes.White,
            Data = Geometry.Parse("M4.6,18.8 L9.4,12.2 L12.4,15.6 L16.2,10.6 L19.4,18.8 Z")
        };
        c.Children.Add(mountains);
        return Wrap(c, size);
    }

    public static FrameworkElement Document(double size)
    {
        var c = Box();
        c.Children.Add(RoundRect(5.2, 3.4, 13.6, 17.2, 2.0, stroke: 1.7));
        for (var i = 0; i < 4; i++)
            c.Children.Add(RoundRect(8.2, 8.2 + i * 2.7, i == 3 ? 5.0 : 7.6, 1.4, 0.5, fill: true));
        return Wrap(c, size);
    }

    public static FrameworkElement More(double size)
    {
        var c = Box();
        for (var i = 0; i < 3; i++)
        {
            var dot = new Ellipse { Width = 2.6, Height = 2.6, Fill = Brushes.White };
            Canvas.SetLeft(dot, 6.1 + i * 4.6);
            Canvas.SetTop(dot, 10.7);
            c.Children.Add(dot);
        }
        return Wrap(c, size);
    }

    static Canvas Box() => new() { Width = 24, Height = 24, SnapsToDevicePixels = true };

    static FrameworkElement Wrap(Canvas canvas, double size)
        => new Viewbox
        {
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            Child = canvas,
            IsHitTestVisible = false,
            SnapsToDevicePixels = true
        };

    static FrameworkElement RoundRect(double x, double y, double w, double h, double r, bool fill = false, double stroke = 0)
    {
        var rect = new Rectangle
        {
            Width = w,
            Height = h,
            RadiusX = r,
            RadiusY = r,
            Fill = fill ? Brushes.White : Brushes.Transparent,
            Stroke = fill && stroke <= 0 ? null : Brushes.White,
            StrokeThickness = stroke > 0 ? stroke : 0,
            SnapsToDevicePixels = true
        };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        return rect;
    }

    static Polygon Triangle(double x1, double y1, double x2, double y2, double x3, double y3)
        => new()
        {
            Points = [new Point(x1, y1), new Point(x2, y2), new Point(x3, y3)],
            Fill = Brushes.White,
            SnapsToDevicePixels = true
        };
}
