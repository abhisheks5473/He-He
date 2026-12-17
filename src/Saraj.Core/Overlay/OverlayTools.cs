using System.Globalization;
using System.Text.Json;
using Saraj.Core.Actions;
using Saraj.Core.Layout;

namespace Saraj.Core.Overlay;

/// <summary>The drawing tools, offered to both providers, and how their calls become overlay actions.</summary>
public static class OverlayTools
{
    public static readonly string[] Names =
    [
        "draw_circle", "draw_box", "draw_arrow", "draw_path", "add_note", "show_text", "show_panel", "draw_diagram",
        "point_to", "restyle", "clear_drawing", "set_mode",
    ];

    private const int DefaultRadius = 36;
    private const int NoteWidth = 260;
    private const int TextWidth = 520;
    private const int PanelWidth = 380;

    public static IEnumerable<SarajTool> Catalog(CoordinateSpace space)
    {
        var where = CoordinateMapper.Explain(space);
        ToolParameter Num(string name, string description, bool required = true) => new(name, "number", description, required);
        ToolParameter Text(string name, string description, bool required = true) => new(name, "string", description, required);
        var color = Text("color", "A colour name (saffron, mint, red, green, blue, yellow, purple, white, black) or #RRGGBB. Saffron if left out.", false);
        ToolParameter[] style =
        [
            Text("text_color", "Text colour: a name or #RRGGBB.", false),
            Text("background", "Background colour: a name or #RRGGBB.", false),
            new("size", "string", "Text size.", false, ["small", "medium", "large"]),
        ];

        yield return new("point_to", "Point at something on screen with a ring and an arrow, to show the user where it is. Use it when asked \"where is…\". " + where, [
            Num("x", "Horizontal position."), Num("y", "Vertical position."), Text("label", "A short label beside it.", false),
        ]);
        yield return new("draw_circle", "Circle something on screen. " + where, [
            Num("x", "Centre, horizontal."), Num("y", "Centre, vertical."), Num("radius", "Radius in the same units as x.", false), color,
        ]);
        yield return new("draw_box", "Highlight a rectangle on screen. " + where, [
            Num("x0", "One corner, horizontal."), Num("y0", "One corner, vertical."), Num("x1", "The opposite corner, horizontal."), Num("y1", "The opposite corner, vertical."), color,
        ]);
        yield return new("draw_arrow", "Draw an arrow from one point to another. " + where, [
            Num("from_x", "Start, horizontal."), Num("from_y", "Start, vertical."), Num("to_x", "Tip, horizontal."), Num("to_y", "Tip, vertical."), color,
        ]);
        yield return new("draw_path", "Draw a freehand line through points. " + where, [
            Text("points", "Points as \"x,y x,y x,y\" (2 to 200 of them)."), color,
        ]);
        yield return new("add_note", "Stick a short note on the screen at a point. " + where, [
            Num("x", "Where the note's top-left goes, horizontal."), Num("y", "Vertical."), Text("text", "The note."), .. style,
        ]);
        yield return new("show_text", "Show text floating on screen, such as an answer, a list or a tip. Near the top centre if no position is given. " + where, [
            Text("text", "The text."), Num("x", "Top-left, horizontal.", false), Num("y", "Top-left, vertical.", false), .. style,
        ]);
        yield return new("show_panel", "Show a panel with a title and text anywhere on screen; lines starting with \"- \" become bullets. " + where, [
            Text("title", "The title."), Text("text", "The body."), Num("x", "Top-left, horizontal.", false), Num("y", "Top-left, vertical.", false),
            Num("width", "Width in the same units as x.", false), .. style,
        ]);
        yield return new("draw_diagram", "Sketch a simple diagram or flowchart: boxes with labels, linked by lines. Centred on screen if no position is given. " + where, [
            Text("steps", "Box labels separated by ; (\"Start; Check input; Done\")."),
            Text("links", "Links between boxes by number, like \"1>2, 2>3, 3>1\"; a simple chain if left out.", false),
            new("direction", "string", "Flow direction.", false, ["down", "right"]),
            Num("x", "Top-left, horizontal.", false), Num("y", "Top-left, vertical.", false), .. style,
        ]);
        yield return new("restyle", "Change a drawing's text colour, background colour, size or line colour.", [
            Text("id", "The drawing's id, like \"d3\"."), .. style, color,
        ]);
        yield return new("clear_drawing", "Remove a drawing by its id, or all of them.", [
            Text("id", "The drawing's id, like \"d3\", or \"all\"."),
        ]);
        yield return new("set_mode", "Switch between teach mode (you only point and explain; the user does the clicking) and do mode (you act). Switch when the user asks to be shown how, or asks you to do it.", [
            new("mode", "string", "Which mode.", true, ["teach", "do"]),
        ]);
    }

