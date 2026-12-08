namespace DeskRecall.Conversion;

public sealed class MenuLayoutRequest
{
    public required RectD CenterRect { get; init; }
    public required RectD WorkArea { get; init; }
    public required IReadOnlyList<CategoryKind> Categories { get; init; }
    public CategoryKind? OpenCategory { get; init; }
    public IReadOnlyList<string>? FormatIds { get; init; }
    public string? OpenFormatId { get; init; }
    public IReadOnlyList<string>? ProfileIds { get; init; }
    public string? HoveredProfileId { get; init; }
    public bool ShowEstimate { get; init; }
}

public enum HoverTargetKind { None, Category, Format, Profile, Bridge }

public readonly record struct HoverTarget(HoverTargetKind Kind, string? Id)
{
    public static HoverTarget Empty { get; } = new(HoverTargetKind.None, null);
}

public sealed class MenuLayout
{
    public required RectD CenterRect { get; init; }
    public required RectD WorkArea { get; init; }
    public required IReadOnlyList<TileRect> Categories { get; init; }
    public ExpandDirection? FormatDirection { get; init; }
    public required IReadOnlyList<TileRect> Formats { get; init; }
    public RectD? Pointer { get; init; }
    public ExpandDirection? PointerSide { get; init; }
    public ExpandDirection? ProfileDirection { get; init; }
    public required IReadOnlyList<TileRect> Profiles { get; init; }
    public RectD? Connector { get; init; }
    public RectD? EstimateLabel { get; init; }
    public required IReadOnlyList<RectD> Bridges { get; init; }
    public required RectD OverlayBounds { get; init; }

    public HoverTarget HitTest(double x, double y)
    {
        foreach (var p in Profiles)
            if (p.Bounds.Contains(x, y)) return new(HoverTargetKind.Profile, p.Id);
        foreach (var f in Formats)
            if (f.Bounds.Contains(x, y)) return new(HoverTargetKind.Format, f.Id);
        foreach (var c in Categories)
            if (c.Bounds.Contains(x, y)) return new(HoverTargetKind.Category, c.Id);
        if (EstimateLabel is RectD est && est.Contains(x, y))
            return new(HoverTargetKind.Bridge, OpenFormatIdOrNull());
        if (Pointer is RectD ptr && ptr.Inflate(8).Contains(x, y))
            return new(HoverTargetKind.Bridge, OpenCategoryIdOrNull());
        if (Connector is RectD conn && conn.Inflate(10).Contains(x, y))
            return new(HoverTargetKind.Bridge, OpenFormatIdOrNull());
        foreach (var b in Bridges)
            if (b.Contains(x, y)) return new(HoverTargetKind.Bridge, null);
        return HoverTarget.Empty;
    }

    public string? OpenCategoryIdOrNull() => Categories.FirstOrDefault(c => c.IsActive).Id;
    public string? OpenFormatIdOrNull() => Formats.FirstOrDefault(f => f.IsActive).Id;
}

