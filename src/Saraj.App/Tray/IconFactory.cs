using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Saraj.App.Tray;

/// <summary>
/// Draws the Saraj mark (a saffron hexagon with an indigo pointer) at any size,
/// so the tray and window icons are sharp without shipping bitmap files.
/// </summary>
internal static partial class IconFactory
{
    private static readonly PointF[] Hexagon =
    [
        new(14f, 1f), new(25.3f, 7.5f), new(25.3f, 20.5f), new(14f, 27f), new(2.7f, 20.5f), new(2.7f, 7.5f),
    ];

    private static readonly PointF[] Pointer =
    [
        new(10f, 7f), new(10f, 20f), new(13.2f, 17f), new(15.6f, 22f), new(17.6f, 21f), new(15.2f, 16.2f), new(19.5f, 16f),
    ];

    public static Icon CreateIcon(int size)
    {
        using var bitmap = Render(size);
        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    public static BitmapSource CreateImageSource(int size)
    {
        using var icon = CreateIcon(size);
        var source = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }

    private static Bitmap Render(int size)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.Clear(Color.Transparent);

        var scale = size / 28f;
        using var saffron = new SolidBrush(SarajMenuColors.Accent);
        using var indigo = new SolidBrush(SarajMenuColors.Panel);
        g.FillPolygon(saffron, Scale(Hexagon, scale));
        g.FillPolygon(indigo, Scale(Pointer, scale));
        return bitmap;
    }

    private static PointF[] Scale(PointF[] points, float scale) =>
        points.Select(p => new PointF(p.X * scale, p.Y * scale)).ToArray();

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(IntPtr hIcon);
}
