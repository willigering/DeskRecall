using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using DeskRecall.Conversion.Ui;
using DeskRecall.Conversion.Ui.Native;
using DeskRecall.Conversion;
using ExpandDirection = DeskRecall.Conversion.ExpandDirection;

namespace DeskRecall.Conversion.Ui.Views;

internal sealed class RadialMenuWindow : Window
{
    readonly Canvas _canvas = new() { Background = Brushes.Transparent };
    readonly HoverStateMachine _hover = new();
    readonly DispatcherTimer _hoverTick;
    IReadOnlyList<CategoryKind> _categories = [];
    IReadOnlyList<OutputFormat> _formats = [];
    MediaFamily _family;
    string _filePath = "";
    string _displayName = "";
    MediaInfo? _info;
    RectD _center;
    RectD _work;
    bool _drawPlaceholder;
    readonly Dictionary<string, ContentControl> _tiles = new();
    MenuLayout? _layout;
    string? _forcedCategory;
    string? _forcedFormat;
    string? _forcedProfile;
    bool _forceLocked;
    string _signature = "";
    bool _chosen;

    public event Action<ConversionPlan>? ProfileChosen;
    public event Action? RequestClose;

    public MenuLayout? Layout => _layout;
    public bool DrawPlaceholder => _drawPlaceholder;

    public RadialMenuWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        Content = _canvas;
        Cursor = Cursors.Arrow;

        _hoverTick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        _hoverTick.Tick += (_, _) =>
        {
            if (!_forceLocked && NativeMethods.GetCursorPos(out var cursor))
                TrackPhysical(cursor.X, cursor.Y);
            _hover.Tick(Now());
            if (!_forceLocked) RebuildIfChanged();
        };

