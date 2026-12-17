using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Layout;

public class PanelSnapTests
{
    // 1920x1080 display with a 48 px taskbar at the bottom.
    private static readonly PixelRect Primary = new(0, 0, 1920, 1032);

    // A second display to the left of the primary one, so its coordinates are negative.
    private static readonly PixelRect LeftDisplay = new(-2560, -200, 2560, 1400);

    [Theory]
    [InlineData(0, PanelSlot.TopLeft)]
    [InlineData(639, PanelSlot.TopLeft)]
    [InlineData(640, PanelSlot.TopCenter)]
    [InlineData(960, PanelSlot.TopCenter)]
    [InlineData(1280, PanelSlot.TopCenter)]
    [InlineData(1281, PanelSlot.TopRight)]
    [InlineData(1919, PanelSlot.TopRight)]
    public void Picks_the_slot_by_thirds_of_the_work_area(int centerX, PanelSlot expected) =>
        Assert.Equal(expected, PanelSnap.NearestSlot(Primary, centerX));

    [Fact]
    public void Drops_outside_the_work_area_snap_to_the_nearest_end()
    {
        Assert.Equal(PanelSlot.TopLeft, PanelSnap.NearestSlot(Primary, -300));
        Assert.Equal(PanelSlot.TopRight, PanelSnap.NearestSlot(Primary, 2500));
    }

    [Theory]
    [InlineData(-2500, PanelSlot.TopLeft)]
    [InlineData(-1280, PanelSlot.TopCenter)]
    [InlineData(-10, PanelSlot.TopRight)]
    public void Works_with_negative_coordinates(int centerX, PanelSlot expected) =>
        Assert.Equal(expected, PanelSnap.NearestSlot(LeftDisplay, centerX));

    [Theory]
    [InlineData(PanelSlot.TopLeft, 8, 8)]
    [InlineData(PanelSlot.TopCenter, 660, 8)]
    [InlineData(PanelSlot.TopRight, 1312, 8)]
    public void Places_the_panel_in_each_slot(PanelSlot slot, int x, int y) =>
        Assert.Equal((x, y), PanelSnap.PositionFor(slot, Primary, panelWidth: 600, panelHeight: 90, margin: 8));

    [Fact]
    public void Places_the_panel_on_a_display_with_negative_coordinates()
    {
        Assert.Equal((-2552, -192), PanelSnap.PositionFor(PanelSlot.TopLeft, LeftDisplay, 600, 90, 8));
        Assert.Equal((-1580, -192), PanelSnap.PositionFor(PanelSlot.TopCenter, LeftDisplay, 600, 90, 8));
        Assert.Equal((-608, -192), PanelSnap.PositionFor(PanelSlot.TopRight, LeftDisplay, 600, 90, 8));
    }

    [Theory]
    [InlineData(PanelSlot.TopLeft)]
    [InlineData(PanelSlot.TopCenter)]
    [InlineData(PanelSlot.TopRight)]
    public void A_panel_wider_than_the_display_is_pinned_to_its_left_edge(PanelSlot slot)
    {
        var small = new PixelRect(100, 50, 500, 400);
        Assert.Equal((100, 50), PanelSnap.PositionFor(slot, small, panelWidth: 800, panelHeight: 900, margin: 8));
    }

    [Fact]
    public void Panel_stays_inside_the_work_area()
    {
        foreach (var slot in Enum.GetValues<PanelSlot>())
        {
            var (x, y) = PanelSnap.PositionFor(slot, Primary, 600, 90, 8);
            Assert.InRange(x, Primary.Left, Primary.Right - 600);
            Assert.InRange(y, Primary.Top, Primary.Bottom - 90);
        }
    }

    [Fact]
    public void Rejects_negative_sizes() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PanelSnap.PositionFor(PanelSlot.TopLeft, Primary, -1, 10, 0));
}
