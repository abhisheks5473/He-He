namespace Saraj.Core.Layout;

/// <summary>Where the panel sits along the top edge of a display.</summary>
public enum PanelSlot
{
    TopLeft,
    TopCenter,
    TopRight,
}

/// <summary>
/// Placement maths for the floating panel: which top slot a drop point belongs to,
/// and where the panel goes for a slot. All values are physical pixels.
/// </summary>
public static class PanelSnap
{
    /// <summary>
    /// Picks the slot for a panel dropped with its center at <paramref name="panelCenterX"/>:
    /// the left third of the work area snaps left, the right third snaps right, the middle snaps center.
    /// </summary>
    public static PanelSlot NearestSlot(PixelRect workArea, int panelCenterX)
    {
        var third = workArea.Width / 3.0;
        var offset = panelCenterX - workArea.Left;
        if (offset < third)
        {
            return PanelSlot.TopLeft;
        }

        return offset > 2 * third ? PanelSlot.TopRight : PanelSlot.TopCenter;
    }

    /// <summary>
    /// Top-left corner for a panel of the given size in the given slot, kept inside the work area.
    /// </summary>
    public static (int X, int Y) PositionFor(PanelSlot slot, PixelRect workArea, int panelWidth, int panelHeight, int margin)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(panelWidth);
        ArgumentOutOfRangeException.ThrowIfNegative(panelHeight);
        ArgumentOutOfRangeException.ThrowIfNegative(margin);

        var x = slot switch
        {
            PanelSlot.TopLeft => workArea.Left + margin,
            PanelSlot.TopRight => workArea.Right - margin - panelWidth,
            _ => workArea.Left + ((workArea.Width - panelWidth) / 2),
        };
        var y = workArea.Top + margin;

        // A panel wider or taller than the work area is pinned to its top-left corner.
        x = Math.Max(workArea.Left, Math.Min(x, workArea.Right - panelWidth));
        y = Math.Max(workArea.Top, Math.Min(y, workArea.Bottom - panelHeight));
        return (x, y);
    }
}
