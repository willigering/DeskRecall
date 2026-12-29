using DeskRecall.Core.Apps;
using DeskRecall.Core.Desktops;
using DeskRecall.Core.Models;
using Xunit;

namespace DeskRecall.Core.Tests;

public class PlusListFixTests
{
    static DesktopProgram P(string proc, string? path = @"C:\Apps\x.exe") => new()
    {
        Key = "proc:" + proc, DisplayName = proc, ProcessName = proc, ExecutablePath = path,
    };

    static ProgramUsageEntry U(string proc, int count) => new()
    {
        Key = "proc:" + proc, ProcessName = proc, DisplayName = proc, Count = count, ExecutablePath = @"C:\Apps\" + proc + ".exe",
    };

    [Fact]
    public void Auffuellen_folgt_der_Reihenfolge_Desktop_Profil_andere_Desktops_offen_Verlauf()
    {
        var fill = new FrequentFillSources
        {
            OtherDesktops = new[] { U("other", 4) },
            Running = new[] { P("running") },
            History = new[] { P("history") },
            Installed = new[] { new InstalledAppEntry("Installiert", @"C:\Apps\inst.exe", null, null, null, null, null, false) },
        };
        var result = FrequentPrograms.BuildFrequent(new[] { U("mine", 2) }, new[] { P("profile") }, fill);
        Assert.Equal(new[] { "proc:mine", "proc:profile", "proc:other", "proc:running", "proc:history" }, result.Programs.Select(p => p.Key).ToArray());
        Assert.False(result.InstalledShownDirectly);
    }

    [Fact]
    public void Ohne_alles_werden_installierte_Programme_direkt_gezeigt()
    {
        var fill = new FrequentFillSources
        {
            Installed = new[]
            {
                new InstalledAppEntry("DaVinci Resolve", @"C:\Program Files\Blackmagic Design\DaVinci Resolve\Resolve.exe", null, null, null, null, null, false),
                new InstalledAppEntry("Blender", @"C:\Blender\blender.exe", null, null, null, null, null, false),
            },
        };
        var result = FrequentPrograms.BuildFrequent(Array.Empty<ProgramUsageEntry>(), Array.Empty<DesktopProgram>(), fill);
        Assert.True(result.InstalledShownDirectly);
        Assert.Contains(result.Programs, p => p.DisplayName == "DaVinci Resolve");
    }

    [Fact]
    public void Leere_Quellen_ergeben_leere_Liste_ohne_erfundene_Eintraege()
    {
        var result = FrequentPrograms.BuildFrequent(Array.Empty<ProgramUsageEntry>(), Array.Empty<DesktopProgram>(), new FrequentFillSources());
        Assert.Empty(result.Programs);
        Assert.False(result.InstalledShownDirectly);
    }

    [Fact]
    public void Hoechstens_sechs_Eintraege_und_keine_Doppelten()
    {
        var fill = new FrequentFillSources
        {
            OtherDesktops = new[] { U("a", 3), U("b", 2) },
            Running = new[] { P("a"), P("c"), P("d") },
            History = new[] { P("e"), P("f"), P("g") },
        };
        var result = FrequentPrograms.BuildFrequent(Array.Empty<ProgramUsageEntry>(), Array.Empty<DesktopProgram>(), fill);
        Assert.Equal(6, result.Programs.Count);
        Assert.Equal(6, result.Programs.Select(p => p.Key).Distinct().Count());
        Assert.Equal("proc:a", result.Programs[0].Key);
    }

    [Fact]
    public void Suche_findet_Resolve_als_Teil_des_Namens()
    {
        var installed = new[]
        {
            new InstalledAppEntry("DaVinci Resolve", @"C:\Program Files\Blackmagic Design\DaVinci Resolve\Resolve.exe", null, null, null, null, null, false),
            new InstalledAppEntry("Blender", @"C:\Blender\blender.exe", null, null, null, null, null, false),
        };
        var more = FrequentPrograms.More(Array.Empty<DesktopProgram>(), Array.Empty<DesktopProgram>(), installed, "resolve");
        Assert.Single(more);
        Assert.Equal("DaVinci Resolve", more[0].DisplayName);
    }