/// <summary>
/// Platziert Kategorie-, Format- und Profilkacheln um die Datei,
/// wählt die freie Ausklapprichtung und hält alles im Arbeitsbereich.
/// </summary>
public static class MenuLayoutEngine
{
    public static MenuLayout Build(MenuLayoutRequest request)
    {
        var work = request.WorkArea;
        var center = request.CenterRect;
        var categories = PlaceCategories(center, work, request.Categories, request.OpenCategory);

        IReadOnlyList<TileRect> formats = [];
        IReadOnlyList<TileRect> profiles = [];
        IReadOnlyList<RectD> bridges = [];
        RectD? pointer = null, connector = null, estimate = null;
        ExpandDirection? formatDir = null, pointerSide = null, profileDir = null;

        if (request.OpenCategory is { } openCat && request.FormatIds is { Count: > 0 } formatIds)
        {
            var host = categories.FirstOrDefault(c => c.Id == IdOf(openCat));
            if (host.Id is not null)
            {
                var placed = PlaceFormats(host.Bounds, work, center, formatIds, request.OpenFormatId);
                formats = placed.Tiles;
                pointer = placed.Pointer;
                pointerSide = placed.Direction;
                formatDir = placed.Direction;
                if (placed.Bridge is RectD fb) bridges = [fb];

                if (request.OpenFormatId is not null && request.ProfileIds is { Count: > 0 } profileIds)
                {
                    var formatTile = formats.FirstOrDefault(f => f.Id == request.OpenFormatId);
                    if (formatTile.Id is not null)
                    {
                        var stack = PlaceProfiles(formatTile.Bounds, work, center, profileIds, request.HoveredProfileId, true, formatDir ?? ExpandDirection.Right, categories.Select(c => c.Bounds).Concat(formats.Where(f => f.Id != request.OpenFormatId).Select(f => f.Bounds)));
                        profiles = stack.Tiles;
                        connector = stack.Connector;
                        // Platz für die Größenschätzung ist immer eingeplant, damit nichts springt, wenn sie erscheint.
                        estimate = request.ShowEstimate ? stack.Estimate : null;
                        profileDir = stack.Direction;
                        var list = bridges.ToList();
                        if (stack.Bridge is RectD pb) list.Add(pb);
                        bridges = list;
                    }
                }
            }
        }

        var all = new List<RectD> { center };
        all.AddRange(categories.Select(c => c.Bounds));
        all.AddRange(formats.Select(f => f.Bounds));
        all.AddRange(profiles.Select(p => p.Bounds));
        if (pointer is RectD p) all.Add(p);
        if (connector is RectD c) all.Add(c);
        if (estimate is RectD e) all.Add(e);
        var overlay = RectD.Union(all).Inflate(LayoutMetrics.OverlayPadding).ClampInside(work);

        return new MenuLayout
        {
            CenterRect = center,
            WorkArea = work,
            Categories = categories,
            FormatDirection = formatDir,
            Formats = formats,
            Pointer = pointer,
            PointerSide = pointerSide,
            ProfileDirection = profileDir,
            Profiles = profiles,
            Connector = connector,
            EstimateLabel = estimate,
            Bridges = bridges,
            OverlayBounds = overlay
        };
    }

    public static Slot PreferredSlot(CategoryKind kind) => kind switch
    {
        CategoryKind.Video => Slot.Top,
        CategoryKind.Audio => Slot.Right,
        CategoryKind.Image => Slot.Bottom,
        _ => Slot.Left
    };

    public static string IdOf(CategoryKind kind) => kind.ToString().ToLowerInvariant();

    static IReadOnlyList<TileRect> PlaceCategories(RectD center, RectD work, IReadOnlyList<CategoryKind> kinds, CategoryKind? open)
    {
        var used = new HashSet<Slot>();
        var result = new List<TileRect>(kinds.Count);
        foreach (var kind in kinds)
        {
            var slot = ChooseSlot(PreferredSlot(kind), center, work, used);
            used.Add(slot);
            var bounds = CategoryBounds(center, slot).ClampInside(work);
            // Nach dem Klemmen nicht über die Datei rutschen: erneut nach außen schieben, sofern Platz bleibt.
            bounds = PushAwayFromCenter(bounds, center, work);
            result.Add(new TileRect(IdOf(kind), bounds, open == kind));
        }
        return result;
    }

    static Slot ChooseSlot(Slot preferred, RectD center, RectD work, HashSet<Slot> used)
    {
        foreach (var slot in SlotOrder(preferred))
        {
            if (used.Contains(slot)) continue;
            var bounds = CategoryBounds(center, slot);
            if (bounds.IsFullyInside(work)) return slot;
        }
        foreach (var slot in SlotOrder(preferred))
            if (!used.Contains(slot)) return slot;
        return preferred;
    }

    static IEnumerable<Slot> SlotOrder(Slot preferred)
    {
        yield return preferred;
        yield return Opposite(preferred);
        if (preferred is Slot.Top or Slot.Bottom)
        {
            yield return Slot.Right;
            yield return Slot.Left;
        }
        else
        {
            yield return Slot.Top;
            yield return Slot.Bottom;
        }
    }

