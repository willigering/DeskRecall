using System.IO;

namespace DeskRecall.Conversion.Ui;

/// <summary>Pfade der Umwandlung: FFmpeg landet im Desk-Control-Datenordner (portabel: neben der EXE unter „Daten“).</summary>
internal static class AppPaths
{
    public static string ExePath { get; } = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DeskRecall.exe");
    public static string AppDirectory { get; } = Path.GetDirectoryName(ExePath) ?? AppContext.BaseDirectory;
    public static string DataDirectory { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskRecall");
}
