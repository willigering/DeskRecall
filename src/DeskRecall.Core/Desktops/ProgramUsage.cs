using System.Text.Json;
using System.Text.Json.Serialization;
using DeskRecall.Core.Apps;
using DeskRecall.Core.Models;

namespace DeskRecall.Core.Desktops;

/// <summary>Wie oft ein Programm auf einem Desktop neu geöffnet wurde. Keine Fenstertitel.</summary>
public sealed class ProgramUsageEntry
{
    public string Key { get; set; } = "";
    /// <summary>Kennung des virtuellen Desktops (bleibt beim Umsortieren gleich).</summary>
    public string DesktopId { get; set; } = "";
    /// <summary>Position des Desktops bei der letzten Zählung (Ersatz, falls die Kennung nicht mehr existiert).</summary>
    public int DesktopIndex { get; set; }
    public int Count { get; set; }
    public DateTimeOffset LastUsed { get; set; }

    // Startangaben, damit ein häufiges Programm auch ohne Profil/Regel gestartet werden kann.
    public string ProcessName { get; set; } = "";
    public string? ExecutablePath { get; set; }
    public string? AppUserModelId { get; set; }
    public string? DisplayName { get; set; }
    public AppKind Kind { get; set; }
}

/// <summary>
/// Zählt lokal, wie oft ein Programm auf welchem Desktop neu geöffnet wird.
/// Bereits offene Fenster werden beim Start nur als bekannt vermerkt, Verschieben zählt nicht.
/// </summary>
public sealed class ProgramUsageTracker
{
    public const int MaxEntries = 300;
    private readonly object _lock = new();
    private readonly Dictionary<long, string> _known = new();
    private readonly List<ProgramUsageEntry> _entries = new();
    private bool _baselineDone;
    private bool _dirty;

    public bool BaselineDone { get { lock (_lock) return _baselineDone; } }
    public bool IsDirty { get { lock (_lock) return _dirty; } }

    public IReadOnlyList<ProgramUsageEntry> Entries
    {
        get { lock (_lock) return _entries.Select(Clone).ToList(); }
    }

    private static ProgramUsageEntry Clone(ProgramUsageEntry e) => new()
    {
        Key = e.Key, DesktopId = e.DesktopId, DesktopIndex = e.DesktopIndex, Count = e.Count, LastUsed = e.LastUsed,
        ProcessName = e.ProcessName, ExecutablePath = e.ExecutablePath, AppUserModelId = e.AppUserModelId,
        DisplayName = e.DisplayName, Kind = e.Kind,
    };

    public static bool IsExcluded(WindowRecord w)
    {
        var n = AppIdentity.NormalizeProcessName(w.ProcessName);
        if (n is "deskrecall" or "deskcontrol") return true;
        if (w.Kind == AppKind.Explorer) return false;
        if (n == "explorer") return true;
        return AppCatalog.IsNeverLaunch(w.ProcessName) && w.Kind != AppKind.Uwp;
    }

    /// <summary>Erster Abgleich nach dem Start: vorhandene Fenster gelten als bekannt und werden nicht gezählt.</summary>
    public void SetBaseline(IEnumerable<WindowRecord> windows)
    {
        lock (_lock)
        {
            foreach (var w in windows)
                _known[w.Handle] = DesktopProgramCatalog.KeyOf(w);
            _baselineDone = true;
        }
    }

    /// <summary>
    /// Gleicht mit den aktuell offenen Fenstern ab. Neue Fenster werden gezählt, verschobene nur umgemerkt.
    /// Vor dem ersten Abgleich wird nur die Grundmenge erfasst.
    /// </summary>
    public void Observe(IReadOnlyList<WindowRecord> windows, IReadOnlyList<DesktopInfo> desktops, Guid activeDesktopId, DateTimeOffset now)
    {
        lock (_lock)
        {
            if (!_baselineDone)
            {
                foreach (var w in windows) _known[w.Handle] = DesktopProgramCatalog.KeyOf(w);
                _baselineDone = true;
                return;
            }
            foreach (var w in windows)
            {
                if (_known.ContainsKey(w.Handle)) continue;
                _known[w.Handle] = DesktopProgramCatalog.KeyOf(w);
                CountNew(w, desktops, activeDesktopId, now);
            }
            // Geschlossene Fenster werden über das Ereignis „Fenster zerstört“ vergessen. Hier nicht entfernen,
            // damit ein kurzzeitig nicht aufgezähltes Fenster später nicht erneut als neu gezählt wird.
        }
    }