    static Slot Opposite(Slot slot) => slot switch
    {
        Slot.Top => Slot.Bottom,
        Slot.Bottom => Slot.Top,
        Slot.Right => Slot.Left,
        _ => Slot.Right
    };

    public static RectD CategoryBounds(RectD center, Slot slot)
    {
        var s = LayoutMetrics.CategoryTile;
        var g = LayoutMetrics.CategoryGap;
        return slot switch
        {
            Slot.Top => RectD.FromCenter(center.CenterX, center.Top - g - s / 2.0, s, s),
            Slot.Bottom => RectD.FromCenter(center.CenterX, center.Bottom + g + s / 2.0, s, s),
            Slot.Right => RectD.FromCenter(center.Right + g + s / 2.0, center.CenterY, s, s),
            _ => RectD.FromCenter(center.Left - g - s / 2.0, center.CenterY, s, s)
        };
    }

    static RectD PushAwayFromCenter(RectD tile, RectD center, RectD work)
    {
        if (!tile.Intersects(center.Inflate(4))) return tile;
        var padded = center.Inflate(LayoutMetrics.CategoryGap);
        var candidates = new[]
        {
            tile with { Y = padded.Top - tile.Height },
            tile with { Y = padded.Bottom },
            tile with { X = padded.Right },
            tile with { X = padded.Left - tile.Width }
        };
        foreach (var c in candidates)
            if (c.IsFullyInside(work) && !c.Intersects(padded)) return c;
        return tile.ClampInside(work);
    }

    sealed record FormatPlacement(IReadOnlyList<TileRect> Tiles, RectD Pointer, ExpandDirection Direction, RectD Bridge);

    static FormatPlacement PlaceFormats(RectD host, RectD work, RectD center, IReadOnlyList<string> ids, string? activeId)
    {
        var preferred = OutwardFrom(host, center);
        foreach (var dir in DirectionOrder(preferred))
        {
            if (TryPlaceFormats(host, work, ids, activeId, dir, out var placement) &&
                PlacementFits(placement.Tiles, placement.Pointer, work, center))
                return placement;
        }
        // Fallback: bevorzugte Richtung, dann in den Arbeitsbereich schieben
        TryPlaceFormats(host, work, ids, activeId, preferred, out var fallback);
        return ShiftFormatPlacement(fallback, work);
    }

    static bool TryPlaceFormats(RectD host, RectD work, IReadOnlyList<string> ids, string? activeId, ExpandDirection dir, out FormatPlacement placement)
    {
        var gap = LayoutMetrics.PointerGap;
        var ps = LayoutMetrics.PointerSize;
        var fw = LayoutMetrics.FormatWidth;
        var fh = LayoutMetrics.FormatHeight;
        var fg = LayoutMetrics.FormatGap;
        var n = ids.Count;
        RectD pointer;
        var tiles = new List<TileRect>(n);

        if (dir is ExpandDirection.Right or ExpandDirection.Left)
        {
            var alongRight = dir == ExpandDirection.Right;
            var pointerX = alongRight ? host.Right + gap : host.Left - gap - ps;
            pointer = new RectD(pointerX, host.CenterY - ps / 2.0, ps, ps);
            var start = alongRight ? pointer.Right + gap : pointer.Left - gap - (n * fw + (n - 1) * fg);
            var y = host.CenterY - fh / 2.0;
            for (var i = 0; i < n; i++)
            {
                var x = start + i * (fw + fg);
                tiles.Add(new TileRect(ids[i], new RectD(x, y, fw, fh), ids[i] == activeId));
            }
        }
        else
        {
            var alongDown = dir == ExpandDirection.Down;
            var pointerY = alongDown ? host.Bottom + gap : host.Top - gap - ps;
            pointer = new RectD(host.CenterX - ps / 2.0, pointerY, ps, ps);
            var start = alongDown ? pointer.Bottom + gap : pointer.Top - gap - (n * fh + (n - 1) * fg);
            var x = host.CenterX - fw / 2.0;
            for (var i = 0; i < n; i++)
            {
                var y = start + i * (fh + fg);
                tiles.Add(new TileRect(ids[i], new RectD(x, y, fw, fh), ids[i] == activeId));
            }
        }

        var union = RectD.Union(tiles.Select(t => t.Bounds).Append(pointer).Append(host));
        var bridge = BridgeBetween(host, union, dir);
        placement = new FormatPlacement(tiles, pointer, dir, bridge);
        return true;
    }