    public static bool IsOverlayTool(string name) => Names.Contains(name);

    /// <summary>Turns an overlay tool call into an action. Positions need the frame the model last saw.</summary>
    public static AgentAction Parse(string name, JsonElement args, CoordinateMapper? mapper)
    {
        var a = new Reader(args, mapper);
        return name switch
        {
            "point_to" => new DrawAction(new PointerItem(a.Point("x", "y"), a.OptionalText("label") is { } label ? Short(label, 60) : null)),
            "draw_circle" => new DrawAction(new CircleItem(a.Point("x", "y"), a.Radius("radius", "x", "y"), a.Color("color") ?? OverlayColor.Saffron)),
            "draw_box" => new DrawAction(new BoxItem(a.Mapper.RegionToScreen(a.Number("x0"), a.Number("y0"), a.Number("x1"), a.Number("y1")), a.Color("color") ?? OverlayColor.Saffron)),
            "draw_arrow" => new DrawAction(new ArrowItem(a.Point("from_x", "from_y"), a.Point("to_x", "to_y"), a.Color("color") ?? OverlayColor.Saffron)),
            "draw_path" => new DrawAction(new PathItem(a.Points("points"), a.Color("color") ?? OverlayColor.Saffron)),
            "add_note" => new DrawAction(Note(a)),
            "show_text" => new DrawAction(FloatingText(a)),
            "show_panel" => new DrawAction(Panel(a)),
            "draw_diagram" => new DrawAction(Diagram(a)),
            "restyle" => new RestyleAction(a.Text("id"), a.Color("text_color"), a.Color("background"), a.Size(), a.Color("color")),
            "clear_drawing" => a.Text("id").Trim() is var id && id.Equals("all", StringComparison.OrdinalIgnoreCase) ? new ClearAction(null) : new ClearAction(id),
            "set_mode" => new SetModeAction(a.Text("mode").Trim().Equals("teach", StringComparison.OrdinalIgnoreCase)),
            _ => throw new ToolArgumentException($"Saraj has no drawing tool called {name}."),
        };
    }

    private static TextItem Note(Reader a)
    {
        var text = Short(a.Text("text"), 400);
        var style = a.Style(OverlayStyle.Note);
        var (w, h) = TextMetrics.Measure(text, style.FontSize, NoteWidth);
        var at = a.Point("x", "y");
        return new TextItem(OverlayPlacement.Fit(at.X, at.Y, w, h, a.Display), text, style, IsNote: true);
    }

    private static TextItem FloatingText(Reader a)
    {
        var text = Short(a.Text("text"), 1200);
        var style = a.Style(OverlayStyle.Default);
        var (w, h) = TextMetrics.Measure(text, style.FontSize, TextWidth);
        var rect = a.OptionalPoint("x", "y") is { } at ? OverlayPlacement.Fit(at.X, at.Y, w, h, a.Display) : OverlayPlacement.TopCentre(w, h, a.Display);
        return new TextItem(rect, text, style, IsNote: false);
    }

    private static PanelItem Panel(Reader a)
    {
        var title = Short(a.Text("title"), 80);
        var body = Short(a.Text("text"), 2000);
        var style = a.Style(OverlayStyle.Default);
        var width = a.OptionalWidth("width") ?? PanelWidth;
        var (_, bodyHeight) = TextMetrics.Measure(body, style.FontSize, width);
        var height = bodyHeight + (int)(style.FontSize * 2.2);
        var rect = a.OptionalPoint("x", "y") is { } at ? OverlayPlacement.Fit(at.X, at.Y, width, height, a.Display) : OverlayPlacement.TopCentre(width, height, a.Display);
        return new PanelItem(rect, title, body, style);
    }

