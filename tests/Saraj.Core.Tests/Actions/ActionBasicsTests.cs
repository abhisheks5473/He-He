using Saraj.Core.Actions;
using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Actions;

public class KeyComboTests
{
    [Theory]
    [InlineData("ctrl+s", KeyModifiers.Ctrl, 'S')]
    [InlineData("Ctrl+Shift+T", KeyModifiers.Ctrl | KeyModifiers.Shift, 'T')]
    [InlineData("alt+Tab", KeyModifiers.Alt, VirtualKeys.Tab)]
    [InlineData("Return", KeyModifiers.None, VirtualKeys.Return)]
    [InlineData("enter", KeyModifiers.None, VirtualKeys.Return)]
    [InlineData("Page_Down", KeyModifiers.None, VirtualKeys.PageDown)]
    [InlineData("pgup", KeyModifiers.None, VirtualKeys.PageUp)]
    [InlineData("super+d", KeyModifiers.Win, 'D')]
    [InlineData("cmd+r", KeyModifiers.Win, 'R')]
    [InlineData("F5", KeyModifiers.None, VirtualKeys.F1 + 4)]
    [InlineData("alt+F4", KeyModifiers.Alt, VirtualKeys.F1 + 3)]
    [InlineData("ctrl+1", KeyModifiers.Ctrl, '1')]
    [InlineData("BackSpace", KeyModifiers.None, VirtualKeys.Back)]
    [InlineData("arrow_left", KeyModifiers.None, VirtualKeys.Left)]
    public void Common_shortcuts_parse_to_virtual_keys(string text, KeyModifiers modifiers, int vk)
    {
        var combo = KeyCombo.Parse(text, out var error);

        Assert.Null(error);
        Assert.Equal(modifiers, combo!.Modifiers);
        Assert.Equal((ushort)vk, combo.VirtualKey);
        Assert.Null(combo.Character);
    }

    [Theory]
    [InlineData("ctrl++", KeyModifiers.Ctrl, '+')]
    [InlineData("ctrl+plus", KeyModifiers.Ctrl, '+')]
    [InlineData("ctrl+/", KeyModifiers.Ctrl, '/')]
    [InlineData("shift+slash", KeyModifiers.Shift, '/')]
    [InlineData("+", KeyModifiers.None, '+')]
    [InlineData("ctrl+minus", KeyModifiers.Ctrl, '-')]
    public void Punctuation_keys_are_left_to_the_keyboard_layout(string text, KeyModifiers modifiers, char character)
    {
        var combo = KeyCombo.Parse(text, out _);

        Assert.Equal(modifiers, combo!.Modifiers);
        Assert.Equal(character, combo.Character);
        Assert.Null(combo.VirtualKey);
    }

