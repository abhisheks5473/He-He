using System.Globalization;
using System.Text;
using Saraj.Core.Layout;

namespace Saraj.Core.Actions;

/// <summary>A control chosen for a click by its label, and where to click it.</summary>
/// <param name="Quality">How well its name matched the label: 3 exact, 2 one starts with the other, 1 shares all words of the shorter.</param>
/// <param name="Distance">Pixels from where the model aimed to the control's edge; 0 when the aim was on it.</param>
/// <param name="ClickAt">Where to click: the aim itself when it was on the control, otherwise the control's centre.</param>
public sealed record TargetMatch(UiElement Element, int Quality, int Distance, ScreenPoint ClickAt)
{
    /// <summary>True when Saraj moved the click off the model's aim onto the control.</summary>
    public bool Moved => Distance > 0;
}

/// <summary>
/// Lands a click on the control the model named. The live model aims from a small, compressed frame, so its
/// positions are often a little off; the label it gives ("Choose your mode", "Light") is far more reliable. Among
/// the controls Windows UI Automation lists near the aim, this picks the one whose name matches the label best and is
/// closest, within a distance that grows with how well the name matches. Plain text only counts close to the aim,
/// since it's often a caption beside the control meant. No match within reach means no move.
/// </summary>
public static class TargetMatcher
{
    /// <summary>Words that describe a control's kind rather than name it ("Light option", "Save button").</summary>
    private static readonly string[] KindWords =
    [
        "drop down menu", "drop down list", "drop down", "dropdown menu", "dropdown list", "dropdown", "combo box", "combobox",
        "radio button", "toggle switch", "check box", "checkbox", "menu item", "list item", "text box", "text field",
        "button", "link", "tab", "toggle", "switch", "option", "item", "menu", "field", "icon", "entry", "box",
    ];

    /// <summary>Pixels added to a plain element's distance when ranking, so a real control up to this much further wins.</summary>
    private const int PlainPenalty = 100;

    /// <summary>Roles that only show text or group others: fine to match, but a real control wins a tie.</summary>
    private static readonly HashSet<string> PlainRoles = new(StringComparer.Ordinal) { "text", "group", "pane", "custom", "image", "window", "document" };

    /// <summary>Roles of controls you click to do something, as opposed to text, panes and groups.</summary>
    private static readonly HashSet<string> ControlRoles = new(StringComparer.Ordinal)
    {
        "button", "checkbox", "combo box", "edit", "link", "list item", "menu item", "radio button", "slider", "spinner",
        "split button", "tab", "tree item", "data item",
    };

    /// <summary>True for a role that is a control in its own right (a button, a list item), as UI Automation names it.</summary>
    public static bool IsControlRole(string? role) => role is not null && ControlRoles.Contains(role);

    /// <summary>
    /// The best control for <paramref name="label"/> near <paramref name="aim"/>, or null when none is close enough.
    /// <paramref name="display"/> sets the scale: reach is a share of its diagonal. <paramref name="aimOnControl"/>:
    /// the aim already lands on a control, so the click moves only to a match close by, never across the screen.
    /// </summary>
    public static TargetMatch? Choose(IReadOnlyList<UiElement> candidates, string label, ScreenPoint aim, PixelRect display, bool aimOnControl = false)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        var wanted = Normalize(label);
        if (wanted.Length == 0)
        {
            return null;
        }

        var bare = StripKind(wanted);
        var diagonal = Math.Sqrt(((double)display.Width * display.Width) + ((double)display.Height * display.Height));
        var matches = new List<TargetMatch>();
        foreach (var element in candidates)
        {
            var bounds = element.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0 || !display.Contains(bounds.CenterX, bounds.CenterY))
            {
                continue;
            }

            var quality = Math.Max(Quality(element.Name, wanted), bare == wanted ? 0 : Quality(element.Name, bare));
            if (quality == 0)
            {
                continue;
            }

