using Xunit;
﻿using DeskRecall.Core.Desktops;
using DeskRecall.Core.Models;

namespace DeskRecall.Core.Tests;

public class ProgramUsageTests
{
    private static readonly Guid D1 = Guid.NewGuid();
    private static readonly Guid D2 = Guid.NewGuid();
    private static readonly List<DesktopInfo> Desktops = new()
    {
        new DesktopInfo { Id = D1, Index = 0, Name = "Arbeit" },
        new DesktopInfo { Id = D2, Index = 1, Name = "Privat" },
    };
    private static readonly DateTimeOffset Now = new(2026, 12, 29, 12, 0, 0, TimeSpan.FromHours(1));

    private static WindowRecord Win(string proc, long handle, Guid desktop, AppKind kind = AppKind.Normal)
    {
        var w = T.W(proc, handle: handle, kind: kind);
        w.DesktopId = desktop;
        w.DesktopIndex = desktop == D1 ? 0 : 1;
        return w;
    }

    [Fact]
    public void Neue_Fenster_werden_je_Desktop_gezaehlt()
    {
        var t = new ProgramUsageTracker();
        t.SetBaseline(Array.Empty<WindowRecord>());
        t.Observe(new[] { Win("firefox", 1, D1), Win("code", 2, D2) }, Desktops, D1, Now);
        t.Observe(new[] { Win("firefox", 1, D1), Win("code", 2, D2), Win("firefox", 3, D1) }, Desktops, D1, Now.AddMinutes(1));
        var top1 = t.TopFor(Desktops[0], 6);
        var top2 = t.TopFor(Desktops[1], 6);
        Assert.Equal(2, top1.Single().Count);
        Assert.Equal("firefox", top1.Single().ProcessName);
        Assert.Equal(1, top2.Single().Count);
        Assert.Equal("code", top2.Single().ProcessName);
    }

    [Fact]
    public void Vorhandene_Fenster_beim_Start_und_Aktualisierungen_zaehlen_nicht_doppelt()
    {
        var t = new ProgramUsageTracker();
        var open = new[] { Win("firefox", 1, D1), Win("code", 2, D1) };
        t.Observe(open, Desktops, D1, Now); // erster Abgleich = Grundmenge
        t.Observe(open, Desktops, D1, Now.AddSeconds(5));
        t.Observe(open, Desktops, D1, Now.AddSeconds(10));
        Assert.Empty(t.Entries);
    }

    [Fact]
    public void Verschieben_auf_anderen_Desktop_zaehlt_nicht()
    {
        var t = new ProgramUsageTracker();
        t.SetBaseline(Array.Empty<WindowRecord>());
        t.Observe(new[] { Win("firefox", 1, D1) }, Desktops, D1, Now);
        t.Observe(new[] { Win("firefox", 1, D2) }, Desktops, D1, Now.AddSeconds(3));
        Assert.Single(t.Entries);
        Assert.Equal(1, t.Entries[0].Count);
        Assert.Equal(D1.ToString("N"), t.Entries[0].DesktopId);
    }

    [Fact]
    public void Angezeigtes_Fenster_und_Abgleich_zaehlen_zusammen_nur_einmal()
    {
        var t = new ProgramUsageTracker();
        t.SetBaseline(Array.Empty<WindowRecord>());
        var w = Win("spotify", 7, D2);
        Assert.True(t.NoteShown(w, Desktops, D1, Now));
        Assert.False(t.NoteShown(w, Desktops, D1, Now));
        t.Observe(new[] { w }, Desktops, D1, Now.AddSeconds(1));
        Assert.Equal(1, t.Entries.Single().Count);
    }

    [Fact]
    public void Systemprozesse_und_Desk_Control_werden_nicht_gezaehlt()
    {
        var t = new ProgramUsageTracker();
        t.SetBaseline(Array.Empty<WindowRecord>());
        t.Observe(new[] { Win("DeskRecall", 1, D1), Win("SearchHost", 2, D1), Win("explorer", 3, D1), Win("notepad", 4, D1) }, Desktops, D1, Now);
        Assert.Single(t.Entries);
        Assert.Equal("notepad", t.Entries[0].ProcessName);
    }

    [Fact]
    public void Sortierung_nach_Anzahl_dann_letzter_Nutzung()
    {
        var t = new ProgramUsageTracker();
        t.Load(new[]
        {
            new ProgramUsageEntry { Key = "proc:a", ProcessName = "a", DesktopId = D1.ToString("N"), Count = 2, LastUsed = Now },
            new ProgramUsageEntry { Key = "proc:b", ProcessName = "b", DesktopId = D1.ToString("N"), Count = 5, LastUsed = Now.AddDays(-3) },
            new ProgramUsageEntry { Key = "proc:c", ProcessName = "c", DesktopId = D1.ToString("N"), Count = 2, LastUsed = Now.AddHours(1) },
            new ProgramUsageEntry { Key = "proc:d", ProcessName = "d", DesktopId = D2.ToString("N"), Count = 9, LastUsed = Now },
        });
        Assert.Equal(new[] { "b", "c", "a" }, t.TopFor(Desktops[0], 6).Select(e => e.ProcessName).ToArray());
    }