    static FormatPlacement ShiftFormatPlacement(FormatPlacement placement, RectD work)
    {
        var union = RectD.Union(placement.Tiles.Select(t => t.Bounds).Append(placement.Pointer));
        var clamped = union.ClampInside(work);
        var dx = clamped.X - union.X;
        var dy = clamped.Y - union.Y;
        if (Math.Abs(dx) < 0.1 && Math.Abs(dy) < 0.1) return placement;
        var tiles = placement.Tiles.Select(t => t with { Bounds = t.Bounds.Offset(dx, dy) }).ToList();
        return placement with { Tiles = tiles, Pointer = placement.Pointer.Offset(dx, dy), Bridge = placement.Bridge.Offset(dx, dy) };
    }

    sealed record ProfilePlacement(IReadOnlyList<TileRect> Tiles, RectD Connector, RectD? Estimate, ExpandDirection Direction, RectD Bridge);

    static ProfilePlacement PlaceProfiles(RectD format, RectD work, RectD center, IReadOnlyList<string> ids, string? activeId, bool showEstimate, ExpandDirection formatDir, IEnumerable<RectD> categoryBounds)
    {
        var obstacles = categoryBounds.ToList();
        var preferred = PerpendicularDown(formatDir);
        var alignments = formatDir == ExpandDirection.Left
            ? new[] { true, false }   // zuerst rechte Kanten bündig, dann links
            : new[] { false, true };  // zuerst linke Kanten bündig, dann rechts
        foreach (var dir in DirectionOrder(preferred))
        {
            foreach (var alignRight in (dir is ExpandDirection.Down or ExpandDirection.Up ? alignments : new[] { false }))
            {
                if (TryPlaceProfiles(format, work, ids, activeId, showEstimate, dir, alignRight, out var p) &&
                    PlacementFits(p.Tiles, p.Estimate, work, center, obstacles) &&
                    p.Connector.IsFullyInside(work.Inflate(4)))
                    return p;
            }
        }
        // Nichts passt sauber: den Kandidaten mit der geringsten Überdeckung nehmen (nach dem Zurückschieben in den Bildschirm).
        var keepOff = new List<RectD>(obstacles) { center.Inflate(8) };
        ProfilePlacement? best = null;
        var bestScore = double.MaxValue;
        foreach (var dir in DirectionOrder(preferred))
        {
            foreach (var alignRight in new[] { false, true })
            {
                if (!TryPlaceProfiles(format, work, ids, activeId, showEstimate, dir, alignRight, out var cand)) continue;
                cand = ShiftProfiles(cand, work);
                var score = 0.0;
                foreach (var tile in cand.Tiles)
                    foreach (var o in keepOff)
                        score += OverlapArea(tile.Bounds, o);
                if (score < bestScore) { bestScore = score; best = cand; }
            }
        }
        if (best is not null) return best;
        TryPlaceProfiles(format, work, ids, activeId, showEstimate, preferred, formatDir == ExpandDirection.Left, out var fallback);
        return ShiftProfiles(fallback, work);
    }

    static double OverlapArea(RectD a, RectD b)
    {
        var w = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
        var h = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
        return w > 0 && h > 0 ? w * h : 0;
    }

