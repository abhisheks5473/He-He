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

    public static PixelRect FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;

    public override string ToString() => $"({Left},{Top} {Width}x{Height})";
}
