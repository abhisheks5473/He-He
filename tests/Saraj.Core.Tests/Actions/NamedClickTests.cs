using Saraj.Core.Actions;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Actions;

public class TargetMatcherTests
{
    /// <summary>A 2560×1600 display, like a 150 % laptop screen.</summary>
    private static readonly PixelRect Display = new(0, 0, 2560, 1600);

    private static UiElement Element(string name, string role, int left, int top, int width, int height) =>
        new("", role, name, null, new PixelRect(left, top, width, height), true, false, []);

    [Theory]
    [InlineData("&Save…", "save")]
    [InlineData("  Choose your mode: ", "choose your mode")]
    [InlineData("Don’t ask again", "dont ask again")]
    [InlineData("Wi-Fi", "wi fi")]
    [InlineData(null, "")]
    public void Labels_are_compared_without_case_punctuation_or_accelerators(string? text, string expected) =>
        Assert.Equal(expected, TargetMatcher.Normalize(text));

    [Theory]
    [InlineData("light option", "light")]
    [InlineData("the save button", "save")]
    [InlineData("choose your mode dropdown", "choose your mode")]
    [InlineData("choose your mode drop down", "choose your mode")]
    [InlineData("dropdown", "dropdown")]
    [InlineData("search box", "search")]
    public void A_trailing_kind_word_is_not_part_of_the_name(string label, string expected) =>
        Assert.Equal(expected, TargetMatcher.StripKind(label));

    [Theory]
    [InlineData("Light", "light", 3)]
    [InlineData("Choose your mode", "choose your mode dropdown", 2)]
    [InlineData("Choose your mode, Dark", "choose your mode", 2)]
    [InlineData("Choose your mode", "mode", 1)]
    [InlineData("Lighting", "light", 0)]
    [InlineData("", "light", 0)]
    [InlineData("OK", "ok", 3)]
    [InlineData("Go to the page", "go", 0)] // a two-letter word alone is too weak to match inside a longer name
    public void Match_quality_runs_from_exact_to_none(string name, string label, int expected) =>
        Assert.Equal(expected, TargetMatcher.Quality(name, label));

    [Fact]
    public void An_aim_just_off_a_control_moves_to_its_centre()
    {
        var light = Element("Light", "list item", 1200, 700, 300, 48);

        var match = TargetMatcher.Choose([light], "Light", new ScreenPoint(1250, 770), Display);

        Assert.NotNull(match);
        Assert.Same(light, match.Element);
        Assert.True(match.Moved);
        Assert.Equal(new ScreenPoint(1350, 724), match.ClickAt);
    }

    [Fact]
    public void An_aim_already_on_the_control_is_kept()
    {
        var box = Element("Choose your mode", "combo box", 1800, 400, 400, 60);

        var match = TargetMatcher.Choose([box], "Choose your mode dropdown", new ScreenPoint(1850, 420), Display);

        Assert.NotNull(match);
        Assert.False(match.Moved);
        Assert.Equal(new ScreenPoint(1850, 420), match.ClickAt);
    }

    [Fact]
    public void Of_two_controls_with_the_same_label_the_nearer_wins()
    {
        var far = Element("Light", "list item", 200, 200, 200, 40);
        var near = Element("Light", "list item", 1200, 700, 200, 40);

        var match = TargetMatcher.Choose([far, near], "light", new ScreenPoint(1180, 760), Display);

        Assert.Same(near, match?.Element);
    }

    [Fact]
    public void A_real_control_wins_over_its_own_text_when_both_are_under_the_aim()
    {
        var text = Element("Light", "text", 1210, 705, 60, 30);
        var item = Element("Light", "list item", 1200, 700, 300, 48);

        var match = TargetMatcher.Choose([text, item], "Light", new ScreenPoint(1220, 715), Display);

        Assert.Same(item, match?.Element);
        Assert.False(match!.Moved);
    }

