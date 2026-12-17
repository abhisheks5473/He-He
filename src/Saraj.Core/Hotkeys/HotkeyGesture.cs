using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Saraj.Core.Hotkeys;

/// <summary>
/// A global shortcut such as "Win+Alt+Space": modifier keys plus exactly one other key.
/// </summary>
public sealed record HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    /// <summary>The launch shortcut Saraj uses unless the user picks another (see PLAN.md section 5).</summary>
    public static HotkeyGesture Default { get; } = new(HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x20);

    /// <summary>
    /// Shortcuts offered when the configured one can't be registered, in order of preference.
    /// </summary>
    public static IReadOnlyList<HotkeyGesture> Alternatives { get; } =
    [
        Default,
        new(HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0x20),
        new(HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x20),
        new(HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 0x20),
    ];

    public static HotkeyGesture Parse(string text) =>
        TryParse(text, out var gesture, out var error) ? gesture : throw new FormatException(error);

    /// <summary>
    /// Parses text like "Win+Alt+Space" or "ctrl + shift + k". Names are case-insensitive.
    /// </summary>
    public static bool TryParse(
        string? text,
        [NotNullWhen(true)] out HotkeyGesture? gesture,
        [NotNullWhen(false)] out string? error)
    {
        gesture = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "The shortcut is empty.";
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        int? key = null;

        foreach (var rawPart in text.Split('+'))
        {
            var part = rawPart.Trim();
            if (part.Length == 0)
            {
                error = $"\"{text}\" has an empty part. Use names like Plus or Minus for those keys.";
                return false;
            }

            var modifier = ParseModifier(part);
            if (modifier != HotkeyModifiers.None)
            {
                modifiers |= modifier;
                continue;
            }

            if (!KeyNames.TryGetVirtualKey(part, out var vk))
            {
                error = $"\"{part}\" isn't a key name Saraj knows.";
                return false;
            }

            if (key is not null)
            {
                error = "A shortcut can have only one key besides Ctrl, Alt, Shift and Win.";
                return false;
            }

            key = vk;
        }

        if (key is null)
        {
            error = "Add a key besides Ctrl, Alt, Shift and Win.";
            return false;
        }

        if ((modifiers & (HotkeyModifiers.Ctrl | HotkeyModifiers.Alt | HotkeyModifiers.Win)) == 0)
        {
            error = "Add Ctrl, Alt or Win, so the shortcut doesn't block normal typing.";
            return false;
        }

        gesture = new HotkeyGesture(modifiers, key.Value);
        error = null;
        return true;
    }

    public bool Has(HotkeyModifiers modifier) => (Modifiers & modifier) == modifier;

    /// <summary>Canonical text, modifiers in the order Win, Ctrl, Alt, Shift.</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Has(HotkeyModifiers.Win))
        {
            sb.Append("Win+");
        }

        if (Has(HotkeyModifiers.Ctrl))
        {
            sb.Append("Ctrl+");
        }

        if (Has(HotkeyModifiers.Alt))
        {
            sb.Append("Alt+");
        }

        if (Has(HotkeyModifiers.Shift))
        {
            sb.Append("Shift+");
        }

        sb.Append(KeyNames.GetName(VirtualKey));
        return sb.ToString();
    }

    private static HotkeyModifiers ParseModifier(string part) => part.ToUpperInvariant() switch
    {
        "CTRL" or "CONTROL" => HotkeyModifiers.Ctrl,
        "ALT" => HotkeyModifiers.Alt,
        "SHIFT" => HotkeyModifiers.Shift,
        "WIN" or "WINDOWS" => HotkeyModifiers.Win,
        _ => HotkeyModifiers.None,
    };
}
