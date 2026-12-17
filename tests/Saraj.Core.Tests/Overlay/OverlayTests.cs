using System.Text.Json;
using Saraj.Core.Actions;
using Saraj.Core.Capture;
using Saraj.Core.Layout;
using Saraj.Core.Overlay;
using Saraj.Core.Tests.Actions;

namespace Saraj.Core.Tests.Overlay;

public class OverlayStyleTests
{
    [Theory]
    [InlineData("red", "#E63946")]
    [InlineData("Saffron", "#FF9F1C")]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("1e1b3a", "#1E1B3A")]
    [InlineData("#00FF00", "#00FF00")]
    public void Colours_by_name_or_hex(string text, string expected)
    {
        Assert.Equal(expected, OverlayColor.Parse(text));
    }

    [Theory]
    [InlineData("chartreuse-ish")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("")]
    [InlineData(null)]
    public void Unknown_colours_are_null(string? text)
    {
        Assert.Null(OverlayColor.Parse(text));
    }

    [Fact]
    public void Opacity_is_added_as_alpha()
    {
        Assert.Equal("#80FF9F1C", OverlayColor.WithAlpha("#FF9F1C", 0.5));
        Assert.Equal("#FF1E1B3A", OverlayColor.WithAlpha("#1E1B3A", 2));
    }

    [Fact]
    public void Longer_text_grows_wider_then_wraps_taller()
    {
        var shortText = TextMetrics.Measure("Hi", 16, 400);
        var longer = TextMetrics.Measure("A somewhat longer line", 16, 400);
        var wrapped = TextMetrics.Measure(new string('x', 200), 16, 400);

        Assert.True(longer.Width > shortText.Width);
        Assert.Equal(shortText.Height, longer.Height);
        Assert.True(wrapped.Width <= 400);
        Assert.True(wrapped.Height > longer.Height * 2);
    }

    [Fact]
    public void Boxes_are_kept_on_their_display()
    {
        var display = new PixelRect(-1920, 0, 1920, 1080);

        var spilling = OverlayPlacement.Fit(-100, 1050, 300, 200, display);
        var centred = OverlayPlacement.Centre(400, 200, display);

        Assert.Equal(new PixelRect(-308, 872, 300, 200), spilling); // 8 px in from the right and bottom edges
        Assert.Equal(new PixelRect(-1160, 440, 400, 200), centred);
        Assert.Equal(display.Width - 16, OverlayPlacement.Fit(0, 0, 5000, 50, display).Width);
    }
}

public class DiagramLayoutTests
{
    private static void AssertNoOverlaps(DiagramLayout.Result result)
    {
        foreach (var a in result.Nodes)
        {
            foreach (var b in result.Nodes.Where(n => n.Index > a.Index))
            {
                Assert.False(a.Box.Intersects(b.Box), $"{a.Label} overlaps {b.Label}");
            }
        }
    }

    [Fact]
    public void A_chain_flows_down_one_box_per_layer()
    {
        var result = DiagramLayout.Arrange(["Start", "Check input", "Done"], null, leftToRight: false);

        Assert.Equal(2, result.Links.Count);
        Assert.True(result.Nodes[0].Box.Bottom < result.Nodes[1].Box.Top);
        Assert.True(result.Nodes[1].Box.Bottom < result.Nodes[2].Box.Top);
        AssertNoOverlaps(result);
        Assert.Equal(result.Nodes.Max(n => n.Box.Bottom), result.Height);
    }

    [Fact]
    public void Branches_sit_side_by_side_and_join_below()
    {
        var result = DiagramLayout.Arrange(["Order", "Pack", "Bill", "Ship"], [(0, 1), (0, 2), (1, 3), (2, 3)], leftToRight: false);

        var (pack, bill, ship) = (result.Nodes[1].Box, result.Nodes[2].Box, result.Nodes[3].Box);
        Assert.Equal(pack.Top, bill.Top);
        Assert.True(ship.Top > pack.Bottom);
        AssertNoOverlaps(result);
    }