    [Fact]
    public void A_control_out_of_reach_is_not_used()
    {
        // An exact name may be a fifth of the diagonal away (about 600 px here); a word match much less.
        var exact = Element("Light", "list item", 2000, 1400, 100, 40);
        var partial = Element("Light theme preview", "image", 900, 300, 100, 40);

        Assert.Null(TargetMatcher.Choose([exact], "Light", new ScreenPoint(200, 200), Display));
        Assert.Null(TargetMatcher.Choose([partial], "theme", new ScreenPoint(600, 300), Display));
        Assert.NotNull(TargetMatcher.Choose([partial], "theme", new ScreenPoint(860, 320), Display));
    }

    [Fact]
    public void Controls_off_the_display_and_empty_labels_never_match()
    {
        var offscreen = Element("Light", "list item", 3000, 100, 100, 40);

        Assert.Null(TargetMatcher.Choose([offscreen], "Light", new ScreenPoint(2550, 120), Display));
        Assert.Null(TargetMatcher.Choose([Element("Light", "button", 10, 10, 50, 20)], " … ", new ScreenPoint(20, 20), Display));
    }

    [Fact]
    public void A_caption_far_from_the_aim_never_pulls_the_click_off_the_control()
    {
        // Settings rows put the caption on the left and the drop-down on the right; the drop-down may be named after
        // its value ("Dark"), so only the caption matches the label the model gave.
        var caption = Element("Choose your mode", "text", 300, 400, 250, 30);
        var dropDown = Element("Dark", "combo box", 1900, 395, 300, 40);

        Assert.Null(TargetMatcher.Choose([caption, dropDown], "Choose your mode", new ScreenPoint(1950, 410), Display));
        Assert.Same(caption, TargetMatcher.Choose([caption, dropDown], "Choose your mode", new ScreenPoint(420, 450), Display)?.Element);
    }

    [Fact]
    public void A_list_item_close_by_beats_a_group_with_the_same_name_under_the_aim()
    {
        // Seen live in Settings: the aim landed on a "Dark" group; the clickable "Dark" item was 65 px away.
        var group = Element("Dark", "group", 1500, 470, 400, 40);
        var item = Element("Dark", "list item", 1600, 540, 220, 44);

        var match = TargetMatcher.Choose([group, item], "Dark", new ScreenPoint(1715, 489), Display);

        Assert.Same(item, match?.Element);
        Assert.Equal(new ScreenPoint(1710, 562), match!.ClickAt);
    }

    [Fact]
    public void A_better_name_beats_a_nearer_weaker_one()
    {
        var exact = Element("Light", "list item", 1200, 700, 200, 40);
        var partial = Element("Light mode help", "link", 1000, 760, 200, 30);

        var match = TargetMatcher.Choose([partial, exact], "Light", new ScreenPoint(1100, 775), Display);

        Assert.Same(exact, match?.Element);
    }
}

