using DeskRecall.Core.Apps;
using DeskRecall.Core.Models;
using DeskRecall.Core.Rules;

namespace DeskRecall.Core.Desktops;

/// <summary>Ein Programm, das normalerweise auf einen Desktop gehört (aus Profil oder Programmregel).</summary>
public sealed class DesktopProgram
{
    public required string Key { get; init; }
    public required string DisplayName { get; set; }
    public string ProcessName { get; set; } = "";
    public string? ExecutablePath { get; set; }
    public string? AppUserModelId { get; set; }
    public string? IconPath { get; set; }
    public string? DocumentPath { get; set; }
    public string? ExplorerFolderPath { get; set; }
    public AppKind Kind { get; set; }
    /// <summary>Auf diesem Desktop ist bereits ein Fenster dieses Programms offen.</summary>
    public bool IsOpen { get; set; }
    /// <summary>Fenster auf diesem Desktop (für „zum Fenster wechseln“).</summary>
    public long? OpenHandle { get; set; }
    public Guid OpenDesktopId { get; set; }

    public bool IsStoreApp => !string.IsNullOrWhiteSpace(AppUserModelId)
        && (Kind == AppKind.Uwp || string.IsNullOrWhiteSpace(ExecutablePath) || AppIdentity.IsPackagedPath(ExecutablePath));

    public WindowRecord ToLaunchRecord() => new()
    {
        ProcessName = ProcessName,
        ExecutablePath = ExecutablePath,
        AppUserModelId = AppUserModelId,
        DisplayName = DisplayName,
        DocumentPath = DocumentPath,
        ExplorerFolderPath = ExplorerFolderPath,
        Kind = Kind,
    };
}

/// <summary>
/// Ermittelt die Programme, die normalerweise auf einen Desktop gehören: aus dem aktiven Profil
/// und aus den Programmregeln (auch angeheftete Programme), ohne Doppelte.
/// </summary>
public static class DesktopProgramCatalog
{
    public const string EmptyHint =
        "Für diesen Desktop sind noch keine Programme hinterlegt. Ordne Programme über „Weitere Programme“ und das Stecknadel-Symbol zu " +
        "oder speichere die aktuelle Anordnung mit „Profil speichern“ als Profil.";

    public static string KeyOf(string? processName, string? executablePath, string? aumid, AppKind kind)
    {
        if (!string.IsNullOrWhiteSpace(aumid) && (kind == AppKind.Uwp || string.IsNullOrWhiteSpace(executablePath) || AppIdentity.IsPackagedPath(executablePath)))
            return "aumid:" + aumid.Trim().ToLowerInvariant();
        var proc = AppIdentity.NormalizeProcessName(processName);
        if (proc.Length == 0 && !string.IsNullOrWhiteSpace(executablePath))
            proc = AppIdentity.NormalizeProcessName(WinPath.GetFileName(executablePath));
        return "proc:" + proc;
    }

    public static string KeyOf(WindowRecord w) => KeyOf(w.ProcessName, w.ExecutablePath, w.AppUserModelId, w.Kind);

    public static string KeyOf(AppRule r)
    {
        var kind = !string.IsNullOrWhiteSpace(r.AppUserModelId) && (string.IsNullOrWhiteSpace(r.ExecutablePath) || AppIdentity.IsPackagedPath(r.ExecutablePath))
            ? AppKind.Uwp : AppKind.Normal;
        return KeyOf(r.ProcessName, r.ExecutablePath, r.AppUserModelId, kind);
    }

