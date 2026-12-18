using System.Globalization;
using System.Text.Json;
using Saraj.Core.Agent;

namespace Saraj.Core.Actions;

/// <summary>A tool call Saraj can't run as given; the message tells the model what to fix.</summary>
public sealed class ToolArgumentException : Exception
{
    public ToolArgumentException()
    {
    }

    public ToolArgumentException(string message)
        : base(message)
    {
    }

    public ToolArgumentException(string message, Exception inner)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Turns tool calls from either provider into <see cref="AgentAction"/>s, checking every argument and mapping
/// positions to screen pixels through the frame the model last saw.
/// </summary>
public static class ToolCallParser
{
    /// <summary>The toolset name Claude's computer-use members carry.</summary>
    public const string ComputerToolset = "computer";

    /// <param name="mapper">Maps the model's positions to the screen; null before any frame was sent.</param>
    /// <exception cref="ToolArgumentException">The call can't be run; the message is for the model.</exception>
    public static AgentAction Parse(ToolCall call, CoordinateMapper? mapper)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Toolset != ComputerToolset && Overlay.OverlayTools.IsOverlayTool(call.Name))
        {
            return Overlay.OverlayTools.Parse(call.Name, call.Arguments, mapper) with { Tool = call.Name };
        }

        var args = new Args(call.Arguments, mapper);
        var action = call.Toolset == ComputerToolset ? ParseComputerMember(call.Name, args) : ParseSaraj(call.Name, args);
        return action with { Tool = call.Name };
    }

    private static AgentAction ParseSaraj(string name, Args a) => name switch
    {
        "click" => new ClickAction(a.Point("x", "y"), a.Button("button"), a.Int("clicks", 1, 1, 3), a.Modifiers("modifiers")) { Target = Label(a.OptionalText("target")) },
        "move_pointer" => new MoveAction(a.Point("x", "y")),
        "drag" => new DragAction(a.Point("from_x", "from_y"), a.Point("to_x", "to_y"), a.Modifiers("modifiers")),
        "scroll" => new ScrollAction(a.OptionalPoint("x", "y"), a.Direction("direction"), a.Int("amount", null, 1, 50), a.Modifiers("modifiers")),
        "app_zoom" => new ZoomAction(a.OptionalPoint("x", "y"), a.Choice("direction", "in", "out") == "in", a.Int("steps", 1, 1, 20)),
        "type_text" => new TypeTextAction(a.Text("text"), a.Bool("press_enter")),
        "paste_text" => new PasteTextAction(a.Text("text")),
        "press_keys" => new KeyAction(a.Combo("keys"), a.Int("repeat", 1, 1, 100)),
        "hold_keys" => new HoldKeyAction(a.Combo("keys"), a.Seconds("seconds")),
        "wait" => new WaitAction(a.Seconds("seconds"), a.Bool("until_screen_settles")),
        "screenshot" => new ScreenshotAction(a.OptionalInt("display", 1, 16), null),
        "look_closer" => new ScreenshotAction(null, a.Region("x0", "y0", "x1", "y1")),
        "switch_display" => new SwitchDisplayAction(a.Int("display", null, 1, 16)),
        "launch_app" => new LaunchAppAction(a.Text("name")),
        "open_settings_page" => new OpenSettingsPageAction(SettingsPage.Normalize(a.Text("page"))
            ?? throw new ToolArgumentException("page should be a Windows Settings page name like \"colors\" or \"ms-settings:display\": letters, digits and dashes only.")),
        "windows_search" => new WindowsSearchAction(a.Text("query"), a.Bool("open_top_result")),
        "switch_virtual_desktop" => new SwitchDesktopAction(a.Choice("direction", "left", "right") == "right"),
        "ui_snapshot" => new UiSnapshotAction(),
        "ui_invoke" => UiInvoke(a),
        "get_context" => new GetContextAction(),
        "remember" => new RememberAction(a.Text("text")),
        "forget" => new ForgetAction(a.Text("what")),
        "open_text_chat" => new OpenTextChatAction(a.OptionalText("topic")),
        "hand_off" => new HandOffAction(a.Text("task")),
        "task_done" => new TaskDoneAction(a.Has("status")
            ? a.Choice("status", "done", "need_user", "stuck") switch { "need_user" => TaskOutcome.NeedUser, "stuck" => TaskOutcome.Stuck, _ => TaskOutcome.Done }
            : TaskOutcome.Done),
        _ => throw new ToolArgumentException($"Saraj has no tool called {name}."),
    };

    /// <summary>A click's target label, trimmed; null when it's empty or too long to be a control's name.</summary>
    private static string? Label(string? text) => string.IsNullOrWhiteSpace(text) || text.Trim().Length > 120 ? null : text.Trim();

    /// <summary>Claude's computer-use toolset members, in screenshot pixels.</summary>
    private static AgentAction ParseComputerMember(string name, Args a) => name switch
    {
        "screenshot" => new ScreenshotAction(null, null),
        "zoom" => new ScreenshotAction(null, a.RegionArray("region")),
        "left_click" => new ClickAction(a.OptionalPointArray("coordinate"), MouseButton.Left, 1, a.Modifiers("text")),
        "right_click" => new ClickAction(a.OptionalPointArray("coordinate"), MouseButton.Right, 1, a.Modifiers("text")),
        "middle_click" => new ClickAction(a.OptionalPointArray("coordinate"), MouseButton.Middle, 1, a.Modifiers("text")),
        "double_click" => new ClickAction(a.OptionalPointArray("coordinate"), MouseButton.Left, 2, a.Modifiers("text")),
        "triple_click" => new ClickAction(a.OptionalPointArray("coordinate"), MouseButton.Left, 3, a.Modifiers("text")),
        "left_click_drag" => new DragAction(a.PointArray("start_coordinate"), a.PointArray("coordinate"), a.Modifiers("text")),
        "mouse_move" => new MoveAction(a.PointArray("coordinate")),
        "left_mouse_down" => new MouseButtonAction(MouseButton.Left, Down: true),
        "left_mouse_up" => new MouseButtonAction(MouseButton.Left, Down: false),
        "cursor_position" => new CursorPositionAction(),
        "scroll" => new ScrollAction(a.OptionalPointArray("coordinate"), a.Direction("scroll_direction"), a.Int("scroll_amount", 3, 1, 50), a.Modifiers("text")),
        "type" => new TypeTextAction(a.Text("text", allowEmpty: true), PressEnter: false),
        "key" => new KeyAction(a.Combo("text"), a.Int("repeat", 1, 1, 100)),
        "hold_key" => new HoldKeyAction(a.Combo("text"), a.Seconds("duration")),
        "wait" => new WaitAction(a.Seconds("duration"), UntilSettled: false),
        _ => throw new ToolArgumentException($"Saraj doesn't support the computer action {name}."),
    };

    private static UiInvokeAction UiInvoke(Args a)
    {
        var verb = a.Choice("action", "invoke", "toggle", "select", "expand", "collapse", "focus", "set_value") switch
        {
            "toggle" => UiVerb.Toggle,
            "select" => UiVerb.Select,
            "expand" => UiVerb.Expand,
            "collapse" => UiVerb.Collapse,
            "focus" => UiVerb.Focus,
            "set_value" => UiVerb.SetValue,
            _ => UiVerb.Invoke,
        };
        var value = a.OptionalText("value");
        if (verb == UiVerb.SetValue && value is null)
        {
            throw new ToolArgumentException("set_value needs a value.");
        }

        return new UiInvokeAction(a.Text("id"), verb, value);
    }

    /// <summary>Reads arguments with clear messages for the model when one is missing or wrong.</summary>
    private sealed class Args(JsonElement json, CoordinateMapper? mapper)
    {
        private CoordinateMapper Mapper => mapper
            ?? throw new ToolArgumentException("No screen frame has been sent yet, so positions can't be used. Call screenshot first.");

        public ScreenPoint Point(string x, string y) => Mapper.ToScreen(Number(x), Number(y));

        public ScreenPoint? OptionalPoint(string x, string y)
        {
            var hasX = Has(x);
            if (hasX != Has(y))
            {
                throw new ToolArgumentException($"Give both {x} and {y}, or neither.");
            }

            return hasX ? Point(x, y) : null;
        }

        public ScreenPoint PointArray(string name)
        {
            var values = Numbers(name, 2);
            return Mapper.ToScreen(values[0], values[1]);
        }

        public ScreenPoint? OptionalPointArray(string name) => Has(name) ? PointArray(name) : null;

        public Layout.PixelRect Region(string x0, string y0, string x1, string y1) =>
            Mapper.RegionToScreen(Number(x0), Number(y0), Number(x1), Number(y1));

        public Layout.PixelRect RegionArray(string name)
        {
            var v = Numbers(name, 4);
            return Mapper.RegionToScreen(v[0], v[1], v[2], v[3]);
        }

        public double Number(string name)
        {
            var value = Get(name) ?? throw new ToolArgumentException($"{name} is missing.");
            return value.ValueKind switch
            {
                JsonValueKind.Number => value.GetDouble(),
                JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) => d,
                _ => throw new ToolArgumentException($"{name} should be a number."),
            };
        }

        public int Int(string name, int? fallback, int min, int max)
        {
            if (!Has(name))
            {
                return fallback ?? throw new ToolArgumentException($"{name} is missing.");
            }

            var value = Number(name);
            if (double.IsNaN(value) || value < min || value > max)
            {
                throw new ToolArgumentException($"{name} should be from {min} to {max}.");
            }

            return (int)Math.Round(value);
        }

        public int? OptionalInt(string name, int min, int max) => Has(name) ? Int(name, null, min, max) : null;

        public TimeSpan Seconds(string name)
        {
            var value = Number(name);
            if (double.IsNaN(value) || value < 0 || value > 300)
            {
                throw new ToolArgumentException($"{name} should be a number of seconds from 0 to 300 (Saraj waits at most 30).");
            }

            return TimeSpan.FromSeconds(Math.Min(value, 30));
        }

        public bool Bool(string name) => Get(name) is { } value && value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase),
            _ => throw new ToolArgumentException($"{name} should be true or false."),
        };

        public string Text(string name, bool allowEmpty = false)
        {
            var text = OptionalText(name) ?? (allowEmpty && Has(name) ? "" : throw new ToolArgumentException($"{name} is missing."));
            if (!allowEmpty && text.Length == 0)
            {
                throw new ToolArgumentException($"{name} is empty.");
            }

            return text;
        }

        public string? OptionalText(string name) => Get(name) is { } value
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ValueKind == JsonValueKind.Null ? null : value.GetRawText()
            : null;

        public string Choice(string name, params string[] choices)
        {
            var text = Text(name).Trim().ToLowerInvariant();
            return choices.Contains(text) ? text : throw new ToolArgumentException($"{name} should be one of: {string.Join(", ", choices)}.");
        }

        public MouseButton Button(string name) => Has(name)
            ? Choice(name, "left", "right", "middle") switch { "right" => MouseButton.Right, "middle" => MouseButton.Middle, _ => MouseButton.Left }
            : MouseButton.Left;

        public ScrollDirection Direction(string name) => Choice(name, "up", "down", "left", "right") switch
        {
            "up" => ScrollDirection.Up,
            "left" => ScrollDirection.Left,
            "right" => ScrollDirection.Right,
            _ => ScrollDirection.Down,
        };

        public KeyModifiers Modifiers(string name) =>
            KeyCombo.ParseModifiers(OptionalText(name), out var error) ?? throw new ToolArgumentException(error ?? $"{name} isn't valid.");

        public KeyCombo Combo(string name) =>
            KeyCombo.Parse(Text(name), out var error) ?? throw new ToolArgumentException(error ?? $"{name} isn't a key.");

        private double[] Numbers(string name, int count)
        {
            var value = Get(name) ?? throw new ToolArgumentException($"{name} is missing.");
            if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count
                || value.EnumerateArray().Any(v => v.ValueKind != JsonValueKind.Number))
            {
                throw new ToolArgumentException($"{name} should be a list of {count} numbers.");
            }

            return value.EnumerateArray().Select(v => v.GetDouble()).ToArray();
        }

        public bool Has(string name) => Get(name) is { ValueKind: not JsonValueKind.Null };

        private JsonElement? Get(string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value : null;
    }
}