    [Fact]
    public void Loops_are_drawn_without_breaking_the_layers()
    {
        var result = DiagramLayout.Arrange(["Try", "Check", "Fix"], [(0, 1), (1, 2), (2, 0)], leftToRight: false);

        Assert.Equal(3, result.Links.Count);
        Assert.True(result.Nodes[0].Box.Top < result.Nodes[1].Box.Top);
        Assert.True(result.Nodes[1].Box.Top < result.Nodes[2].Box.Top);
    }

    [Fact]
    public void Left_to_right_flows_across()
    {
        var result = DiagramLayout.Arrange(["A", "B", "C"], null, leftToRight: true);

        Assert.True(result.Nodes[0].Box.Right < result.Nodes[1].Box.Left);
        Assert.True(result.Nodes[1].Box.Right < result.Nodes[2].Box.Left);
        Assert.True(result.Width > result.Height);
    }

    [Fact]
    public void Links_start_and_end_on_box_edges()
    {
        var result = DiagramLayout.Arrange(["Top", "Bottom"], null, leftToRight: false);

        var link = Assert.Single(result.Links);
        Assert.Equal(result.Nodes[0].Box.Bottom, link.Start.Y, 3);
        Assert.Equal(result.Nodes[1].Box.Top, link.End.Y, 3);
    }

    [Fact]
    public void Labels_and_links_parse_from_text()
    {
        Assert.Equal(["Start", "Middle", "End"], DiagramLayout.ParseLabels("Start; Middle ;\nEnd;"));
        Assert.Equal([(0, 1), (1, 2), (2, 0)], DiagramLayout.ParseLinks("1>2, 2->3; 3>1", out _)!);
        Assert.Null(DiagramLayout.ParseLinks("", out var none));
        Assert.Null(none);
        Assert.Null(DiagramLayout.ParseLinks("1 to 2", out var error));
        Assert.Contains("1>2", error, StringComparison.Ordinal);
        Assert.Empty(DiagramLayout.Arrange([], null, false).Nodes);
    }
}

public class OverlayBoardTests
{
    private static readonly CircleItem Circle = new(new ScreenPoint(100, 100), 30, OverlayColor.Saffron);

    [Fact]
    public void Drawings_get_short_ids_and_can_be_removed_or_cleared()
    {
        var board = new OverlayBoard();
        var changes = 0;
        board.Changed += (_, _) => changes++;

        var first = board.Add(Circle);
        var second = board.Add(Circle with { Radius = 10 });
        Assert.Equal(("d1", "d2"), (first, second));
        Assert.True(board.Remove("d1"));
        Assert.False(board.Remove("d1"));
        Assert.Equal(1, board.Clear());

        Assert.Empty(board.Items);
        Assert.Equal(4, changes);
    }

    [Fact]
    public void The_answer_text_is_replaced_not_stacked()
    {
        var board = new OverlayBoard();
        var text = new TextItem(new PixelRect(0, 0, 10, 10), "one", OverlayStyle.Default, false) { Id = OverlayBoard.AnswerId };

        board.Add(text);
        board.Add(text with { Text = "two" });

        Assert.Equal("two", Assert.IsType<TextItem>(Assert.Single(board.Items)).Text);
    }

    [Fact]
    public void Restyling_changes_only_what_was_given()
    {
        var board = new OverlayBoard();
        var id = board.Add(new TextItem(new PixelRect(0, 0, 10, 10), "note", OverlayStyle.Note, true));
        var circle = board.Add(Circle);

        board.Restyle(new RestyleAction(id, null, "#000000", TextSize.Large, null));
        board.Restyle(new RestyleAction(circle, null, null, null, "#2EC4B6"));

        var note = Assert.IsType<TextItem>(board.Items[0]);
        Assert.Equal(OverlayStyle.Note.TextColor, note.Style.TextColor);
        Assert.Equal("#000000", note.Style.Background);
        Assert.Equal(TextSize.Large, note.Style.Size);
        Assert.Equal("#2EC4B6", Assert.IsType<CircleItem>(board.Items[1]).Color);
        Assert.False(board.Restyle(new RestyleAction("d99", null, null, null, "red")));
    }