    [Fact]
    public void Verknuepfung_mit_MSI_Symbol_oder_ohne_Ziel_bleibt_erhalten()
    {
        var entries = InstalledAppCatalog.FromShortcuts(new[]
        {
            new ShortcutRecord(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Blackmagic Design\DaVinci Resolve\DaVinci Resolve.lnk",
                "DaVinci Resolve", @"C:\Windows\Installer\{12345678-1234-1234-1234-123456789ABC}\ResolveIcon.exe.ico", null, null, null, null),
            new ShortcutRecord(@"C:\Start\Programs\Ohne Ziel.lnk", "Ohne Ziel", null, null, null, null, null),
            new ShortcutRecord(@"C:\Start\Programs\Handbuch.lnk", "Handbuch", @"C:\App\handbuch.chm", null, null, null, null),
            new ShortcutRecord(@"C:\Start\Programs\Webseite.lnk", "Webseite", @"C:\App\seite.url", null, null, null, null),
        });
        Assert.Equal(2, entries.Count);
        var resolve = entries.Single(e => e.Name == "DaVinci Resolve");
        Assert.Null(resolve.TargetPath);
        Assert.EndsWith("DaVinci Resolve.lnk", resolve.ShortcutPath);
        var program = FrequentPrograms.FromInstalled(resolve);
        Assert.EndsWith(".lnk", program.ExecutablePath);
        Assert.Contains(entries, e => e.Name == "Ohne Ziel");
    }

    [Fact]
    public void Gesperrter_Unterordner_verwirft_nicht_den_ganzen_Startmenue_Baum()
    {
        var files = new Dictionary<string, string[]>
        {
            [@"C:\SM"] = new[] { @"C:\SM\A.lnk" },
            [@"C:\SM\Blackmagic"] = new[] { @"C:\SM\Blackmagic\DaVinci Resolve.lnk" },
        };
        var dirs = new Dictionary<string, string[]>
        {
            [@"C:\SM"] = new[] { @"C:\SM\Gesperrt", @"C:\SM\Blackmagic" },
        };
        var found = InstalledAppCatalog.WalkShortcutFiles(@"C:\SM",
            d => files.TryGetValue(d, out var f) ? f : d.EndsWith("Gesperrt") ? throw new UnauthorizedAccessException() : Array.Empty<string>(),
            d => dirs.TryGetValue(d, out var s) ? s : Array.Empty<string>());
        Assert.Contains(@"C:\SM\Blackmagic\DaVinci Resolve.lnk", found);
        Assert.Contains(@"C:\SM\A.lnk", found);
    }

    [Fact]
    public void UserAssist_Namen_werden_dekodiert_und_Laufzahl_gelesen()
    {
        Assert.Equal(@"C:\Program Files\App\Resolve.exe", UserAssistHistory.Rot13(UserAssistHistory.Rot13(@"C:\Program Files\App\Resolve.exe")));
        var encoded = UserAssistHistory.Rot13(@"P:\Tools\Resolve.exe");
        var decoded = UserAssistHistory.DecodeName(encoded, _ => null, s => s);
        Assert.Equal(@"P:\Tools\Resolve.exe", decoded);
        Assert.Null(UserAssistHistory.DecodeName(UserAssistHistory.Rot13("UEME_RUNPATH"), _ => null, s => s));

        var data = new byte[72];
        BitConverter.GetBytes(12).CopyTo(data, 4);
        var parsed = UserAssistHistory.ParseValue(data);
        Assert.NotNull(parsed);
        Assert.Equal(7, parsed!.Value.Count);
        Assert.Null(UserAssistHistory.ParseValue(new byte[10]));
    }

    [Fact]
    public void Verlauf_nimmt_nur_Programme_und_Verknuepfungen()
    {
        Assert.NotNull(FrequentPrograms.FromHistoryPath(@"C:\Program Files\Blackmagic Design\DaVinci Resolve\Resolve.exe"));
        Assert.Equal("DaVinci Resolve", FrequentPrograms.FromHistoryPath(@"C:\x\Resolve.exe")!.DisplayName);
        Assert.Null(FrequentPrograms.FromHistoryPath(@"C:\x\readme.txt"));
    }

    [Fact]
    public void Andere_Desktops_werden_zusammengefasst()
    {
        var d1 = Guid.NewGuid();
        var d2 = Guid.NewGuid();
        var d3 = Guid.NewGuid();
        var desktops = new List<DesktopInfo>
        {
            new() { Id = d1, Index = 0 }, new() { Id = d2, Index = 1 }, new() { Id = d3, Index = 2 },
        };
        var t = new ProgramUsageTracker();
        t.SetBaseline(Array.Empty<WindowRecord>());
        WindowRecord W(string proc, long h, Guid d, int i) { var w = T.W(proc, handle: h); w.DesktopId = d; w.DesktopIndex = i; return w; }
        var now = DateTimeOffset.Now;
        t.Observe(new[] { W("resolve", 1, d2, 1) }, desktops, d1, now);
        t.Observe(new[] { W("resolve", 1, d2, 1), W("resolve", 2, d3, 2), W("code", 3, d1, 0) }, desktops, d1, now);
        var other = t.TopOtherDesktops(desktops[0], 6);
        Assert.Single(other);
        Assert.Equal(2, other[0].Count);
        Assert.Equal("resolve", other[0].ProcessName);
    }
}
