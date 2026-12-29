using Xunit;
﻿using DeskRecall.Core.Abstractions;
using DeskRecall.Core.Desktops;
using DeskRecall.Core.Models;
using DeskRecall.Core.Rules;

namespace DeskRecall.Core.Tests;

public class DesktopProgramCatalogTests
{
    private static readonly FakeVirtualDesktops Vd = new("Arbeit", "Privat", "Spiele");

    private static SessionSnapshot Profile(params WindowRecord[] windows) => new()
    {
        Desktops = new()
        {
            new DesktopInfo { Id = Vd.Desktops[0].Id, Index = 0, Name = "Arbeit" },
            new DesktopInfo { Id = Vd.Desktops[1].Id, Index = 1, Name = "Privat" },
            new DesktopInfo { Id = Vd.Desktops[2].Id, Index = 2, Name = "Spiele" },
        },
        Windows = windows.ToList(),
    };

    private static WindowRecord Saved(string proc, int desktop, long handle = 0)
    {
        var w = T.W(proc, desktop: desktop, handle: handle);
        w.DesktopId = Vd.Desktops[desktop].Id;
        return w;
    }

    [Fact]
    public void Liste_nimmt_Profil_und_Regeln_ohne_Doppelte()
    {
        var profile = Profile(Saved("firefox", 1), Saved("code", 1), Saved("steam", 2));
        var rules = new List<AppRule>
        {
            new() { Name = "Firefox", ProcessName = "firefox", TargetDesktop = 2 },
            new() { Name = "Visual Studio", ProcessName = "devenv", TargetDesktop = 2, ExecutablePath = @"C:\VS\devenv.exe" },
            new() { Name = "Aus", ProcessName = "notepad", TargetDesktop = 2, Enabled = false },
            new() { Name = "Weg", ProcessName = "calc", TargetDesktop = 2, Exclude = true },
            new() { Name = "Anderswo", ProcessName = "spotify", TargetDesktop = 1 },
        };
        var list = DesktopProgramCatalog.Build(Vd.Desktops[1], profile, rules, Vd.Desktops, Array.Empty<WindowRecord>(), Vd.Desktops[0].Id);
        Assert.Equal(new[] { "firefox", "code", "devenv" }, list.Select(p => AppIdentity.NormalizeProcessName(p.ProcessName)).ToArray());
        Assert.Equal("Visual Studio", list[2].DisplayName);
    }

    [Fact]
    public void Offen_nur_wenn_Fenster_auf_diesem_Desktop_liegt()
    {
        var profile = Profile(Saved("firefox", 1), Saved("code", 1));
        var liveFirefox = Saved("firefox", 0, 11);   // offen, aber auf Desktop 1
        var liveCode = Saved("code", 1, 12);         // offen auf Desktop 2
        var list = DesktopProgramCatalog.Build(Vd.Desktops[1], profile, Array.Empty<AppRule>(), Vd.Desktops, new[] { liveFirefox, liveCode }, Vd.Desktops[0].Id);
        var firefox = list.Single(p => p.ProcessName == "firefox");
        var code = list.Single(p => p.ProcessName == "code");
        Assert.False(firefox.IsOpen);
        Assert.True(code.IsOpen);
        Assert.Equal(12, code.OpenHandle);
        Assert.Equal(new[] { "firefox" }, DesktopProgramCatalog.Missing(list).Select(p => p.ProcessName).ToArray());
    }

    [Fact]
    public void Store_Apps_werden_ueber_AUMID_unterschieden()
    {
        var a = Saved("ApplicationFrameHost", 0); a.Kind = AppKind.Uwp; a.AppUserModelId = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";
        var b = Saved("ApplicationFrameHost", 0); b.Kind = AppKind.Uwp; b.AppUserModelId = "Microsoft.WindowsNotepad_8wekyb3d8bbwe!App";
        var list = DesktopProgramCatalog.Build(Vd.Desktops[0], Profile(a, b), Array.Empty<AppRule>(), Vd.Desktops, Array.Empty<WindowRecord>(), Vd.Desktops[0].Id);
        Assert.Equal(2, list.Count);
        Assert.All(list, p => Assert.True(p.IsStoreApp));
    }

    [Fact]
    public void Leere_Liste_wenn_nichts_zugeordnet_ist()
    {
        var list = DesktopProgramCatalog.Build(Vd.Desktops[2], Profile(Saved("firefox", 0)), Array.Empty<AppRule>(), Vd.Desktops, Array.Empty<WindowRecord>(), Vd.Desktops[0].Id);
        Assert.Empty(list);
        Assert.Contains("Programm hinzufügen", DesktopProgramCatalog.EmptyHint);
    }
}

public class DesktopProgramStarterTests
{
    private sealed class Env
    {
        public FakeVirtualDesktops Vd { get; } = new("Arbeit", "Privat", "Spiele");
        public FakeWindows Windows { get; } = new();
        public FakeProcesses Processes { get; }
        public FakeClock Clock { get; } = new();
        public DesktopProgramStarter Starter { get; }
        public Env()
        {
            Processes = new FakeProcesses(Windows);
            Vd.Current = Vd.Desktops[0].Id;
            Starter = new DesktopProgramStarter(Windows, Vd, Processes, Clock) { WindowTimeout = TimeSpan.FromSeconds(3), SettleDelay = TimeSpan.Zero };
        }
        public DesktopProgram Program(string proc, AppKind kind = AppKind.Normal, string? aumid = null) => new()
        {
            Key = DesktopProgramCatalog.KeyOf(proc, null, aumid, kind),
            DisplayName = proc,
            ProcessName = proc,
            ExecutablePath = $@"C:\Apps\{proc}\{proc}.exe",
            AppUserModelId = aumid,
            Kind = kind,
        };
        public WindowRecord Live(string proc, int desktop, long handle)
        {
            var w = T.W(proc, desktop: desktop, handle: handle);
            w.DesktopId = Vd.Desktops[desktop].Id;
            Windows.Add(w);
            Vd.WindowDesktop[handle] = w.DesktopId;
            return w;
        }
    }

