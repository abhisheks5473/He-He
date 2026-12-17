using System.Globalization;
using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Actions;

/// <summary>
/// Converts between the model's coordinates and physical screen pixels, using the frame the model last saw.
/// Points outside the frame are clamped to its display, so a slightly-off coordinate never lands on another monitor.
/// </summary>
public sealed class CoordinateMapper
{
    public CoordinateMapper(FrameGeometry frame, CoordinateSpace space)
    {
        Frame = frame;
        Space = space;
    }

    public FrameGeometry Frame { get; }

    public CoordinateSpace Space { get; }

    /// <summary>How the model should give positions, for tool descriptions.</summary>
    public static string Explain(CoordinateSpace space) => space == CoordinateSpace.Grid1000
        ? "x and y are on a 0–1000 grid over the latest screen frame: 0,0 is the top-left corner and 1000,1000 the bottom-right."
        : "x and y are pixels in the latest screen frame, 0,0 at its top-left corner.";

    public ScreenPoint ToScreen(double x, double y)
    {
        var (sx, sy) = Space == CoordinateSpace.Grid1000 ? Frame.NormalizedToScreen(x, y) : Frame.FrameToScreen(x, y);
        return new ScreenPoint(sx, sy);
    }

    /// <summary>A rectangle given by two corners, in any order, as screen pixels (at least 8×8, inside the display).</summary>
    public PixelRect RegionToScreen(double x0, double y0, double x1, double y1)
    {
        var a = ToScreen(Math.Min(x0, x1), Math.Min(y0, y1));
        var b = ToScreen(Math.Max(x0, x1), Math.Max(y0, y1));
        var display = Frame.Display;
        var right = Math.Min(Math.Max(b.X, a.X + 8), display.Right);
        var bottom = Math.Min(Math.Max(b.Y, a.Y + 8), display.Bottom);
        return PixelRect.FromEdges(Math.Min(a.X, right - 8), Math.Min(a.Y, bottom - 8), right, bottom);
    }

    /// <summary>A screen point in the model's coordinates, or null when it's on another display.</summary>
    public (int X, int Y)? FromScreen(int x, int y)
    {
        if (!Frame.Display.Contains(x, y))
        {
            return null;
        }

        if (Space == CoordinateSpace.FramePixels)
        {
            return Frame.ScreenToFrame(x, y);
        }

        var display = Frame.Display;
        return ((int)((x - display.Left) * 1000L / display.Width), (int)((y - display.Top) * 1000L / display.Height));
    }

    /// <summary>"512,384" in the model's coordinates, or "off this display".</summary>
    public string Format(int screenX, int screenY) =>
        FromScreen(screenX, screenY) is { } p ? string.Create(CultureInfo.InvariantCulture, $"{p.X},{p.Y}") : "off this display";

    /// <summary>The centre of a screen rectangle, in the model's coordinates, or null when it's off this display.</summary>
    public string? FormatCenter(PixelRect rect) =>
        FromScreen(rect.CenterX, rect.CenterY) is { } p ? string.Create(CultureInfo.InvariantCulture, $"{p.X},{p.Y}") : null;
}
