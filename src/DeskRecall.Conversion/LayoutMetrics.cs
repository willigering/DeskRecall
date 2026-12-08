namespace DeskRecall.Conversion;

/// <summary>Pixelmaße aus dem Entwurfsbild. Alle Werte in DIP.</summary>
public static class LayoutMetrics
{
    public const double CategoryTile = 76;
    public const double CategoryRadius = 10;
    public const double CategoryGap = 14;

    public const double FormatWidth = 70;
    public const double FormatHeight = 50;
    public const double FormatRadius = 8;
    public const double FormatGap = 8;

    public const double ProfileWidth = 232;
    public const double ProfileHeight = 40;
    public const double ProfileRadius = 8;
    public const double ProfileGap = 6;

    public const double PointerSize = 10;
    public const double PointerGap = 6;
    public const double ConnectorLength = 12;
    public const double ConnectorThickness = 2;

    public const double EstimateHeight = 26;
    public const double EstimateMinWidth = 240;
    public const double EstimateGap = 8;
    public const double OverlayPadding = 28;
    public const double BridgeThickness = 28;

    public const int DefaultHoldMilliseconds = DeskRecall.Core.Settings.ConversionSettings.DefaultHoldMilliseconds;
    public const int MinHoldMilliseconds = DeskRecall.Core.Settings.ConversionSettings.MinHoldMilliseconds;
    public const int MaxHoldMilliseconds = DeskRecall.Core.Settings.ConversionSettings.MaxHoldMilliseconds;
    public const int HoverGraceMilliseconds = 240;
    public const int DragThresholdFallback = 6;
}
