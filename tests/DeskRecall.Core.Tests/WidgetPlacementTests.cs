using DeskRecall.Core.Geometry;
using DeskRecall.Core.Models;
using DeskRecall.Core.Settings;
using DeskRecall.Core.Storage;
using Xunit;

namespace DeskRecall.Core.Tests;

public class WidgetPlacementTests
{
    static readonly WorkRect Screen = new(0, 0, 1000, 800);

    [Theory]
    [InlineData(double.NaN, 0.5)]
    [InlineData(double.PositiveInfinity, 0.5)]
    [InlineData(-0.2, 0)]
    [InlineData(1.4, 1)]
    [InlineData(0.25, 0.25)]
    public void Along_is_clamped_to_the_edge(double raw, double expected) =>
        Assert.Equal(expected, WidgetPlacement.NormalizeAlong(raw));

    [Fact]
    public void Right_edge_is_flush_and_centered_by_default()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Right, 0.5, 220, 400, margin: 8);
        Assert.Equal(1000 - 220 - 8, slot.Left, 3);
        Assert.Equal((800 - 400) / 2.0, slot.Top, 3);
    }

    [Fact]
    public void Left_edge_pins_to_the_start_when_along_is_zero()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Left, 0, 220, 400, margin: 8);
        Assert.Equal(8, slot.Left, 3);
        Assert.Equal(0, slot.Top, 3);
    }

    [Fact]
    public void Vertical_edge_reaches_the_bottom_when_along_is_one()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Left, 1, 220, 400, margin: 8);
        Assert.Equal(800 - 400, slot.Top, 3);
    }

    [Fact]
    public void Top_edge_slides_horizontally_and_stays_flush()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Top, 0.25, 220, 400, margin: 8);
        Assert.Equal(8, slot.Top, 3);
        Assert.Equal(0.25 * 1000 - 110, slot.Left, 3);
    }

    [Fact]
    public void Bottom_edge_sits_on_the_work_area()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Bottom, 1, 220, 400, margin: 8);
        Assert.Equal(800 - 400 - 8, slot.Top, 3);
        Assert.Equal(1000 - 220, slot.Left, 3);
    }

    [Fact]
    public void Oversized_widget_stays_inside_the_work_area()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Top, 0.5, 1400, 900, margin: 8);
        Assert.Equal(0, slot.Left, 3);
        Assert.Equal(0, slot.Top, 3);
    }

    [Fact]
    public void Hidden_edge_is_flush_without_margin()
    {
        var slot = WidgetPlacement.Place(Screen, WidgetDock.Bottom, 0.5, 156, 4, margin: 0);
        Assert.Equal(800 - 4, slot.Top, 3);
        Assert.Equal((1000 - 156) / 2.0, slot.Left, 3);
    }

    [Fact]
    public void Tall_widget_keeps_the_bottom_edge_while_sliding()
    {
        var edge = WidgetPlacement.NearestEdge(Screen, 400, 190, 220, 600, WidgetDock.Bottom);
        Assert.Equal(WidgetDock.Bottom, edge);
    }

    [Fact]
    public void Pulling_past_the_corner_changes_the_edge()
    {
        var snapped = WidgetPlacement.Snap(Screen, WidgetDock.Right, desiredLeft: 40, desiredTop: 8, 220, 400, margin: 8, hysteresis: 0);
        Assert.Equal(WidgetDock.Top, snapped.Edge);
        Assert.Equal(8, snapped.Slot.Top, 3);
        Assert.InRange(snapped.Along, 0, 1);
    }

    [Fact]
    public void Hysteresis_keeps_the_current_edge()
    {
        // Oben ist 20 px entfernt, rechts 40 px – ohne Toleranz würde die Kante wechseln.
        var edge = WidgetPlacement.NearestEdge(Screen, 740, 20, 220, 400, WidgetDock.Right, hysteresis: 40);
        Assert.Equal(WidgetDock.Right, edge);
    }

    [Fact]
    public void Corner_follows_the_pointer_and_stays_there()
    {
        // Zeiger 20 px vor der rechten Kante und 80 px unter der oberen: rechts gewinnt,
        // auch wenn die aktuelle Kante oben ist. Dieselbe Stelle noch einmal gefragt bleibt rechts.
        var edge = WidgetPlacement.NearestEdge(Screen, 980, 80, WidgetDock.Top);
        Assert.Equal(WidgetDock.Right, edge);
        Assert.Equal(WidgetDock.Right, WidgetPlacement.NearestEdge(Screen, 980, 80, edge));
    }

    [Fact]
    public void Corner_switches_only_when_the_other_side_is_clearly_closer()
    {
        // 10 px unter der Oberkante, 200 px vor der rechten Kante.
        var edge = WidgetPlacement.NearestEdge(Screen, 800, 10, WidgetDock.Right);
        Assert.Equal(WidgetDock.Top, edge);
        Assert.Equal(WidgetDock.Top, WidgetPlacement.NearestEdge(Screen, 800, 10, edge));
    }

    [Fact]
    public void Diagonal_keeps_the_side_already_chosen()
    {
        // Genau auf der Winkelhalbierenden der Ecke bleibt die bisherige Seite.
        Assert.Equal(WidgetDock.Top, WidgetPlacement.NearestEdge(Screen, 970, 30, WidgetDock.Top, hysteresis: 0));
        Assert.Equal(WidgetDock.Right, WidgetPlacement.NearestEdge(Screen, 970, 30, WidgetDock.Right, hysteresis: 0));
    }

    [Fact]
    public void Diagonal_without_a_current_side_picks_the_vertical_edge()
    {
        Assert.Equal(WidgetDock.Right, WidgetPlacement.NearestEdge(Screen, 970, 30, WidgetDock.Bottom, hysteresis: 0));
        Assert.Equal(WidgetDock.Left, WidgetPlacement.NearestEdge(Screen, 30, 30, WidgetDock.Bottom, hysteresis: 0));
    }

    [Fact]
    public void Snap_follows_the_pointer_along_the_edge()
    {
        var snapped = WidgetPlacement.Snap(Screen, WidgetDock.Right, 1000 - 220 - 8, 100, 220, 400, margin: 8);
        Assert.Equal(WidgetDock.Right, snapped.Edge);
        Assert.Equal(1000 - 220 - 8, snapped.Slot.Left, 3);
        Assert.Equal(100, snapped.Slot.Top, 3);
        Assert.Equal(300 / 800.0, snapped.Along, 3);
    }

    [Fact]
    public void Dock_and_along_roundtrip_through_settings_json()
    {
        var settings = new AppSettings();
        settings.Widget.Dock = WidgetDock.Bottom;
        settings.Widget.Along = 0.2;
        var back = Json.Deserialize<AppSettings>(Json.Serialize(settings));
        Assert.NotNull(back);
        Assert.Equal(WidgetDock.Bottom, back.Widget.Dock);
        Assert.Equal(0.2, back.Widget.Along, 3);
    }

    [Fact]
    public void Missing_along_stays_centered_and_old_docks_still_load()
    {
        var settings = Json.Deserialize<AppSettings>("{ \"widget\": { \"dock\": \"Left\" } }");
        Assert.NotNull(settings);
        Assert.Equal(WidgetDock.Left, settings.Widget.Dock);
        Assert.Equal(0.5, settings.Widget.Along, 3);
        SettingsService.Normalize(settings);
        Assert.Equal(0.5, settings.Widget.Along, 3);
    }
}
