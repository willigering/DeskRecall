using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskRecall.Conversion.Ui.Views;
using DeskRecall.Core.Logging;
using DeskRecall.Core.Settings;
using DeskRecall.ViewModels;
using DeskRecall.Views;

namespace DeskRecall.Conversion.Ui.Preview;

/// <summary>
/// Erzeugt Bilder der Umwandeln-Oberfläche im Desk-Control-Design (DeskRecall.exe --umwandeln-screenshots &lt;Ordner&gt;).
/// Startet keinen Maus-Hook, ändert keine Einstellungen und legt nichts in der Registry an.
/// </summary>
internal static class ScreenshotRunner
{
    const double W = 1280, H = 800;

    public static void Run(string outputDirectory)
    {
        Directory.CreateDirectory(outputDirectory);
        var host = new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = W, Height = H, Left = 0, Top = 0,
            ShowInTaskbar = false, Title = "Desk Control Vorschau", UseLayoutRounding = true, Topmost = true,
            Content = new Border { Background = Wallpaper() }
        };
        host.Show();
        Pump();

        var video = new MediaInfo { Duration = TimeSpan.FromSeconds(150), Width = 1920, Height = 1080, Fps = 30, SampleRate = 48000, Channels = 2, HasVideo = true, HasAudio = true, FileSize = 40_000_000 };
        var photo = new MediaInfo { Width = 4000, Height = 3000, FileSize = 5_200_000 };
        var tmpDir = Path.Combine(Path.GetTempPath(), "deskcontrol-vorschau");
        Directory.CreateDirectory(tmpDir);
        string Temp(string name) { var p = Path.Combine(tmpDir, name); if (!File.Exists(p)) File.WriteAllBytes(p, [0]); return p; }

        var work = new RectD(0, 0, W, H);
        var center = RectD.FromCenter(480, 380, 92, 96);
        Menu(host, Temp("Garten.mp4"), center, work, video, CategoryKind.Audio, "mp3", "high", Path.Combine(outputDirectory, "01-umwandeln-audio.png"));
        Menu(host, Temp("Garten.mp4"), RectD.FromCenter(380, 480, 92, 96), work, video, CategoryKind.Video, "mp4", "small", Path.Combine(outputDirectory, "02-umwandeln-video.png"));
        Menu(host, Temp("Garten.mp4"), center, work, video, CategoryKind.Image, "png", "high", Path.Combine(outputDirectory, "03-umwandeln-einzelbild.png"));
        Menu(host, Temp("Urlaub.jpg"), RectD.FromCenter(300, 330, 92, 96), work, photo, CategoryKind.Image, "webp", "small", Path.Combine(outputDirectory, "04-umwandeln-bild.png"));

        var card = new ProgressCard();
        card.Show();
        card.Left = W - 440; card.Top = H - 260;
        Pump();
        card.Update("Garten_kleine-datei-720p.mp4", "42 % – noch etwa 1 Minute", 0.42, 1);
        Pump();
        card.Top = H - card.ActualHeight - 8;
        Pump();
        CaptureComposite(host, card, Path.Combine(outputDirectory, "05-fortschritt.png"));
        card.Close();

        var settings = SettingsFrame(tmpDir);
        settings.Show();
        Pump();
        Save(Render((Visual)settings.Content, (int)settings.Width, (int)settings.Height), Path.Combine(outputDirectory, "06-einstellungen-umwandeln.png"));
        if (settings.Content is FrameworkElement fe && fe.FindName("PageScroll") is ScrollViewer sv)
        {
            sv.ScrollToEnd();
            Pump();
            Save(Render((Visual)settings.Content, (int)settings.Width, (int)settings.Height), Path.Combine(outputDirectory, "07-einstellungen-umwandeln-unten.png"));
        }
        settings.Close();