    [Theory]
    [InlineData("win", KeyModifiers.Win)]
    [InlineData("shift", KeyModifiers.Shift)]
    [InlineData("ctrl+shift", KeyModifiers.Ctrl | KeyModifiers.Shift)]
    public void Modifiers_alone_have_no_key(string text, KeyModifiers modifiers)
    {
        var combo = KeyCombo.Parse(text, out _);

        Assert.Equal(modifiers, combo!.Modifiers);
        Assert.False(combo.HasKey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("hyperdrive")]
    [InlineData("s+ctrl")]
    [InlineData("ctrl+banana")]
    [InlineData("F25")]
    public void Nonsense_is_refused_with_a_reason(string text)
    {
        Assert.Null(KeyCombo.Parse(text, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Modifier_lists_for_clicks_reject_real_keys()
    {
        Assert.Equal(KeyModifiers.None, KeyCombo.ParseModifiers(null, out _));
        Assert.Equal(KeyModifiers.Ctrl | KeyModifiers.Alt, KeyCombo.ParseModifiers("ctrl+alt", out _));
        Assert.Null(KeyCombo.ParseModifiers("ctrl+s", out var error));
        Assert.Contains("modifier keys only", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("SHIFT+CTRL+t", "ctrl+shift+T")]
    [InlineData("alt+f4", "alt+F4")]
    [InlineData("ctrl++", "ctrl++")]
    [InlineData("win", "win")]
    [InlineData("escape", "esc")]
    public void Combos_print_in_a_canonical_form(string text, string expected)
    {
        var printed = KeyCombo.Parse(text, out _)!.ToString();

        Assert.Equal(expected, printed);
    }
}

public class PointerPathTests
{
    [Fact]
    public void A_path_ends_exactly_on_the_target_and_never_goes_backwards()
    {
        var path = PointerPath.Plan(new ScreenPoint(-500, 900), new ScreenPoint(700, 100), 30);

        Assert.Equal(new ScreenPoint(700, 100), path[^1]);
        Assert.InRange(path.Count, 20, 30);
        for (var i = 1; i < path.Count; i++)
        {
            Assert.True(path[i].X >= path[i - 1].X);
            Assert.True(path[i].Y <= path[i - 1].Y);
        }
    }

    [Fact]
    public void Paths_ease_in_and_out()
    {
        var path = PointerPath.Plan(new ScreenPoint(0, 0), new ScreenPoint(1000, 0), 20);

        var firstStep = path[1].X - path[0].X;
        var middleStep = path[10].X - path[9].X;
        var lastStep = path[^1].X - path[^2].X;
        Assert.True(middleStep > firstStep * 3, $"{firstStep} {middleStep}");
        Assert.True(middleStep > lastStep * 3, $"{lastStep} {middleStep}");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void No_steps_is_a_single_jump(int steps)
    {
        Assert.Equal([new ScreenPoint(3, 4)], PointerPath.Plan(new ScreenPoint(0, 0), new ScreenPoint(3, 4), steps));
    }

    [Fact]
    public void Speed_settings_get_slower_from_fast_to_deliberate()
    {
        Assert.True(SpeedProfile.Fast.PointerTravel < SpeedProfile.Balanced.PointerTravel);
        Assert.True(SpeedProfile.Balanced.PointerTravel < SpeedProfile.Deliberate.PointerTravel);
        Assert.True(SpeedProfile.Fast.KeyInterval < SpeedProfile.Balanced.KeyInterval);
        Assert.True(SpeedProfile.Balanced.KeyInterval < SpeedProfile.Deliberate.KeyInterval);
        Assert.Same(SpeedProfile.Balanced, SpeedProfile.For((ActionSpeed)42));
        Assert.True(SpeedProfile.Deliberate.DoubleClickGap < TimeSpan.FromMilliseconds(200)); // inside Windows' 500 ms default
    }
}

public class CoordinateMapperTests
{
    /// <summary>A 1920×1080 display to the left of the main one, sent as a 1280×720 frame.</summary>
    private static readonly FrameGeometry LeftDisplay = new(new PixelRect(-1920, 0, 1920, 1080), 1280, 720);

    [Fact]
    public void The_grid_covers_the_display_from_corner_to_corner()
    {
        var map = new CoordinateMapper(LeftDisplay, CoordinateSpace.Grid1000);

        Assert.Equal(new ScreenPoint(-1920, 0), map.ToScreen(0, 0));
        Assert.Equal(new ScreenPoint(-960, 540), map.ToScreen(500, 500));
        Assert.Equal(new ScreenPoint(-1, 1079), map.ToScreen(1000, 1000));
    }

    [Fact]
    public void Frame_pixels_scale_up_to_screen_pixels()
    {
        var map = new CoordinateMapper(LeftDisplay, CoordinateSpace.FramePixels);

        Assert.Equal(new ScreenPoint(-1920, 0), map.ToScreen(0, 0)); // under the centre of frame pixel 0,0
        Assert.Equal(new ScreenPoint(-960, 540), map.ToScreen(640, 360));
    }

    [Theory]
    [InlineData(CoordinateSpace.Grid1000, -50, 2000)]
    [InlineData(CoordinateSpace.FramePixels, 99999, -3)]
    public void Points_off_the_frame_stay_on_its_display(CoordinateSpace space, double x, double y)
    {
        var point = new CoordinateMapper(LeftDisplay, space).ToScreen(x, y);

        Assert.True(LeftDisplay.Display.Contains(point.X, point.Y), point.ToString());
    }

    [Theory]
    [InlineData(CoordinateSpace.Grid1000)]
    [InlineData(CoordinateSpace.FramePixels)]
    public void Screen_points_map_back_close_to_where_they_came_from(CoordinateSpace space)
    {
        var map = new CoordinateMapper(LeftDisplay, space);
        var screen = map.ToScreen(321, 123);

        var back = map.FromScreen(screen.X, screen.Y)!.Value;

        Assert.InRange(back.X, 320, 322);
        Assert.InRange(back.Y, 122, 124);
        Assert.Null(map.FromScreen(10, 10)); // on the main display, not this one
        Assert.Equal("off this display", map.Format(10, 10));
    }

    [Fact]
    public void Regions_are_ordered_clamped_and_never_tiny()
    {
        var map = new CoordinateMapper(LeftDisplay, CoordinateSpace.Grid1000);

        var region = map.RegionToScreen(600, 600, 400, 400);
        var tiny = map.RegionToScreen(999, 999, 1000, 1000);

        Assert.Equal(PixelRect.FromEdges(-1152, 432, -768, 648), region);
        Assert.True(tiny.Width >= 8 && tiny.Height >= 8);
        Assert.True(tiny.Right <= LeftDisplay.Display.Right && tiny.Bottom <= LeftDisplay.Display.Bottom);
    }
}

public class AppMatcherTests
{
    private static readonly string[] Apps = ["Notepad", "Notepad++", "Microsoft Edge", "Settings", "Sound Settings", "Calculator", "Word", "WordPad", "Paint", "Snipping Tool", "File Explorer"];

    [Theory]
    [InlineData("notepad", "Notepad")]
    [InlineData("Notepad++", "Notepad++")]
    [InlineData("edge", "Microsoft Edge")]
    [InlineData("settings", "Settings")]
    [InlineData("word", "Word")]
    [InlineData("calculater", "Calculator")]
    [InlineData("snipping", "Snipping Tool")]
    [InlineData("explorer", "File Explorer")]
    [InlineData("open the paint app", "Paint")]
    public void The_name_the_model_meant_is_found(string query, string expected)
    {
        Assert.Equal(expected, AppMatcher.Find(query, Apps, out _));
    }

    [Fact]
    public void Unknown_apps_match_nothing()
    {
        Assert.Null(AppMatcher.Find("Photoshop", Apps, out var suggestions));
        Assert.Empty(suggestions);
        Assert.Null(AppMatcher.Find("", Apps, out _));
    }

    [Fact]
    public void Suggestions_list_the_closest_names()
    {
        AppMatcher.Find("note", Apps, out var suggestions);

        Assert.Equal(["Notepad", "Notepad++"], suggestions.Take(2));
    }
}

public class TargetGuardTests
{
    private static readonly TargetInfo Notepad = new(@"C:\Windows\notepad.exe", "notes.txt - Notepad", false, false, false);

    [Fact]
    public void Ordinary_windows_pass()
    {
        Assert.Null(TargetGuard.Check(Notepad, BlockList.Empty, typing: true));
    }

    [Fact]
    public void Each_refusal_explains_itself()
    {
        var admin = TargetGuard.Check(Notepad with { Elevated = true }, BlockList.Empty, typing: false);
        var hidden = TargetGuard.Check(Notepad, new BlockList(["notepad.exe"], []), typing: false);
        var hiddenByTitle = TargetGuard.Check(Notepad, new BlockList([], ["notes.txt"]), typing: false);
        var saraj = TargetGuard.Check(Notepad with { IsSaraj = true }, BlockList.Empty, typing: false);
        var password = TargetGuard.Check(Notepad with { PasswordField = true }, BlockList.Empty, typing: true);

        Assert.Contains("administrator", admin!.Message, StringComparison.Ordinal);
        Assert.Contains("notepad", admin.Notice, StringComparison.Ordinal);
        Assert.Contains("hidden", hidden!.Message, StringComparison.Ordinal);
        Assert.NotNull(hiddenByTitle);
        Assert.Contains("panel", saraj!.Message, StringComparison.Ordinal);
        Assert.Null(saraj.Notice);
        Assert.Contains("password", password!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_password_field_only_blocks_typing()
    {
        Assert.Null(TargetGuard.Check(Notepad with { PasswordField = true }, BlockList.Empty, typing: false));
    }

    [Theory]
    [InlineData("Windows PowerShell", true)]
    [InlineData("PowerShell 7 (x64)", true)]
    [InlineData("Terminal", true)]
    [InlineData("Command Prompt", true)]
    [InlineData("Registry Editor", true)]
    [InlineData("Notepad", false)]
    [InlineData("Settings", false)]
    [InlineData("Microsoft Edge", false)]
    public void System_changing_apps_are_flagged(string app, bool sensitive)
    {
        Assert.Equal(sensitive, TargetGuard.IsSensitiveApp(app));
    }
}