    /// <summary>Gehört das Live-Fenster zu diesem Programm?</summary>
    public static bool Matches(DesktopProgram p, WindowRecord w)
    {
        if (!string.IsNullOrWhiteSpace(p.AppUserModelId) && !string.IsNullOrWhiteSpace(w.AppUserModelId))
            return string.Equals(p.AppUserModelId.Trim(), w.AppUserModelId.Trim(), StringComparison.OrdinalIgnoreCase);
        if (p.Key.StartsWith("aumid:", StringComparison.Ordinal))
            return string.Equals(p.Key, KeyOf(w), StringComparison.Ordinal);
        // Store-Fenster ohne Kennung nicht über den gemeinsamen Rahmenprozess zuordnen.
        if (AppIdentity.NormalizeProcessName(w.ProcessName) == "applicationframehost" && p.Key != "proc:applicationframehost") return false;
        if (string.Equals(p.Key, KeyOf(w), StringComparison.Ordinal)) return true;
        if (!string.IsNullOrWhiteSpace(p.ExecutablePath) && !string.IsNullOrWhiteSpace(w.ExecutablePath)
            && string.Equals(InstalledAppCatalog.NormalizePath(p.ExecutablePath), InstalledAppCatalog.NormalizePath(w.ExecutablePath), StringComparison.Ordinal))
            return true;
        var a = AppIdentity.NormalizeProcessName(p.ProcessName);
        return a.Length > 0 && a == AppIdentity.NormalizeProcessName(w.ProcessName);
    }

