namespace DeskRecall.Conversion.Tests;

public class HoverStateMachineTests
{
    static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(240);

    [Fact]
    public void Kategorie_oeffnet_sofort()
    {
        var s = new HoverStateMachine(Grace);
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "audio"), TimeSpan.Zero);
        Assert.Equal("audio", s.OpenCategoryId);
        Assert.Null(s.OpenFormatId);
        Assert.False(s.HasPendingCollapse);
    }

    [Fact]
    public void Format_und_profil_halten_den_zweig()
    {
        var s = new HoverStateMachine(Grace);
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "audio"), TimeSpan.Zero);
        s.MoveTo(new HoverTarget(HoverTargetKind.Format, "mp3"), TimeSpan.FromMilliseconds(50));
        s.MoveTo(new HoverTarget(HoverTargetKind.Profile, "high"), TimeSpan.FromMilliseconds(80));
        Assert.Equal("audio", s.OpenCategoryId);
        Assert.Equal("mp3", s.OpenFormatId);
        Assert.Equal("high", s.HoveredProfileId);
    }

    [Fact]
    public void Bruecke_verhindert_das_zuklappen()
    {
        var s = new HoverStateMachine(Grace);
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "audio"), TimeSpan.Zero);
        s.MoveTo(HoverTarget.Empty, TimeSpan.FromMilliseconds(10));
        Assert.True(s.HasPendingCollapse);
        s.MoveTo(new HoverTarget(HoverTargetKind.Bridge, null), TimeSpan.FromMilliseconds(200));
        Assert.False(s.HasPendingCollapse);
        s.Tick(TimeSpan.FromMilliseconds(400));
        Assert.Equal("audio", s.OpenCategoryId);
    }

    [Fact]
    public void Nachlauf_klappt_erst_nach_240_ms()
    {
        var s = new HoverStateMachine(Grace);
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "audio"), TimeSpan.Zero);
        s.MoveTo(new HoverTarget(HoverTargetKind.Format, "mp3"), TimeSpan.FromMilliseconds(20));
        s.MoveTo(HoverTarget.Empty, TimeSpan.FromMilliseconds(30));
        s.Tick(TimeSpan.FromMilliseconds(269));
        Assert.Equal("audio", s.OpenCategoryId);
        Assert.Equal("mp3", s.OpenFormatId);
        s.Tick(TimeSpan.FromMilliseconds(270));
        Assert.Null(s.OpenCategoryId);
        Assert.Null(s.OpenFormatId);
        Assert.False(s.HasPendingCollapse);
    }

    [Fact]
    public void Andere_kategorie_wechselt_sofort()
    {
        var s = new HoverStateMachine(Grace);
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "audio"), TimeSpan.Zero);
        s.MoveTo(new HoverTarget(HoverTargetKind.Format, "mp3"), TimeSpan.FromMilliseconds(10));
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "video"), TimeSpan.FromMilliseconds(20));
        Assert.Equal("video", s.OpenCategoryId);
        Assert.Null(s.OpenFormatId);
        Assert.Null(s.HoveredProfileId);
        Assert.False(s.HasPendingCollapse);
    }

    [Fact]
    public void Rueckkehr_vor_ablauf_behaelt_den_zweig()
    {
        var s = new HoverStateMachine(Grace);
        s.MoveTo(new HoverTarget(HoverTargetKind.Category, "audio"), TimeSpan.Zero);
        s.MoveTo(HoverTarget.Empty, TimeSpan.FromMilliseconds(5));
        s.MoveTo(new HoverTarget(HoverTargetKind.Format, "wav"), TimeSpan.FromMilliseconds(200));
        s.Tick(TimeSpan.FromMilliseconds(400));
        Assert.Equal("audio", s.OpenCategoryId);
        Assert.Equal("wav", s.OpenFormatId);
    }
}