        TrayMenu(host, Path.Combine(outputDirectory, "08-infobereich-menue.png"));
        host.Close();
    }

    static void Menu(Window host, string file, RectD center, RectD work, MediaInfo info, CategoryKind cat, string format, string profile, string path)
    {
        var menu = new RadialMenuWindow();
        menu.Open(file, center, work, info, drawPlaceholder: true, displayName: Path.GetFileName(file));
        menu.Left = host.Left; menu.Top = host.Top; menu.Width = W; menu.Height = H;
        menu.ForceBranch(cat, format, profile);
        Settle(900); // Öffnungsanimation abwarten
        CaptureComposite(host, menu, path);
        menu.CloseMenu();
        menu.Close();
    }

    /// <summary>Nachbau des Desk-Control-Einstellungsfensters mit der echten Seite „Umwandeln“.</summary>
    static Window SettingsFrame(string tmpDir)
    {
        const string xaml = """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                  Background="{StaticResource PanelBrush}" TextElement.FontFamily="{StaticResource UiFont}" TextElement.FontSize="13" TextElement.Foreground="{StaticResource TextBrush}">
                <Grid.ColumnDefinitions><ColumnDefinition Width="240" /><ColumnDefinition Width="*" /></Grid.ColumnDefinitions>
                <Border Background="{StaticResource BgBrush}" BorderBrush="{StaticResource LineBrush}" BorderThickness="0,0,1,0">
                    <DockPanel Margin="12,16,12,12">
                        <StackPanel DockPanel.Dock="Top" Orientation="Horizontal" Margin="8,0,0,18">
                            <Image Source="{StaticResource LogoImage}" Width="22" Height="22" />
                            <TextBlock Text="Desk Control" FontFamily="{StaticResource DisplayFont}" FontSize="16" FontWeight="SemiBold" Margin="10,0,0,0" VerticalAlignment="Center" />
                        </StackPanel>
                        <ListBox x:Name="Nav" Style="{StaticResource NavListBox}">
                            <ListBox.ItemTemplate>
                                <DataTemplate>
                                    <StackPanel Orientation="Horizontal">
                                        <TextBlock Text="{Binding Glyph}" Style="{StaticResource IconText}" FontSize="15" Width="20" Margin="2,0,12,0" />
                                        <TextBlock Text="{Binding Title}" VerticalAlignment="Center" />
                                    </StackPanel>
                                </DataTemplate>
                            </ListBox.ItemTemplate>
                        </ListBox>
                    </DockPanel>
                </Border>
                <ScrollViewer x:Name="PageScroll" Grid.Column="1" VerticalScrollBarVisibility="Auto" />
            </Grid>
            """;
        var root = (Grid)XamlReader.Parse(xaml);
        var pages = new List<NavItem>
        {
            new() { Key = "general", Title = "Allgemein", Glyph = "\uE80F" },
            new() { Key = "backup", Title = "Sicherung", Glyph = "\uE753" },
            new() { Key = "restore", Title = "Fensterverteilung", Glyph = "\uE777" },
            new() { Key = "rules", Title = "Programmregeln", Glyph = "\uE8FD" },
            new() { Key = "profiles", Title = "Profile", Glyph = "\uE81E" },
            new() { Key = "convert", Title = "Umwandeln", Glyph = "\uE8AB" },
            new() { Key = "appearance", Title = "Erscheinungsbild", Glyph = "\uE790" },
            new() { Key = "desktops", Title = "Virtuelle Desktops", Glyph = "\uE7C4" },
            new() { Key = "monitors", Title = "Monitore", Glyph = "\uE7F4" },
            new() { Key = "exclusions", Title = "Ausnahmen", Glyph = "\uE71C" },
            new() { Key = "diagnostics", Title = "Diagnose", Glyph = "\uE9D9" },
            new() { Key = "info", Title = "Info", Glyph = "\uE946" },
        };
        var nav = (ListBox)root.FindName("Nav");
        nav.ItemsSource = pages;
        nav.SelectedIndex = 5;
        var log = new LoggingService(Path.Combine(tmpDir, "logs"));
        var service = new SettingsService(Path.Combine(tmpDir, "vorschau-settings.json"), log);
        var vm = new ConversionSettingsViewModel(service, new PreviewHost());
        ((ScrollViewer)root.FindName("PageScroll")).Content = new ConversionSettingsPage { DataContext = vm };
        return new Window
        {
            WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Width = 1000, Height = 700, Left = 0, Top = 0,
            ShowInTaskbar = false, Content = root, UseLayoutRounding = true
        };
    }

    /// <summary>Nachbau des Infobereich-Menüs von Desk Control 2.1 mit den Umwandeln-Einträgen.</summary>
    static void TrayMenu(Window host, string path)
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, string glyph) => new()
        {
            Header = header,
            Icon = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 12 }
        };
        menu.Items.Add(Item("Widget ausblenden", "\uE7C4"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Jetzt sichern", "\uE74E"));
        menu.Items.Add(Item("Profil speichern …", "\uE7C1"));
        menu.Items.Add(Item("Fenster verteilen", "\uE777"));
        menu.Items.Add(Item("Nach Profil verteilen", "\uE81E"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Datei umwandeln …", "\uE8AB"));
        menu.Items.Add(Item("Umwandeln pausieren", "\uE769"));
        menu.Items.Add(Item("Umwandlung abbrechen", "\uE711"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Einstellungen", "\uE713"));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Beenden", "\uE7E8"));
        menu.PlacementTarget = host;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Center;
        menu.IsOpen = true;
        Pump();
        menu.UpdateLayout();
        Save(Render(menu, (int)Math.Ceiling(menu.ActualWidth), (int)Math.Ceiling(menu.ActualHeight)), path);
        menu.IsOpen = false;
    }

    sealed class PreviewHost : IConversionHost
    {
        public string FfmpegStatusText() => "In Verwendung: FFmpeg 8.0 – Pfad: C:\\Users\\Willi\\AppData\\Local\\DeskRecall\\ffmpeg\\ffmpeg.exe";
        public bool FfmpegFound => true;
        public string HookStatusText => "Bereit – Datei im Explorer oder auf dem Desktop gedrückt halten.";
        public bool IsBusy => false;
        public Task<bool> DownloadFfmpegAsync() => Task.FromResult(false);
        public void ChooseAndConvertFile() { }
        public event Action? StatusChanged { add { } remove { } }
    }

    static Brush Wallpaper()
    {
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0x1B, 0x2A, 0x4A), 0));
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0x3A, 0x2E, 0x6A), 0.55));
        b.GradientStops.Add(new GradientStop(Color.FromRgb(0x6A, 0x7F, 0xB8), 1));
        b.Freeze();
        return b;
    }

    static void Settle(int ms)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms) { Pump(); Thread.Sleep(15); }
    }

    static void Pump()
    {
        for (var i = 0; i < 2; i++)
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(
                i == 0 ? System.Windows.Threading.DispatcherPriority.ApplicationIdle : System.Windows.Threading.DispatcherPriority.ContextIdle,
                new Action(() => frame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(frame);
        }
    }

    static void CaptureComposite(Window background, Window overlay, string path)
    {
        background.UpdateLayout();
        overlay.UpdateLayout();
        var bg = Render(background, (int)W, (int)H);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawImage(bg, new Rect(0, 0, W, H));
            var ov = Render(overlay, (int)Math.Ceiling(overlay.ActualWidth), (int)Math.Ceiling(overlay.ActualHeight));
            dc.DrawImage(ov, new Rect(overlay.Left - background.Left, overlay.Top - background.Top, overlay.ActualWidth, overlay.ActualHeight));
        }
        var composed = new RenderTargetBitmap((int)W, (int)H, 96, 96, PixelFormats.Pbgra32);
        composed.Render(dv);
        Save(composed, path);
    }

    static RenderTargetBitmap Render(Visual visual, int w, int h)
    {
        var rtb = new RenderTargetBitmap(Math.Max(1, w), Math.Max(1, h), 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        return rtb;
    }

    static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(path);
        encoder.Save(fs);
    }
}
