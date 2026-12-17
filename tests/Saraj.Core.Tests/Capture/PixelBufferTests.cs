using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Capture;

public class PixelBufferTests
{
    internal static byte[] Solid(int width, int height, int stride, byte r, byte g, byte b)
    {
        var buffer = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * stride) + (x * 4);
                buffer[i] = b;
                buffer[i + 1] = g;
                buffer[i + 2] = r;
                buffer[i + 3] = 0xFF;
            }
        }

        return buffer;
    }

    private static (byte R, byte G, byte B) At(byte[] buffer, int stride, int x, int y)
    {
        var i = (y * stride) + (x * 4);
        return (buffer[i + 2], buffer[i + 1], buffer[i]);
    }

    [Fact]
    public void Fill_paints_exactly_the_rectangle()
    {
        const int w = 10, h = 8, stride = 48; // padded rows
        var buffer = Solid(w, h, stride, 255, 255, 255);

        PixelBuffer.Fill(buffer, w, h, stride, new PixelRect(2, 3, 4, 2), (1, 2, 3));

        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var inside = x is >= 2 and < 6 && y is >= 3 and < 5;
                Assert.Equal(inside ? ((byte)1, (byte)2, (byte)3) : ((byte)255, (byte)255, (byte)255), At(buffer, stride, x, y));
            }
        }

        // Row padding is left alone.
        Assert.Equal(0, buffer[(3 * stride) + 44]);
    }

    [Fact]
    public void Fill_ignores_the_parts_outside_the_buffer()
    {
        var buffer = Solid(4, 4, 16, 9, 9, 9);
        PixelBuffer.Fill(buffer, 4, 4, 16, new PixelRect(-10, 2, 100, 100), (0, 0, 0));

        Assert.Equal(((byte)9, (byte)9, (byte)9), At(buffer, 16, 3, 1));
        Assert.Equal(((byte)0, (byte)0, (byte)0), At(buffer, 16, 0, 2));
        Assert.Equal(((byte)0, (byte)0, (byte)0), At(buffer, 16, 3, 3));
    }

    [Fact]
    public void Mask_uses_Saraj_indigo()
    {
        var buffer = Solid(2, 2, 8, 255, 255, 255);
        PixelBuffer.Mask(buffer, 2, 2, 8, [new PixelRect(0, 0, 1, 1)]);
        Assert.Equal(PixelBuffer.MaskColor, At(buffer, 8, 0, 0));
    }

    [Fact]
    public void Rejects_a_buffer_that_is_too_small() =>
        Assert.Throws<ArgumentException>(() => PixelBuffer.Fill(new byte[10], 4, 4, 16, new PixelRect(0, 0, 1, 1), (0, 0, 0)));
}
