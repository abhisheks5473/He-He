using Saraj.Core.Capture;

namespace Saraj.Core.Tests.Capture;

public class FrameSizingTests
{
    [Theory]
    [InlineData(2560, 1600, 1280, 1280, 800)]
    [InlineData(1920, 1080, 1280, 1280, 720)]
    [InlineData(3840, 2160, 1920, 1920, 1080)]
    [InlineData(1080, 1920, 1280, 720, 1280)]     // portrait monitor
    [InlineData(1280, 720, 1920, 1280, 720)]      // never upscales
    [InlineData(5120, 1440, 1280, 1280, 360)]     // super-wide
    public void Fits_the_long_edge_and_keeps_the_aspect_ratio(int w, int h, int maxEdge, int expectedW, int expectedH) =>
        Assert.Equal((expectedW, expectedH), FrameSizing.Fit(w, h, maxEdge));

    [Theory]
    [InlineData(1280, 800, 1334)]   // 46 x 29 tiles
    [InlineData(28, 28, 1)]
    [InlineData(29, 28, 2)]
    [InlineData(2576, 1456, 4784)]
    public void Counts_image_tiles(int w, int h, int tokens) =>
        Assert.Equal(tokens, FrameSizing.ImageTokens(w, h));

    [Theory]
    [InlineData(3840, 2160)]
    [InlineData(2560, 1600)]
    [InlineData(5120, 2880)]
    [InlineData(7680, 1080)]
    public void Respects_an_image_token_budget(int w, int h)
    {
        var (fw, fh) = FrameSizing.Fit(w, h, maxLongEdge: 2576, maxImageTokens: 4784);

        Assert.True(fw <= 2576 && fh <= 2576);
        Assert.InRange(FrameSizing.ImageTokens(fw, fh), 1, 4784);
        Assert.Equal(w / (double)h, fw / (double)fh, 1);
    }

    [Fact]
    public void Rejects_empty_sizes() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => FrameSizing.Fit(0, 100, 1280));
}
