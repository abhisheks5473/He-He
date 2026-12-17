using Saraj.Core.Layout;

namespace Saraj.Core.Capture;

/// <summary>
/// Operations on a 32-bit BGRA pixel buffer, top row first. <c>stride</c> is the number of bytes per row.
/// Frames only ever live in memory; nothing here writes to disk.
/// </summary>
public static class PixelBuffer
{
    /// <summary>The colour masked areas are painted with: Saraj indigo (#1E1B3A).</summary>
    public static readonly (byte R, byte G, byte B) MaskColor = (0x1E, 0x1B, 0x3A);

    /// <summary>Paints a rectangle (in buffer pixels) with <paramref name="color"/>; parts outside the buffer are ignored.</summary>
    public static void Fill(Span<byte> bgra, int width, int height, int stride, PixelRect rect, (byte R, byte G, byte B) color)
    {
        Validate(bgra.Length, width, height, stride);
        var area = rect.Intersect(new PixelRect(0, 0, width, height));
        if (area.IsEmpty)
        {
            return;
        }

        Span<byte> pixel = [color.B, color.G, color.R, 0xFF];
        for (var y = area.Top; y < area.Bottom; y++)
        {
            var row = bgra.Slice((y * stride) + (area.Left * 4), area.Width * 4);
            for (var x = 0; x < row.Length; x += 4)
            {
                pixel.CopyTo(row.Slice(x, 4));
            }
        }
    }

    /// <summary>Paints every rectangle in Saraj indigo.</summary>
    public static void Mask(Span<byte> bgra, int width, int height, int stride, IEnumerable<PixelRect> rects)
    {
        ArgumentNullException.ThrowIfNull(rects);
        foreach (var rect in rects)
        {
            Fill(bgra, width, height, stride, rect, MaskColor);
        }
    }

    internal static void Validate(int length, int width, int height, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * 4);
        if (length < ((height - 1) * stride) + (width * 4))
        {
            throw new ArgumentException("The buffer is smaller than width, height and stride say.", nameof(length));
        }
    }
}
