using DeskRecall.Core.Abstractions;
using DeskRecall.Core.Models;
using DeskRecall.Core.Rules;
using DeskRecall.Core.Settings;

namespace DeskRecall.Core.Desktops;

public enum DistributionStatus { Moved, AlreadyAssigned, Planned, Unassigned, Failed }

public sealed record WindowAssignment(WindowRecord Window, DistributionStatus Status, string? DesktopName = null)
{
    public string Description => Status switch
    {
        DistributionStatus.Moved => $"verschoben → {DesktopName}",
        DistributionStatus.AlreadyAssigned => $"bereits auf {DesktopName}",
        DistributionStatus.Planned => $"→ {DesktopName}",
        DistributionStatus.Failed => $"Verschieben nach {DesktopName} fehlgeschlagen",
        _ => "keine eindeutige Zuordnung",
    };
}

public sealed record DistributionReport(IReadOnlyList<WindowAssignment> Items, bool Preview)
{
    public string Summary
    {
        get
        {
            if (Items.Count == 0) return "Keine passenden geöffneten Fenster gefunden.";
            var moved = Items.Count(i => i.Status == (Preview ? DistributionStatus.Planned : DistributionStatus.Moved));
            var assigned = Items.Count(i => i.Status == DistributionStatus.AlreadyAssigned);
            var unassigned = Items.Count(i => i.Status == DistributionStatus.Unassigned);
            var failed = Items.Count(i => i.Status == DistributionStatus.Failed);
            var parts = new List<string> { $"{moved} {(Preview ? "zum Verschieben" : "verschoben")}" };
            if (assigned > 0) parts.Add($"{assigned} bereits richtig");
            if (unassigned > 0) parts.Add($"{unassigned} ohne eindeutige Zuordnung");
            if (failed > 0) parts.Add($"{failed} fehlgeschlagen");
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>Verteilt vorhandene Fenster anhand von Programmregeln und gespeicherten Desktop-Zuordnungen.</summary>
public sealed class WindowDistributor(IWindowManager windows, IVirtualDesktopService desktops, IRuleEngine rules)
{
    public DistributionReport Distribute(SessionSnapshot? profile, AppSettings settings, CancellationToken cancellationToken,
        bool preview = false, long? newWindow = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!desktops.CanManage)
            throw new InvalidOperationException("Die virtuelle Desktop-Verwaltung ist auf diesem Windows-System gerade nicht verfügbar.");

        var current = desktops.GetDesktops();
        if (current.Count == 0)
            throw new InvalidOperationException("Windows hat keine virtuellen Desktops gemeldet.");

        var savedByApp = (profile?.Windows ?? Enumerable.Empty<WindowRecord>())
            .Where(w => !w.IsPinned && w.DesktopIndex >= 0)
            .ToLookup(w => w.AppKey);
        var excludedApps = settings.Exclusions.ProcessNames.Select(AppIdentity.NormalizeProcessName).ToHashSet();
        var excludedTitles = settings.Exclusions.TitleContains.Where(t => !string.IsNullOrWhiteSpace(t)).ToArray();
        var result = new List<WindowAssignment>();
        foreach (var window in windows.EnumerateAppWindows(detailed: false))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if ((newWindow is long handle && window.Handle != handle) || window.IsPinned
                || excludedApps.Contains(AppIdentity.NormalizeProcessName(window.ProcessName))
                || excludedTitles.Any(t => window.Title.Contains(t, StringComparison.OrdinalIgnoreCase))) continue;

            var rule = rules.Evaluate(window, liveOnly: newWindow.HasValue);
            if (rule.Excluded || (newWindow.HasValue && rules.Evaluate(window).Excluded)) continue;

            var saved = ChooseSavedWindow(window, savedByApp[window.AppKey]);
            var index = rule.TargetDesktopIndex ?? saved?.DesktopIndex;
            if (index is null)
            {
                result.Add(new(window, DistributionStatus.Unassigned));
                continue;
            }

            var savedId = rule.TargetDesktopIndex is null ? saved!.DesktopId : Guid.Empty;
            var target = current.FirstOrDefault(d => d.Id == savedId);
            var savedDesktop = profile?.Desktops.FirstOrDefault(d => d.Index == index);
            if (target is null && rule.TargetDesktopIndex is null && !string.IsNullOrWhiteSpace(savedDesktop?.Name))
            {
                var named = current.Where(d => string.Equals(d.Name, savedDesktop.Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
                if (named.Count == 1) target = named[0];
            }

            // Die Grenze gilt nur fürs automatische Anlegen aus einer Datei oder Regel.
            var canCreate = settings.Desktops.CreateMissingDesktops && index < 64;
            while (target is null && index >= current.Count && canCreate && !preview)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = profile?.Desktops.FirstOrDefault(d => d.Index == current.Count)?.Name;
                if (desktops.CreateDesktop(name) is not { } created) break;
                var updated = desktops.GetDesktops();
                if (updated.Count <= current.Count || updated.All(d => d.Id != created.Id)) break;
                current = updated;
            }

            target ??= current.FirstOrDefault(d => d.Index == index);
            var label = target?.DisplayName ?? $"Desktop {index.Value + 1L}";
            if (target is null)
            {
                result.Add(new(window, preview && canCreate ? DistributionStatus.Planned : DistributionStatus.Failed, label));
                continue;
            }

            if (desktops.GetWindowDesktopId(window.Handle) == target.Id)
            {
                result.Add(new(window, DistributionStatus.AlreadyAssigned, label));
                continue;
            }

            var status = preview ? DistributionStatus.Planned
                : windows.IsAlive(window.Handle) && desktops.MoveWindowToDesktop(window.Handle, target.Id)
                    ? DistributionStatus.Moved : DistributionStatus.Failed;
            result.Add(new(window, status, label));
        }
        return new DistributionReport(result, preview);
    }

    private static WindowRecord? ChooseSavedWindow(WindowRecord window, IEnumerable<WindowRecord> candidates)
    {
        var saved = candidates.ToList();
        var exact = saved.FirstOrDefault(w => w.Handle != 0 && w.Handle == window.Handle && w.ProcessId == window.ProcessId);
        if (exact is not null) return exact;
        if (!string.IsNullOrWhiteSpace(window.Title))
        {
            var byTitle = saved.Where(w => string.Equals(w.Title, window.Title, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byTitle.Count > 0) return SingleDesktop(byTitle);
        }
        return SingleDesktop(saved);
    }

    private static WindowRecord? SingleDesktop(List<WindowRecord> candidates) =>
        candidates.Select(w => w.DesktopIndex).Distinct().Take(2).Count() == 1 ? candidates[0] : null;
}
