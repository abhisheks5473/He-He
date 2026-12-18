using System.Text.Json;
using System.Text.Json.Nodes;
using Saraj.Core.Agent;

namespace Saraj.Core.Actions;

/// <summary>How a provider writes parameter schemas.</summary>
public enum SchemaStyle
{
    /// <summary>Gemini: the OpenAPI subset with upper-case type names ("OBJECT", "STRING").</summary>
    Gemini,

    /// <summary>Standard JSON Schema with lower-case type names, as the Anthropic API takes it.</summary>
    JsonSchema,
}

/// <summary>A tool Saraj offers the model, written once and rendered for each provider.</summary>
public sealed record SarajTool(string Name, string Description, IReadOnlyList<ToolParameter> Parameters)
{
    public JsonElement Schema(SchemaStyle style)
    {
        var properties = new JsonObject();
        foreach (var p in Parameters)
        {
            var property = new JsonObject
            {
                ["type"] = Type(p.Type, style),
                ["description"] = p.Description,
            };
            if (p.Choices is { Count: > 0 } choices)
            {
                property["enum"] = new JsonArray([.. choices.Select(c => (JsonNode)JsonValue.Create(c))]);
            }

            properties[p.Name] = property;
        }

        var schema = new JsonObject { ["type"] = Type("object", style), ["properties"] = properties };
        var required = Parameters.Where(p => p.Required).Select(p => (JsonNode)JsonValue.Create(p.Name)).ToArray();
        if (required.Length > 0)
        {
            schema["required"] = new JsonArray(required);
        }

        return JsonSerializer.SerializeToElement(schema);
    }

    private static string Type(string type, SchemaStyle style) => style == SchemaStyle.Gemini ? type.ToUpperInvariant() : type;
}

/// <param name="Type">"string", "integer", "number", "boolean" or "object".</param>
public sealed record ToolParameter(string Name, string Type, string Description, bool Required = true, IReadOnlyList<string>? Choices = null);

/// <summary>
/// The tools the model can call. The live provider gets all of them. The turn-based provider has Claude's own
/// computer-use toolset for pointer, keys and screenshots, plus the ones here it doesn't cover.
/// </summary>
public static class ToolCatalog
{
    /// <summary>Tools that only look or draw: offered even when Saraj may not act.</summary>
    public static readonly IReadOnlyList<string> LookAndDraw =
    [
        "screenshot", "look_closer", "ui_snapshot", "get_context", "switch_display", "remember", "forget", "open_text_chat",
        .. Overlay.OverlayTools.Names,
    ];

    /// <summary>Tools that change something on the PC: calling one starts (or continues) a task on the live provider.</summary>
    public static readonly IReadOnlySet<string> Acting = new HashSet<string>(StringComparer.Ordinal)
    {
        "click", "move_pointer", "drag", "scroll", "app_zoom", "type_text", "paste_text", "press_keys", "hold_keys",
        "launch_app", "open_settings_page", "windows_search", "switch_virtual_desktop", "ui_invoke",
    };

    /// <summary>Tools that only read the screen; they count as progress during a task but don't start one.</summary>
    public static readonly IReadOnlySet<string> Looking = new HashSet<string>(StringComparer.Ordinal)
    {
        "screenshot", "look_closer", "ui_snapshot", "get_context", "wait", "switch_display",
    };

    /// <param name="act">Whether Saraj may act; without it only the looking and drawing tools are offered.</param>
    /// <param name="handOff">Whether a coding-agent command is set up for hand_off.</param>
    public static IReadOnlyList<SarajTool> ForLive(CoordinateSpace space, bool act = true, bool handOff = false) =>
        [.. PointerAndKeys(space).Concat(Shared(space)).Concat(Overlay.OverlayTools.Catalog(space)).Concat(Assist(act && handOff))
            .Where(t => act || LookAndDraw.Contains(t.Name))];

