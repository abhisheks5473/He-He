using System.Text.Json;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Actions;

public class ToolCatalogTests
{
    [Fact]
    public void Live_tools_use_gemini_schema_types_and_run_without_blocking()
    {
        var declarations = ToolCatalog.LiveDeclarations(CoordinateSpace.Grid1000);

        var click = declarations.Single(d => d.Name == "click");
        Assert.True(click.NonBlocking);
        var schema = click.Parameters!.Value;
        Assert.Equal("OBJECT", schema.GetProperty("type").GetString());
        Assert.Equal("NUMBER", schema.GetProperty("properties").GetProperty("x").GetProperty("type").GetString());
        Assert.Equal(["x", "y", "target"], schema.GetProperty("required").EnumerateArray().Select(e => e.GetString()));
        Assert.Contains("0–1000 grid", schema.GetProperty("properties").GetProperty("x").GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Equal(["left", "right", "middle"], schema.GetProperty("properties").GetProperty("button").GetProperty("enum").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public void Tools_without_parameters_have_no_required_list()
    {
        var snapshot = ToolCatalog.ForLive(CoordinateSpace.Grid1000).Single(t => t.Name == "ui_snapshot");

        var schema = snapshot.Schema(SchemaStyle.JsonSchema);

        Assert.Equal("object", schema.GetProperty("type").GetString());
        Assert.False(schema.TryGetProperty("required", out _));
    }

    [Fact]
    public void Tool_names_are_unique_and_the_turn_based_set_leaves_pointer_and_keys_to_the_toolset()
    {
        var live = ToolCatalog.ForLive(CoordinateSpace.FramePixels).Select(t => t.Name).ToList();
        var turns = ToolCatalog.ForTurns().Select(t => t.Name).ToList();

        Assert.Equal(live.Count, live.Distinct().Count());
        Assert.Contains("launch_app", turns);
        Assert.Contains("ui_invoke", turns);
        Assert.DoesNotContain("click", turns);
        Assert.DoesNotContain("type_text", turns);
        Assert.DoesNotContain("screenshot", turns);
        Assert.All(turns, t => Assert.Contains(t, live));
        Assert.Contains("pixels in the latest screen frame", ToolCatalog.ForLive(CoordinateSpace.FramePixels).Single(t => t.Name == "click").Parameters[0].Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_acting_and_looking_tool_exists_and_task_done_comes_only_with_actions()
    {
        var live = ToolCatalog.ForLive(CoordinateSpace.Grid1000).Select(t => t.Name).ToHashSet();

        Assert.All(ToolCatalog.Acting, name => Assert.Contains(name, live));
        Assert.All(ToolCatalog.Looking, name => Assert.Contains(name, live));
        Assert.Empty(ToolCatalog.Acting.Intersect(ToolCatalog.Looking));
        Assert.Contains("task_done", live);
        Assert.DoesNotContain("task_done", ToolCatalog.ForLive(CoordinateSpace.Grid1000, act: false).Select(t => t.Name));
        Assert.DoesNotContain("task_done", ToolCatalog.ForTurns().Select(t => t.Name)); // Claude's turns end when it stops calling tools
        Assert.All(ToolCatalog.ForLive(CoordinateSpace.Grid1000).Where(t => !ToolCatalog.Acting.Contains(t.Name) && !ToolCatalog.Looking.Contains(t.Name)),
            t => Assert.True(t.Name is "task_done" or "remember" or "forget" or "open_text_chat" or "hand_off" || Saraj.Core.Overlay.OverlayTools.IsOverlayTool(t.Name), t.Name));
    }

    [Fact]
    public void A_click_asks_for_its_target_label()
    {
        var click = ToolCatalog.ForLive(CoordinateSpace.Grid1000).Single(t => t.Name == "click");

        var target = Assert.Single(click.Parameters, p => p.Name == "target");
        Assert.True(target.Required); // the model leaves optional fields out; an empty string is allowed for unlabelled spots
        Assert.Equal("string", target.Type);
    }
}

public class ToolCallParserTests
{
    private static ToolCall Call(string name, string json, string? toolset = null) =>
        new("id-1", name, JsonDocument.Parse(json).RootElement.Clone(), toolset);

    private static AgentAction Parse(string name, string json, string? toolset = null) =>
        ToolCallParser.Parse(Call(name, json, toolset), Rig.Grid);

    private static string Refusal(string name, string json, string? toolset = null, CoordinateMapper? mapper = null) =>
        Assert.Throws<ToolArgumentException>(() => ToolCallParser.Parse(Call(name, json, toolset), mapper ?? Rig.Grid)).Message;

    [Fact]
    public void A_live_click_maps_the_grid_to_the_screen()
    {
        var click = Assert.IsType<ClickAction>(Parse("click", """{"x": 500, "y": 250, "button": "right", "clicks": 2, "modifiers": "shift"}"""));

        Assert.Equal(new ScreenPoint(1000, 250), click.At);
        Assert.Equal(MouseButton.Right, click.Button);
        Assert.Equal(2, click.Count);
        Assert.Equal(KeyModifiers.Shift, click.Modifiers);
        Assert.Equal("click", click.Tool);
    }

    [Fact]
    public void A_click_keeps_its_target_label_trimmed_and_drops_an_empty_or_huge_one()
    {
        Assert.Equal("Light", Assert.IsType<ClickAction>(Parse("click", """{"x": 1, "y": 1, "target": "  Light "}""")).Target);
        Assert.Null(Assert.IsType<ClickAction>(Parse("click", """{"x": 1, "y": 1, "target": "   "}""")).Target);
        Assert.Null(Assert.IsType<ClickAction>(Parse("click", """{"x": 1, "y": 1}""")).Target);
        Assert.Null(Assert.IsType<ClickAction>(Parse("click", $$"""{"x": 1, "y": 1, "target": "{{new string('a', 200)}}"}""")).Target);
    }

    [Theory]
    [InlineData("colors", "ms-settings:colors")]
    [InlineData(" MS-Settings:Personalization-Background ", "ms-settings:personalization-background")]
    [InlineData("network-wifi", "ms-settings:network-wifi")]
    public void A_settings_page_is_opened_by_its_address(string page, string uri) =>
        Assert.Equal(uri, Assert.IsType<OpenSettingsPageAction>(Parse("open_settings_page", $$"""{"page": "{{page}}"}""")).Uri);

    [Theory]
    [InlineData("colors & calc")]
    [InlineData("https://example.com")]
    [InlineData("ms-settings:colors?x=1")]
    [InlineData("..\\..\\windows")]
    public void Anything_but_a_settings_page_name_is_refused(string page) =>
        Assert.Contains("Windows Settings page", Refusal("open_settings_page", $$"""{"page": "{{page.Replace("\\", "\\\\", StringComparison.Ordinal)}}"}"""), StringComparison.Ordinal);

    [Fact]
    public void Task_done_reads_its_status_and_defaults_to_done()
    {
        Assert.Equal(TaskOutcome.Done, Assert.IsType<TaskDoneAction>(Parse("task_done", "{}")).Outcome);
        Assert.Equal(TaskOutcome.NeedUser, Assert.IsType<TaskDoneAction>(Parse("task_done", """{"status": "need_user"}""")).Outcome);
        Assert.Equal(TaskOutcome.Stuck, Assert.IsType<TaskDoneAction>(Parse("task_done", """{"status": "STUCK"}""")).Outcome);
        Assert.Contains("one of", Refusal("task_done", """{"status": "maybe"}"""), StringComparison.Ordinal);
    }

    [Fact]
    public void Numbers_sent_as_strings_are_accepted()
    {
        var click = Assert.IsType<ClickAction>(Parse("click", """{"x": "100", "y": "100"}"""));

        Assert.Equal(new ScreenPoint(200, 100), click.At);
        Assert.Equal(MouseButton.Left, click.Button);
    }

    [Fact]
    public void Live_tools_cover_the_rest_of_the_catalog()
    {
        Assert.IsType<MoveAction>(Parse("move_pointer", """{"x": 1, "y": 1}"""));
        var drag = Assert.IsType<DragAction>(Parse("drag", """{"from_x": 0, "from_y": 0, "to_x": 1000, "to_y": 1000}"""));
        Assert.Equal(new ScreenPoint(1999, 999), drag.To);
        var scroll = Assert.IsType<ScrollAction>(Parse("scroll", """{"direction": "Down", "amount": 5}"""));
        Assert.Null(scroll.At);
        Assert.Equal(ScrollDirection.Down, scroll.Direction);
        Assert.True(Assert.IsType<ZoomAction>(Parse("app_zoom", """{"direction": "in"}""")).ZoomIn);
        Assert.True(Assert.IsType<TypeTextAction>(Parse("type_text", """{"text": "hi", "press_enter": true}""")).PressEnter);
        Assert.IsType<PasteTextAction>(Parse("paste_text", """{"text": "long"}"""));
        Assert.Equal(3, Assert.IsType<KeyAction>(Parse("press_keys", """{"keys": "down", "repeat": 3}""")).Repeat);
        Assert.Equal(TimeSpan.FromSeconds(2), Assert.IsType<HoldKeyAction>(Parse("hold_keys", """{"keys": "shift", "seconds": 2}""")).Duration);
        Assert.True(Assert.IsType<WaitAction>(Parse("wait", """{"seconds": 3, "until_screen_settles": true}""")).UntilSettled);
        Assert.Equal(2, Assert.IsType<ScreenshotAction>(Parse("screenshot", """{"display": 2}""")).Display);
        Assert.Equal(PixelRect.FromEdges(200, 100, 400, 300), Assert.IsType<ScreenshotAction>(Parse("look_closer", """{"x0": 100, "y0": 100, "x1": 200, "y1": 300}""")).Region);
        Assert.Equal(2, Assert.IsType<SwitchDisplayAction>(Parse("switch_display", """{"display": 2}""")).Display);
        Assert.Equal("Notepad", Assert.IsType<LaunchAppAction>(Parse("launch_app", """{"name": "Notepad"}""")).Name);
        Assert.False(Assert.IsType<WindowsSearchAction>(Parse("windows_search", """{"query": "dark mode"}""")).OpenTopResult);
        Assert.False(Assert.IsType<SwitchDesktopAction>(Parse("switch_virtual_desktop", """{"direction": "left"}""")).ToTheRight);
        Assert.IsType<UiSnapshotAction>(Parse("ui_snapshot", "{}"));
        var invoke = Assert.IsType<UiInvokeAction>(Parse("ui_invoke", """{"id": "e4", "action": "set_value", "value": "Hello"}"""));
        Assert.Equal(UiVerb.SetValue, invoke.Verb);
        Assert.IsType<GetContextAction>(Parse("get_context", "{}"));
    }

    [Fact]
    public void Claude_members_use_screenshot_pixels_and_their_own_argument_names()
    {
        var pixels = new CoordinateMapper(Rig.Grid.Frame, CoordinateSpace.FramePixels);
        AgentAction Member(string name, string json) => ToolCallParser.Parse(Call(name, json, ToolCallParser.ComputerToolset), pixels);

        var click = Assert.IsType<ClickAction>(Member("left_click", """{"coordinate": [500, 250], "text": "ctrl"}"""));
        Assert.Equal(new ScreenPoint(1001, 501), click.At);
        Assert.Equal(KeyModifiers.Ctrl, click.Modifiers);
        Assert.Null(Assert.IsType<ClickAction>(Member("right_click", "{}")).At);
        Assert.Equal(3, Assert.IsType<ClickAction>(Member("triple_click", """{"coordinate": [1, 1]}""")).Count);
        Assert.IsType<DragAction>(Member("left_click_drag", """{"start_coordinate": [1, 1], "coordinate": [9, 9]}"""));
        Assert.True(Assert.IsType<MouseButtonAction>(Member("left_mouse_down", "{}")).Down);
        var scroll = Assert.IsType<ScrollAction>(Member("scroll", """{"scroll_direction": "up", "scroll_amount": 4, "coordinate": [10, 10]}"""));
        Assert.Equal(4, scroll.Clicks);
        Assert.Equal("", Assert.IsType<TypeTextAction>(Member("type", """{"text": ""}""")).Text);
        var key = Assert.IsType<KeyAction>(Member("key", """{"text": "Tab", "repeat": 4}"""));
        Assert.Equal(4, key.Repeat);
        Assert.Equal(TimeSpan.FromSeconds(30), Assert.IsType<WaitAction>(Member("wait", """{"duration": 120}""")).Duration);
        var zoom = Assert.IsType<ScreenshotAction>(Member("zoom", """{"region": [100, 200, 400, 350]}"""));
        Assert.Equal(PixelRect.FromEdges(201, 401, 801, 701), zoom.Region); // screen pixels under those screenshot pixels
        Assert.IsType<CursorPositionAction>(Member("cursor_position", "{}"));
        Assert.IsType<ScreenshotAction>(Member("screenshot", "{}"));
    }

    [Fact]
    public void Positions_need_a_frame_first()
    {
        var message = Assert.Throws<ToolArgumentException>(() => ToolCallParser.Parse(Call("click", """{"x": 1, "y": 1}"""), null)).Message;

        Assert.Contains("screenshot", message, StringComparison.Ordinal);
        Assert.IsType<LaunchAppAction>(ToolCallParser.Parse(Call("launch_app", """{"name": "Paint"}"""), null)); // no position, no frame needed
    }

    [Theory]
    [InlineData("click", """{"x": 1}""", "y is missing")]
    [InlineData("click", """{"x": "left", "y": 1}""", "x should be a number")]
    [InlineData("click", """{"x": 1, "y": 1, "clicks": 9}""", "clicks should be from 1 to 3")]
    [InlineData("click", """{"x": 1, "y": 1, "button": "side"}""", "button should be one of")]
    [InlineData("click", """{"x": 1, "y": 1, "modifiers": "ctrl+s"}""", "modifier keys only")]
    [InlineData("scroll", """{"direction": "down", "amount": 2, "x": 5}""", "both x and y")]
    [InlineData("press_keys", """{"keys": "hyperdrive"}""", "Unknown key")]
    [InlineData("type_text", """{"text": ""}""", "text is empty")]
    [InlineData("ui_invoke", """{"id": "e1", "action": "set_value"}""", "needs a value")]
    [InlineData("wait", """{"seconds": -1}""", "seconds should be")]
    [InlineData("teleport", "{}", "no tool called teleport")]
    public void Bad_arguments_get_a_message_the_model_can_act_on(string name, string json, string expected)
    {
        Assert.Contains(expected, Refusal(name, json), StringComparison.Ordinal);
    }

    [Fact]
    public void Bad_claude_arguments_are_explained_too()
    {
        Assert.Contains("list of 2 numbers", Refusal("left_click", """{"coordinate": [1]}""", ToolCallParser.ComputerToolset), StringComparison.Ordinal);
        Assert.Contains("doesn't support", Refusal("fly", "{}", ToolCallParser.ComputerToolset), StringComparison.Ordinal);
    }
}
