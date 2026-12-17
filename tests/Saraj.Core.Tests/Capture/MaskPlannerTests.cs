using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Capture;

public class MaskPlannerTests
{
    private static readonly PixelRect Display = new(0, 0, 1000, 800);

    private static long Area(IEnumerable<PixelRect> rects) => rects.Sum(r => r.Area);

    [Fact]
    public void Nothing_blocked_means_nothing_masked() =>
        Assert.Empty(MaskPlanner.Plan(Display, [new(new PixelRect(0, 0, 500, 500), Blocked: false, Opaque: true)]));

    [Fact]
    public void An_uncovered_blocked_window_is_masked_whole()
    {
        var bank = new PixelRect(100, 100, 300, 200);
        Assert.Equal([bank], MaskPlanner.Plan(Display, [new(bank, Blocked: true, Opaque: true)]));
    }

    [Fact]
    public void The_part_hidden_by_an_opaque_window_above_is_not_masked()
    {
        var editor = new WindowLayer(new PixelRect(0, 0, 250, 800), Blocked: false, Opaque: true);
        var bank = new WindowLayer(new PixelRect(100, 100, 300, 200), Blocked: true, Opaque: true);

        var masks = MaskPlanner.Plan(Display, [editor, bank]);

        Assert.Equal([new PixelRect(250, 100, 150, 200)], masks);
    }

    [Fact]
    public void A_window_below_the_blocked_one_does_not_reduce_the_mask()
    {
        var bank = new WindowLayer(new PixelRect(100, 100, 300, 200), Blocked: true, Opaque: true);
        var editor = new WindowLayer(new PixelRect(0, 0, 1000, 800), Blocked: false, Opaque: true);

        Assert.Equal(300 * 200, Area(MaskPlanner.Plan(Display, [bank, editor])));
    }

    [Fact]
    public void See_through_windows_above_do_not_hide_a_blocked_window()
    {
        // Saraj's own panel (excluded from capture) or a translucent overlay on top of a blocked app.
        var overlay = new WindowLayer(new PixelRect(0, 0, 1000, 800), Blocked: false, Opaque: false);
        var bank = new WindowLayer(new PixelRect(100, 100, 300, 200), Blocked: true, Opaque: true);

        Assert.Equal(300 * 200, Area(MaskPlanner.Plan(Display, [overlay, bank])));
    }

    [Fact]
    public void A_blocked_window_fully_hidden_by_another_window_is_not_masked()
    {
        var full = new WindowLayer(new PixelRect(0, 0, 1000, 800), Blocked: false, Opaque: true);
        var bank = new WindowLayer(new PixelRect(100, 100, 300, 200), Blocked: true, Opaque: true);

        Assert.Empty(MaskPlanner.Plan(Display, [full, bank]));
    }

    [Fact]
    public void Several_windows_above_cut_several_holes()
    {
        var a = new WindowLayer(new PixelRect(0, 0, 200, 800), Blocked: false, Opaque: true);
        var b = new WindowLayer(new PixelRect(300, 0, 100, 800), Blocked: false, Opaque: true);
        var bank = new WindowLayer(new PixelRect(100, 100, 400, 100), Blocked: true, Opaque: true);

        var masks = MaskPlanner.Plan(Display, [a, b, bank]);

        // Visible: x 200-300 and x 400-500, each 100 wide and 100 tall.
        Assert.Equal(2 * 100 * 100, Area(masks));
        Assert.All(masks, m => Assert.False(m.Intersects(a.Bounds) || m.Intersects(b.Bounds)));
    }

    [Fact]
    public void Masks_are_clipped_to_the_display()
    {
        var bank = new WindowLayer(new PixelRect(900, 700, 300, 300), Blocked: true, Opaque: true);
        Assert.Equal([new PixelRect(900, 700, 100, 100)], MaskPlanner.Plan(Display, [bank]));
    }

    [Fact]
    public void Works_on_a_display_with_negative_coordinates()
    {
        var left = new PixelRect(-1920, -300, 1920, 1080);
        var bank = new WindowLayer(new PixelRect(-500, -400, 800, 300), Blocked: true, Opaque: true);

        Assert.Equal([PixelRect.FromEdges(-500, -300, 0, -100)], MaskPlanner.Plan(left, [bank]));
    }

    [Fact]
    public void A_blocked_window_hides_windows_below_it_as_well()
    {
        var top = new WindowLayer(new PixelRect(0, 0, 500, 800), Blocked: true, Opaque: false);
        var lower = new WindowLayer(new PixelRect(0, 0, 600, 800), Blocked: true, Opaque: true);

        var masks = MaskPlanner.Plan(Display, [top, lower]);

        Assert.Equal(600 * 800, Area(masks));
    }

    [Fact]
    public void Screen_masks_convert_to_frame_pixels_rounding_outwards()
    {
        var geometry = new FrameGeometry(new PixelRect(-1920, 0, 1920, 1080), 1280, 720);
        var masks = MaskPlanner.ToFrame([new PixelRect(-1919, 1, 3, 3), new PixelRect(5000, 0, 10, 10)], geometry);

        Assert.Equal([new PixelRect(0, 0, 3, 3)], masks);
    }

    [Fact]
    public void Sweep_covers_the_path_between_two_positions_plus_a_margin()
    {
        var before = new PixelRect(100, 100, 50, 40);
        var after = new PixelRect(300, 60, 50, 40);

        var swept = MaskPlanner.Sweep(before, after, margin: 4);

        Assert.Equal(PixelRect.FromEdges(96, 56, 354, 144), swept);
        Assert.Equal(MaskPlanner.Sweep(after, before, 4), swept);
        Assert.Equal(new PixelRect(98, 98, 54, 44), MaskPlanner.Sweep(before, before, 2));
    }

    [Fact]
    public void Frame_masks_drop_duplicates_and_rectangles_inside_others()
    {
        // Masks planned before and after the copy often repeat, or one sits inside the other.
        var geometry = new FrameGeometry(new PixelRect(0, 0, 1000, 1000), 1000, 1000);
        var window = new PixelRect(100, 100, 300, 200);
        var moved = new PixelRect(500, 500, 100, 100);

        var masks = MaskPlanner.ToFrame([window, window, new PixelRect(150, 150, 50, 50), moved], geometry);

        Assert.Equal([window, moved], masks);
    }
}
