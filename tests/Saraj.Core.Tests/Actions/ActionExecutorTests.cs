using Saraj.Core.Actions;
using Saraj.Core.Capture;
using Saraj.Core.Layout;

namespace Saraj.Core.Tests.Actions;

public class ActionExecutorTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact]
    public async Task A_click_moves_there_then_presses_and_releases_the_button()
    {
        var rig = new Rig();

        var result = await rig.Run(new ClickAction(new ScreenPoint(400, 300), MouseButton.Left, 1, KeyModifiers.None));

        Assert.True(result.Ok);
        Assert.Equal(["move 400,300", "down Left", "up Left"], rig.InputEvents);
        Assert.StartsWith("Clicked at 200,300, on ", result.Message, StringComparison.Ordinal); // reported on the model's 0–1000 grid
    }

    [Fact]
    public async Task A_ctrl_double_click_holds_ctrl_around_both_clicks()
    {
        var rig = new Rig();

        await rig.Run(new ClickAction(null, MouseButton.Left, 2, KeyModifiers.Ctrl));

        Assert.Equal(["key down ctrl", "down Left", "up Left", "down Left", "up Left", "key up ctrl"], rig.InputEvents);
    }

    [Fact]
    public async Task Pointer_moves_are_animated_at_the_chosen_speed()
    {
        var rig = new Rig(SpeedProfile.Balanced);

        await rig.Run(new MoveAction(new ScreenPoint(1000, 600)));

        var moves = rig.InputEvents.Where(e => e.StartsWith("move", StringComparison.Ordinal)).ToList();
        Assert.InRange(moves.Count, 10, 16);
        Assert.Equal("move 1000,600", moves[^1]);
        Assert.InRange(rig.Timing.Total.TotalMilliseconds, 240, 260); // the profile's 250 ms travel
    }

    [Fact]
    public async Task Shortcuts_press_modifiers_in_order_and_release_them_in_reverse()
    {
        var rig = new Rig();

        await rig.Run(new KeyAction(KeyCombo.Parse("ctrl+shift+t", out _)!, 1));

        Assert.Equal(["key down ctrl", "key down shift", "key down T", "key up T", "key up shift", "key up ctrl"], rig.InputEvents);
        Assert.Contains("focus for keys", rig.Log);
    }

    [Fact]
    public async Task Character_keys_go_through_the_keyboard_layout()
    {
        var rig = new Rig();

        await rig.Run(new KeyAction(KeyCombo.Parse("ctrl+/", out _)!, 2));

        Assert.Equal(["key down ctrl", "char down /", "char up /", "key up ctrl", "key down ctrl", "char down /", "char up /", "key up ctrl"], rig.InputEvents);
    }

    [Fact]
    public async Task A_character_the_layout_lacks_fails_and_releases_the_modifiers()
    {
        var rig = new Rig();
        rig.Input.Missing.Add('§');

        var result = await rig.Run(new KeyAction(KeyCombo.Parse("ctrl+§", out _)!, 1));

        Assert.False(result.Ok);
        Assert.Contains("type_text", result.Message, StringComparison.Ordinal);
        Assert.Equal(["key down ctrl", "key up ctrl"], rig.InputEvents);
    }

    [Fact]
    public async Task Typing_sends_characters_directly_and_new_lines_as_enter()
    {
        var rig = new Rig();

        var result = await rig.Run(new TypeTextAction("Hi\r\nyo\t!", PressEnter: true));

        Assert.True(result.Ok);
        Assert.Equal(["u H", "u i", "key down enter", "key up enter", "u y", "u o", "key down tab", "key up tab", "u !", "key down enter", "key up enter"], rig.InputEvents);
        Assert.DoesNotContain("Hi", result.Message, StringComparison.Ordinal); // results and logs give counts, not the text
    }

    [Fact]
    public async Task Typing_is_paced_by_the_speed_setting()
    {
        var rig = new Rig(SpeedProfile.Deliberate);

        await rig.Run(new TypeTextAction("abcde", PressEnter: false));

        Assert.Equal(4, rig.Timing.Delays.Count(d => d == SpeedProfile.Deliberate.KeyInterval));
    }

    [Fact]
    public async Task Very_long_typing_is_refused_in_favour_of_paste()
    {
        var rig = new Rig();

        var result = await rig.Run(new TypeTextAction(new string('a', ActionExecutor.MaxTypedLength + 1), PressEnter: false));

        Assert.False(result.Ok);
        Assert.Contains("paste_text", result.Message, StringComparison.Ordinal);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Paste_puts_text_on_the_clipboard_presses_ctrl_v_then_restores_the_clipboard()
    {
        var rig = new Rig();

        var result = await rig.Run(new PasteTextAction("secret-free text"));

        Assert.True(result.Ok);
        var order = rig.Log.Where(l => l.StartsWith("clipboard", StringComparison.Ordinal) || l.StartsWith("key", StringComparison.Ordinal)).ToList();
        Assert.Equal(["clipboard set (16)", "key down ctrl", "key down V", "key up V", "key up ctrl", "clipboard restored"], order);
    }

    [Fact]
    public async Task Nothing_is_typed_into_a_password_field()
    {
        var rig = new Rig();
        rig.Desktop.Target = rig.Desktop.Target with { PasswordField = true };

        var typed = await rig.Run(new TypeTextAction("hunter2", PressEnter: false));
        var pasted = await rig.Run(new PasteTextAction("hunter2"));
        var enter = await rig.Run(new KeyAction(KeyCombo.Parse("enter", out _)!, 1));

        Assert.False(typed.Ok);
        Assert.False(pasted.Ok);
        Assert.NotNull(typed.Notice);
        Assert.True(enter.Ok); // pressing Enter in a password field is fine; typing into it isn't
        Assert.Equal(["key down enter", "key up enter"], rig.InputEvents);
        Assert.DoesNotContain(rig.Log, l => l.StartsWith("clipboard", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Administrator_apps_get_a_plain_refusal_and_no_input()
    {
        var rig = new Rig();
        rig.Desktop.Target = new TargetInfo(@"C:\Windows\regedit.exe", "Registry Editor", false, Elevated: true, false);

        var result = await rig.Run(new ClickAction(new ScreenPoint(10, 10), MouseButton.Left, 1, KeyModifiers.None));

        Assert.False(result.Ok);
        Assert.Contains("administrator", result.Message, StringComparison.Ordinal);
        Assert.Contains("regedit", result.Notice, StringComparison.Ordinal);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Apps_hidden_from_Saraj_are_never_acted_in()
    {
        var rig = new Rig(blocked: new BlockList(["KeePassXC.exe"], []));
        rig.Desktop.Target = new TargetInfo(@"C:\Apps\KeePassXC.exe", "Passwords", false, false, false);

        var click = await rig.Run(new ClickAction(new ScreenPoint(10, 10), MouseButton.Left, 1, KeyModifiers.None));
        var keys = await rig.Run(new KeyAction(KeyCombo.Parse("ctrl+c", out _)!, 1));

        Assert.False(click.Ok);
        Assert.False(keys.Ok);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task A_drag_whose_end_is_on_a_refused_window_never_presses_the_button()
    {
        var rig = new Rig();
        rig.Desktop.TargetAt = p => p.X > 1000 ? new TargetInfo(@"C:\x\admin.exe", "Admin", false, Elevated: true, false) : rig.Desktop.Target;

        var result = await rig.Run(new DragAction(new ScreenPoint(100, 100), new ScreenPoint(1500, 100), KeyModifiers.None));

        Assert.False(result.Ok);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Stopping_mid_drag_releases_the_button_and_modifiers()
    {
        var rig = new Rig(SpeedProfile.Balanced);
        using var stop = new CancellationTokenSource();
        rig.Timing.CancelAt = stop;
        rig.Timing.CancelAtDelay = 20; // somewhere in the move with the button down

        var result = await rig.Run(new DragAction(new ScreenPoint(100, 100), new ScreenPoint(900, 700), KeyModifiers.Shift), stop.Token);

        Assert.False(result.Ok);
        Assert.Contains("Stopped", result.Message, StringComparison.Ordinal);
        var events = rig.InputEvents;
        Assert.Contains("down Left", events);
        Assert.Equal("up Left", events[^1]);
        Assert.Contains("key up shift", events);
        Assert.True(events.IndexOf("key up shift") > events.IndexOf("down Left"));
    }

    [Fact]
    public async Task A_button_held_across_actions_is_released_by_release_all()
    {
        var rig = new Rig();

        await rig.Run(new MouseButtonAction(MouseButton.Left, Down: true));
        await rig.Run(new MoveAction(new ScreenPoint(50, 60)));
        rig.Executor.ReleaseAll();
        rig.Executor.ReleaseAll(); // nothing left the second time

        Assert.Equal(["down Left", "move 50,60", "up Left"], rig.InputEvents);
    }

    [Fact]
    public async Task Scrolling_turns_the_wheel_one_step_at_a_time()
    {
        var rig = new Rig();

        await rig.Run(new ScrollAction(new ScreenPoint(5, 5), ScrollDirection.Down, 3, KeyModifiers.None));
        await rig.Run(new ScrollAction(null, ScrollDirection.Right, 1, KeyModifiers.None));

        Assert.Equal(["move 5,5", "wheel -120", "wheel -120", "wheel -120", "wheel 120 h"], rig.InputEvents);
    }

    [Fact]
    public async Task Zoom_is_ctrl_plus_wheel()
    {
        var rig = new Rig();

        var result = await rig.Run(new ZoomAction(null, ZoomIn: true, 2));

        Assert.True(result.Ok);
        Assert.Equal(["key down ctrl", "wheel 120", "wheel 120", "key up ctrl"], rig.InputEvents);
    }

    [Fact]
    public async Task Windows_search_opens_start_types_and_opens_the_top_result()
    {
        var rig = new Rig();

        await rig.Run(new WindowsSearchAction("bluetooth", OpenTopResult: true));

        var events = rig.InputEvents;
        Assert.Equal(["key down win", "key up win"], events.Take(2));
        Assert.Equal("bluetooth", string.Concat(events.Where(e => e.StartsWith("u ", StringComparison.Ordinal)).Select(e => e[2..])));
        Assert.Equal(["key down enter", "key up enter"], events.TakeLast(2));
    }

    [Fact]
    public async Task Switching_virtual_desktops_presses_win_ctrl_arrow()
    {
        var rig = new Rig();

        await rig.Run(new SwitchDesktopAction(ToTheRight: true));

        Assert.Equal(["key down win", "key down ctrl", "key down right", "key up right", "key up ctrl", "key up win"], rig.InputEvents);
    }

    [Fact]
    public async Task Launch_finds_the_closest_start_menu_name()
    {
        var rig = new Rig();

        var result = await rig.Run(new LaunchAppAction("edge"));

        Assert.True(result.Ok);
        Assert.Contains("launch Microsoft Edge", rig.Log);
    }

    [Fact]
    public async Task Launch_of_an_unknown_app_suggests_names_and_launches_nothing()
    {
        var rig = new Rig();

        var result = await rig.Run(new LaunchAppAction("Photoshop"));

        Assert.False(result.Ok);
        Assert.Contains("windows_search", result.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Log, l => l.StartsWith("launch", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("powershell")]
    [InlineData("Terminal")]
    public async Task Terminals_open_only_with_approval(string name)
    {
        var rig = new Rig();
        rig.Review.Answers.Enqueue(false);

        var declined = await rig.Run(new LaunchAppAction(name));
        var approved = await rig.Run(new LaunchAppAction(name));

        Assert.False(declined.Ok);
        Assert.Contains("said no", declined.Message, StringComparison.Ordinal);
        Assert.True(approved.Ok);
        Assert.Equal(2, rig.Review.Asked.Count);
        Assert.Single(rig.Log, l => l.StartsWith("launch", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_harmless_name_that_matches_a_system_tool_is_reviewed_too()
    {
        var rig = new Rig();
        rig.Desktop.Apps.Add("Registry Editor");
        rig.Review.Answers.Enqueue(false);

        var result = await rig.Run(new LaunchAppAction("registry"));

        Assert.False(result.Ok);
        Assert.Equal("Open Registry Editor", Assert.Single(rig.Review.Asked).Summary);
    }

    [Fact]
    public async Task Screenshots_and_close_ups_come_back_as_images()
    {
        var rig = new Rig();

        var full = await rig.Run(new ScreenshotAction(2, null));
        var close = await rig.Run(new ScreenshotAction(null, new PixelRect(100, 100, 400, 200)));

        Assert.True(full.Image!.IsFullFrame);
        Assert.False(close.Image!.IsFullFrame);
        Assert.Contains("full frame", close.Message, StringComparison.Ordinal);
        Assert.Contains("capture display 2", rig.Log);
    }

    [Fact]
    public async Task Waiting_for_the_screen_to_settle_reports_either_way()
    {
        var rig = new Rig();
        rig.Desktop.Settles = false;

        var result = await rig.Run(new WaitAction(TimeSpan.FromSeconds(99), UntilSettled: true));

        Assert.Contains("settle 30", rig.Log); // capped
        Assert.Contains("still changing", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Snapshots_list_ids_positions_and_hide_password_values()
    {
        var rig = new Rig();
        rig.Desktop.Snapshot = new UiSnapshot("Notepad", "notes.txt", [
            new UiElement("e1", "button", "Save", null, new PixelRect(100, 100, 100, 40), true, false, [UiVerb.Invoke]),
            new UiElement("e2", "edit", "Password", "hunter2", new PixelRect(0, 0, 10, 10), true, true, [UiVerb.SetValue]),
            new UiElement("e3", "edit", "Search", "cats", new PixelRect(1000, 500, 200, 20), false, false, [UiVerb.SetValue, UiVerb.Focus]),
        ], 250);

        var result = await rig.Run(new UiSnapshotAction());

        var lines = result.Message.Split('\n');
        Assert.Contains("3 controls of 250", lines[0], StringComparison.Ordinal);
        Assert.Equal("e1 button \"Save\" at 75,120 [invoke]", lines[1].TrimEnd());
        Assert.DoesNotContain("hunter2", result.Message, StringComparison.Ordinal);
        Assert.Contains("(password field)", lines[2], StringComparison.Ordinal);
        Assert.Contains("value=\"cats\"", lines[3], StringComparison.Ordinal);
        Assert.Contains("disabled", lines[3], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Setting_a_value_in_a_password_control_is_refused()
    {
        var rig = new Rig();
        rig.Desktop.Target = rig.Desktop.Target with { PasswordField = true };

        var set = await rig.Run(new UiInvokeAction("e2", UiVerb.SetValue, "x"));
        var focus = await rig.Run(new UiInvokeAction("e2", UiVerb.Focus, null));

        Assert.False(set.Ok);
        Assert.True(focus.Ok);
        Assert.Equal(["invoke e2 Focus"], rig.Log.Where(l => l.StartsWith("invoke", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Context_reports_the_app_focus_selection_pointer_and_displays()
    {
        var rig = new Rig();

        var result = await rig.Run(new GetContextAction());

        Assert.Contains("Active app: Notepad", result.Message, StringComparison.Ordinal);
        Assert.Contains("Selected text: \"hello\"", result.Message, StringComparison.Ordinal);
        Assert.Contains("Pointer at 500,500", result.Message, StringComparison.Ordinal);
        Assert.Contains("1 Display 1 (the one you see)", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cursor_position_is_given_in_the_models_coordinates()
    {
        var rig = new Rig();
        rig.Input.Cursor = new ScreenPoint(1000, 250);

        var result = await rig.Run(new CursorPositionAction());

        Assert.Equal("X=500, Y=250", result.Message);
    }

    [Fact]
    public async Task Actions_run_one_at_a_time()
    {
        var rig = new Rig(SpeedProfile.Balanced);

        await Task.WhenAll(
            rig.Run(new TypeTextAction("aaaa", false)),
            rig.Run(new TypeTextAction("bbbb", false)));

        var typed = string.Concat(rig.InputEvents.Where(e => e.StartsWith("u ", StringComparison.Ordinal)).Select(e => e[2..]));
        Assert.True(typed is "aaaabbbb" or "bbbbaaaa", typed);
    }

    [Fact]
    public async Task A_stopped_action_that_never_started_sends_nothing()
    {
        var rig = new Rig();
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        var result = await rig.Run(new ClickAction(new ScreenPoint(1, 1), MouseButton.Left, 1, KeyModifiers.None), stop.Token);

        Assert.False(result.Ok);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Without_a_frame_positions_are_reported_in_screen_pixels()
    {
        var log = new List<string>();
        using var executor = new ActionExecutor(new FakeInput(log), new FakeDesktop(log), new FakeTiming(), () => Rig.Instant, () => BlockList.Empty);

        var result = await executor.RunAsync(new ClickAction(new ScreenPoint(7, 8), MouseButton.Right, 1, KeyModifiers.None), null, None);

        Assert.StartsWith("Right-clicked at 7,8, on ", result.Message, StringComparison.Ordinal);
    }
}