    static bool TryPlaceProfiles(RectD format, RectD work, IReadOnlyList<string> ids, string? activeId, bool showEstimate, ExpandDirection dir, bool alignRight, out ProfilePlacement placement)
    {
        var pw = LayoutMetrics.ProfileWidth;
        var ph = LayoutMetrics.ProfileHeight;
        var pg = LayoutMetrics.ProfileGap;
        var cl = LayoutMetrics.ConnectorLength;
        var ct = LayoutMetrics.ConnectorThickness;
        var n = ids.Count;
        var stack = n * ph + Math.Max(0, n - 1) * pg;
        var estimateSpace = showEstimate ? LayoutMetrics.EstimateGap + LayoutMetrics.EstimateHeight : 0;
        var tiles = new List<TileRect>(n);
        RectD connector;
        RectD? estimate = null;

        if (dir is ExpandDirection.Down or ExpandDirection.Up)
        {
            var down = dir == ExpandDirection.Down;
            // Bündig mit der Formatkachel: links bei Ausklappen nach rechts, rechts bei Ausklappen nach links.
            // Der Verbinder bleibt in der Mitte der Formatkachel.
            var x = alignRight ? format.Right - pw : format.Left;
            if (down)
            {
                connector = RectD.FromCenter(format.CenterX, format.Bottom + cl / 2.0, ct, cl);
                var y = connector.Bottom;
                for (var i = 0; i < n; i++)
                {
                    tiles.Add(new TileRect(ids[i], new RectD(x, y + i * (ph + pg), pw, ph), ids[i] == activeId));
                }
                if (showEstimate)
                {
                    var last = tiles[^1].Bounds;
                    estimate = EstimateRect(x, last.Bottom + LayoutMetrics.EstimateGap, pw);
                }
            }
            else
            {
                connector = RectD.FromCenter(format.CenterX, format.Top - cl / 2.0, ct, cl);
                var y0 = connector.Top - stack;
                for (var i = 0; i < n; i++)
                    tiles.Add(new TileRect(ids[i], new RectD(x, y0 + i * (ph + pg), pw, ph), ids[i] == activeId));
                if (showEstimate)
                    estimate = EstimateRect(x, tiles[0].Bounds.Top - LayoutMetrics.EstimateGap - LayoutMetrics.EstimateHeight, pw);
            }
        }
        else
        {
            var right = dir == ExpandDirection.Right;
            var y = format.CenterY - stack / 2.0;
            if (right)
            {
                connector = RectD.FromCenter(format.Right + cl / 2.0, format.CenterY, cl, ct);
                var x = connector.Right;
                for (var i = 0; i < n; i++)
                    tiles.Add(new TileRect(ids[i], new RectD(x, y + i * (ph + pg), pw, ph), ids[i] == activeId));
            }
            else
            {
                connector = RectD.FromCenter(format.Left - cl / 2.0, format.CenterY, cl, ct);
                var x = connector.Left - pw;
                for (var i = 0; i < n; i++)
                    tiles.Add(new TileRect(ids[i], new RectD(x, y + i * (ph + pg), pw, ph), ids[i] == activeId));
            }
            if (showEstimate)
            {
                var col = RectD.Union(tiles.Select(t => t.Bounds));
                estimate = EstimateRect(col.X, col.Bottom + LayoutMetrics.EstimateGap, pw);
            }
        }

        // Nur den Schätztext seitlich im Arbeitsbereich halten – die Pillen selbst
        // nicht über die Kategorie schieben; dafür gibt es den Richtungswechsel.
        if (estimate is RectD ev && !ev.IsFullyInside(work))
            estimate = ev.ClampInside(work);

        var bridge = BridgeBetween(format, RectD.Union(tiles.Select(t => t.Bounds).Append(connector).Concat(estimate is RectD ex ? [ex] : Array.Empty<RectD>())), dir);
        placement = new ProfilePlacement(tiles, connector, estimate, dir, bridge);
        return true;
    }

    static ProfilePlacement ShiftProfiles(ProfilePlacement placement, RectD work)
    {
        var parts = placement.Tiles.Select(t => t.Bounds).Append(placement.Connector);
        if (placement.Estimate is RectD e) parts = parts.Append(e);
        var union = RectD.Union(parts);
        var clamped = union.ClampInside(work);
        var dx = clamped.X - union.X;
        var dy = clamped.Y - union.Y;
        if (Math.Abs(dx) < 0.1 && Math.Abs(dy) < 0.1) return placement;
        var tiles = placement.Tiles.Select(t => t with { Bounds = t.Bounds.Offset(dx, dy) }).ToList();
        return placement with
        {
            Tiles = tiles,
            Connector = placement.Connector.Offset(dx, dy),
            Estimate = placement.Estimate?.Offset(dx, dy),
            Bridge = placement.Bridge.Offset(dx, dy)
        };
    }


