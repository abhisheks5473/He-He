using Saraj.Core.Layout;

namespace Saraj.Core.Capture;

/// <summary>
/// A top-level window as seen in a capture. <paramref name="Blocked"/>: the user hid this app or window from Saraj.
/// <paramref name="Opaque"/>: the window fully hides what's under it in a capture. Windows that are
/// excluded from capture, layered or click-through don't, so blocked windows under them stay masked.
/// </summary>
public sealed record WindowLayer(PixelRect Bounds, bool Blocked, bool Opaque);

public static class MaskPlanner
{
    /// <summary>
    /// The parts of a display to paint over: every visible part of a blocked window, in physical screen pixels.
    /// <paramref name="windowsTopFirst"/> must be in z-order, topmost first. When unsure, it masks more, not less.
    /// </summary>
    public static IReadOnlyList<PixelRect> Plan(PixelRect display, IEnumerable<WindowLayer> windowsTopFirst)
    {
        ArgumentNullException.ThrowIfNull(windowsTopFirst);

        var covers = new List<PixelRect>();
        var masks = new List<PixelRect>();

        foreach (var window in windowsTopFirst)
        {
            var onDisplay = window.Bounds.Intersect(display);
            if (onDisplay.IsEmpty)
            {
                continue;
            }

            if (window.Blocked)
            {
                IEnumerable<PixelRect> visible = [onDisplay];
                foreach (var cover in covers)
                {
                    visible = visible.SelectMany(piece => piece.Subtract(cover)).ToList();
                }

                masks.AddRange(visible.Where(piece => !piece.IsEmpty));
            }

            // A blocked window is painted over, so it hides what's under it as well as an opaque one does.
            if (window.Opaque || window.Blocked)
            {
                covers.Add(onDisplay);
            }
        }

        return masks;
    }

    /// <summary>
    /// The whole area a window passed over while moving from <paramref name="before"/> to <paramref name="after"/>,
    /// grown by <paramref name="margin"/> on every side. Masking this covers the window wherever it was in between.
    /// </summary>
    public static PixelRect Sweep(PixelRect before, PixelRect after, int margin) =>
        PixelRect.FromEdges(
            Math.Min(before.Left, after.Left) - margin,
            Math.Min(before.Top, after.Top) - margin,
            Math.Max(before.Right, after.Right) + margin,
            Math.Max(before.Bottom, after.Bottom) + margin);

    /// <summary>
    /// Converts screen rectangles on <paramref name="geometry"/>'s display to frame pixels, rounding outwards.
    /// Duplicates and rectangles inside another one are dropped, so the count matches what's visibly covered.
    /// </summary>
    public static IReadOnlyList<PixelRect> ToFrame(IEnumerable<PixelRect> screenRects, FrameGeometry geometry)
    {
        ArgumentNullException.ThrowIfNull(screenRects);
        ArgumentNullException.ThrowIfNull(geometry);

        var frame = new PixelRect(0, 0, geometry.FrameWidth, geometry.FrameHeight);
        var rects = screenRects
            .Select(r => PixelRect.FromEdges(
                (int)Math.Floor((r.Left - geometry.Display.Left) / geometry.ScaleX),
                (int)Math.Floor((r.Top - geometry.Display.Top) / geometry.ScaleY),
                (int)Math.Ceiling((r.Right - geometry.Display.Left) / geometry.ScaleX),
                (int)Math.Ceiling((r.Bottom - geometry.Display.Top) / geometry.ScaleY)).Intersect(frame))
            .Where(r => !r.IsEmpty)
            .Distinct()
            .ToList();

        return rects
            .Where(r => !rects.Any(other => other != r && other.Intersect(r) == r))
            .ToList();
    }
}
