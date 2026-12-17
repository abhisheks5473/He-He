namespace Saraj.Core.Layout;

/// <summary>
/// A rectangle in physical screen pixels. On multi-monitor setups Left and Top can be negative.
/// </summary>
public readonly record struct PixelRect(int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;

    public int Bottom => Top + Height;

    public int CenterX => Left + (Width / 2);

    public int CenterY => Top + (Height / 2);

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public long Area => IsEmpty ? 0 : (long)Width * Height;

    public static PixelRect FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    public bool Intersects(PixelRect other) =>
        !IsEmpty && !other.IsEmpty
        && other.Left < Right && Left < other.Right
        && other.Top < Bottom && Top < other.Bottom;

    /// <summary>The overlap of two rectangles, or an empty rectangle when they don't overlap.</summary>
    public PixelRect Intersect(PixelRect other)
    {
        if (!Intersects(other))
        {
            return default;
        }

        return FromEdges(
            Math.Max(Left, other.Left),
            Math.Max(Top, other.Top),
            Math.Min(Right, other.Right),
            Math.Min(Bottom, other.Bottom));
    }

    /// <summary>
    /// This rectangle minus <paramref name="hole"/>: up to four non-overlapping pieces
    /// (a band above the hole, a band below it, and the parts left and right of it).
    /// </summary>
    public IEnumerable<PixelRect> Subtract(PixelRect hole)
    {
        if (IsEmpty)
        {
            yield break;
        }

        var cut = Intersect(hole);
        if (cut.IsEmpty)
        {
            yield return this;
            yield break;
        }

        if (cut.Top > Top)
        {
            yield return FromEdges(Left, Top, Right, cut.Top);
        }

        if (cut.Bottom < Bottom)
        {
            yield return FromEdges(Left, cut.Bottom, Right, Bottom);
        }

        if (cut.Left > Left)
        {
            yield return FromEdges(Left, cut.Top, cut.Left, cut.Bottom);
        }

        if (cut.Right < Right)
        {
            yield return FromEdges(cut.Right, cut.Top, Right, cut.Bottom);
        }
    }

    public PixelRect Offset(int dx, int dy) => this with { Left = Left + dx, Top = Top + dy };

    public override string ToString() => $"({Left},{Top} {Width}x{Height})";
}
