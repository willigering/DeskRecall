using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DeskRecall.Conversion.Ui.Views;

/// <summary>
/// Farben und Flächen des Umwandeln-Menüs – übernommen aus dem Desk-Control-Design (Themes/Theme.xaml):
/// dunkle Karten, Lila-Akzent, Segoe UI, Eckenradius 8. Kein Leuchten, nur ein ruhiger Schatten.
/// </summary>
internal static class Theme
{
    /// <summary>Desk Control UiFont.</summary>
    public static readonly FontFamily Inter = new("Segoe UI Variable Text, Segoe UI");

    // Desk Control: AccentColor #8B6CF0, AccentLightColor #A78BFA, TextBrush #F2F0F7, TextDimBrush #A9A4B8
    public static readonly Color Lilac = Color.FromRgb(0xA7, 0x8B, 0xFA);
    public static readonly Color LilacDeep = Color.FromRgb(0x8B, 0x6C, 0xF0);
    public static readonly Color LilacBorder = Color.FromRgb(0xA7, 0x8B, 0xFA);
    public static readonly Color EstimateText = Color.FromRgb(0xF2, 0xF0, 0xF7);
    public static readonly Color TagText = Color.FromRgb(0xC9, 0xB8, 0xFF);
    public static readonly Color SelectionFill = Color.FromArgb(0x55, 0x8B, 0x6C, 0xF0);
    public static readonly Color SelectionBorder = Color.FromRgb(0x8B, 0x6C, 0xF0);

    public static readonly Brush LilacBrush = new SolidColorBrush(Lilac);
    public static readonly Brush LilacBorderBrush = new SolidColorBrush(LilacBorder);
    public static readonly Brush EstimateBrush = new SolidColorBrush(EstimateText);
    public static readonly Brush TagBrush = new SolidColorBrush(TagText);
    public static readonly Brush WhiteBrush = Brushes.White;
    public static readonly Brush MuteBrush = new SolidColorBrush(Color.FromRgb(0xA9, 0xA4, 0xB8));

    public static readonly Brush InactiveBorder = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
    public static readonly Brush SubtleBorder = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

    static readonly Brush ActiveBorder = new SolidColorBrush(Color.FromRgb(0xB7, 0xA0, 0xFB));
    static readonly Brush CardFill = new SolidColorBrush(Color.FromArgb(0xF4, 0x25, 0x21, 0x2F));
    static readonly Brush PanelSolid = new SolidColorBrush(Color.FromRgb(0x1E, 0x1B, 0x26));

    static Theme()
    {
        foreach (var b in new[] { LilacBrush, LilacBorderBrush, EstimateBrush, TagBrush, MuteBrush, InactiveBorder, SubtleBorder, ActiveBorder, CardFill, PanelSolid })
            b.Freeze();
    }

    /// <summary>Kontur wie bei den Desk-Control-Karten: aktiv Lila, sonst feine helle Linie.</summary>
    public static Brush Rim(bool active) => active ? ActiveBorder : InactiveBorder;

    /// <summary>Flache Kartenfläche (kein Glas, kein Glanz). Maße bleiben für die Kompatibilität erhalten.</summary>
    public static Brush GlassSurface(double w, double h, double radius, Brush baseFill, double gloss = 0.5, bool deep = false) => baseFill;

    public static Brush GlossyButtonFill(bool accent) => accent ? ActiveFill() : InactiveFill();

    /// <summary>Schatten der Desk-Control-Dialoge.</summary>
    public static DropShadowEffect WindowShadow() => new()
    {
        Color = Colors.Black,
        BlurRadius = 24,
        ShadowDepth = 4,
        Direction = 270,
        Opacity = 0.5,
        RenderingBias = RenderingBias.Performance
    };

    /// <summary>Desk Control CardBrush (#262230), fast deckend, damit Text auf jedem Hintergrund lesbar bleibt.</summary>
    public static Brush InactiveFill() => CardFill;

    public static Brush PanelFill() => PanelSolid;

    public static DropShadowEffect TextShadow() => new()
    {
        Color = Colors.Black,
        BlurRadius = 4,
        ShadowDepth = 0,
        Opacity = 0.8
    };

    /// <summary>Desk Control AccentGradient (#A78BFA → #7C5CE6), wie die Hauptschaltflächen.</summary>
    public static Brush ActiveFill()
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xA7, 0x8B, 0xFA), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x7C, 0x5C, 0xE6), 1));
        brush.Freeze();
        return brush;
    }

    public static DropShadowEffect IdleShadow() => new()
    {
        Color = Colors.Black,
        BlurRadius = 12,
        ShadowDepth = 2,
        Direction = 270,
        Opacity = 0.45,
        RenderingBias = RenderingBias.Performance
    };

    /// <summary>Früher ein Leuchten – jetzt bewusst nur ein ruhiger Schatten (kein Glow).</summary>
    public static DropShadowEffect LilacGlow(double blur = 18, double opacity = 0.9) => IdleShadow();

    public static void StyleFlatButton(Button button, bool accent)
    {
        button.Style = (Style)Application.Current.FindResource(accent ? "PrimaryButton" : "SecondaryButton");
    }

    public static void StyleCloseButton(Button button)
    {
        button.Style = (Style)Application.Current.FindResource("IconButton");
        button.Content = "\uE8BB";
        button.ToolTip = "Schließen";
        button.Width = 32;
        button.Height = 32;
    }
}
