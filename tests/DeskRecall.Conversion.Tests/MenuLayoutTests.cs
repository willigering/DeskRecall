namespace DeskRecall.Conversion.Tests;

public class MenuLayoutTests
{
    static readonly RectD Screen = new(0, 0, 1920, 1080);
    static readonly RectD Center = RectD.FromCenter(960, 540, 64, 88);

    static MenuLayoutRequest BaseRequest(params CategoryKind[] cats) => new()
    {
        CenterRect = Center,
        WorkArea = Screen,
        Categories = cats
    };

    [Fact]
    public void Drei_kategorien_stehen_im_kreuz_um_die_datei()
    {
        var layout = MenuLayoutEngine.Build(BaseRequest(CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image));
        Assert.Equal(3, layout.Categories.Count);
        var video = layout.Categories.Single(c => c.Id == "video");
        var audio = layout.Categories.Single(c => c.Id == "audio");
        var image = layout.Categories.Single(c => c.Id == "image");

        Assert.Equal(LayoutMetrics.CategoryTile, video.Bounds.Width);
        Assert.True(video.Bounds.Bottom <= Center.Top - LayoutMetrics.CategoryGap + 0.5);
        Assert.InRange(video.Bounds.CenterX, Center.CenterX - 1, Center.CenterX + 1);

        Assert.True(audio.Bounds.Left >= Center.Right + LayoutMetrics.CategoryGap - 0.5);
        Assert.InRange(audio.Bounds.CenterY, Center.CenterY - 1, Center.CenterY + 1);

        Assert.True(image.Bounds.Top >= Center.Bottom + LayoutMetrics.CategoryGap - 0.5);
        Assert.DoesNotContain(layout.Categories, c => c.Bounds.Intersects(Center));
    }

