using Saraj.Platform.Capture;

namespace Saraj.Platform.Tests;

public class JpegEncoderTests
{
    private static byte[] TwoColours(int width, int height)
    {
        // Left half orange (#FF9F1C), right half indigo (#1E1B3A).
        var bgra = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                var (r, g, b) = x < width / 2 ? (0xFF, 0x9F, 0x1C) : (0x1E, 0x1B, 0x3A);
                bgra[i] = (byte)b;
                bgra[i + 1] = (byte)g;
                bgra[i + 2] = (byte)r;
                bgra[i + 3] = 0xFF;
            }
        }

        return bgra;
    }

    [Fact]
    public async Task Encodes_a_scaled_jpeg_that_keeps_the_picture()
    {
        var jpeg = await JpegEncoder.EncodeAsync(TwoColours(400, 200), 400, 200, 200, 100, quality: 80);

        Assert.Equal([0xFF, 0xD8], jpeg[..2]);   // JPEG start-of-image marker
        var (pixels, width, height) = await TestSupport.DecodeAsync(jpeg);
        Assert.Equal((200, 100), (width, height));
        Assert.True(TestSupport.Near(TestSupport.PixelAt(pixels, width, 40, 50), (0xFF, 0x9F, 0x1C)));
        Assert.True(TestSupport.Near(TestSupport.PixelAt(pixels, width, 160, 50), (0x1E, 0x1B, 0x3A)));
    }

    [Fact]
    public async Task Lower_quality_gives_a_smaller_file()
    {
        var noisy = new byte[640 * 360 * 4];
        new Random(7).NextBytes(noisy);

        var high = await JpegEncoder.EncodeAsync(noisy, 640, 360, 640, 360, quality: 95);
        var low = await JpegEncoder.EncodeAsync(noisy, 640, 360, 640, 360, quality: 40);

        Assert.True(low.Length < high.Length, $"quality 40: {low.Length} bytes, quality 95: {high.Length} bytes");
    }
}
