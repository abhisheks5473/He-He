using Saraj.Core.Layout;

namespace Saraj.Core.Capture;

/// <summary>
/// How a sent frame lines up with the screen: which display it shows (in physical screen pixels)
/// and the size it was scaled to. Converts the model's coordinates back to screen pixels.
/// </summary>
public sealed record FrameGeometry(PixelRect Display, int FrameWidth, int FrameHeight)
{
    public double ScaleX => Display.Width / (double)FrameWidth;

    public double ScaleY => Display.Height / (double)FrameHeight;

    /// <summary>
    /// A point in frame pixels to the screen pixel under its centre. Points outside the frame are
    /// clamped to the display's edge, so a slightly-off coordinate never lands on another monitor.
    /// </summary>
    public (int X, int Y) FrameToScreen(double frameX, double frameY)
    {
        var x = Display.Left + (int)Math.Floor((Math.Clamp(frameX, 0, FrameWidth - 1) + 0.5) * ScaleX);
        var y = Display.Top + (int)Math.Floor((Math.Clamp(frameY, 0, FrameHeight - 1) + 0.5) * ScaleY);
        return (Math.Min(x, Display.Right - 1), Math.Min(y, Display.Bottom - 1));
    }

    /// <summary>A point on a 0–1000 grid over the frame (0,0 top-left; 1000,1000 bottom-right) to screen pixels.</summary>
    public (int X, int Y) NormalizedToScreen(double x1000, double y1000)
    {
        var x = Display.Left + (int)Math.Floor(Math.Clamp(x1000, 0, 1000) / 1000.0 * Display.Width);
        var y = Display.Top + (int)Math.Floor(Math.Clamp(y1000, 0, 1000) / 1000.0 * Display.Height);
        return (Math.Min(x, Display.Right - 1), Math.Min(y, Display.Bottom - 1));
    }

    /// <summary>A screen pixel to frame pixels, or null when it's on another display.</summary>
    public (int X, int Y)? ScreenToFrame(int screenX, int screenY)
    {
        if (!Display.Contains(screenX, screenY))
        {
            return null;
        }

        return ((int)((screenX - Display.Left) / ScaleX), (int)((screenY - Display.Top) / ScaleY));
    }
}