    private static DiagramItem Diagram(Reader a)
    {
        var labels = DiagramLayout.ParseLabels(a.Text("steps"));
        if (labels.Count == 0)
        {
            throw new ToolArgumentException("steps is empty; give box labels separated by ;.");
        }

        var links = DiagramLayout.ParseLinks(a.OptionalText("links"), out var error);
        if (error is not null)
        {
            throw new ToolArgumentException(error);
        }

        var style = a.Style(OverlayStyle.Default);
        var layout = DiagramLayout.Arrange(labels, links, a.OptionalText("direction") is { } d && d.Trim().Equals("right", StringComparison.OrdinalIgnoreCase), style.FontSize);
        const int pad = 16;
        var (w, h) = (layout.Width + (2 * pad), layout.Height + (2 * pad));
        var rect = a.OptionalPoint("x", "y") is { } at ? OverlayPlacement.Fit(at.X, at.Y, w, h, a.Display) : OverlayPlacement.Centre(w, h, a.Display);
        return new DiagramItem(rect, layout, style);
    }

    private static string Short(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    private sealed class Reader(JsonElement json, CoordinateMapper? mapper)
    {
        public CoordinateMapper Mapper => mapper
            ?? throw new ToolArgumentException("No screen frame has been sent yet, so positions can't be used. Call screenshot first.");

        public PixelRect Display => Mapper.Frame.Display;

        public ScreenPoint Point(string x, string y) => Mapper.ToScreen(Number(x), Number(y));

        public ScreenPoint? OptionalPoint(string x, string y) => Has(x) && Has(y) ? Point(x, y) : null;

        public int Radius(string name, string x, string y)
        {
            if (!Has(name))
            {
                return DefaultRadius;
            }

            var centre = Point(x, y);
            var edge = Mapper.ToScreen(Number(x) + Number(name), Number(y));
            return Math.Clamp(Math.Abs(edge.X - centre.X), 6, 600);
        }

        public int? OptionalWidth(string name)
        {
            if (!Has(name))
            {
                return null;
            }

            var origin = Mapper.ToScreen(0, 0);
            var edge = Mapper.ToScreen(Number(name), 0);
            return Math.Clamp(edge.X - origin.X, 160, Display.Width - 16);
        }

        public List<ScreenPoint> Points(string name)
        {
            var points = new List<ScreenPoint>();
            foreach (var pair in Text(name).Split([' ', ';', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = pair.Split(',');
                if (xy.Length != 2
                    || !double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var px)
                    || !double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var py))
                {
                    throw new ToolArgumentException($"points look like \"x,y x,y\"; \"{pair}\" doesn't.");
                }

                points.Add(Mapper.ToScreen(px, py));
            }

            return points.Count is >= 2 and <= 200 ? points : throw new ToolArgumentException("points needs 2 to 200 points.");
        }

        public OverlayStyle Style(OverlayStyle fallback) => new(
            Color("text_color") ?? fallback.TextColor,
            Color("background") is { } bg ? OverlayColor.WithAlpha(bg, 0.92) : fallback.Background,
            Size() ?? fallback.Size);

        public TextSize? Size() => OptionalText("size")?.Trim().ToLowerInvariant() switch
        {
            null => null,
            "small" => TextSize.Small,
            "medium" => TextSize.Medium,
            "large" => TextSize.Large,
            var other => throw new ToolArgumentException($"size should be small, medium or large, not \"{other}\"."),
        };

        public string? Color(string name) => OptionalText(name) is { } text
            ? OverlayColor.Parse(text) ?? throw new ToolArgumentException($"{name} \"{text}\" isn't a colour Saraj knows; use a name like red or #RRGGBB.")
            : null;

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

        public string Text(string name) =>
            OptionalText(name) is { Length: > 0 } text ? text : throw new ToolArgumentException($"{name} is missing.");

        public string? OptionalText(string name) =>
            Get(name) is { ValueKind: JsonValueKind.String } value && value.GetString() is { } s && s.Trim().Length > 0 ? s : null;

        private bool Has(string name) => Get(name) is { ValueKind: not JsonValueKind.Null };

        private JsonElement? Get(string name) =>
            json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out var value) ? value : null;
    }
}