    /// <summary>Ordnet ein gespeichertes Fenster seinem heutigen Desktop zu (Kennung, sonst Name, sonst Position).</summary>
    internal static DesktopInfo? MapSavedDesktop(WindowRecord w, SessionSnapshot? profile, IReadOnlyList<DesktopInfo> current)
    {
        if (w.DesktopId != Guid.Empty)
        {
            var byId = current.FirstOrDefault(d => d.Id == w.DesktopId);
            if (byId is not null) return byId;
        }
        var saved = profile?.Desktops.FirstOrDefault(d => d.Id != Guid.Empty && d.Id == w.DesktopId)
                    ?? profile?.Desktops.FirstOrDefault(d => d.Index == w.DesktopIndex);
        if (saved is not null && !string.IsNullOrWhiteSpace(saved.Name))
        {
            var named = current.Where(d => string.Equals(d.Name, saved.Name, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
            if (named.Count == 1) return named[0];
        }
        return current.FirstOrDefault(d => d.Index == w.DesktopIndex);
    }

    private static bool OnDesktop(WindowRecord w, DesktopInfo target, Guid activeDesktopId)
    {
        if (w.IsPinned) return true; // angeheftet: auf jedem Desktop sichtbar
        if (w.DesktopId != Guid.Empty) return w.DesktopId == target.Id;
        return w.DesktopIndex == target.Index;
    }

    /// <summary>
    /// Programme für <paramref name="target"/>, in stabiler Reihenfolge (Profil zuerst, dann Regeln), ohne Doppelte,
    /// mit Kennzeichnung, ob auf diesem Desktop bereits ein Fenster offen ist.
    /// </summary>
    public static List<DesktopProgram> Build(
        DesktopInfo target,
        SessionSnapshot? profile,
        IEnumerable<AppRule> rules,
        IReadOnlyList<DesktopInfo> currentDesktops,
        IEnumerable<WindowRecord> liveWindows,
        Guid activeDesktopId)
    {
        var list = new List<DesktopProgram>();
        var byKey = new Dictionary<string, DesktopProgram>(StringComparer.Ordinal);

        void Add(DesktopProgram p)
        {
            if (byKey.TryGetValue(p.Key, out var existing))
            {
                existing.ExecutablePath ??= p.ExecutablePath;
                existing.AppUserModelId ??= p.AppUserModelId;
                existing.IconPath ??= p.IconPath;
                existing.DocumentPath ??= p.DocumentPath;
                existing.ExplorerFolderPath ??= p.ExplorerFolderPath;
                if (existing.Kind == AppKind.Normal && p.Kind != AppKind.Normal) existing.Kind = p.Kind;
                return;
            }
            byKey[p.Key] = p;
            list.Add(p);
        }

        foreach (var w in (profile?.Windows ?? Enumerable.Empty<WindowRecord>()).Where(w => !w.IsPinned).OrderBy(w => w.ZOrder))
        {
            if (w.DesktopIndex < 0 && w.DesktopId == Guid.Empty) continue;
            var mapped = MapSavedDesktop(w, profile, currentDesktops);
            if (mapped is null || mapped.Id != target.Id) continue;
            if (IsSystem(w.ProcessName, w.Kind)) continue;
            var name = AppCatalog.FriendlyName(w.ProcessName) ?? w.FriendlyName;
            Add(new DesktopProgram
            {
                Key = KeyOf(w),
                DisplayName = string.IsNullOrWhiteSpace(name) ? w.ProcessName : name,
                ProcessName = w.ProcessName,
                ExecutablePath = w.ExecutablePath,
                AppUserModelId = w.AppUserModelId,
                IconPath = w.ExecutablePath,
                DocumentPath = w.DocumentPath,
                ExplorerFolderPath = w.Kind == AppKind.Explorer ? w.ExplorerFolderPath : null,
                Kind = w.Kind,
            });
        }

        foreach (var rule in rules.Where(r => r.Enabled && !r.Exclude && r.TargetDesktop == target.Index + 1))
        {
            if (IsSystem(rule.ProcessName, AppKind.Normal) && string.IsNullOrWhiteSpace(rule.AppUserModelId)) continue;
            var proc = string.IsNullOrWhiteSpace(rule.ProcessName) && !string.IsNullOrWhiteSpace(rule.ExecutablePath)
                ? WinPath.GetFileNameWithoutExtension(rule.ExecutablePath) : rule.ProcessName;
            var name = !string.IsNullOrWhiteSpace(rule.Name) ? rule.Name : AppCatalog.FriendlyName(proc) ?? proc;
            var kind = !string.IsNullOrWhiteSpace(rule.AppUserModelId) && (string.IsNullOrWhiteSpace(rule.ExecutablePath) || AppIdentity.IsPackagedPath(rule.ExecutablePath))
                ? AppKind.Uwp : AppCatalog.Classify(proc, "", rule.AppUserModelId);
            Add(new DesktopProgram
            {
                Key = KeyOf(rule),
                DisplayName = string.IsNullOrWhiteSpace(name) ? "Programm" : name,
                ProcessName = proc,
                ExecutablePath = rule.ExecutablePath,
                AppUserModelId = rule.AppUserModelId,
                IconPath = rule.IconPath ?? rule.ExecutablePath,
                Kind = kind,
            });
        }

        MarkOpen(list, target, liveWindows, activeDesktopId);
        return list;
    }

    private static bool IsSystem(string processName, AppKind kind)
    {
        var n = AppIdentity.NormalizeProcessName(processName);
        if (kind is AppKind.Explorer or AppKind.Uwp) return false; // Store-Apps laufen im Rahmenprozess
        return n == "explorer" || AppCatalog.IsNeverLaunch(processName) && n != "explorer";
    }

    /// <summary>Aktualisiert „offen“ anhand der aktuell offenen Fenster.</summary>
    public static void MarkOpen(IEnumerable<DesktopProgram> programs, DesktopInfo target, IEnumerable<WindowRecord> liveWindows, Guid activeDesktopId)
    {
        var live = liveWindows.ToList();
        foreach (var p in programs)
        {
            var open = live.FirstOrDefault(w => Matches(p, w) && OnDesktop(w, target, activeDesktopId));
            p.IsOpen = open is not null;
            p.OpenHandle = open?.Handle;
            p.OpenDesktopId = open is null ? Guid.Empty : (open.IsPinned ? activeDesktopId : open.DesktopId);
        }
    }

    /// <summary>„Alle starten“: nur die Programme, die auf diesem Desktop noch fehlen.</summary>
    public static List<DesktopProgram> Missing(IEnumerable<DesktopProgram> programs) => programs.Where(p => !p.IsOpen).ToList();
}
