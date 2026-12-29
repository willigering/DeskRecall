using Microsoft.Win32;
using DeskRecall.Core.Apps;
using DeskRecall.Core.Desktops;

namespace DeskRecall.Platform.Services;

/// <summary>
/// Ergänzt die Programmliste um Einträge aus „App Paths“ und den Deinstallations-Einträgen der Registrierung.
/// Nur lesend; Fehler werden übersprungen.
/// </summary>
public static class RegistryAppSource
{
    public static List<InstalledAppEntry> Read()
    {
        var list = new List<InstalledAppEntry>();
        ReadAppPaths(list);
        ReadUninstall(list);
        return list;
    }

    static void ReadAppPaths(List<InstalledAppEntry> list)
    {
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths", writable: false);
                if (key is null) continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    try
                    {
                        if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                        using var sub = key.OpenSubKey(name, writable: false);
                        var path = (sub?.GetValue(null) as string)?.Trim().Trim('"');
                        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) continue;
                        var proc = Path.GetFileNameWithoutExtension(path);
                        if (proc.StartsWith("unins", StringComparison.OrdinalIgnoreCase)) continue;
                        var display = AppCatalog.FriendlyName(proc) ?? proc;
                        list.Add(new InstalledAppEntry(display, path, null, null, Path.GetDirectoryName(path), null, path, false));
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    static void ReadUninstall(List<InstalledAppEntry> list)
    {
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default), (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", writable: false);
                if (key is null) continue;
                foreach (var name in key.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = key.OpenSubKey(name, writable: false);
                        if (sub is null) continue;
                        if (sub.GetValue("SystemComponent") is int sc && sc == 1) continue;
                        if (sub.GetValue("ParentKeyName") is string) continue;
                        var display = (sub.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(display)) continue;
                        if (InstalledAppCatalog.IsIgnoredShortcutName(display)) continue;
                        var icon = (sub.GetValue("DisplayIcon") as string)?.Trim();
                        var exe = IconToExe(icon);
                        if (exe is null) continue;
                        list.Add(new InstalledAppEntry(display, exe, null, null, Path.GetDirectoryName(exe), null, exe, false));
                    }
                    catch { }
                }
            }
            catch { }
        }
    }

    /// <summary>„C:\Pfad\Programm.exe,0“ → Pfad, nur wenn es eine vorhandene .exe ist.</summary>
    public static string? IconToExe(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return null;
        var s = icon.Trim();
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            if (end > 1) s = s[1..end];
        }
        else
        {
            var comma = s.LastIndexOf(',');
            if (comma > 2 && int.TryParse(s[(comma + 1)..].Trim(), out _)) s = s[..comma];
        }
        s = s.Trim().Trim('"');
        if (!s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
        var file = Path.GetFileNameWithoutExtension(s);
        if (file.StartsWith("unins", StringComparison.OrdinalIgnoreCase) || file.Contains("setup", StringComparison.OrdinalIgnoreCase)) return null;
        try { return File.Exists(s) ? s : null; } catch { return null; }
    }
}

/// <summary>Liest den lokalen Windows-Startverlauf (UserAssist) nur lesend. Inhalte werden nie protokolliert.</summary>
public static class UserAssistReader
{
    public static List<LaunchHistoryEntry> Read()
    {
        var result = new Dictionary<string, LaunchHistoryEntry>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(UserAssistHistory.KeyPath, writable: false);
            if (root is null) return new();
            foreach (var guid in root.GetSubKeyNames())
            {
                try
                {
                    using var count = root.OpenSubKey(guid + @"\Count", writable: false);
                    if (count is null) continue;
                    foreach (var valueName in count.GetValueNames())
                    {
                        try
                        {
                            var path = UserAssistHistory.DecodeName(valueName, UserAssistHistory.KnownFolder, Environment.ExpandEnvironmentVariables);
                            if (path is null) continue;
                            var parsed = UserAssistHistory.ParseValue(count.GetValue(valueName) as byte[]);
                            if (parsed is null) continue;
                            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) continue;
                            if (!File.Exists(path)) continue;
                            if (result.TryGetValue(path, out var existing))
                            {
                                result[path] = existing with
                                {
                                    RunCount = existing.RunCount + parsed.Value.Count,
                                    LastUsed = parsed.Value.LastUsed > existing.LastUsed ? parsed.Value.LastUsed : existing.LastUsed,
                                };
                            }
                            else result[path] = new LaunchHistoryEntry(path, parsed.Value.Count, parsed.Value.LastUsed);
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }
        catch { }
        return result.Values.OrderByDescending(e => e.RunCount).ThenByDescending(e => e.LastUsed).ToList();
    }
}
