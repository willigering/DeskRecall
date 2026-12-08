using DeskRecall.Core.Logging;

namespace DeskRecall.Conversion.Ui;

/// <summary>Schreibt Meldungen der Umwandlung in das normale Desk-Control-Protokoll (Bereich „Umwandeln“).</summary>
internal static class Log
{
    const string Area = "Umwandeln";
    public static ILogService? Sink { get; set; }

    public static void Info(string message)
    {
        try { Sink?.Info(Area, message); } catch { }
    }

    public static void Error(string message, Exception? ex = null)
    {
        try { Sink?.Error(Area, message, ex); } catch { }
    }
}
