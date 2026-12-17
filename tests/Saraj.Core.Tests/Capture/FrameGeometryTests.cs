using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Capture;

public class FrameGeometryTests
{
    // A 2560x1600 display at 150% scaling, sent as 1280x800.
    private static readonly FrameGeometry Primary = new(new PixelRect(0, 0, 2560, 1600), 1280, 800);

    // A 1920x1080 display to the left of the primary one and higher up: negative coordinates.
    private static readonly FrameGeometry Left = new(new PixelRect(-1920, -300, 1920, 1080), 1280, 720);

    [Theory]
    [InlineData(0, 0, 1, 1)]
    [InlineData(640, 400, 1281, 801)]
    [InlineData(1279, 799, 2559, 1599)]
    public void Maps_frame_pixels_to_the_centre_of_the_screen_pixels_under_them(double fx, double fy, int x, int y) =>
        Assert.Equal((x, y), Primary.FrameToScreen(fx, fy));

    [Theory]
    [InlineData(-50, -50, 1, 1)]
    [InlineData(5000, 5000, 2559, 1599)]
    public void Clamps_points_outside_the_frame_to_its_display(double fx, double fy, int x, int y) =>
        Assert.Equal((x, y), Primary.FrameToScreen(fx, fy));

    [Fact]
    public void Works_on_a_display_with_negative_coordinates()
    {
        Assert.Equal((-1920, -300), Left.FrameToScreen(0, 0));
        Assert.Equal((-960, 240), Left.FrameToScreen(640, 360));
        Assert.Equal((-1, 779), Left.FrameToScreen(1279, 719));
    }

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(500, 500, 1280, 800)]
    [InlineData(1000, 1000, 2559, 1599)]
    public void Maps_a_0_to_1000_grid_to_screen_pixels(double nx, double ny, int x, int y) =>
        Assert.Equal((x, y), Primary.NormalizedToScreen(nx, ny));

    [Fact]
    public void Normalized_points_on_a_negative_display_stay_on_it()
    {
        var (x, y) = Left.NormalizedToScreen(1000, 0);
        Assert.Equal((-1, -300), (x, y));
    }

    [Fact]
    public void Screen_to_frame_round_trips_and_rejects_other_displays()
    {
        Assert.Equal((640, 400), Primary.ScreenToFrame(1281, 801));
        Assert.Null(Primary.ScreenToFrame(-5, 10));
        Assert.Equal((0, 0), Left.ScreenToFrame(-1920, -300));
    }

    [Fact]
    public void Every_frame_pixel_maps_back_to_itself()
    {
        for (var fx = 0; fx < 1280; fx += 37)
        {
            for (var fy = 0; fy < 720; fy += 41)
            {
                var (x, y) = Left.FrameToScreen(fx, fy);
                Assert.Equal((fx, fy), Left.ScreenToFrame(x, y));
            }
        }
    }
}
