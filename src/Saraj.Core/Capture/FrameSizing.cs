namespace Saraj.Core.Capture;

public static class FrameSizing
{
    /// <summary>Image tokens are counted in tiles of this many pixels on a side.</summary>
    public const int TokenTile = 28;

    /// <summary>
    /// The size to send a <paramref name="width"/> x <paramref name="height"/> capture at:
    /// same aspect ratio, never larger than the capture, the long side at most <paramref name="maxLongEdge"/>,
    /// and, when <paramref name="maxImageTokens"/> is given, at most that many 28-pixel tiles.
    /// </summary>
    public static (int Width, int Height) Fit(int width, int height, int maxLongEdge, int? maxImageTokens = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLongEdge);

        var scale = Math.Min(1.0, (double)maxLongEdge / Math.Max(width, height));
        var (w, h) = Scaled(width, height, scale);

        if (maxImageTokens is { } budget)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(budget);
            while (ImageTokens(w, h) > budget && (w > 1 || h > 1))
            {
                scale *= Math.Sqrt((double)budget / ImageTokens(w, h)) * 0.99;
                (w, h) = Scaled(width, height, scale);
            }
        }

        return (w, h);
    }

    /// <summary>How many 28 x 28 tiles an image of this size covers.</summary>
    public static int ImageTokens(int width, int height) =>
        (int)(Math.Ceiling(width / (double)TokenTile) * Math.Ceiling(height / (double)TokenTile));

    private static (int Width, int Height) Scaled(int width, int height, double scale) =>
        (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
}