        Loaded += (_, _) =>
        {
            if (PresentationSource.FromVisual(this) is HwndSource src)
            {
                NativeMethods.ApplyNoActivate(src.Handle);
                src.AddHook(WndProc);
            }
        };
        MouseMove += OnMouseMove;
        MouseLeftButtonDown += OnMouseDown;
        MouseLeftButtonUp += OnMouseUp;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) RequestClose?.Invoke();
        };
    }

    public void Open(string filePath, RectD centerDip, RectD workAreaDip, MediaInfo? info, bool drawPlaceholder, string? displayName = null)
    {
        _filePath = filePath;
        _displayName = displayName ?? System.IO.Path.GetFileName(filePath);
        _center = centerDip;
        // Nur ein Ausschnitt um die Datei statt des ganzen Bildschirms: ein durchsichtiges Vollbildfenster ruckelt.
        const double RegionW = 1200, RegionH = 1000;
        var rw = Math.Min(RegionW, workAreaDip.Width);
        var rh = Math.Min(RegionH, workAreaDip.Height);
        var rx = Math.Clamp(centerDip.CenterX - rw / 2, workAreaDip.Left, workAreaDip.Right - rw);
        var ry = Math.Clamp(centerDip.CenterY - rh / 2, workAreaDip.Top, workAreaDip.Bottom - rh);
        workAreaDip = new RectD(rx, ry, rw, rh);
        _work = workAreaDip;
        _info = info;
        _drawPlaceholder = drawPlaceholder;
        _family = FileClassifier.Classify(filePath);
        _categories = FileClassifier.CategoriesFor(_family);
        _hover.Reset();
        _chosen = false;
        _signature = "";
        _forceLocked = false;
        _forcedCategory = _forcedFormat = _forcedProfile = null;

        Left = workAreaDip.X;
        Top = workAreaDip.Y;
        Width = Math.Max(1, workAreaDip.Width);
        Height = Math.Max(1, workAreaDip.Height);

        _tiles.Clear();
        Rebuild(animateBranch: false, animateOpen: true);
        if (!IsVisible) Show();
        _hoverTick.Start();
    }

    public void ForceBranch(CategoryKind category, string formatId, string? profileId)
    {
        _forceLocked = true;
        _forcedCategory = MenuLayoutEngine.IdOf(category);
        _forcedFormat = formatId;
        _forcedProfile = profileId;
        _hover.Reset();
        _hover.MoveTo(new HoverTarget(HoverTargetKind.Category, _forcedCategory), Now());
        _hover.MoveTo(new HoverTarget(HoverTargetKind.Format, formatId), Now());
        if (profileId is not null)
            _hover.MoveTo(new HoverTarget(HoverTargetKind.Profile, profileId), Now());
        Rebuild(animateBranch: false);
    }

    public void UpdateMediaInfo(MediaInfo? info)
    {
        _info = info;
        if (IsVisible) Rebuild(animateBranch: false);
    }

    public void CloseMenu()
    {
        _hoverTick.Stop();
        _hover.Reset();
        _tiles.Clear();
        Hide();
    }

    public bool HitTestPhysical(int physicalX, int physicalY)
    {
        var p = PointFromScreen(new Point(physicalX, physicalY));
        return HitTestLocal(p.X, p.Y);
    }

    public bool HitTestLocal(double x, double y)
    {
        if (_layout is null) return false;
        var target = _layout.HitTest(_work.X + x, _work.Y + y);
        return target.Kind != HoverTargetKind.None;
    }

    // Track physical input independently of Explorer's mouse capture. WPF window events
    // alone are unreliable after a long hold on a shell item, especially during drag detection.
    public void TrackPhysical(int x, int y)
    {
        if (_forceLocked || _layout is null) return;
        TrackLocal(PointFromScreen(new Point(x, y)));
    }

    void TrackLocal(Point p)
    {
        if (_forceLocked || _layout is null) return;
        _hover.MoveTo(_layout.HitTest(_work.X + p.X, _work.Y + p.Y), Now());
        RebuildIfChanged();
    }

    public void ClickPhysical(int x, int y)
    {
        var p = PointFromScreen(new Point(x, y));
        TrackLocal(p);
        TryChooseProfile(p);
    }

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_MOUSEACTIVATE)
        {
            handled = true;
            return new IntPtr(NativeMethods.MA_NOACTIVATE);
        }
        return IntPtr.Zero;
    }

    void OnMouseMove(object sender, MouseEventArgs e)
    {
        TrackLocal(e.GetPosition(this));
    }

    /// <summary>Zeichnet nur neu, wenn sich Zweig, Hover oder Mediendaten wirklich geändert haben.</summary>
    void RebuildIfChanged()
    {
        var sig = $"{_hover.OpenCategoryId}|{_hover.OpenFormatId}|{_hover.HoveredProfileId}|{_info is not null}";
        if (sig == _signature && _layout is not null) return;
        _signature = sig;
        Rebuild(animateBranch: true);
    }

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Auswahl schon beim Drücken: ein verlorenes Loslassen darf den Klick nicht schlucken.
        TryChooseProfile(e.GetPosition(this));
    }

    bool TryChooseProfile(Point p)
    {
        if (_layout is null || _chosen) return false;
        var target = _layout.HitTest(_work.X + p.X, _work.Y + p.Y);
        if (target.Kind != HoverTargetKind.Profile || target.Id is null) return false;
        // Hover nachziehen, falls die Maus schneller war als die Anzeige
        _hover.MoveTo(target, Now());
        var plan = BuildPlan(target.Id);
        if (plan is null)
        {
            Log.Error($"Kein Plan für Profil {target.Id} (Kategorie={_hover.OpenCategoryId}, Format={_hover.OpenFormatId}).");
            return false;
        }
        _chosen = true;
        Log.Info($"Profil gewählt: {plan.Format.Id}/{plan.Profile.Id} für {plan.SourcePath}");
        ProfileChosen?.Invoke(plan);
        return true;
    }

    void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_layout is null) return;
        var p = e.GetPosition(this);
        var target = _layout.HitTest(_work.X + p.X, _work.Y + p.Y);
        if (target.Kind == HoverTargetKind.Profile)
        {
            TryChooseProfile(p);
            return;
        }
        if (_chosen) return;
        if (target.Kind == HoverTargetKind.None && !_drawPlaceholder)
            RequestClose?.Invoke();
        else if (target.Kind == HoverTargetKind.None)
        {
            // Platzhalter in der Mitte: außerhalb der Kacheln schließen, außer direkt auf der Datei im Vorschaumodus bleibt offen? Spec: Klick außerhalb schließt.
            RequestClose?.Invoke();
        }
    }

    ConversionPlan? BuildPlan(string profileId)
    {
        if (_hover.OpenCategoryId is null || _hover.OpenFormatId is null) return null;
        if (!Enum.TryParse<CategoryKind>(_hover.OpenCategoryId, ignoreCase: true, out var cat)) return null;
        var format = ConversionCatalog.FindFormat(_family, cat, _hover.OpenFormatId);
        if (format is null) return null;
        var profile = ConversionCatalog.FindProfile(format, profileId);
        if (profile is null) return null;
        var dest = OutputPaths.Suggest(_filePath, format.Extension);
        dest = OutputPaths.AvoidOverwrite(_filePath, dest);
        return new ConversionPlan(_filePath, _family, cat, format, profile, dest);
    }

    void Rebuild(bool animateBranch, bool animateOpen = false)
    {
        var openCat = ParseCat(_forceLocked ? _forcedCategory : _hover.OpenCategoryId);
        var openFmt = _forceLocked ? _forcedFormat : _hover.OpenFormatId;
        var openProf = _forceLocked ? _forcedProfile : _hover.HoveredProfileId;
        _formats = openCat is { } oc ? ConversionCatalog.FormatsFor(_family, oc) : [];
        var formatIds = _formats.Select(f => f.Id).ToList();
        var profiles = openFmt is null ? [] : _formats.FirstOrDefault(f => f.Id == openFmt)?.Profiles ?? [];
        var profileIds = profiles.Select(p => p.Id).ToList();
        var estimate = TryEstimate(openCat, openFmt, openProf);

        _layout = MenuLayoutEngine.Build(new MenuLayoutRequest
        {
            CenterRect = _center,
            WorkArea = _work,
            Categories = _categories,
            OpenCategory = openCat,
            FormatIds = formatIds,
            OpenFormatId = openFmt,
            ProfileIds = profileIds,
            HoveredProfileId = openProf,
            ShowEstimate = estimate is not null && profileIds.Count > 0
        });

        _canvas.Children.Clear();
        var visibleTiles = new HashSet<string>();
        var categoryIndex = 0;
        var formatIndex = 0;
        var profileIndex = 0;
        var centerOrigin = new Point(_layout.CenterRect.X + _layout.CenterRect.Width / 2,
            _layout.CenterRect.Y + _layout.CenterRect.Height / 2);
        var categoryBounds = _layout.Categories.Where(t => t.IsActive).Select(t => (RectD?)t.Bounds).FirstOrDefault();
        var formatOrigin = categoryBounds is { } cb
            ? new Point(cb.X + cb.Width / 2, cb.Y + cb.Height / 2) : centerOrigin;
        var formatBounds = _layout.Formats.Where(t => t.IsActive).Select(t => (RectD?)t.Bounds).FirstOrDefault();
        var profileOrigin = formatBounds is { } fb
            ? new Point(fb.X + fb.Width / 2, fb.Y + fb.Height / 2) : formatOrigin;
        if (_drawPlaceholder)
            _canvas.Children.Add(CreateFileBadge(_layout.CenterRect, _displayName, _family));

        foreach (var tile in _layout.Categories)
        {
            if (!Enum.TryParse<CategoryKind>(tile.Id, ignoreCase: true, out var kind)) continue;
            AddTile($"category:{tile.Id}", CreateCategoryTile(tile, kind), tile.Bounds,
                centerOrigin, categoryIndex++ * 35, animateOpen, visibleTiles);
        }

        if (_layout.Pointer is RectD pointer && _layout.PointerSide is { } side)
            _canvas.Children.Add(CreatePointer(pointer, side));

        foreach (var tile in _layout.Formats)
        {
            var label = _formats.FirstOrDefault(f => f.Id == tile.Id)?.Label ?? tile.Id.ToUpperInvariant();
            AddTile($"format:{openCat}:{tile.Id}", CreateFormatTile(tile, label), tile.Bounds,
                formatOrigin, formatIndex++ * 24, animateBranch, visibleTiles);
        }

        if (_layout.Connector is RectD connector && _layout.ProfileDirection is { } pdir)
            _canvas.Children.Add(CreateConnector(connector, pdir));

        foreach (var tile in _layout.Profiles)
        {
            var profile = profiles.FirstOrDefault(p => p.Id == tile.Id);
            if (profile is null) continue;
            var est = openProf == profile.Id ? estimate : SizeEstimator.Estimate(
                _formats.First(f => f.Id == openFmt), profile, _family, _info);
            AddTile($"profile:{openCat}:{openFmt}:{tile.Id}", CreateProfileTile(tile, profile, est), tile.Bounds,
                profileOrigin, profileIndex++ * 28, animateBranch, visibleTiles);
        }

        if (_layout.EstimateLabel is RectD estRect && estimate is { } size)
            _canvas.Children.Add(CreateEstimate(estRect, size.ToSummaryString()));

        foreach (var key in _tiles.Keys.Where(key => !visibleTiles.Contains(key)).ToArray())
            _tiles.Remove(key);
    }

    // Keep the animated host when hover or media metadata refreshes the tile contents.
    // Rebuilding the menu must not interrupt an entrance animation already in flight.
    void AddTile(string key, FrameworkElement content, RectD bounds, Point origin,
        int delayMs, bool animate, HashSet<string> visibleTiles)
    {
        visibleTiles.Add(key);
        var isNew = !_tiles.TryGetValue(key, out var host);
        host ??= new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            RenderTransformOrigin = new Point(0.5, 0.5),
            CacheMode = new BitmapCache()
        };
        _tiles[key] = host;
        host.Content = content;
        host.Width = bounds.Width;
        host.Height = bounds.Height;
        _canvas.Children.Add(Place(host, bounds));
        if (!isNew || !animate || !SystemParameters.ClientAreaAnimation) return;

        var scale = new ScaleTransform();
        var move = new TranslateTransform();
        var transforms = new TransformGroup();
        transforms.Children.Add(scale);
        transforms.Children.Add(move);
        host.RenderTransform = transforms;

        var delay = TimeSpan.FromMilliseconds(delayMs);
        var duration = TimeSpan.FromMilliseconds(380);
        var spring = new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut };
        var glide = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation Motion(double from, double to, IEasingFunction easing) => new(from, to, duration)
        {
            BeginTime = delay,
            EasingFunction = easing,
            FillBehavior = FillBehavior.Stop
        };
        // Explicit base values keep delayed tiles hidden and restore final geometry afterwards.
        host.Opacity = 1;
        host.BeginAnimation(OpacityProperty, new DoubleAnimationUsingKeyFrames
        {
            FillBehavior = FillBehavior.Stop,
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(delay)),
                new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(delay + TimeSpan.FromMilliseconds(200)), glide)
            }
        });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, Motion(0.78, 1, spring));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, Motion(0.78, 1, spring));
        // A short outward drift conveys the origin without overlapping distant branches.
        var dx = origin.X - (bounds.X + bounds.Width / 2);
        var dy = origin.Y - (bounds.Y + bounds.Height / 2);
        var distance = Math.Max(1, Math.Sqrt(dx * dx + dy * dy));
        move.BeginAnimation(TranslateTransform.XProperty, Motion(dx / distance * 24, 0, glide));
        move.BeginAnimation(TranslateTransform.YProperty, Motion(dy / distance * 24, 0, glide));
    }

    SizeEstimate? TryEstimate(CategoryKind? cat, string? formatId, string? profileId)
    {
        if (cat is null || formatId is null || profileId is null) return null;
        var format = ConversionCatalog.FindFormat(_family, cat.Value, formatId);
        var profile = format is null ? null : ConversionCatalog.FindProfile(format, profileId);
        if (format is null || profile is null) return null;
        return SizeEstimator.Estimate(format, profile, _family, _info);
    }

    FrameworkElement CreateCategoryTile(TileRect tile, CategoryKind kind)
    {
        var border = GlassTile(tile.Bounds, tile.IsActive, LayoutMetrics.CategoryRadius, 76);
        var icon = VectorIcons.ForCategory(kind, 34);
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        border.Child = icon;
        return Place(border, tile.Bounds);
    }

    FrameworkElement CreateFormatTile(TileRect tile, string label)
    {
        var border = GlassTile(tile.Bounds, tile.IsActive, LayoutMetrics.FormatRadius, 50);
        // Lange Namen wie „MP4 (H.265)“ oder „M4A (AAC)“ zweizeilig statt abgeschnitten
        var twoLines = label.Length > 5 && label.Contains(' ');
        border.Child = new TextBlock
        {
            Text = twoLines ? label.Replace(" ", "\n", StringComparison.Ordinal) : label,
            FontFamily = Theme.Inter,
            FontWeight = FontWeights.SemiBold,
            FontSize = twoLines ? 14 : label.Length > 4 ? 16 : 18,
            LineHeight = twoLines ? 16 : double.NaN,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            TextAlignment = TextAlignment.Center,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false
        };
        return Place(border, tile.Bounds);
    }

    FrameworkElement CreateProfileTile(TileRect tile, ConversionProfile profile, SizeEstimate? estimate)
    {
        var active = tile.IsActive;
        var border = GlassTile(tile.Bounds, active, LayoutMetrics.ProfileRadius, 38);
        var title = new TextBlock
        {
            Text = profile.Title,
            FontFamily = Theme.Inter,
            FontWeight = FontWeights.SemiBold,
            FontSize = 15,
            Foreground = Brushes.White,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var grid = new Grid { Margin = new Thickness(12, 0, 10, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(title);
        var tag = profile.ParameterTag;
        if (!string.IsNullOrWhiteSpace(tag))
        {
            var t = new TextBlock
            {
                Text = tag,
                FontFamily = Theme.Inter,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = active ? Brushes.White : Theme.TagBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            Grid.SetColumn(t, 1);
            grid.Children.Add(t);
        }
        border.Child = grid;
        return Place(border, tile.Bounds);
    }

    FrameworkElement CreateEstimate(RectD rect, string text)
    {
        // Schätzung auf einer kleinen Desk-Control-Karte, damit sie auf jedem Hintergrund lesbar bleibt.
        var block = new TextBlock
        {
            Text = text,
            FontFamily = Theme.Inter,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = Theme.EstimateBrush,
            TextAlignment = TextAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var pill = new Border
        {
            Background = Theme.InactiveFill(),
            BorderBrush = Theme.InactiveBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 1, 10, 1),
            HorizontalAlignment = HorizontalAlignment.Center,
            Child = block
        };
        var host = new Grid { Width = rect.Width, Height = rect.Height, IsHitTestVisible = false };
        host.Children.Add(pill);
        return Place(host, rect);
    }

    FrameworkElement CreatePointer(RectD rect, ExpandDirection dir)
    {
        var points = dir switch
        {
            ExpandDirection.Right => "0,0 1,0.5 0,1",
            ExpandDirection.Left => "1,0 0,0.5 1,1",
            ExpandDirection.Down => "0,0 1,0 0.5,1",
            _ => "0,1 1,1 0.5,0"
        };
        var poly = new Polygon
        {
            Stretch = Stretch.Fill,
            Fill = Theme.ActiveFill(),
            Stroke = Theme.LilacBorderBrush,
            StrokeThickness = 0.8,
            Points = ParsePoints(points),
            IsHitTestVisible = false,
            Width = rect.Width,
            Height = rect.Height
        };
        return Place(poly, rect);
    }

    static PointCollection ParsePoints(string data)
    {
        var c = new PointCollection();
        foreach (var part in data.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var xy = part.Split(',');
            c.Add(new Point(double.Parse(xy[0], System.Globalization.CultureInfo.InvariantCulture),
                            double.Parse(xy[1], System.Globalization.CultureInfo.InvariantCulture)));
        }
        return c;
    }

    FrameworkElement CreateConnector(RectD rect, ExpandDirection dir)
    {
        var line = new Border
        {
            Width = rect.Width,
            Height = rect.Height,
            Background = Theme.LilacBorderBrush,
            CornerRadius = new CornerRadius(1),
            IsHitTestVisible = false
        };
        return Place(line, rect);
    }

    Border GlassTile(RectD bounds, bool active, double radius, double minSide)
    {
        var border = new Border
        {
            Width = bounds.Width,
            Height = bounds.Height,
            CornerRadius = new CornerRadius(radius),
            Background = Theme.GlassSurface(bounds.Width, bounds.Height, radius, active ? Theme.ActiveFill() : Theme.InactiveFill(), active ? 0.9 : 0.6, deep: active),
            BorderBrush = Theme.Rim(active),
            BorderThickness = new Thickness(active ? 1.5 : 1),
            Effect = active ? Theme.LilacGlow(minSide >= 70 ? 20 : 16, 0.88) : Theme.IdleShadow(),
            SnapsToDevicePixels = true,
            UseLayoutRounding = true
        };
        return border;
    }

    FrameworkElement CreateFileBadge(RectD rect, string name, MediaFamily family)
    {
        var host = new StackPanel
        {
            Width = rect.Width,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var iconBox = new Border
        {
            Width = 48,
            Height = 48,
            HorizontalAlignment = HorizontalAlignment.Center,
            Background = FileIconFill(family),
            CornerRadius = new CornerRadius(8),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 10, ShadowDepth = 2, Opacity = 0.35
            }
        };
        var glyph = family switch
        {
            MediaFamily.Video => VectorIcons.Video(26),
            MediaFamily.Audio => VectorIcons.Audio(26),
            MediaFamily.Image => VectorIcons.Image(26),
            _ => VectorIcons.More(26)
        };
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        iconBox.Child = glyph;

        var label = new TextBlock
        {
            Text = name,
            FontFamily = Theme.Inter,
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, BlurRadius = 4, ShadowDepth = 0, Opacity = 0.8
            }
        };
        host.Children.Add(iconBox);
        host.Children.Add(label);

        var frame = new Border
        {
            Width = rect.Width,
            Height = rect.Height,
            Background = new SolidColorBrush(Theme.SelectionFill),
            BorderBrush = new SolidColorBrush(Theme.SelectionBorder),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(4, 6, 4, 4),
            Child = host,
            IsHitTestVisible = false
        };
        return Place(frame, rect);
    }

    static Brush FileIconFill(MediaFamily family)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0.2, 0), EndPoint = new Point(0.8, 1) };
        if (family == MediaFamily.Video)
        {
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0xA7, 0x8B, 0xFA), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x7C, 0x5C, 0xE6), 1));
        }
        else if (family == MediaFamily.Audio)
        {
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x8B, 0x6C, 0xF0), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x5B, 0x43, 0xC4), 1));
        }
        else
        {
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x3D, 0xD6, 0x8C), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(0x23, 0x9A, 0x63), 1));
        }
        brush.Freeze();
        return brush;
    }

    FrameworkElement Place(FrameworkElement el, RectD screen)
    {
        Canvas.SetLeft(el, screen.X - _work.X);
        Canvas.SetTop(el, screen.Y - _work.Y);
        if (el.Width is double.NaN or 0) el.Width = screen.Width;
        if (el.Height is double.NaN or 0 && el is not TextBlock) el.Height = screen.Height;
        return el;
    }

    static CategoryKind? ParseCat(string? id)
        => Enum.TryParse<CategoryKind>(id, ignoreCase: true, out var k) ? k : null;

    static TimeSpan Now() => TimeSpan.FromMilliseconds(Environment.TickCount64);
}