    /// <summary>Ein neu angezeigtes Fenster (Ereignis). Zählt nur, wenn das Handle noch nicht bekannt ist.</summary>
    public bool NoteShown(WindowRecord? w, IReadOnlyList<DesktopInfo> desktops, Guid activeDesktopId, DateTimeOffset now)
    {
        if (w is null) return false;
        lock (_lock)
        {
            if (!_baselineDone)
            {
                _known[w.Handle] = DesktopProgramCatalog.KeyOf(w);
                return false;
            }
            if (_known.ContainsKey(w.Handle)) return false;
            _known[w.Handle] = DesktopProgramCatalog.KeyOf(w);
            return CountNew(w, desktops, activeDesktopId, now);
        }
    }

    public void NoteDestroyed(long handle)
    {
        lock (_lock) _known.Remove(handle);
    }

    private bool CountNew(WindowRecord w, IReadOnlyList<DesktopInfo> desktops, Guid activeDesktopId, DateTimeOffset now)
    {
        if (IsExcluded(w)) return false;
        var desktopId = w.IsPinned || w.DesktopId == Guid.Empty ? activeDesktopId : w.DesktopId;
        if (desktopId == Guid.Empty) return false;
        var index = desktops.FirstOrDefault(d => d.Id == desktopId)?.Index ?? w.DesktopIndex;
        var key = DesktopProgramCatalog.KeyOf(w);
        var idText = desktopId.ToString("N");
        var entry = _entries.FirstOrDefault(e => e.Key == key && e.DesktopId == idText);
        if (entry is null)
        {
            entry = new ProgramUsageEntry { Key = key, DesktopId = idText };
            _entries.Add(entry);
        }
        entry.DesktopIndex = index;
        entry.Count++;
        entry.LastUsed = now;
        entry.ProcessName = w.ProcessName;
        entry.ExecutablePath = w.ExecutablePath ?? entry.ExecutablePath;
        entry.AppUserModelId = w.AppUserModelId ?? entry.AppUserModelId;
        entry.DisplayName = AppCatalog.FriendlyName(w.ProcessName) ?? (string.IsNullOrWhiteSpace(w.DisplayName) ? w.ProcessName : w.DisplayName);
        entry.Kind = w.Kind;
        Trim();
        _dirty = true;
        return true;
    }

    private void Trim()
    {
        if (_entries.Count <= MaxEntries) return;
        var drop = _entries.OrderBy(e => e.LastUsed).ThenBy(e => e.Count).Take(_entries.Count - MaxEntries).ToList();
        foreach (var d in drop) _entries.Remove(d);
    }

    /// <summary>Häufig geöffnete Programme eines Desktops, häufigste zuerst, bei Gleichstand zuletzt genutzte zuerst.</summary>
    public List<ProgramUsageEntry> TopFor(DesktopInfo desktop, int max)
    {
        lock (_lock)
        {
            var idText = desktop.Id.ToString("N");
            var knownIds = _entries.Any(e => e.DesktopId == idText);
            return _entries
                .Where(e => e.DesktopId == idText || (!knownIds && e.DesktopIndex == desktop.Index && !_entries.Any(o => o.DesktopId == idText)))
                .OrderByDescending(e => e.Count)
                .ThenByDescending(e => e.LastUsed)
                .Take(max)
                .Select(Clone)
                .ToList();
        }
    }

    /// <summary>Zählungen der anderen Desktops, je Programm zusammengefasst, häufigste zuerst.</summary>
    public List<ProgramUsageEntry> TopOtherDesktops(DesktopInfo desktop, int max)
    {
        lock (_lock)
        {
            var idText = desktop.Id.ToString("N");
            var mine = _entries.Where(e => e.DesktopId == idText).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            var ownIds = mine.Count > 0;
            return _entries
                .Where(e => e.DesktopId != idText && (ownIds || e.DesktopIndex != desktop.Index))
                .GroupBy(e => e.Key, StringComparer.Ordinal)
                .Select(g =>
                {
                    var latest = g.OrderByDescending(e => e.LastUsed).First();
                    var sum = Clone(latest);
                    sum.Count = g.Sum(e => e.Count);
                    return sum;
                })
                .OrderByDescending(e => e.Count)
                .ThenByDescending(e => e.LastUsed)
                .Take(max)
                .ToList();
        }
    }

    public void Load(IEnumerable<ProgramUsageEntry>? entries)
    {
        lock (_lock)
        {
            _entries.Clear();
            if (entries is null) return;
            foreach (var e in entries.Where(e => !string.IsNullOrWhiteSpace(e.Key) && e.Count > 0))
                _entries.Add(Clone(e));
            Trim();
            _dirty = false;
        }
    }

    public void MarkSaved() { lock (_lock) _dirty = false; }
}