    [Fact]
    public void The_oldest_drawings_make_way_past_the_limit()
    {
        var board = new OverlayBoard();
        for (var i = 0; i < OverlayBoard.MaxItems + 5; i++)
        {
            board.Add(Circle);
        }

        Assert.Equal(OverlayBoard.MaxItems, board.Items.Count);
        Assert.Equal("d6", board.Items[0].Id);
    }
}

public class OverlayToolTests
{
    private static AgentAction Parse(string name, string json, CoordinateMapper? mapper = null) =>
        ToolCallParser.Parse(new Saraj.Core.Agent.ToolCall("c1", name, JsonDocument.Parse(json).RootElement.Clone()), mapper ?? Rig.Grid);

    private static T Item<T>(string name, string json)
        where T : OverlayItem => Assert.IsType<T>(Assert.IsType<DrawAction>(Parse(name, json)).Item);

    [Fact]
    public void Pointing_and_circling_map_to_the_screen()
    {
        var pointer = Item<PointerItem>("point_to", """{"x": 500, "y": 500, "label": "Dark mode"}""");
        var circle = Item<CircleItem>("draw_circle", """{"x": 500, "y": 500, "radius": 50}""");

        Assert.Equal(new ScreenPoint(1000, 500), pointer.At);
        Assert.Equal("Dark mode", pointer.Label);
        Assert.Equal(100, circle.Radius); // 50 grid units of a 2000 px wide display
        Assert.Equal(OverlayColor.Saffron, circle.Color);
    }

    [Fact]
    public void Boxes_arrows_and_paths()
    {
        var box = Item<BoxItem>("draw_box", """{"x0": 100, "y0": 100, "x1": 200, "y1": 300, "color": "mint"}""");
        var arrow = Item<ArrowItem>("draw_arrow", """{"from_x": 0, "from_y": 0, "to_x": 500, "to_y": 500}""");
        var path = Item<PathItem>("draw_path", """{"points": "0,0 100,100 200,50"}""");

        Assert.Equal(PixelRect.FromEdges(200, 100, 400, 300), box.Rect);
        Assert.Equal(OverlayColor.Mint, box.Color);
        Assert.Equal(new ScreenPoint(1000, 500), arrow.To);
        Assert.Equal(3, path.Points.Count);
    }

    [Fact]
    public void Notes_near_the_edge_stay_on_screen()
    {
        var note = Item<TextItem>("add_note", """{"x": 995, "y": 995, "text": "Click here next"}""");

        Assert.True(note.IsNote);
        Assert.True(note.Rect.Right <= 2000 && note.Rect.Bottom <= 1000);
        Assert.Equal(OverlayStyle.Note, note.Style);
    }

    [Fact]
    public void Floating_text_defaults_to_the_top_centre_and_takes_a_style()
    {
        var text = Item<TextItem>("show_text", """{"text": "Your meeting moved to 3 pm", "text_color": "yellow", "background": "black", "size": "large"}""");

        Assert.False(text.IsNote);
        Assert.InRange(text.Rect.CenterX, 990, 1010);
        Assert.Equal("#FFD60A", text.Style.TextColor);
        Assert.Equal("#EB000000", text.Style.Background);
        Assert.Equal(TextSize.Large, text.Style.Size);
    }

    [Fact]
    public void Panels_and_diagrams()
    {
        var panel = Item<PanelItem>("show_panel", """{"title": "Steps", "text": "- Open Settings\n- Pick Personalisation", "x": 10, "y": 10, "width": 250}""");
        var diagram = Item<DiagramItem>("draw_diagram", """{"steps": "Plan; Build; Test", "direction": "right"}""");

        Assert.Equal(500, panel.Rect.Width); // 250 grid units of 2000 px
        Assert.Equal(3, diagram.Layout.Nodes.Count);
        Assert.True(diagram.Layout.Width > diagram.Layout.Height);
        Assert.InRange(diagram.Rect.CenterX, 990, 1010);
    }

