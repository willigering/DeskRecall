namespace DeskRecall.Conversion;

/// <summary>
/// Merkt sich, ob das Umwandeln-Menü gerade offen ist. Nach einem Fehler oder wenn das Menüfenster
/// verschwunden ist, muss die Sperre gelöst werden, sonst reagiert das Gedrückthalten nicht mehr.
/// </summary>
public sealed class MenuLock
{
    readonly object _gate = new();
    bool _open;

    public bool IsOpen { get { lock (_gate) return _open; } }

    public void Open() { lock (_gate) _open = true; }

    public void Close() { lock (_gate) _open = false; }

    /// <summary>Löst die Sperre, wenn das Menü laut Zustand offen ist, aber kein Menüfenster sichtbar ist.</summary>
    public bool ReleaseIfStale(bool menuWindowVisible)
    {
        lock (_gate)
        {
            if (_open && !menuWindowVisible)
            {
                _open = false;
                return true;
            }
            return false;
        }
    }

    /// <summary>Nach einer fehlgeschlagenen Umwandlung: Sperre lösen, außer ein neues Menü ist sichtbar offen.</summary>
    public void RecoverAfterFailure(bool menuWindowVisible) => ReleaseIfStale(menuWindowVisible || false);

    /// <summary>Darf ein neues Menü geöffnet werden? Nur wenn keines offen ist.</summary>
    public bool CanOpen => !IsOpen;
}

/// <summary>Entscheidet, ob ein Mittelklick abgefangen werden darf.</summary>
public static class MiddleClickPolicy
{
    /// <param name="conversionEnabled">Umwandeln ist nicht pausiert.</param>
    /// <param name="middleClickEnabled">Einstellung „Mittelklick öffnet das Menü“.</param>
    /// <param name="explorerOrDesktop">Unter dem Zeiger liegt ein Explorer-Fenster oder der Desktop.</param>
    /// <param name="menuOpen">Das Umwandeln-Menü ist bereits offen.</param>
    /// <param name="injected">Der Klick wurde von einem Programm erzeugt.</param>
    public static bool ShouldCapture(bool conversionEnabled, bool middleClickEnabled, bool explorerOrDesktop, bool menuOpen, bool injected)
        => conversionEnabled && middleClickEnabled && explorerOrDesktop && !menuOpen && !injected;

    /// <summary>Nach der Dateisuche: Menü nur öffnen, wenn eine unterstützte Datei gefunden wurde; sonst Klick durchreichen.</summary>
    public static bool ShouldOpenMenu(string? locatedPath)
        => locatedPath is not null && FileClassifier.IsSupported(locatedPath);
}