    [Fact]
    public async Task Neues_Fenster_landet_auf_dem_gewuenschten_Desktop()
    {
        var e = new Env();
        e.Processes.OnLaunch["code"] = _ => e.Live("code", 0, 50); // erscheint auf dem aktiven Desktop 1
        var r = await e.Starter.StartAsync(e.Program("code"), e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.Started, r.Status);
        Assert.Equal(e.Vd.Desktops[1].Id, e.Vd.WindowDesktop[50]);
        Assert.Single(e.Processes.Launched);
    }

    [Fact]
    public async Task Schon_offenes_Programm_wird_nicht_doppelt_gestartet()
    {
        var e = new Env();
        e.Live("firefox", 1, 70);
        var r = await e.Starter.StartAsync(e.Program("firefox", AppKind.Browser), e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.Activated, r.Status);
        Assert.Empty(e.Processes.Launched);
        Assert.Contains(70, e.Windows.Focused);
    }

    [Fact]
    public async Task Laufender_Browser_auf_anderem_Desktop_bekommt_neues_Fenster_das_alte_bleibt()
    {
        var e = new Env();
        e.Live("firefox", 0, 80);
        e.Processes.OnLaunch["firefox"] = _ => e.Live("firefox", 0, 81);
        var r = await e.Starter.StartAsync(e.Program("firefox", AppKind.Browser), e.Vd.Desktops[2]);
        Assert.Equal(ProgramStartStatus.Started, r.Status);
        Assert.Contains("-new-window", e.Processes.Launched.Single().Arguments);
        Assert.Equal(e.Vd.Desktops[0].Id, e.Vd.WindowDesktop[80]);
        Assert.Equal(e.Vd.Desktops[2].Id, e.Vd.WindowDesktop[81]);
    }

    [Fact]
    public async Task Einzelinstanz_ohne_neues_Fenster_verschiebt_das_vorhandene_nicht()
    {
        var e = new Env();
        e.Live("spotify", 0, 90);
        var r = await e.Starter.StartAsync(e.Program("spotify"), e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.RunningElsewhere, r.Status);
        Assert.Equal(e.Vd.Desktops[0].Id, e.Vd.WindowDesktop[90]);
        Assert.DoesNotContain(e.Vd.Calls, c => c.StartsWith("move 90"));
    }

    [Fact]
    public async Task Fehlender_Programmpfad_meldet_sich_ohne_Absturz()
    {
        var e = new Env();
        e.Processes.Missing.Add("code");
        var r = await e.Starter.StartAsync(e.Program("code"), e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.NotFound, r.Status);
        Assert.Contains("nicht gefunden", r.Message);
        Assert.Empty(e.Processes.Launched);
    }

    [Fact]
    public async Task Eingeschraenkte_Desktop_Schnittstelle_startet_nicht_auf_fremdem_Desktop()
    {
        var e = new Env();
        e.Vd.Manage = false;
        var r = await e.Starter.StartAsync(e.Program("code"), e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.Failed, r.Status);
        Assert.Contains("nur lesen", r.Message);
        Assert.Empty(e.Processes.Launched);
    }

    [Fact]
    public async Task Store_App_wird_ueber_AUMID_gestartet()
    {
        var e = new Env();
        var p = e.Program("ApplicationFrameHost", AppKind.Uwp, "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App");
        p.ExecutablePath = null;
        e.Processes.OnLaunch["explorer"] = _ =>
        {
            var w = e.Live("ApplicationFrameHost", 0, 60);
            w.Kind = AppKind.Uwp;
            w.AppUserModelId = p.AppUserModelId;
            e.Windows.Remove(60);
            e.Windows.Add(w);
        };
        var r = await e.Starter.StartAsync(p, e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.Started, r.Status);
        Assert.Equal(p.AppUserModelId, e.Processes.Launched.Single().AppUserModelId);
        Assert.Equal(e.Vd.Desktops[1].Id, e.Vd.WindowDesktop[60]);
    }

    [Fact]
    public async Task Alle_starten_startet_nur_fehlende()
    {
        var e = new Env();
        e.Live("code", 1, 30);
        e.Processes.OnLaunch["firefox"] = _ => e.Live("firefox", 0, 31);
        e.Processes.OnLaunch["devenv"] = _ => e.Live("devenv", 0, 32);
        var programs = new List<DesktopProgram> { e.Program("code"), e.Program("firefox", AppKind.Browser), e.Program("devenv") };
        var results = await e.Starter.StartMissingAsync(programs, e.Vd.Desktops[1]);
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Equal(ProgramStartStatus.Started, r.Status));
        Assert.Equal(2, e.Processes.Launched.Count);
        Assert.DoesNotContain(e.Processes.Launched, l => l.FileName.Contains("code", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(e.Vd.Desktops[1].Id, e.Vd.WindowDesktop[31]);
        Assert.Equal(e.Vd.Desktops[1].Id, e.Vd.WindowDesktop[32]);
        Assert.Equal(e.Vd.Desktops[1].Id, e.Vd.WindowDesktop[30]);
    }

    [Fact]
    public async Task Langsames_Programm_ohne_Fenster_meldet_Zeitlimit()
    {
        var e = new Env();
        var r = await e.Starter.StartAsync(e.Program("blender"), e.Vd.Desktops[1]);
        Assert.Equal(ProgramStartStatus.NoWindow, r.Status);
        Assert.Single(e.Processes.Launched);
    }
}
