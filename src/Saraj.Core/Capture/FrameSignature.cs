namespace Saraj.Core.Capture;

/// <summary>
/// A tiny fingerprint of a frame: the average brightness of each cell in a grid laid over it.
/// Two frames whose fingerprints match closely look the same, so the second one needn't be sent.
/// </summary>
public sealed class FrameSignature
{
    public const int DefaultColumns = 64;
    public const int DefaultRows = 36;

    private readonly byte[] cells;

    private FrameSignature(int columns, int rows, byte[] cells)
    {
        Columns = columns;
        Rows = rows;
        this.cells = cells;
    }

    public int Columns { get; }

    public int Rows { get; }

    public ReadOnlySpan<byte> Cells => cells;

    /// <summary>
    /// Builds the fingerprint of a BGRA buffer. Reads every second pixel in each direction, which is plenty
    /// to notice a typed character while staying fast on a 4K frame.
    /// </summary>
    public static FrameSignature Compute(
        ReadOnlySpan<byte> bgra, int width, int height, int stride, int columns = DefaultColumns, int rows = DefaultRows)
    {
        PixelBuffer.Validate(bgra.Length, width, height, stride);
        columns = Math.Min(columns, width);
        rows = Math.Min(rows, height);

        var sums = new long[columns * rows];
        var counts = new int[columns * rows];
        for (var y = 0; y < height; y += 2)
        {
            var cellRow = y * rows / height;
            var row = bgra.Slice(y * stride, width * 4);
            for (var x = 0; x < width; x += 2)
            {
                var i = x * 4;

                // Integer luma (BT.601): 0.299 R + 0.587 G + 0.114 B.
                var luma = ((77 * row[i + 2]) + (150 * row[i + 1]) + (29 * row[i])) >> 8;
                var cell = (cellRow * columns) + (x * columns / width);
                sums[cell] += luma;
                counts[cell]++;
            }
        }

        var result = new byte[columns * rows];
        for (var c = 0; c < result.Length; c++)
        {
            result[c] = counts[c] == 0 ? (byte)0 : (byte)(sums[c] / counts[c]);
        }

        return new FrameSignature(columns, rows, result);
    }

    /// <summary>How many cells differ in average brightness by at least <paramref name="threshold"/> (0–255).</summary>
    public int ChangedCells(FrameSignature other, int threshold)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.Columns != Columns || other.Rows != Rows)
        {
            return cells.Length;
        }

        var changed = 0;
        for (var c = 0; c < cells.Length; c++)
        {
            if (Math.Abs(cells[c] - other.cells[c]) >= threshold)
            {
                changed++;
            }
        }

        return changed;
    }
}

/// <summary>
/// Decides whether a captured frame is worth sending. It compares each frame with the last one sent
/// (not the last one captured), so slow changes add up and are never lost.
/// </summary>
public sealed class ChangeDetector(int threshold = ChangeDetector.DefaultThreshold)
{
    /// <summary>
    /// Brightness difference that counts as a change. Low enough that one typed character registers,
    /// high enough to ignore dithering and colour noise.
    /// </summary>
    public const int DefaultThreshold = 2;

    private FrameSignature? lastSent;
    private string? lastSentSource;

    /// <summary>True when <paramref name="frame"/> differs from the last frame sent from the same display.</summary>
    public bool HasChanged(FrameSignature frame, string source)
    {
        ArgumentNullException.ThrowIfNull(frame);
        return lastSent is null
            || lastSentSource != source
            || frame.ChangedCells(lastSent, threshold) > 0;
    }

    /// <summary>Records that <paramref name="frame"/> was sent.</summary>
    public void MarkSent(FrameSignature frame, string source)
    {
        lastSent = frame;
        lastSentSource = source;
    }

    /// <summary>Forgets the last frame, so the next one is always sent (after a pause, say).</summary>
    public void Reset()
    {
        lastSent = null;
        lastSentSource = null;
    }
}
