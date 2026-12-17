using Saraj.Core.Hotkeys;

namespace Saraj.Core.Tests.Hotkeys;

public class HotkeyConflictsTests
{
    [Theory]
    [InlineData("Ctrl+Space")]          // Chinese IME on/off
    [InlineData("Alt+Space")]           // window menu
    [InlineData("Win+Space")]           // keyboard layout
    [InlineData("Win+Shift+Space")]
    [InlineData("Win+Ctrl+Space")]
    [InlineData("Alt+Tab")]
    [InlineData("Ctrl+Shift+Esc")]      // Task Manager
    [InlineData("Ctrl+Alt+Delete")]
    [InlineData("Alt+F4")]
    [InlineData("Win+L")]               // any Win+single key
    [InlineData("Win+E")]
    [InlineData("Win+Shift+S")]         // snipping
    [InlineData("Win+Ctrl+D")]          // new virtual desktop
    [InlineData("Win+Ctrl+Right")]
    [InlineData("Win+Alt+K")]           // mute mic in calls
    [InlineData("Win+Alt+R")]           // recording
    [InlineData("Win+Shift+Left")]      // move window to other monitor
    [InlineData("Win+Ctrl+3")]          // taskbar app
    public void Flags_Windows_shortcuts_as_reserved(string text)
    {
        var conflict = HotkeyConflicts.Check(HotkeyGesture.Parse(text));
        Assert.Equal(ConflictSeverity.Reserved, conflict.Severity);
        Assert.False(string.IsNullOrWhiteSpace(conflict.Description));
    }

    [Theory]
    [InlineData("Ctrl+Shift+Space")]    // Office and code editors
    [InlineData("Ctrl+Alt+Space")]      // same as AltGr+Space on some layouts
    [InlineData("Ctrl+Alt+S")]
    [InlineData("Ctrl+C")]
    [InlineData("Alt+F")]
    public void Warns_about_app_and_layout_clashes(string text) =>
        Assert.Equal(ConflictSeverity.Warning, HotkeyConflicts.Check(HotkeyGesture.Parse(text)).Severity);

    [Theory]
    [InlineData("Win+Alt+Space")]
    [InlineData("Alt+Shift+Space")]
    [InlineData("Ctrl+Alt+Shift+F9")]
    public void Accepts_shortcuts_with_no_known_clash(string text) =>
        Assert.Equal(HotkeyConflict.None, HotkeyConflicts.Check(HotkeyGesture.Parse(text)));

    [Fact]
    public void The_default_has_no_known_clash() =>
        Assert.Equal(ConflictSeverity.None, HotkeyConflicts.Check(HotkeyGesture.Default).Severity);

    [Fact]
    public void No_alternative_is_reserved_by_Windows()
    {
        foreach (var gesture in HotkeyGesture.Alternatives)
        {
            Assert.NotEqual(ConflictSeverity.Reserved, HotkeyConflicts.Check(gesture).Severity);
        }
    }
}