public class NamedClickTests
{
    [Fact]
    public async Task A_named_click_lands_on_the_control_and_says_what_it_clicked()
    {
        var rig = new Rig();
        rig.Desktop.Named.Add(new UiElement("", "list item", "Light", null, new PixelRect(600, 400, 200, 40), true, false, []));

        // The model aims a little below the item (grid 295,470 is screen 590,470 on the 2000×1000 test display).
        var result = await rig.Run(new ClickAction(new ScreenPoint(590, 470), MouseButton.Left, 1, KeyModifiers.None) { Target = "Light" });

        Assert.True(result.Ok, result.Message);
        Assert.Equal(["move 700,420", "down Left", "up Left"], rig.InputEvents);
        Assert.Contains("\"Light\" (list item)", result.Message, StringComparison.Ordinal);
        Assert.Contains("just off it", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_match_the_click_goes_where_the_model_aimed_and_says_so()
    {
        var rig = new Rig();

        var result = await rig.Run(new ClickAction(new ScreenPoint(590, 470), MouseButton.Left, 1, KeyModifiers.None) { Target = "Light" });

        Assert.True(result.Ok);
        Assert.Equal(["move 590,470", "down Left", "up Left"], rig.InputEvents);
        Assert.Contains("no control labelled \"Light\"", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_aim_already_on_a_control_is_not_pulled_to_a_far_one_with_the_label()
    {
        var rig = new Rig();
        rig.Desktop.Target = rig.Desktop.Target with { ControlName = "Dark", ControlRole = "combo box" };
        rig.Desktop.Named.Add(new UiElement("", "button", "Light", null, new PixelRect(1000, 400, 100, 40), true, false, []));

        // About 400 px away: within reach for an exact name, but the aim is on a real control.
        var result = await rig.Run(new ClickAction(new ScreenPoint(590, 420), MouseButton.Left, 1, KeyModifiers.None) { Target = "Light" });

        Assert.Equal(["move 590,420", "down Left", "up Left"], rig.InputEvents);
        Assert.Contains("\"Dark\" (combo box)", result.Message, StringComparison.Ordinal);

        // Off any control, the same label does move the click.
        rig.Log.Clear();
        rig.Desktop.Target = rig.Desktop.Target with { ControlName = null, ControlRole = "pane" };
        await rig.Run(new ClickAction(new ScreenPoint(590, 420), MouseButton.Left, 1, KeyModifiers.None) { Target = "Light" });
        Assert.Equal(["move 1050,420", "down Left", "up Left"], rig.InputEvents);
    }

    [Fact]
    public async Task An_out_of_date_aim_needs_its_control_or_nothing_is_clicked()
    {
        var rig = new Rig();

        var result = await rig.Run(new ClickAction(new ScreenPoint(590, 470), MouseButton.Left, 1, KeyModifiers.None) { Target = "Light", MustMatchTarget = true });

        Assert.False(result.Ok);
        Assert.Empty(rig.InputEvents);
        Assert.Contains("previous step changed the screen", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_safety_checks_judge_the_control_the_click_lands_on()
    {
        var rig = new Rig();
        rig.Desktop.TargetAt = p => p.X > 1000 ? new TargetInfo(@"C:\x\admin.exe", "Admin", false, Elevated: true, false) : rig.Desktop.Target;
        rig.Desktop.Named.Add(new UiElement("", "button", "Apply", null, new PixelRect(1050, 400, 100, 40), true, false, []));

        var result = await rig.Run(new ClickAction(new ScreenPoint(990, 420), MouseButton.Left, 1, KeyModifiers.None) { Target = "Apply" });

        Assert.False(result.Ok);
        Assert.Empty(rig.InputEvents);
        Assert.Contains("administrator", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_settings_page_opens_through_the_desktop_and_is_refused_in_teach_mode()
    {
        var rig = new Rig();
        var opened = await rig.Run(new OpenSettingsPageAction("ms-settings:colors"));
        Assert.False(opened.Ok); // the fake desktop has no Settings pages: the default says so
        Assert.Contains("isn't available here", opened.Message, StringComparison.Ordinal);
        Assert.True(ActionExecutor.IsInput(new OpenSettingsPageAction("ms-settings:colors")));
        Assert.True(SettingsPage.IsValid("ms-settings:colors"));
        Assert.False(SettingsPage.IsValid("ms-settings:Colors"));
    }

    [Fact]
    public async Task A_plain_click_names_the_control_it_hit()
    {
        var rig = new Rig();
        rig.Desktop.Target = rig.Desktop.Target with { ControlName = "OK", ControlRole = "button" };

        var result = await rig.Run(new ClickAction(new ScreenPoint(400, 300), MouseButton.Left, 1, KeyModifiers.None));

        Assert.Equal("Clicked at 200,300, on \"OK\" (button) in notepad.", result.Message);
    }

    [Fact]
    public async Task A_click_on_something_unnamed_suggests_it_may_have_missed()
    {
        var rig = new Rig();
        rig.Desktop.Target = rig.Desktop.Target with { ControlRole = "pane" };

        var result = await rig.Run(new ClickAction(new ScreenPoint(400, 300), MouseButton.Left, 1, KeyModifiers.None));

        Assert.Contains("an unnamed pane", result.Message, StringComparison.Ordinal);
        Assert.Contains("probably missed", result.Message, StringComparison.Ordinal);
    }
}
