using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DeskRecall.Conversion.Ui.Native;

namespace DeskRecall.Conversion.Ui.Views;

/// <summary>Dunkles Anwendungsfenster mit eigener Titelleiste.</summary>
internal class GlassWindowBase : Window
{
    public GlassWindowBase(string title, double width, double height)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Title = "Desk Control – " + title;
        FontFamily = Theme.Inter;
        Foreground = Theme.EstimateBrush;
        Width = Math.Min(width, SystemParameters.WorkArea.Width);
        Height = Math.Min(height, SystemParameters.WorkArea.Height);
        Topmost = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Background = (Brush)Application.Current.FindResource("PanelBrush"),
            BorderBrush = (Brush)Application.Current.FindResource("LineStrongBrush"),
            BorderThickness = new Thickness(1),
            Effect = Theme.WindowShadow(),
            Margin = new Thickness(16)
        };

        var root = new DockPanel();
        var header = new Grid { Margin = new Thickness(22, 12, 14, 12), Background = Brushes.Transparent };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var titleBlock = new TextBlock
        {
            Text = title,
            FontFamily = Theme.Inter,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center
        };
        var close = new Button { Content = "×" };
        Theme.StyleCloseButton(close);
        close.Click += (_, _) => Close();
        header.Children.Add(titleBlock);
        Grid.SetColumn(close, 1);
        header.Children.Add(close);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        Body = new DockPanel { Margin = new Thickness(20, 0, 20, 20) };
        root.Children.Add(Body);
        card.Child = root;
        Content = card;

        header.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { }
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };

        Loaded += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource src)
            {
                NativeMethods.RoundCorners(src.Handle);
                NativeMethods.UseDarkMode(src.Handle);

            }
        };
    }

    protected DockPanel Body { get; }
}