    [Fact]
    public void Auffuellen_mit_Profil_und_Regeln_ohne_Doppelte()
    {
        var usage = new[] { new ProgramUsageEntry { Key = "proc:firefox", ProcessName = "firefox", Count = 3 } };
        var rules = new[]
        {
            new DesktopProgram { Key = "proc:firefox", DisplayName = "Firefox", ProcessName = "firefox" },
            new DesktopProgram { Key = "proc:code", DisplayName = "Code", ProcessName = "code" },
            new DesktopProgram { Key = "proc:spotify", DisplayName = "Spotify", ProcessName = "spotify" },
        };
        var list = FrequentPrograms.Frequent(usage, rules);
        Assert.Equal(new[] { "proc:firefox", "proc:code", "proc:spotify" }, list.Select(p => p.Key).ToArray());

        var many = Enumerable.Range(0, 10).Select(i => new DesktopProgram { Key = "proc:p" + i, DisplayName = "P" + i, ProcessName = "p" + i }).ToList();
        Assert.Equal(6, FrequentPrograms.Frequent(Array.Empty<ProgramUsageEntry>(), many).Count);
    }

    [Fact]
    public void Weitere_Programme_ohne_die_bereits_gezeigten()
    {
        var frequent = new[] { new DesktopProgram { Key = "proc:firefox", DisplayName = "Firefox", ProcessName = "firefox" } };
        var rules = new[]
        {
            new DesktopProgram { Key = "proc:firefox", DisplayName = "Firefox", ProcessName = "firefox" },
            new DesktopProgram { Key = "proc:code", DisplayName = "Visual Studio Code", ProcessName = "code" },
        };
        var installed = new[]
        {
            new DeskRecall.Core.Apps.InstalledAppEntry("Visual Studio Code", @"C:\VS Code\code.exe", null, null, null, null, null, false),
            new DeskRecall.Core.Apps.InstalledAppEntry("Blender", @"C:\Blender\blender.exe", null, null, null, null, null, false),
            new DeskRecall.Core.Apps.InstalledAppEntry("GIMP", @"C:\GIMP\gimp.exe", null, null, null, null, null, false),
        };
        var more = FrequentPrograms.More(frequent, rules, installed);
        Assert.Equal(new[] { "Visual Studio Code", "Blender", "GIMP" }, more.Select(p => p.DisplayName).ToArray());
        var search = FrequentPrograms.More(frequent, rules, installed, "gimp");
        Assert.Equal(new[] { "GIMP" }, search.Select(p => p.DisplayName).ToArray());
    }

    [Fact]
    public void Speichern_und_Laden()
    {
        var dir = T.TempDir();
        var store = new ProgramUsageStore(Path.Combine(dir, "program-usage.json"));
        var t = new ProgramUsageTracker();
        t.SetBaseline(Array.Empty<WindowRecord>());
        t.Observe(new[] { Win("firefox", 1, D2) }, Desktops, D1, Now);
        Assert.True(t.IsDirty);
        Assert.True(store.Save(t.Entries));
        t.MarkSaved();
        Assert.False(t.IsDirty);

        var loaded = new ProgramUsageTracker();
        loaded.Load(store.Load());
        var e = Assert.Single(loaded.Entries);
        Assert.Equal(1, e.Count);
        Assert.Equal(D2.ToString("N"), e.DesktopId);
        Assert.Equal("firefox", e.ProcessName);
        Assert.DoesNotContain("Title", File.ReadAllText(store.FilePath), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Defekte_Datei_wird_ignoriert()
    {
        var dir = T.TempDir();
        var path = Path.Combine(dir, "program-usage.json");
        File.WriteAllText(path, "{ kaputt ");
        var store = new ProgramUsageStore(path);
        Assert.Empty(store.Load());
        var t = new ProgramUsageTracker();
        t.Load(store.Load());
        Assert.Empty(t.Entries);
    }

    [Fact]
    public void Groesse_bleibt_begrenzt()
    {
        var t = new ProgramUsageTracker();
        var many = Enumerable.Range(0, ProgramUsageTracker.MaxEntries + 50)
            .Select(i => new ProgramUsageEntry { Key = "proc:p" + i, ProcessName = "p" + i, DesktopId = D1.ToString("N"), Count = 1, LastUsed = Now.AddMinutes(i) });
        t.Load(many);
        Assert.Equal(ProgramUsageTracker.MaxEntries, t.Entries.Count);
    }
}