    /// <summary>Saraj's own tools beside Claude's computer-use toolset (or, without actions, instead of it).</summary>
    public static IReadOnlyList<SarajTool> ForTurns(bool act = true, bool handOff = false) => act
        ? [.. Shared(CoordinateSpace.FramePixels), .. Overlay.OverlayTools.Catalog(CoordinateSpace.FramePixels), .. Assist(handOff)]
        : ForLive(CoordinateSpace.FramePixels, act: false);

    /// <summary>Live declarations: run without pausing the conversation, so Saraj can talk while it acts.</summary>
    public static IReadOnlyList<ToolDeclaration> LiveDeclarations(CoordinateSpace space, bool act = true, bool handOff = false) =>
        ForLive(space, act, handOff).Select(t => new ToolDeclaration(t.Name, t.Description, t.Schema(SchemaStyle.Gemini), NonBlocking: true)).ToList();

    /// <summary>Memory, the text chat and (when set up) the coding-agent hand-off.</summary>
    private static IEnumerable<SarajTool> Assist(bool handOff)
    {
        yield return new("remember", "Remember a fact or preference for future sessions. Only when the user asks you to remember something, or it's clearly a lasting preference (\"I always use dark mode\"). Never passwords, codes or card numbers.", [
            new("text", "string", "The fact, in one short sentence."),
        ]);
        yield return new("forget", "Forget something you remembered, by its id (like m3) or by words in it.", [
            new("what", "string", "The id or the words."),
        ]);
        yield return new("open_text_chat", "Open Saraj's separate text chat window, for a long written answer the user wants to read or copy, or a conversation better typed than spoken.", [
            new("topic", "string", "What to start the chat with.", Required: false),
        ]);
        if (handOff)
        {
            yield return new("hand_off", "Hand a coding task to the user's coding agent, which opens in a terminal. Only when the user asks to hand it off; they approve it first.", [
                new("task", "string", "The task, in plain words."),
            ]);
        }
    }

    private static IEnumerable<SarajTool> PointerAndKeys(CoordinateSpace space)
    {
        var where = CoordinateMapper.Explain(space);
        ToolParameter X(string name = "x", bool required = true) => new(name, "number", "Horizontal position. " + where, required);
        ToolParameter Y(string name = "y", bool required = true) => new(name, "number", "Vertical position.", required);
        var modifiers = new ToolParameter("modifiers", "string", "Modifier keys held during the action, joined with +, like \"ctrl\" or \"ctrl+shift\".", Required: false);

        yield return new("click", "Click a control on the screen. Aim x and y at its centre and give its visible label as target: Saraj uses Windows' list of controls to land exactly on the one with that label near your aim, and the result says what was clicked.", [
            X(), Y(),
            new("target", "string", "The visible label of what you're clicking, as written on screen (like \"Choose your mode\", \"Light\" or \"Save\"). An empty string only when it has no label (a blank spot, a picture)."),
            new("button", "string", "Mouse button; left if left out.", Required: false, ["left", "right", "middle"]),
            new("clicks", "integer", "1 for a click, 2 for a double click, 3 for a triple click. 1 if left out.", Required: false),
            modifiers,
        ]);
        yield return new("move_pointer", "Move the pointer without clicking, for hover menus and tooltips.", [X(), Y()]);
        yield return new("drag", "Press the left button at one point, move to another and release: for sliders, selecting text, moving items.", [
            X("from_x"), Y("from_y"), X("to_x"), Y("to_y"), modifiers,
        ]);
        yield return new("scroll", "Turn the mouse wheel over a point (or where the pointer is).", [
            new("direction", "string", "Which way the content moves into view.", Choices: ["up", "down", "left", "right"]),
            new("amount", "integer", "Wheel steps, about 3 lines each. 1 to 50."),
            X(required: false), Y(required: false), modifiers,
        ]);
        yield return new("type_text", "Type text into the focused control, key by key. For more than a few lines, use paste_text.", [
            new("text", "string", "The text. New lines press Enter."),
            new("press_enter", "boolean", "Press Enter afterwards.", Required: false),
        ]);
        yield return new("press_keys", "Press a key or a shortcut in the active app, like \"ctrl+s\", \"alt+tab\", \"enter\", \"f5\" or \"win+d\".", [
            new("keys", "string", "Modifiers first, joined with +."),
            new("repeat", "integer", "Press it this many times (1 to 100). 1 if left out.", Required: false),
        ]);
        yield return new("hold_keys", "Hold a key or shortcut down for a while, then release it.", [
            new("keys", "string", "Modifiers first, joined with +."),
            new("seconds", "number", "How long, up to 30."),
        ]);
        yield return new("wait", "Wait for an app to load or an animation to end.", [
            new("seconds", "number", "How long, up to 30."),
            new("until_screen_settles", "boolean", "Stop waiting as soon as the screen stops changing.", Required: false),
        ]);
        yield return new("screenshot", "Get a fresh frame now, instead of waiting for the next one.", [
            new("display", "integer", "Which display, 1 for the first; the one you see if left out.", Required: false),
        ]);
        yield return new("look_closer", "Get a sharp close-up of part of the screen, to read small text. A full frame follows it; keep giving positions on the full frame.", [
            X("x0"), Y("y0"), X("x1"), Y("y1"),
        ]);
        yield return new("task_done", "Call when the task the user gave you is finished, or when you must stop for them (to choose, confirm or do a step themselves), or when you can't go on. Tell them the outcome aloud too. Until you call it, Saraj reminds you to carry on after each step.", [
            new("status", "string", "done: finished. need_user: waiting for the user. stuck: you can't go on.", Choices: ["done", "need_user", "stuck"]),
        ]);
    }

