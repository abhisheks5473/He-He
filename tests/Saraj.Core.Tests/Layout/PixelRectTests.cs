using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Layout;

public class PixelRectTests
{
    private static readonly PixelRect Box = new(0, 0, 100, 100);

    [Fact]
    public void Intersect_returns_the_overlap()
    {
        Assert.Equal(new PixelRect(50, 60, 50, 40), Box.Intersect(new PixelRect(50, 60, 200, 200)));
        Assert.Equal(new PixelRect(-10, -20, 5, 5), new PixelRect(-50, -50, 45, 35).Intersect(new PixelRect(-10, -20, 100, 100)));
    }

    [Fact]
    public void Touching_edges_do_not_intersect()
    {
        Assert.False(Box.Intersects(new PixelRect(100, 0, 10, 10)));
        Assert.True(Box.Intersect(new PixelRect(0, 100, 10, 10)).IsEmpty);
    }

    [Fact]
    public void Subtracting_a_disjoint_rect_leaves_it_whole() =>
        Assert.Equal([Box], Box.Subtract(new PixelRect(200, 200, 10, 10)));

    [Fact]
    public void Subtracting_a_covering_rect_leaves_nothing() =>
        Assert.Empty(Box.Subtract(new PixelRect(-5, -5, 200, 200)));

    [Fact]
    public void Subtracting_a_hole_in_the_middle_leaves_four_pieces_with_the_right_area()
    {
        var hole = new PixelRect(25, 25, 50, 50);
        var pieces = Box.Subtract(hole).ToList();

        Assert.Equal(4, pieces.Count);
        Assert.Equal(Box.Area - hole.Area, pieces.Sum(p => p.Area));
        Assert.All(pieces, p => Assert.False(p.Intersects(hole)));
        for (var i = 0; i < pieces.Count; i++)
        {
            for (var j = i + 1; j < pieces.Count; j++)
            {
                Assert.False(pieces[i].Intersects(pieces[j]), $"{pieces[i]} overlaps {pieces[j]}");
            }
        }
    }

    [Fact]
    public void Subtracting_a_corner_leaves_two_pieces()
    {
        var pieces = Box.Subtract(new PixelRect(60, -10, 100, 50)).ToList();

        Assert.Equal(2, pieces.Count);
        Assert.Contains(new PixelRect(0, 40, 100, 60), pieces);
        Assert.Contains(new PixelRect(0, 0, 60, 40), pieces);
    }
}
