using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskRecall.Conversion.Ui.Services;

namespace DeskRecall.Conversion.Ui.Views;

/// <summary>Bild aus einem Video auswählen: durchblättern per Schieberegler, Mausrad oder Pfeiltasten.</summary>
internal sealed class FramePickerWindow : GlassWindowBase
{
    readonly ConversionService _service;
    readonly string _path;
    readonly double _duration;
    readonly Image _image = new() { Stretch = Stretch.Uniform };
    readonly Slider _slider;
    readonly TextBlock _time = new() { Foreground = Theme.EstimateBrush, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
    readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(110) };
    CancellationTokenSource? _cts;
    int _generation;

    public double? SelectedSeconds { get; private set; }

    public FramePickerWindow(ConversionService service, string path, double duration, double start, string actionText)
        : base("Bild auswählen", 760, 620)
    {
        _service = service;
        _path = path;
        _duration = Math.Max(0.1, duration);

        _slider = new Slider
        {
            Minimum = 0,
            Maximum = Math.Max(0, _duration - 0.05),
            Value = Math.Clamp(start, 0, Math.Max(0, _duration - 0.05)),
            Margin = new Thickness(0, 12, 0, 0),
            IsMoveToPointEnabled = true
        };
        _slider.ValueChanged += (_, _) => { UpdateTime(); _debounce.Stop(); _debounce.Start(); };
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await LoadPreviewAsync(); };

        var hint = new TextBlock
        {
            Text = "Mit Mausrad, Schieberegler oder ← → durchblättern (Umschalt = große Schritte).",
            Foreground = Theme.MuteBrush,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 12)
        };
        var ok = new Button { Content = actionText, Margin = new Thickness(8, 0, 0, 0) };
        Theme.StyleFlatButton(ok, accent: true);
        ok.Click += (_, _) => { SelectedSeconds = _slider.Value; Close(); };
        var cancel = new Button { Content = "Abbrechen" };
        Theme.StyleFlatButton(cancel, accent: false);
        cancel.Click += (_, _) => Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var preview = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x10, 0x14, 0x14)),
            CornerRadius = new CornerRadius(8),
            Child = _image,
            Height = 340,
            ClipToBounds = true
        };
        var stack = new StackPanel();
        stack.Children.Add(preview);
        stack.Children.Add(_slider);
        stack.Children.Add(_time);
        stack.Children.Add(hint);
        stack.Children.Add(buttons);
        Body.Children.Add(stack);

        PreviewMouseWheel += (_, e) =>
        {
            Step(e.Delta > 0 ? -1 : 1, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
            e.Handled = true;
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                Step(e.Key == Key.Left ? -1 : 1, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                e.Handled = true;
            }
            else if (e.Key == Key.Enter) { SelectedSeconds = _slider.Value; Close(); }
        };
        Loaded += async (_, _) => { UpdateTime(); await LoadPreviewAsync(); };
        Closed += (_, _) => _cts?.Cancel();
    }

    void Step(int direction, bool big)
    {
        var step = big ? Math.Max(1, _duration / 20) : Math.Max(0.1, _duration / 200);
        _slider.Value = Math.Clamp(_slider.Value + direction * step, _slider.Minimum, _slider.Maximum);
    }

    void UpdateTime() => _time.Text = $"{Format(_slider.Value)} / {Format(_duration)}";

    static string Format(double s)
    {
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 100}" : $"{t.Minutes}:{t.Seconds:00}.{t.Milliseconds / 100}";
    }

    async Task LoadPreviewAsync()
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var gen = ++_generation;
        var file = await _service.ExtractPreviewAsync(_path, _slider.Value, cts.Token);
        if (file is null || gen != _generation) { if (file is not null) TryDelete(file); return; }
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(file);
            bmp.EndInit();
            bmp.Freeze();
            _image.Source = bmp;
        }
        catch { }
        finally { TryDelete(file); }
    }

    static void TryDelete(string f) { try { File.Delete(f); } catch { } }
}
