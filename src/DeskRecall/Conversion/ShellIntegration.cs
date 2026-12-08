using System.IO;
using System.IO.Pipes;
using System.Text;
using Microsoft.Win32;

namespace DeskRecall.Conversion.Ui;

/// <summary>
/// Rechtsklick-Eintrag „Mit Desk Control umwandeln“ im Explorer (nur HKCU, ohne Administratorrechte).
/// Ein Klick startet kurz eine zweite DeskRecall.exe, die den Pfad über eine Pipe an die laufende Instanz gibt und sich sofort beendet.
/// Unter Windows 11 erscheint der klassische Eintrag unter „Weitere Optionen anzeigen“.
/// </summary>
internal static class ShellIntegration
{
    public const string OpenArgument = "--umwandeln";
    const string PipeName = "GeringDigital.DeskRecall.Umwandeln";
    const string KeyName = "DeskControlUmwandeln";
    static readonly string[] Kinds = ["video", "audio", "image"];
    static bool _listening;

    static string KeyPath(string kind) => $@"Software\Classes\SystemFileAssociations\{kind}\shell\{KeyName}";

    public static void Register(string exePath)
    {
        foreach (var kind in Kinds)
        {
            try
            {
                using var k = Registry.CurrentUser.CreateSubKey(KeyPath(kind), true);
                if (k is null) continue;
                k.SetValue("", "Mit Desk Control umwandeln");
                k.SetValue("Icon", "\"" + exePath + "\"");
                using var c = k.CreateSubKey("command", true);
                c?.SetValue("", "\"" + exePath + "\" " + OpenArgument + " \"%1\"");
            }
            catch (Exception ex) { Log.Error("Rechtsklick-Eintrag konnte nicht gesetzt werden.", ex); }
        }
    }

    public static void Unregister()
    {
        foreach (var kind in Kinds)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(KeyPath(kind), throwOnMissingSubKey: false); }
            catch (Exception ex) { Log.Error("Rechtsklick-Eintrag konnte nicht entfernt werden.", ex); }
        }
    }

    /// <summary>Pfad aus der Befehlszeile (--umwandeln "Datei").</summary>
    public static string? PathFromArgs(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
            if (string.Equals(args[i], OpenArgument, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    public static bool SendToRunning(string path)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            c.Connect(2000);
            var bytes = Encoding.UTF8.GetBytes(path);
            c.Write(bytes, 0, bytes.Length);
            c.Flush();
            return true;
        }
        catch (Exception ex) { Log.Error("Weitergabe an laufende Instanz fehlgeschlagen.", ex); return false; }
    }

    public static void Listen(Action<string> onPath)
    {
        if (_listening) return;
        _listening = true;
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None);
                    s.WaitForConnection();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    var path = Encoding.UTF8.GetString(ms.ToArray()).Trim();
                    if (path.Length > 0) onPath(path);
                }
                catch (Exception ex) { Log.Error("Pipe-Fehler.", ex); Thread.Sleep(1000); }
            }
        }) { IsBackground = true, Name = "DeskControl-Umwandeln-Pipe" };
        t.Start();
    }
}