    private static IEnumerable<SarajTool> Shared(CoordinateSpace space)
    {
        var where = CoordinateMapper.Explain(space);
        yield return new("app_zoom", "Zoom the content of the app under the pointer with Ctrl+wheel (Windows' stand-in for a pinch).", [
            new("direction", "string", "Zoom in or out.", Choices: ["in", "out"]),
            new("steps", "integer", "Wheel steps, 1 to 20. 1 if left out.", Required: false),
            new("x", "number", "Where to zoom, if not at the pointer. " + where, Required: false),
            new("y", "number", "Vertical position, with x.", Required: false),
        ]);
        yield return new("paste_text", "Paste text into the focused control in one go. The user's clipboard is put back afterwards and the text stays out of clipboard history.", [
            new("text", "string", "The text to paste."),
        ]);
        yield return new("launch_app", "Open an app from the Start menu by name, like \"Notepad\", \"Settings\" or \"Microsoft Edge\".", [
            new("name", "string", "The app's name; close is fine."),
        ]);
        yield return new("open_settings_page", "Open a Windows Settings page directly, the quickest way to any setting: for example colors (light or dark mode, accent colour), display, sound, bluetooth, network-wifi, defaultapps, dateandtime, windowsupdate.", [
            new("page", "string", "The page's ms-settings name, like \"colors\" or \"ms-settings:personalization-background\"."),
        ]);
        yield return new("windows_search", "Search Windows from the Start menu: apps, settings pages and files.", [
            new("query", "string", "What to search for."),
            new("open_top_result", "boolean", "Open the top result with Enter.", Required: false),
        ]);
        yield return new("switch_virtual_desktop", "Move to the next virtual desktop on the left or right.", [
            new("direction", "string", "Which way.", Choices: ["left", "right"]),
        ]);
        yield return new("switch_display", "Stream another display from now on (1 is the first). get_context lists them.", [
            new("display", "integer", "The display's number."),
        ]);
        yield return new("ui_snapshot", "List the controls in the active window (buttons, fields, menus) with their names and positions, from Windows UI Automation. More reliable than guessing from the frame when it works.", []);
        yield return new("ui_invoke", "Act on a control from the latest ui_snapshot by its id.", [
            new("id", "string", "The control's id, like \"e12\"."),
            new("action", "string", "What to do.", Choices: ["invoke", "toggle", "select", "expand", "collapse", "focus", "set_value"]),
            new("value", "string", "The new text, for set_value.", Required: false),
        ]);
        yield return new("get_context", "Find out what \"this\" refers to: the active app and window, the focused control, the selected text, the pointer and the displays.", []);
    }
}
