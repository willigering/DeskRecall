using DeskRecall.Core.Abstractions;
using DeskRecall.Core.Apps;
using DeskRecall.Core.Logging;
using DeskRecall.Core.Models;

namespace DeskRecall.Core.Desktops;

public enum ProgramStartStatus
{
    /// <summary>Gestartet und das neue Fenster liegt auf dem gewünschten Desktop.</summary>
    Started,
    /// <summary>War auf diesem Desktop schon offen; das Fenster wurde nach vorn geholt.</summary>
    Activated,
    /// <summary>Gestartet, aber es ist kein neues Fenster erschienen.</summary>
    NoWindow,
    /// <summary>Das Programm läuft bereits auf einem anderen Desktop und hat kein neues Fenster geöffnet.</summary>
    RunningElsewhere,
    NotFound,
    Failed,
    /// <summary>Fenster ist erschienen, konnte aber nicht auf den Desktop verschoben werden.</summary>
    NotMoved,
}

public sealed record ProgramStartResult(DesktopProgram Program, ProgramStartStatus Status, string Message, long? Handle = null)
{
    public bool Ok => Status is ProgramStartStatus.Started or ProgramStartStatus.Activated;
}

/// <summary>
/// Startet ein Programm für einen bestimmten Desktop und legt nur dessen neues Fenster dort ab.
/// Bereits offene, fremde Fenster werden nie verschoben.
/// </summary>
public sealed class DesktopProgramStarter(
    IWindowManager windows,
    IVirtualDesktopService desktops,
    IProcessManager processes,
    IClock clock,
    ILogService? log = null)
{
    public TimeSpan WindowTimeout { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(300);
    /// <summary>Nachkontrolle, weil Live-Regeln ein neues Fenster nach etwa 1,2 s selbst zuordnen können.</summary>
    public TimeSpan SettleDelay { get; init; } = TimeSpan.FromMilliseconds(1800);

    private const string Src = "Programmstart";

    /// <summary>Fenster dieses Programms, die auf dem Ziel-Desktop offen sind.</summary>
    public WindowRecord? FindOpenOnDesktop(DesktopProgram program, DesktopInfo target)
    {
        return SafeEnumerate().FirstOrDefault(w => DesktopProgramCatalog.Matches(program, w)
            && (w.IsPinned || (w.DesktopId != Guid.Empty ? w.DesktopId == target.Id : w.DesktopIndex == target.Index)));
    }

    public async Task<ProgramStartResult> StartAsync(DesktopProgram program, DesktopInfo target, CancellationToken ct = default)
    {
        var name = program.DisplayName;
        try
        {
            // 1. Schon auf diesem Desktop offen → zum Fenster wechseln, nichts doppelt starten.
            if (FindOpenOnDesktop(program, target) is { } open)
            {
                await WindowActivation.ActivateAsync(desktops, windows, open.Handle, target.Id, clock, ct).ConfigureAwait(false);
                return new(program, ProgramStartStatus.Activated, $"{name} ist auf {target.DisplayName} schon offen.", open.Handle);
            }

            var before = SafeEnumerate();
            var beforeHandles = before.Select(w => w.Handle).ToHashSet();
            var elsewhere = before.Where(w => DesktopProgramCatalog.Matches(program, w)).ToList();
            var current = desktops.GetCurrentDesktopId();
            var needsMove = current != target.Id;

            if (needsMove && !desktops.CanManage)
                return new(program, ProgramStartStatus.Failed,
                    $"{name} kann nicht auf {target.DisplayName} gestartet werden: Virtuelle Desktops lassen sich gerade nur lesen. Wechsle zuerst auf {target.DisplayName} und starte es dort.");

            // 2. Starten
            var request = BuildRequest(program, elsewhere.Count > 0, out var problem);
            if (request is null)
                return new(program, ProgramStartStatus.NotFound, problem!);

            LaunchResult launch;
            try { launch = processes.Launch(request); }
            catch (Exception ex) { launch = new LaunchResult(LaunchStatus.Failed, null, ex.Message); }

            switch (launch.Status)
            {
                case LaunchStatus.NotFound:
                    return new(program, ProgramStartStatus.NotFound, $"{name} wurde nicht gefunden. Der Programmpfad fehlt oder das Programm wurde verschoben.");
                case LaunchStatus.RequiresElevation:
                    return new(program, ProgramStartStatus.Failed, $"{name} benötigt Administratorrechte und wurde nicht gestartet.");
                case LaunchStatus.Failed:
                    return new(program, ProgramStartStatus.Failed, $"{name} konnte nicht gestartet werden{(string.IsNullOrWhiteSpace(launch.Message) ? "." : ": " + launch.Message)}");
            }
            log?.Info(Src, $"{name} für {target.DisplayName} gestartet.");

            // 3. Auf ein neues Fenster warten (nur Fenster, die vorher nicht offen waren).
            var deadline = clock.Now + WindowTimeout;
            WindowRecord? fresh = null;
            while (fresh is null)
            {
                ct.ThrowIfCancellationRequested();
                fresh = SafeEnumerate().FirstOrDefault(w => !beforeHandles.Contains(w.Handle) && DesktopProgramCatalog.Matches(program, w));
                if (fresh is not null) break;
                if (clock.Now >= deadline) break;
                await clock.Delay(PollInterval, ct).ConfigureAwait(false);
            }

            if (fresh is null)
            {
                if (elsewhere.Count > 0)
                    return new(program, ProgramStartStatus.RunningElsewhere,
                        $"{name} läuft bereits auf einem anderen Desktop und hat kein neues Fenster geöffnet. Das vorhandene Fenster wurde nicht verschoben.");
                return new(program, ProgramStartStatus.NoWindow,
                    $"{name} wurde gestartet, aber nach {WindowTimeout.TotalSeconds:0} s ist kein Fenster erschienen.");
            }

            // 4. Nur das neue Fenster auf den Ziel-Desktop legen.
            if (!PlaceNewWindow(fresh.Handle, target))
                return new(program, ProgramStartStatus.NotMoved, $"{name} wurde gestartet, aber das Fenster konnte nicht auf {target.DisplayName} verschoben werden.", fresh.Handle);

            if (SettleDelay > TimeSpan.Zero)
            {
                await clock.Delay(SettleDelay, ct).ConfigureAwait(false);
                if (windows.IsAlive(fresh.Handle)) PlaceNewWindow(fresh.Handle, target);
            }
            return new(program, ProgramStartStatus.Started, $"{name} wurde auf {target.DisplayName} gestartet.", fresh.Handle);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            log?.Warn(Src, $"{name}: Start fehlgeschlagen", ex);
            return new(program, ProgramStartStatus.Failed, $"{name} konnte nicht gestartet werden: {ex.Message}");
        }
    }

    /// <summary>„Alle starten“: startet nacheinander nur die Programme, die auf diesem Desktop fehlen.</summary>
    public async Task<IReadOnlyList<ProgramStartResult>> StartMissingAsync(IReadOnlyList<DesktopProgram> programs, DesktopInfo target, CancellationToken ct = default)
    {
        var results = new List<ProgramStartResult>();
        foreach (var p in programs)
        {
            ct.ThrowIfCancellationRequested();
            if (FindOpenOnDesktop(p, target) is not null) continue;
            results.Add(await StartAsync(p, target, ct).ConfigureAwait(false));
        }
        return results;
    }

    private bool PlaceNewWindow(long handle, DesktopInfo target)
    {
        if (!desktops.CanManage) return desktops.GetCurrentDesktopId() == target.Id;
        var where = desktops.GetWindowDesktopId(handle);
        if (where == target.Id) return true;
        return desktops.MoveWindowToDesktop(handle, target.Id);
    }

    private LaunchRequest? BuildRequest(DesktopProgram p, bool alreadyRunning, out string? problem)
    {
        problem = null;
        var name = p.DisplayName;
        if (p.Kind == AppKind.Explorer && !string.IsNullOrWhiteSpace(p.ExplorerFolderPath))
            return new LaunchRequest("explorer.exe", CommandLine.Quote(p.ExplorerFolderPath!), null, null, false, false, name);

        if (p.IsStoreApp)
        {
            if (string.IsNullOrWhiteSpace(p.AppUserModelId))
            {
                problem = $"{name} ist eine Store-App ohne Startkennung und kann nicht gestartet werden.";
                return null;
            }
            return new LaunchRequest("explorer.exe", CommandLine.Quote("shell:AppsFolder\\" + p.AppUserModelId), null, p.AppUserModelId, false, false, name);
        }

        var resolved = processes.Resolve(p.ToLaunchRecord());
        if (resolved is null)
        {
            problem = $"{name} wurde nicht gefunden (Programmpfad fehlt, verschoben oder deinstalliert): {p.ExecutablePath ?? p.ProcessName}";
            return null;
        }

        var args = resolved.Arguments;
        // Browser, die schon laufen, öffnen beim normalen Start oft nur das vorhandene Fenster.
        // Ein neues Fenster lässt sich über den Schalter „neues Fenster“ anfordern.
        if (alreadyRunning && AppCatalog.IsBrowser(p.ProcessName))
            args = Join(args, BrowserNewWindowArgument(p.ProcessName));
        else if (!string.IsNullOrWhiteSpace(p.DocumentPath))
            args = Join(args, CommandLine.Quote(p.DocumentPath!));

        var workDir = WinPath.GetDirectoryName(resolved.FileName);
        return new LaunchRequest(resolved.FileName, args, workDir, null, false, false, name);
    }

    internal static string BrowserNewWindowArgument(string processName) =>
        AppIdentity.NormalizeProcessName(processName) is "firefox" or "librewolf" or "waterfox" or "floorp" or "zen"
            ? "-new-window about:blank"
            : "--new-window";

    private static string? Join(string? a, string? b) =>
        string.IsNullOrWhiteSpace(a) ? b : string.IsNullOrWhiteSpace(b) ? a : a + " " + b;

    private List<WindowRecord> SafeEnumerate()
    {
        try { return windows.EnumerateAppWindows(detailed: false).ToList(); }
        catch (Exception ex) { log?.Warn(Src, "Fenster konnten nicht gelesen werden", ex); return new(); }
    }
}