/// <summary>Speichert die Zählung als JSON im Datenordner. Defekte Dateien werden ignoriert.</summary>
public sealed class ProgramUsageStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    public ProgramUsageStore(string path) => _path = path;
    public string FilePath => _path;

    public List<ProgramUsageEntry> Load()
    {
        try
        {
            if (!File.Exists(_path)) return new();
            var text = File.ReadAllText(_path);
            if (string.IsNullOrWhiteSpace(text)) return new();
            return JsonSerializer.Deserialize<List<ProgramUsageEntry>>(text, Options) ?? new();
        }
        catch
        {
            return new();
        }
    }

    public bool Save(IEnumerable<ProgramUsageEntry> entries)
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(entries.ToList(), Options));
            File.Move(tmp, _path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>Baut die kurze Liste „Häufig geöffnet“ und die Liste „Weitere Programme“.</summary>
public static class FrequentPrograms
{
    public const int MaxFrequent = 6;

    public static DesktopProgram FromUsage(ProgramUsageEntry e) => new()
    {
        Key = e.Key,
        DisplayName = string.IsNullOrWhiteSpace(e.DisplayName) ? (AppCatalog.FriendlyName(e.ProcessName) ?? e.ProcessName) : e.DisplayName!,
        ProcessName = e.ProcessName,
        ExecutablePath = e.ExecutablePath,
        AppUserModelId = e.AppUserModelId,
        IconPath = e.ExecutablePath,
        Kind = e.Kind,
    };

    public static DesktopProgram FromInstalled(InstalledAppEntry a)
    {
        var kind = a.IsUwp ? AppKind.Uwp : AppCatalog.Classify(a.ProcessName, "", a.AppUserModelId);
        var path = a.TargetPath;
        if (string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(a.ShortcutPath)) path = a.ShortcutPath;
        else if (!a.IsUwp && !string.IsNullOrWhiteSpace(path) && !string.IsNullOrWhiteSpace(a.ShortcutPath) && Path.IsPathRooted(path) && !File.Exists(path) && File.Exists(a.ShortcutPath))
            path = a.ShortcutPath; // Ziel verschoben: die Verknüpfung selbst starten

        return new DesktopProgram
        {
            Key = DesktopProgramCatalog.KeyOf(a.ProcessName, a.TargetPath, a.AppUserModelId, kind),
            DisplayName = string.IsNullOrWhiteSpace(a.Name) ? a.ProcessName : a.Name,
            ProcessName = a.ProcessName,
            ExecutablePath = path ?? (a.IsUwp ? null : a.ShortcutPath),
            AppUserModelId = a.AppUserModelId,
            IconPath = a.IconPath ?? a.TargetPath ?? a.ShortcutPath,
            Kind = kind,
        };
    }

    /// <summary>
    /// Bis zu <paramref name="max"/> häufig geöffnete Programme dieses Desktops, aufgefüllt mit Programmen
    /// aus Profil und Regeln, damit die Liste von Anfang an nicht leer ist.
    /// </summary>
    public static List<DesktopProgram> Frequent(IEnumerable<ProgramUsageEntry> usage, IReadOnlyList<DesktopProgram> profileAndRules, int max = MaxFrequent)
        => BuildFrequent(usage, profileAndRules, null, max).Programs;

    /// <summary>
    /// Kurze Liste für das +. Reihenfolge:
    /// 1. Zählung dieses Desktops, 2. Profil und Regeln dieses Desktops,
    /// 3. Zählung der anderen Desktops (zusammengefasst), 4. gerade offene Programme mit Fenster,
    /// 5. lokaler Windows-Startverlauf. Bleibt die Liste ganz leer, kommen die installierten Programme direkt hinein.
    /// </summary>
    public static FrequentList BuildFrequent(
        IEnumerable<ProgramUsageEntry> usageThisDesktop,
        IReadOnlyList<DesktopProgram> profileAndRules,
        FrequentFillSources? fill,
        int max = MaxFrequent)
    {
        var list = new List<DesktopProgram>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddUsage(ProgramUsageEntry u)
        {
            if (list.Count >= max) return;
            var p = FromUsage(u);
            if (profileAndRules.FirstOrDefault(r => r.Key == p.Key) is { } known)
            {
                known.IsOpen = false;
                p = known;
            }
            if (!IsLaunchable(p)) return;
            if (seen.Add(p.Key)) list.Add(p);
        }

        void AddProgram(DesktopProgram p)
        {
            if (list.Count >= max) return;
            if (!IsLaunchable(p)) return;
            if (seen.Add(p.Key)) list.Add(p);
        }

        foreach (var u in usageThisDesktop) AddUsage(u);
        foreach (var r in profileAndRules) AddProgram(r);
        if (fill is not null)
        {
            foreach (var u in fill.OtherDesktops) AddUsage(u);
            foreach (var p in fill.Running) AddProgram(p);
            foreach (var p in fill.History) AddProgram(p);
        }

        var installedShown = false;
        if (list.Count == 0 && fill is not null)
        {
            foreach (var a in fill.Installed)
            {
                if (list.Count >= max) break;
                var n = AppIdentity.NormalizeProcessName(a.ProcessName);
                if (n is "deskrecall" || (AppCatalog.IsNeverLaunch(a.ProcessName) && !a.IsUwp)) continue;
                AddProgram(FromInstalled(a));
            }
            installedShown = list.Count > 0;
        }
        return new FrequentList(list, installedShown);
    }

    /// <summary>Nur Programme anbieten, die sich wirklich starten lassen.</summary>
    public static bool IsLaunchable(DesktopProgram p)
    {
        if (p.Kind == AppKind.Explorer) return !string.IsNullOrWhiteSpace(p.ExplorerFolderPath) || !string.IsNullOrWhiteSpace(p.ExecutablePath);
        if (p.IsStoreApp) return !string.IsNullOrWhiteSpace(p.AppUserModelId);
        if (string.IsNullOrWhiteSpace(p.ExecutablePath)) return !string.IsNullOrWhiteSpace(p.ProcessName);
        return true;
    }

    public static DesktopProgram FromWindow(WindowRecord w) => new()
    {
        Key = DesktopProgramCatalog.KeyOf(w),
        DisplayName = AppCatalog.FriendlyName(w.ProcessName) ?? (string.IsNullOrWhiteSpace(w.DisplayName) ? w.ProcessName : w.DisplayName),
        ProcessName = w.ProcessName,
        ExecutablePath = w.ExecutablePath,
        AppUserModelId = w.AppUserModelId,
        IconPath = w.ExecutablePath,
        Kind = w.Kind,
        ExplorerFolderPath = w.ExplorerFolderPath,
    };

    /// <summary>Programm aus einem Pfad des Windows-Startverlaufs (.exe oder .lnk).</summary>
    public static DesktopProgram? FromHistoryPath(string path)
    {
        var ext = WinPath.GetExtension(path);
        if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        var proc = AppIdentity.NormalizeProcessName(WinPath.GetFileNameWithoutExtension(path));
        if (proc.Length == 0 || proc is "deskrecall" or "explorer" || AppCatalog.IsNeverLaunch(proc)) return null;
        var name = AppCatalog.FriendlyName(proc) ?? InstalledAppCatalog.DisplayNameFromShortcut(path);
        return new DesktopProgram
        {
            Key = DesktopProgramCatalog.KeyOf(proc, path, null, AppKind.Normal),
            DisplayName = name,
            ProcessName = proc,
            ExecutablePath = path,
            IconPath = path,
            Kind = AppKind.Normal,
        };
    }

    /// <summary>Übrige Programme: Rest aus Profil/Regeln plus installierte Programme, ohne die schon oben gezeigten und ohne Doppelte.</summary>
    public static List<DesktopProgram> More(IReadOnlyList<DesktopProgram> frequent, IReadOnlyList<DesktopProgram> profileAndRules, IEnumerable<InstalledAppEntry> installed, string? query = null)
    {
        var shown = frequent.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        var list = new List<DesktopProgram>();
        var seen = new HashSet<string>(shown, StringComparer.Ordinal);
        foreach (var p in profileAndRules)
            if (seen.Add(p.Key)) list.Add(p);
        foreach (var a in installed)
        {
            var n = AppIdentity.NormalizeProcessName(a.ProcessName);
            if (n is "deskrecall" || (AppCatalog.IsNeverLaunch(a.ProcessName) && !a.IsUwp)) continue;
            var p = FromInstalled(a);
            if (seen.Add(p.Key)) list.Add(p);
        }
        var q = (query ?? "").Trim();
        if (q.Length > 0)
        {
            var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            list = list.Where(p => tokens.All(t =>
                p.DisplayName.Contains(t, StringComparison.OrdinalIgnoreCase)
                || p.ProcessName.Contains(t, StringComparison.OrdinalIgnoreCase))).ToList();
        }
        return list;
    }
}

/// <summary>Weitere Quellen zum Auffüllen der kurzen Liste. Alle optional; leere Listen sind erlaubt.</summary>
public sealed class FrequentFillSources
{
    public IReadOnlyList<ProgramUsageEntry> OtherDesktops { get; init; } = Array.Empty<ProgramUsageEntry>();
    public IReadOnlyList<DesktopProgram> Running { get; init; } = Array.Empty<DesktopProgram>();
    public IReadOnlyList<DesktopProgram> History { get; init; } = Array.Empty<DesktopProgram>();
    public IReadOnlyList<InstalledAppEntry> Installed { get; init; } = Array.Empty<InstalledAppEntry>();
}

public sealed record FrequentList(List<DesktopProgram> Programs, bool InstalledShownDirectly);