    static RectD EstimateRect(double columnX, double top, double columnWidth)
    {
        var w = Math.Max(columnWidth, LayoutMetrics.EstimateMinWidth);
        var x = columnX + columnWidth / 2.0 - w / 2.0;
        return new RectD(x, top, w, LayoutMetrics.EstimateHeight);
    }

    static bool PlacementFits(IEnumerable<TileRect> tiles, RectD? extra, RectD work, RectD center, IEnumerable<RectD>? obstacles = null)
    {
        var keepOff = new List<RectD> { center.Inflate(8) };
        if (obstacles is not null) keepOff.AddRange(obstacles);
        foreach (var tile in tiles)
        {
            if (!tile.Bounds.IsFullyInside(work)) return false;
            if (keepOff.Any(o => tile.Bounds.Intersects(o))) return false;
        }
        if (extra is RectD e)
        {
            if (keepOff.Any(o => e.Intersects(o))) return false;
            if (!e.IsFullyInside(work) && !e.Inflate(-10).IsFullyInside(work)) return false;
        }
        return true;
    }

    public static ExpandDirection OutwardFrom(RectD host, RectD center)
    {
        var dx = host.CenterX - center.CenterX;
        var dy = host.CenterY - center.CenterY;
        if (Math.Abs(dx) >= Math.Abs(dy))
            return dx >= 0 ? ExpandDirection.Right : ExpandDirection.Left;
        return dy >= 0 ? ExpandDirection.Down : ExpandDirection.Up;
    }

    static ExpandDirection PerpendicularDown(ExpandDirection formatDir) => formatDir switch
    {
        ExpandDirection.Right or ExpandDirection.Left => ExpandDirection.Down,
        _ => ExpandDirection.Right
    };

    static IEnumerable<ExpandDirection> DirectionOrder(ExpandDirection preferred)
    {
        yield return preferred;
        yield return Opposite(preferred);
        if (preferred is ExpandDirection.Left or ExpandDirection.Right)
        {
            yield return ExpandDirection.Down;
            yield return ExpandDirection.Up;
        }
        else
        {
            yield return ExpandDirection.Right;
            yield return ExpandDirection.Left;
        }
    }

    public static ExpandDirection Opposite(ExpandDirection d) => d switch
    {
        ExpandDirection.Right => ExpandDirection.Left,
        ExpandDirection.Left => ExpandDirection.Right,
        ExpandDirection.Down => ExpandDirection.Up,
        _ => ExpandDirection.Down
    };

    static RectD BridgeBetween(RectD from, RectD to, ExpandDirection dir)
    {
        var t = LayoutMetrics.BridgeThickness;
        return dir switch
        {
            ExpandDirection.Right => RectD.FromLtrb(from.Right - 2, Math.Min(from.CenterY, to.CenterY) - t / 2.0, to.Left + 2, Math.Max(from.CenterY, to.CenterY) + t / 2.0),
            ExpandDirection.Left => RectD.FromLtrb(to.Right - 2, Math.Min(from.CenterY, to.CenterY) - t / 2.0, from.Left + 2, Math.Max(from.CenterY, to.CenterY) + t / 2.0),
            ExpandDirection.Down => RectD.FromLtrb(Math.Min(from.CenterX, to.CenterX) - t / 2.0, from.Bottom - 2, Math.Max(from.CenterX, to.CenterX) + t / 2.0, to.Top + 2),
            _ => RectD.FromLtrb(Math.Min(from.CenterX, to.CenterX) - t / 2.0, to.Bottom - 2, Math.Max(from.CenterX, to.CenterX) + t / 2.0, from.Top + 2)
        };
    }
}
