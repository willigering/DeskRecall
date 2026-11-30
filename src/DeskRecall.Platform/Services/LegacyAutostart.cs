using DeskRecall.Core.Logging;
using Microsoft.Win32;

namespace DeskRecall.Platform.Services;

/// <summary>Entfernt den Autostart-Eintrag, den DeskRecall vor der Umstellung angelegt hat.</summary>
public static class LegacyAutostart
{
    public static void Remove(ILogService log)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            key?.DeleteValue("DeskRecall", throwOnMissingValue: false);
        }
        catch (Exception ex) { log.Warn("Autostart", "Der alte Eintrag konnte nicht entfernt werden", ex); }
    }
}
