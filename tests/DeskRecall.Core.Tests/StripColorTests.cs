using DeskRecall.Core.Settings;
using Xunit;

namespace DeskRecall.Core.Tests;

public class StripColorTests
{
    [Theory]
    [InlineData("#8B6CF0", true, 0x8B, 0x6C, 0xF0)]
    [InlineData("22c55e", true, 0x22, 0xC5, 0x5E)]
    [InlineData("  #FFFFFF ", true, 255, 255, 255)]
    [InlineData("#12345", false, 0, 0, 0)]
    [InlineData("#GGGGGG", false, 0, 0, 0)]
    [InlineData("", false, 0, 0, 0)]
    public void ParsesHex(string text, bool ok, int r, int g, int b)
    {
        Assert.Equal(ok, StripColors.TryParseHex(text, out var rr, out var gg, out var bb));
        if (ok) Assert.Equal((r, g, b), ((int)rr, (int)gg, (int)bb));
    }

    [Fact]
    public void DefaultIsWindowsColor() => Assert.Equal(StripColors.Windows, new WidgetSettings().StripColor);

    [Fact]
    public void LightColorsGetDarkText()
    {
        Assert.True(StripColors.NeedsDarkText(255, 255, 255));
        Assert.False(StripColors.NeedsDarkText(0x8B, 0x6C, 0xF0));
    }
}
