using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using DeskRecall.Conversion.Ui.Native;

namespace DeskRecall.Conversion.Ui.Views;

/// <summary>Kleine Fortschrittskarte im Desk-Control-Design (unten rechts, stiehlt keinen Fokus, kein Blinken).</summary>
internal sealed class ProgressCard : Window
{
    readonly TextBlock _file = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    readonly TextBlock _status = new() { FontSize = 14, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
    readonly Border _track;
    readonly Border _fill;
    readonly Button _cancel = new() { Content = "Abbrechen", MinWidth = 120 };

    public event Action? CancelRequested;

    public ProgressCard()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        Title = "Desk Control – Umwandeln";
        UseLayoutRounding = true;
        FontFamily = (FontFamily)FindResource("UiFont");
        Foreground = (Brush)FindResource("TextBrush");
        _status.Foreground = (Brush)FindResource("TextDimBrush");

        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        header.Children.Add(new Image { Source = (ImageSource)FindResource("LogoImage"), Width = 18, Height = 18 });
        header.Children.Add(new TextBlock
        {
            Text = "Umwandeln",
            FontFamily = (FontFamily)FindResource("DisplayFont"),
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        _fill = new Border { CornerRadius = new CornerRadius(4), Background = (Brush)FindResource("AccentGradient"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        _track = new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = (Brush)FindResource("InputBrush"), Child = _fill, Margin = new Thickness(0, 0, 0, 14) };

        _cancel.Style = (Style)FindResource("SecondaryButton");
        _cancel.HorizontalAlignment = HorizontalAlignment.Right;
        _cancel.Click += (_, _) => CancelRequested?.Invoke();

        var stack = new StackPanel { Margin = new Thickness(20, 16, 20, 16) };
        stack.Children.Add(header);
        stack.Children.Add(_file);
        stack.Children.Add(_status);
        stack.Children.Add(_track);
        stack.Children.Add(_cancel);

        Content = new Border
        {
            Background = (Brush)FindResource("PanelBrush"),
            BorderBrush = (Brush)FindResource("LineStrongBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Margin = new Thickness(12),
            Effect = Theme.WindowShadow(),
            Child = stack
        };
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { DragMove(); } catch { } };
        Loaded += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource src) NativeMethods.ApplyNoActivate(src.Handle);
        };
    }

    public void ShowAtCorner()
    {
        Show();
        UpdateLayout();
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth - 8;
        Top = wa.Bottom - ActualHeight - 8;
    }

    public void Update(string file, string status, double? fraction, int jobs)
    {
        if (!string.IsNullOrEmpty(file)) _file.Text = file;
        _status.Text = status;
        _cancel.Content = jobs > 1 ? "Alle abbrechen" : "Abbrechen";
        var width = Math.Max(0, (_track.ActualWidth > 0 ? _track.ActualWidth : Width - 64));
        _fill.Width = fraction is double f ? width * Math.Clamp(f, 0, 1) : 0;
        _track.Visibility = fraction is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