            // Plain text is often a row's caption ("Choose your mode") beside the control the model aimed at (the
            // drop-down), so a caption only counts when the aim was close to it; real controls get the full reach.
            var distance = DistanceTo(bounds, aim);
            if (distance > Reach(IsPlain(element) || aimOnControl ? 1 : quality, diagonal))
            {
                continue;
            }

            var at = distance == 0 ? aim : new ScreenPoint(bounds.CenterX, bounds.CenterY);
            matches.Add(new TargetMatch(element, quality, distance, at));
        }

        // Plain elements count as a little further away, so a real control close by beats a group or text with the same
        // name under the aim (a drop-down list's "Dark" item, not the "Dark" group around it).
        return matches
            .OrderByDescending(m => m.Quality)
            .ThenBy(m => m.Distance + (IsPlain(m.Element) ? PlainPenalty : 0))
            .ThenBy(m => Area(m.Element))
            .FirstOrDefault();
    }

    /// <summary>How well a control's name matches a normalized label: 3, 2, 1, or 0 for no match.</summary>
    public static int Quality(string? name, string normalizedLabel)
    {
        var have = Normalize(name);
        if (have.Length == 0 || normalizedLabel.Length == 0)
        {
            return 0;
        }

        if (have == normalizedLabel)
        {
            return 3;
        }

        var (shorter, longer) = have.Length <= normalizedLabel.Length ? (have, normalizedLabel) : (normalizedLabel, have);
        if (shorter.Length >= 3 && longer.StartsWith(shorter + " ", StringComparison.Ordinal))
        {
            return 2;
        }

        var shortWords = shorter.Split(' ');
        var longWords = longer.Split(' ').ToHashSet(StringComparer.Ordinal);
        return shortWords.Any(w => w.Length >= 3) && shortWords.All(longWords.Contains) ? 1 : 0;
    }

    /// <summary>Lower case, accelerator ampersands and punctuation dropped, spaces collapsed.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "";
        }

        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormKC))
        {
            if (char.IsLetterOrDigit(c))
            {
                plain.Append(char.ToLower(c, CultureInfo.InvariantCulture));
            }
            else if (c != '&' && c != '\'' && c != '’')
            {
                plain.Append(' ');
            }
        }

        return string.Join(' ', plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The label without a trailing kind word ("light option" → "light"), or the label when that's all it is.</summary>
    public static string StripKind(string normalizedLabel)
    {
        ArgumentNullException.ThrowIfNull(normalizedLabel);
        var label = normalizedLabel.StartsWith("the ", StringComparison.Ordinal) ? normalizedLabel[4..] : normalizedLabel;
        foreach (var kind in KindWords)
        {
            if (label.EndsWith(" " + kind, StringComparison.Ordinal))
            {
                return label[..^(kind.Length + 1)];
            }
        }

        return label;
    }

    /// <summary>How far from the aim a match of this quality may be: a fifth of the display's diagonal for an exact name.</summary>
    public static double Reach(int quality, double diagonal) => quality switch
    {
        >= 3 => Math.Max(120, diagonal * 0.20),
        2 => Math.Max(80, diagonal * 0.12),
        _ => Math.Max(40, diagonal * 0.06),
    };

    /// <summary>Pixels from a point to the nearest edge of a rectangle; 0 inside it.</summary>
    public static int DistanceTo(PixelRect rect, ScreenPoint point)
    {
        var dx = Math.Max(Math.Max(rect.Left - point.X, 0), point.X - (rect.Right - 1));
        var dy = Math.Max(Math.Max(rect.Top - point.Y, 0), point.Y - (rect.Bottom - 1));
        return (int)Math.Round(Math.Sqrt(((double)dx * dx) + ((double)dy * dy)));
    }

    private static bool IsPlain(UiElement element) => PlainRoles.Contains(element.Role);

    private static long Area(UiElement element) => (long)element.Bounds.Width * element.Bounds.Height;
}
