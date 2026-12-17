using Saraj.Core.Hotkeys;

namespace Saraj.Core.Tests.Hotkeys;

public class HotkeyGestureTests
{
    [Fact]
    public void Default_is_Win_Alt_Space()
    {
        Assert.Equal("Win+Alt+Space", HotkeyGesture.Default.ToString());
        Assert.Equal(HotkeyModifiers.Win | HotkeyModifiers.Alt, HotkeyGesture.Default.Modifiers);
        Assert.Equal(0x20, HotkeyGesture.Default.VirtualKey);
    }

    [Theory]
    [InlineData("Win+Alt+Space", HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x20)]
    [InlineData("alt + win + space", HotkeyModifiers.Win | HotkeyModifiers.Alt, 0x20)]
    [InlineData("Control+Shift+K", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, 'K')]
    [InlineData("Ctrl+Alt+F12", HotkeyModifiers.Ctrl | HotkeyModifiers.Alt, 0x7B)]
    [InlineData("Windows+Ctrl+Left", HotkeyModifiers.Win | HotkeyModifiers.Ctrl, 0x25)]
    [InlineData("Alt+Shift+Plus", HotkeyModifiers.Alt | HotkeyModifiers.Shift, 0xBB)]
    [InlineData("Ctrl+7", HotkeyModifiers.Ctrl, '7')]
    [InlineData("Ctrl+Escape", HotkeyModifiers.Ctrl, 0x1B)]
    public void Parses_valid_shortcuts(string text, HotkeyModifiers modifiers, int virtualKey)
    {
        Assert.True(HotkeyGesture.TryParse(text, out var gesture, out var error), error);
        Assert.Equal(new HotkeyGesture(modifiers, virtualKey), gesture);
    }

    [Theory]
    [InlineData("alt+win+space", "Win+Alt+Space")]
    [InlineData("shift+ctrl+k", "Ctrl+Shift+K")]
    [InlineData("SHIFT+ALT+CTRL+WIN+F5", "Win+Ctrl+Alt+Shift+F5")]
    [InlineData("ctrl+return", "Ctrl+Enter")]
    public void Formats_in_canonical_order(string text, string expected) =>
        Assert.Equal(expected, HotkeyGesture.Parse(text).ToString());

    [Fact]
    public void Every_alternative_round_trips_through_text()
    {
        foreach (var gesture in HotkeyGesture.Alternatives)
        {
            Assert.Equal(gesture, HotkeyGesture.Parse(gesture.ToString()));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Space")]
    [InlineData("Shift+K")]
    [InlineData("Ctrl+K+L")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Ctrl++")]
    [InlineData("Ctrl+")]
    public void Rejects_invalid_shortcuts(string? text)
    {
        Assert.False(HotkeyGesture.TryParse(text, out var gesture, out var error));
        Assert.Null(gesture);
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Parse_throws_with_a_readable_message()
    {
        var ex = Assert.Throws<FormatException>(() => HotkeyGesture.Parse("Shift+K"));
        Assert.Contains("Ctrl, Alt or Win", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Alternatives_start_with_the_default_and_have_no_duplicates()
    {
        Assert.Equal(HotkeyGesture.Default, HotkeyGesture.Alternatives[0]);
        Assert.Equal(HotkeyGesture.Alternatives.Count, HotkeyGesture.Alternatives.Distinct().Count());
    }
}