    [Fact]
    public void Restyle_clear_and_mode()
    {
        var restyle = Assert.IsType<RestyleAction>(Parse("restyle", """{"id": "d3", "background": "white", "size": "small"}"""));
        Assert.Equal(("d3", "#FFFFFF", TextSize.Small), (restyle.Id, restyle.Background, restyle.Size));
        Assert.Null(Assert.IsType<ClearAction>(Parse("clear_drawing", """{"id": "ALL"}""")).Id);
        Assert.Equal("d2", Assert.IsType<ClearAction>(Parse("clear_drawing", """{"id": "d2"}""")).Id);
        Assert.True(Assert.IsType<SetModeAction>(Parse("set_mode", """{"mode": "teach"}""")).Teach);
        Assert.False(Assert.IsType<SetModeAction>(Parse("set_mode", """{"mode": "do"}""")).Teach);
    }

    [Theory]
    [InlineData("draw_circle", """{"x": 1, "y": 1, "color": "ultraviolet"}""", "isn't a colour")]
    [InlineData("draw_path", """{"points": "1,1"}""", "2 to 200")]
    [InlineData("draw_path", """{"points": "1;1 2;2"}""", "look like")]
    [InlineData("show_text", """{"text": "hi", "size": "huge"}""", "small, medium or large")]
    [InlineData("draw_diagram", """{"steps": "A; B", "links": "A to B"}""", "1>2")]
    [InlineData("add_note", """{"x": 1, "y": 1}""", "text is missing")]
    public void Bad_drawing_arguments_are_explained(string name, string json, string expected)
    {
        Assert.Contains(expected, Assert.Throws<ToolArgumentException>(() => Parse(name, json)).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Drawing_needs_a_frame_first()
    {
        var error = Assert.Throws<ToolArgumentException>(() => ToolCallParser.Parse(
            new Saraj.Core.Agent.ToolCall("c", "point_to", JsonDocument.Parse("""{"x": 1, "y": 1}""").RootElement.Clone()), null));

        Assert.Contains("screenshot", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Without_actions_only_looking_and_drawing_tools_are_offered()
    {
        var names = ToolCatalog.ForLive(CoordinateSpace.Grid1000, act: false).Select(t => t.Name).ToList();
        var turns = ToolCatalog.ForTurns(act: false).Select(t => t.Name).ToList();
        var full = ToolCatalog.ForLive(CoordinateSpace.Grid1000).Select(t => t.Name).ToList();

        Assert.Contains("point_to", names);
        Assert.Contains("ui_snapshot", names);
        Assert.DoesNotContain("click", names);
        Assert.DoesNotContain("type_text", names);
        Assert.DoesNotContain("launch_app", names);
        Assert.Contains("look_closer", turns);
        Assert.Contains("point_to", full);
        Assert.Equal(full.Count, full.Distinct().Count());
    }

    [Fact]
    public async Task Teach_mode_refuses_input_but_not_looking()
    {
        var log = new List<string>();
        using var executor = new ActionExecutor(new FakeInput(log), new FakeDesktop(log), new FakeTiming(), () => Rig.Instant, () => BlockList.Empty, teachMode: () => true);

        var click = await executor.RunAsync(new ClickAction(new ScreenPoint(1, 1), MouseButton.Left, 1, KeyModifiers.None), Rig.Grid, CancellationToken.None);
        var look = await executor.RunAsync(new GetContextAction(), Rig.Grid, CancellationToken.None);

        Assert.False(click.Ok);
        Assert.Contains("Teach mode", click.Message, StringComparison.Ordinal);
        Assert.True(look.Ok);
        Assert.DoesNotContain(log, l => l.StartsWith("move", StringComparison.Ordinal) || l.StartsWith("down", StringComparison.Ordinal));
    }
}
