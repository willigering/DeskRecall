using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskRecall.Core.Logging;
using DeskRecall.Core.Models;
using DeskRecall.Core.Rules;
using DeskRecall.Core.Settings;
using DeskRecall.Core.Storage;
using DeskRecall.Services;
using DeskRecall.ViewModels;
using DeskRecall.Views;
using Microsoft.Extensions.DependencyInjection;

namespace DeskRecall.Preview;

/// <summary>
/// Bilder der Desktop-Karten mit Plus und der geöffneten Programmliste (DeskRecall.exe --desktop-screenshots &lt;Ordner&gt;).
/// Nutzt einen eigenen Datenordner im Temp-Verzeichnis und startet keine Hooks.
/// </summary>
internal static class DesktopScreenshotRunner
{
    public static void Run(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var dataDir = Path.Combine(Path.GetTempPath(), "deskcontrol-desktop-vorschau");
        if (Directory.Exists(dataDir)) Directory.Delete(dataDir, true);
        var paths = new AppDataPaths(dataDir);
        paths.EnsureCreated();
        var log = new LoggingService(paths.Logs);
        var services = App.ConfigureServices(paths, log);
        var settings = services.GetRequiredService<ISettingsService>();
        settings.Update(s =>
        {
            s.Widget.Placement = WidgetHome.Floating;
            s.Widget.Mode = WidgetDisplayMode.AlwaysExpanded;
            s.Widget.Acrylic = false;
            s.Rules = new List<AppRule>
            {
                new() { Name = "Editor", ProcessName = "notepad", TargetDesktop = 1, ExecutablePath = @"C:\windows\notepad.exe" },
                new() { Name = "WordPad", ProcessName = "write", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\write.exe" },
                new() { Name = "Internet Explorer", ProcessName = "iexplore", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\iexplore.exe" },
                new() { Name = "Registrierungs-Editor", ProcessName = "regedit", TargetDesktop = 1, ExecutablePath = @"C:\windows\regedit.exe" },
                new() { Name = "Wine-Konfiguration", ProcessName = "winecfg", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\winecfg.exe" },
                new() { Name = "Systemsteuerung", ProcessName = "control", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\control.exe" },
                new() { Name = "Minesweeper", ProcessName = "winemine", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\winemine.exe" },
                new() { Name = "DirectX-Diagnose", ProcessName = "dxdiag", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\dxdiag.exe" },
                new() { Name = "Systeminformationen", ProcessName = "msinfo32", TargetDesktop = 1, ExecutablePath = @"C:\windows\system32\msinfo32.exe" },
                new() { Name = "Eingabeaufforderung", ProcessName = "cmd", TargetDesktop = 2, ExecutablePath = @"C:\windows\system32\cmd.exe" },
            };
        });

        var widget = services.GetRequiredService<WidgetWindow>();
        widget.ShowActivated = false;
        widget.Show();
        Pump(1500);

        var vm = (WidgetViewModel)widget.DataContext;
        if (vm.Cards.Count == 0)
        {
            vm.Cards.Add(new DesktopCardViewModel { Id = Guid.NewGuid(), Index = 0, Name = "Arbeit", IsActive = true });
            vm.Cards.Add(new DesktopCardViewModel { Id = Guid.NewGuid(), Index = 1, Name = "Privat" });
        }
        Pump(500);
        widget.UpdateLayout();
        Save(widget, Path.Combine(outputDirectory, "09-desktop-karte-plus.png"));

        var card = vm.Cards[0];
        var list = widget.OpenLaunchListForPreview(card);
        // Beispielzustand: ein Programm ist auf diesem Desktop schon offen.
        if (card.LaunchPrograms.Count > 0) card.LaunchPrograms[0].IsOpen = true;
        Pump(800);
        if (list?.Content is Visual child)
            SaveComposite(widget, list, child, Path.Combine(outputDirectory, "10-desktop-plus-liste.png"));
        else
            File.WriteAllText(Path.Combine(outputDirectory, "fehler.txt"), "Liste nicht gefunden. Karten: " + vm.Cards.Count);

        list?.CloseList();
        Pump(500);
        card.IsMoreOpen = true;
        list = widget.OpenLaunchListForPreview(card);
        Pump(500);
        if (list is not null)
        {
            vm.ShowMoreProgramsAsync(card).GetAwaiter();
            Pump(1500);
            card.MoreSearch = "e";
            vm.RefreshMoreList(card);
            Pump(500);
            if (list.Content is Visual moreChild)
                try { SaveComposite(widget, list, moreChild, Path.Combine(outputDirectory, "11-desktop-plus-weitere.png")); }
                catch (Exception ex) { File.WriteAllText(Path.Combine(outputDirectory, "fehler-weitere.txt"), ex.ToString()); }
            list.CloseList();
        }

        // Leerer Zustand: keine Zuordnung, keine Zählung.
        settings.Update(s => s.Rules = new List<AppRule>());
        Pump(500);
        var empty = widget.OpenLaunchListForPreview(card);
        Pump(1500);
        if (empty?.Content is Visual emptyChild)
            try { SaveComposite(widget, empty, emptyChild, Path.Combine(outputDirectory, "12-desktop-plus-leer.png")); }
            catch (Exception ex) { File.WriteAllText(Path.Combine(outputDirectory, "fehler-leer.txt"), ex.ToString()); }
        empty?.CloseList();

        widget.Close();
    }

    static System.Windows.Controls.Primitives.Popup? FindPopup(DependencyObject root)
    {
        if (root is System.Windows.Controls.Primitives.Popup p && p.Name == "LaunchPopup" && p.IsOpen) return p;
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var found = FindPopup(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }
        if (root is FrameworkElement fe)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(fe).OfType<DependencyObject>())
            {
                if (child is System.Windows.Controls.Primitives.Popup lp && lp.Name == "LaunchPopup" && lp.IsOpen) return lp;
            }
        }
        return null;
    }

    static void Save(Window w, string path)
    {
        var content = (FrameworkElement)w.Content;
        var width = (int)Math.Ceiling(content.ActualWidth) + 20;
        var height = (int)Math.Ceiling(content.ActualHeight) + 20;
        var rtb = new RenderTargetBitmap(Math.Max(1, width), Math.Max(1, height), 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x45)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(10, 10, content.ActualWidth, content.ActualHeight));
        }
        rtb.Render(dv);
        Write(rtb, path);
    }

    static void SaveComposite(Window w, object popup, Visual child, string path)
    {
        var content = (FrameworkElement)w.Content;
        var pc = (FrameworkElement)child;
        var origin = pc.PointToScreen(new Point(0, 0));
        var winOrigin = content.PointToScreen(new Point(0, 0));
        var dx = (origin.X - winOrigin.X) / VisualTreeHelper.GetDpi(content).DpiScaleX;
        var dy = (origin.Y - winOrigin.Y) / VisualTreeHelper.GetDpi(content).DpiScaleY;
        var left = Math.Min(0, dx);
        var top = Math.Min(0, dy);
        var right = Math.Max(content.ActualWidth, dx + pc.ActualWidth);
        var bottom = Math.Max(content.ActualHeight, dy + pc.ActualHeight);
        var width = (int)Math.Ceiling(right - left) + 20;
        var height = (int)Math.Ceiling(bottom - top) + 20;
        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x2F, 0x45)), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(content), null, new Rect(10 - left, 10 - top, content.ActualWidth, content.ActualHeight));
            dc.DrawRectangle(new VisualBrush(pc), null, new Rect(10 + dx - left, 10 + dy - top, pc.ActualWidth, pc.ActualHeight));
        }
        rtb.Render(dv);
        Write(rtb, path);
    }

    static void Write(BitmapSource bmp, string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    static void Pump(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            Thread.Sleep(20);
        }
    }
}