    [Fact]
    public void Audio_zweig_klappt_nach_rechts_mit_zeiger_und_profilen_nach_unten()
    {
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = Center,
            WorkArea = Screen,
            Categories = [CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image],
            OpenCategory = CategoryKind.Audio,
            FormatIds = ["mp3", "wav", "flac"],
            OpenFormatId = "mp3",
            ProfileIds = ["high", "small"],
            HoveredProfileId = "high",
            ShowEstimate = true
        });

        Assert.Equal(ExpandDirection.Right, layout.FormatDirection);
        Assert.Equal(3, layout.Formats.Count);
        Assert.True(layout.Formats[0].Bounds.Left > layout.Categories.Single(c => c.Id == "audio").Bounds.Right);
        Assert.True(layout.Formats[0].IsActive);
        Assert.False(layout.Formats[1].IsActive);
        Assert.NotNull(layout.Pointer);
        Assert.True(layout.Pointer!.Value.Right <= layout.Formats[0].Bounds.Left + 0.1);

        Assert.Equal(ExpandDirection.Down, layout.ProfileDirection);
        Assert.Equal(2, layout.Profiles.Count);
        Assert.True(layout.Profiles[0].Bounds.Top >= layout.Formats[0].Bounds.Bottom);
        Assert.NotNull(layout.Connector);
        Assert.NotNull(layout.EstimateLabel);
        Assert.True(layout.EstimateLabel!.Value.Top >= layout.Profiles[^1].Bounds.Bottom);
        Assert.All(layout.Formats, t => Assert.True(t.Bounds.IsFullyInside(Screen)));
        Assert.All(layout.Profiles, t => Assert.True(t.Bounds.IsFullyInside(Screen)));
        Assert.True(layout.OverlayBounds.IsFullyInside(Screen));
    }

    [Fact]
    public void Am_rechten_rand_klappen_formate_nach_links()
    {
        var center = new RectD(1920 - 80, 500, 56, 80);
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = center,
            WorkArea = Screen,
            Categories = [CategoryKind.Audio],
            OpenCategory = CategoryKind.Audio,
            FormatIds = ["mp3", "wav", "flac"]
        });
        Assert.Equal(ExpandDirection.Left, layout.FormatDirection);
        Assert.All(layout.Formats, t => Assert.True(t.Bounds.IsFullyInside(Screen)));
        Assert.True(layout.Formats[^1].Bounds.Right <= layout.Categories[0].Bounds.Left + 1);
    }

    [Fact]
    public void Am_unteren_rand_klappen_profile_nach_oben()
    {
        var center = new RectD(900, 1080 - 160, 64, 72);
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = center,
            WorkArea = Screen,
            Categories = [CategoryKind.Audio],
            OpenCategory = CategoryKind.Audio,
            FormatIds = ["mp3", "wav", "flac"],
            OpenFormatId = "mp3",
            ProfileIds = ["high", "balanced", "small"],
            ShowEstimate = true
        });
        Assert.Equal(ExpandDirection.Up, layout.ProfileDirection);
        Assert.All(layout.Profiles, t => Assert.True(t.Bounds.IsFullyInside(Screen)));
        Assert.True(layout.Profiles[^1].Bounds.Bottom <= layout.Formats.First(f => f.Id == "mp3").Bounds.Top + 1);
        Assert.NotNull(layout.EstimateLabel);
        Assert.True(layout.EstimateLabel!.Value.IsFullyInside(Screen));
    }

    [Fact]
    public void Alles_bleibt_im_arbeitsbereich_auch_in_der_ecke()
    {
        var center = new RectD(4, 4, 48, 64);
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = center,
            WorkArea = Screen,
            Categories = [CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image],
            OpenCategory = CategoryKind.Video,
            FormatIds = ["mp4", "webm", "mkv", "gif"],
            OpenFormatId = "mp4",
            ProfileIds = ["high", "balanced", "small"],
            ShowEstimate = true
        });
        Assert.All(layout.Categories, t => Assert.True(t.Bounds.IsFullyInside(Screen), t.Id));
        Assert.All(layout.Formats, t => Assert.True(t.Bounds.IsFullyInside(Screen), t.Id));
        Assert.All(layout.Profiles, t => Assert.True(t.Bounds.IsFullyInside(Screen), t.Id));
        Assert.True(layout.OverlayBounds.IsFullyInside(Screen));
    }

    [Fact]
    public void Eine_kategorie_wird_bevorzugt_rechts_platziert()
    {
        var layout = MenuLayoutEngine.Build(BaseRequest(CategoryKind.Audio));
        Assert.Single(layout.Categories);
        Assert.True(layout.Categories[0].Bounds.Left >= Center.Right);
    }

    [Fact]
    public void HitTest_findet_kachel_bruecke_und_leerraum()
    {
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = Center,
            WorkArea = Screen,
            Categories = [CategoryKind.Audio],
            OpenCategory = CategoryKind.Audio,
            FormatIds = ["mp3", "wav"],
            OpenFormatId = "mp3",
            ProfileIds = ["high"],
            ShowEstimate = true
        });
        var audio = layout.Categories[0].Bounds;
        Assert.Equal(HoverTargetKind.Category, layout.HitTest(audio.CenterX, audio.CenterY).Kind);
        var mp3 = layout.Formats[0].Bounds;
        Assert.Equal(new HoverTarget(HoverTargetKind.Format, "mp3"), layout.HitTest(mp3.CenterX, mp3.CenterY));
        var profile = layout.Profiles[0].Bounds;
        Assert.Equal(HoverTargetKind.Profile, layout.HitTest(profile.CenterX, profile.CenterY).Kind);
        Assert.Equal(HoverTargetKind.None, layout.HitTest(10, 10).Kind);
        if (layout.Pointer is RectD p)
            Assert.Equal(HoverTargetKind.Bridge, layout.HitTest(p.CenterX, p.CenterY).Kind);
    }

    [Fact]
    public void Zwei_kategorien_ueberlappen_sich_nicht()
    {
        var layout = MenuLayoutEngine.Build(BaseRequest(CategoryKind.Audio, CategoryKind.Image));
        Assert.False(layout.Categories[0].Bounds.Intersects(layout.Categories[1].Bounds));
    }

    [Fact]
    public void Formate_laufen_nicht_ueber_die_datei()
    {
        var work = new RectD(0, 0, 1100, 700);
        var center = RectD.FromCenter(430, 330, 92, 96);
        foreach (var open in new[] { CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image })
        {
            var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
            {
                CenterRect = center,
                WorkArea = work,
                Categories = [CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image],
                OpenCategory = open,
                FormatIds = ["mp4", "webm", "mkv", "gif"],
                OpenFormatId = "mp4",
                ProfileIds = ["high", "balanced", "small"],
                ShowEstimate = true
            });
            var keep = center.Inflate(4);
            Assert.All(layout.Formats, t => Assert.False(t.Bounds.Intersects(keep), $"{open}: Format {t.Id} überdeckt die Datei"));
            Assert.All(layout.Profiles, t => Assert.False(t.Bounds.Intersects(keep), $"{open}: Profil {t.Id} überdeckt die Datei"));
            Assert.All(layout.Categories, t => Assert.False(t.Bounds.Intersects(keep), $"{open}: Kategorie {t.Id} überdeckt die Datei"));
            Assert.All(layout.Formats, t => Assert.True(t.Bounds.IsFullyInside(work)));
            Assert.All(layout.Profiles, t => Assert.True(t.Bounds.IsFullyInside(work)));
        }
    }

    [Fact]
    public void Profile_liegen_buendig_am_format_und_ueberdecken_keine_kategorie()
    {
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = Center,
            WorkArea = Screen,
            Categories = [CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image],
            OpenCategory = CategoryKind.Audio,
            FormatIds = ["mp3", "wav", "flac"],
            OpenFormatId = "mp3",
            ProfileIds = ["high", "balanced", "small"],
            HoveredProfileId = "high",
            ShowEstimate = true
        });

        Assert.Equal(ExpandDirection.Right, layout.FormatDirection);
        var mp3 = layout.Formats.Single(f => f.Id == "mp3").Bounds;
        Assert.All(layout.Profiles, t => Assert.InRange(t.Bounds.Left, mp3.Left - 0.5, mp3.Left + 0.5));
        // Verbinder bleibt in der Mitte der Formatkachel
        Assert.NotNull(layout.Connector);
        Assert.InRange(layout.Connector!.Value.CenterX, mp3.CenterX - 1, mp3.CenterX + 1);
        AssertNoProfileCategoryOverlap(layout);
    }

    [Fact]
    public void Profile_am_rechten_rand_rechtsbuendig_ohne_kategorie_ueberdeckung()
    {
        var center = new RectD(1920 - 80, 500, 56, 80);
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = center,
            WorkArea = Screen,
            Categories = [CategoryKind.Audio],
            OpenCategory = CategoryKind.Audio,
            FormatIds = ["mp3", "wav", "flac"],
            OpenFormatId = "mp3",
            ProfileIds = ["high", "balanced", "small"],
            ShowEstimate = true
        });
        Assert.Equal(ExpandDirection.Left, layout.FormatDirection);
        var mp3 = layout.Formats.Single(f => f.Id == "mp3").Bounds;
        Assert.All(layout.Profiles, t => Assert.InRange(t.Bounds.Right, mp3.Right - 0.5, mp3.Right + 0.5));
        Assert.NotNull(layout.Connector);
        Assert.InRange(layout.Connector!.Value.CenterX, mp3.CenterX - 1, mp3.CenterX + 1);
        AssertNoProfileCategoryOverlap(layout);
    }

    [Theory]
    [InlineData(CategoryKind.Video)]
    [InlineData(CategoryKind.Audio)]
    [InlineData(CategoryKind.Image)]
    public void Profile_ueberdecken_keine_kategorie(CategoryKind open)
    {
        var work = new RectD(0, 0, 1100, 700);
        var center = RectD.FromCenter(430, 330, 92, 96);
        var layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = center,
            WorkArea = work,
            Categories = [CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image],
            OpenCategory = open,
            FormatIds = ["mp4", "webm", "mkv", "gif"],
            OpenFormatId = "mp4",
            ProfileIds = ["high", "balanced", "small"],
            HoveredProfileId = "small",
            ShowEstimate = true
        });
        AssertNoProfileCategoryOverlap(layout);
        Assert.All(layout.Profiles, t => Assert.True(t.Bounds.IsFullyInside(work)));
    }

    static void AssertNoProfileCategoryOverlap(MenuLayout layout)
    {
        foreach (var profile in layout.Profiles)
        foreach (var category in layout.Categories)
            Assert.False(profile.Bounds.Intersects(category.Bounds.Inflate(1)),
                $"Profil „{profile.Id}“ überdeckt oder berührt Kategorie „{category.Id}“.");
    }
}
