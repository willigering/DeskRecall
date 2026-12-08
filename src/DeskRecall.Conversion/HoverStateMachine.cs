namespace DeskRecall.Conversion;

/// <summary>
/// Hält den geöffneten Zweig auch bei diagonaler Mausbewegung offen (Brücke + 240 ms Nachlauf)
/// und wechselt sofort, wenn eine andere Kategorie getroffen wird.
/// </summary>
public sealed class HoverStateMachine
{
    public TimeSpan Grace { get; }

    public HoverStateMachine(TimeSpan? grace = null)
        => Grace = grace ?? TimeSpan.FromMilliseconds(LayoutMetrics.HoverGraceMilliseconds);

    public string? OpenCategoryId { get; private set; }
    public string? OpenFormatId { get; private set; }
    public string? HoveredProfileId { get; private set; }
    public HoverTarget LastTarget { get; private set; } = HoverTarget.Empty;

    TimeSpan? _collapseAfter;

    public bool HasPendingCollapse => _collapseAfter is not null;

    public void Reset()
    {
        OpenCategoryId = null;
        OpenFormatId = null;
        HoveredProfileId = null;
        LastTarget = HoverTarget.Empty;
        _collapseAfter = null;
    }

    public void MoveTo(HoverTarget target, TimeSpan now)
    {
        LastTarget = target;
        switch (target.Kind)
        {
            case HoverTargetKind.Category:
                if (!string.IsNullOrEmpty(target.Id) && target.Id != OpenCategoryId)
                {
                    OpenCategoryId = target.Id;
                    OpenFormatId = null;
                    HoveredProfileId = null;
                }
                else if (!string.IsNullOrEmpty(target.Id))
                {
                    OpenCategoryId = target.Id;
                }
                _collapseAfter = null;
                break;

            case HoverTargetKind.Format:
                if (!string.IsNullOrEmpty(OpenCategoryId) || !string.IsNullOrEmpty(target.Id))
                {
                    if (OpenFormatId != target.Id)
                        HoveredProfileId = null;
                    OpenFormatId = target.Id;
                }
                _collapseAfter = null;
                break;

            case HoverTargetKind.Profile:
                HoveredProfileId = target.Id;
                _collapseAfter = null;
                break;

            case HoverTargetKind.Bridge:
                _collapseAfter = null;
                break;

            default:
                _collapseAfter ??= now + Grace;
                break;
        }
    }

    public void Tick(TimeSpan now)
    {
        if (_collapseAfter is { } deadline && now >= deadline)
            CollapseBranch();
    }

    public void CollapseBranch()
    {
        OpenCategoryId = null;
        OpenFormatId = null;
        HoveredProfileId = null;
        _collapseAfter = null;
    }
}
