using System.Windows;

namespace DeskRecall.Views;

/// <summary>
/// Der Knopf von Desk Control in der Windows-Taskleiste. Das Fenster selbst bleibt unsichtbar minimiert;
/// ein Klick auf den Knopf stellt es kurz wieder her, wird sofort wieder minimiert und zeigt oder versteckt das Widget.
/// </summary>
public sealed class TaskbarButtonWindow : Window
{
    private readonly Action _toggle;
    private bool _allowClose;

    public TaskbarButtonWindow(Action toggle)
    {
        _toggle = toggle;
        Title = "Desk Control";
        Width = 1; Height = 1;
        Left = -32000; Top = -32000;
        WindowStyle = WindowStyle.None; // ToolWindow würde den Knopf aus der Taskleiste nehmen
        ShowInTaskbar = true;
        ShowActivated = false;
        WindowState = WindowState.Minimized;
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) return;
            WindowState = WindowState.Minimized;
            _toggle();
        };
        Closing += (_, e) =>
        {
            // Schließen über die Taskleiste beendet Desk Control nicht, es blendet nur das Widget aus
            if (_allowClose) return;
            e.Cancel = true;
        };
    }

    /// <summary>Entfernt den Knopf wirklich (Einstellung geändert oder Programm beendet).</summary>
    public void Remove()
    {
        _allowClose = true;
        Close();
    }
}
