using System.Globalization;
using Saraj.Core.Actions;
using Saraj.Core.Layout;

namespace Saraj.Core.Overlay;

public enum TextSize
{
    Small,
    Medium,
    Large,
}

/// <summary>Colours as "#RRGGBB" or "#AARRGGBB". Saraj's own look by default: light text on deep indigo.</summary>
public sealed record OverlayStyle(string TextColor, string Background, TextSize Size)
{
    public static OverlayStyle Default { get; } = new("#F5F3FF", "#E61E1B3A", TextSize.Medium);

    /// <summary>Sticky notes: dark text on saffron.</summary>
    public static OverlayStyle Note { get; } = new("#1E1B3A", "#F2FF9F1C", TextSize.Medium);

    public double FontSize => Size switch { TextSize.Small => 13, TextSize.Large => 22, _ => 16 };
}

/// <summary>Colour names the model may use, and hex values.</summary>
public static class OverlayColor
{
    public const string Saffron = "#FF9F1C";
    public const string Mint = "#2EC4B6";
    public const string Indigo = "#1E1B3A";

    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["saffron"] = Saffron, ["orange"] = Saffron, ["mint"] = Mint, ["teal"] = Mint, ["indigo"] = Indigo,
        ["red"] = "#E63946", ["green"] = "#2A9D58", ["blue"] = "#3A86FF", ["yellow"] = "#FFD60A", ["purple"] = "#8338EC",
        ["pink"] = "#FF5CA8", ["white"] = "#FFFFFF", ["black"] = "#000000", ["gray"] = "#8D8A9E", ["grey"] = "#8D8A9E",
        ["dark"] = Indigo, ["light"] = "#F5F3FF",
    };

    /// <summary>"#RRGGBB" for a name or a hex colour ("#abc", "#aabbcc", "aabbcc"), or null.</summary>
    public static string? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var t = text.Trim();
        if (Names.TryGetValue(t, out var named))
        {
            return named;
        }

        var hex = t.TrimStart('#');
        if (hex.Length == 3 && hex.All(char.IsAsciiHexDigit))
        {
            hex = string.Concat(hex.Select(c => new string(c, 2)));
        }

        return hex.Length == 6 && hex.All(char.IsAsciiHexDigit) ? "#" + hex.ToUpperInvariant() : null;
    }

    /// <summary>A colour with an opacity (0–1) as "#AARRGGBB".</summary>
    public static string WithAlpha(string rgb, double alpha)
    {
        ArgumentNullException.ThrowIfNull(rgb);
        var a = (int)Math.Round(Math.Clamp(alpha, 0, 1) * 255);
        return "#" + a.ToString("X2", CultureInfo.InvariantCulture) + rgb.TrimStart('#')[^6..];
    }
}

/// <summary>
/// Something Saraj draws on the screen, in physical screen pixels. <see cref="Bounds"/> places the X that closes it
/// and decides which display shows it.
/// </summary>
public abstract record OverlayItem
{
    public string Id { get; init; } = "";

    public abstract PixelRect Bounds { get; }

    /// <summary>A short description for the model and the log (never the text of notes).</summary>
    public abstract string Kind { get; }
}

public sealed record CircleItem(ScreenPoint Center, int Radius, string Color) : OverlayItem
{
    public override PixelRect Bounds => new(Center.X - Radius, Center.Y - Radius, Radius * 2, Radius * 2);

    public override string Kind => "circle";
}

/// <summary>A highlighted rectangle.</summary>
public sealed record BoxItem(PixelRect Rect, string Color) : OverlayItem
{
    public override PixelRect Bounds => Rect;

    public override string Kind => "highlight";
}

public sealed record ArrowItem(ScreenPoint From, ScreenPoint To, string Color) : OverlayItem
{
    public override PixelRect Bounds => PixelRect.FromEdges(Math.Min(From.X, To.X), Math.Min(From.Y, To.Y), Math.Max(From.X, To.X) + 1, Math.Max(From.Y, To.Y) + 1);

    public override string Kind => "arrow";
}

/// <summary>A freehand line through points.</summary>
public sealed record PathItem(IReadOnlyList<ScreenPoint> Points, string Color) : OverlayItem
{
    public override PixelRect Bounds => PixelRect.FromEdges(Points.Min(p => p.X), Points.Min(p => p.Y), Points.Max(p => p.X) + 1, Points.Max(p => p.Y) + 1);

    public override string Kind => "drawing";
}

/// <summary>Text in a box: a sticky note, floating text, or an answer.</summary>
public sealed record TextItem(PixelRect Rect, string Text, OverlayStyle Style, bool IsNote) : OverlayItem
{
    public override PixelRect Bounds => Rect;

    public override string Kind => IsNote ? "note" : "text";
}

/// <summary>A panel: a title and formatted text ("- " lines become bullets).</summary>
public sealed record PanelItem(PixelRect Rect, string Title, string Body, OverlayStyle Style) : OverlayItem
{
    public override PixelRect Bounds => Rect;

    public override string Kind => "panel";
}

public sealed record DiagramItem(PixelRect Rect, DiagramLayout.Result Layout, OverlayStyle Style) : OverlayItem
{
    public override PixelRect Bounds => Rect;

    public override string Kind => "diagram";
}

/// <summary>A ring and an arrow pointing at a control, with an optional label.</summary>
public sealed record PointerItem(ScreenPoint At, string? Label) : OverlayItem
{
    public const int Ring = 26;

    public override PixelRect Bounds => new(At.X - Ring, At.Y - Ring, Ring * 2, Ring * 2);

    public override string Kind => "pointer";
}

/// <summary>Rough text measurements for placing boxes before WPF measures them for real.</summary>
public static class TextMetrics
{
    /// <summary>Width and height in pixels of wrapped text at a font size, at most <paramref name="maxWidth"/> wide.</summary>
    public static (int Width, int Height) Measure(string text, double fontSize, int maxWidth, int padding = 12)
    {
        ArgumentNullException.ThrowIfNull(text);
        var charWidth = fontSize * 0.55;
        var lineHeight = fontSize * 1.4;
        var widest = 0.0;
        var lines = 0;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n'))
        {
            var width = Math.Max(1, line.Length) * charWidth;
            var wraps = Math.Max(1, (int)Math.Ceiling(width / (maxWidth - (2 * padding))));
            lines += wraps;
            widest = Math.Max(widest, Math.Min(width, maxWidth - (2 * padding)));
        }

        return ((int)Math.Ceiling(widest) + (2 * padding), (int)Math.Ceiling(lines * lineHeight) + (2 * padding));
    }
}
