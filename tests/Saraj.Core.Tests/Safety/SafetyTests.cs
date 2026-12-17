using Saraj.Core.Actions;
using Saraj.Core.Safety;

namespace Saraj.Core.Tests.Safety;

public class SensitiveDataTests
{
    [Theory]
    [InlineData("4111 1111 1111 1111", "card")]
    [InlineData("my card is 4111-1111-1111-1111 thanks", "card")]
    [InlineData("5500005555555559", "card")]
    [InlineData("234123412346", "Aadhaar")]
    [InlineData("Aadhaar: 2341 2341 2346", "Aadhaar")]
    [InlineData("SSN 123-45-6789", "Social Security")]
    [InlineData("PAN ABCPE1234F", "PAN")]
    public void Card_and_ID_numbers_are_found(string text, string kind)
    {
        Assert.Contains(kind, SensitiveData.Find(text), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1234567812345678")] // fails Luhn
    [InlineData("4111111111111112")] // one digit off a real card number
    [InlineData("Call me on +91 98765 43210")]
    [InlineData("order 9876543210123 shipped")]
    [InlineData("0000 0000 0000 0000")]
    [InlineData("Total: Rs 1,25,000.00 on 18-12-2026")]
    [InlineData("SSN 000-12-3456")]
    [InlineData("abcpe1234f")] // PAN letters are upper case
    [InlineData("")]
    [InlineData(null)]
    public void Ordinary_numbers_pass(string? text)
    {
        Assert.Null(SensitiveData.Find(text));
    }
}

public class SafetyRulesTests
{
    private static TargetInfo App(string process, string title = "Window", string? control = null, string? role = null) =>
        new($@"C:\Apps\{process}", title, false, false, false) { ControlName = control, ControlRole = role };

    private static readonly ScreenPoint Here = new(10, 10);

    private static SafetyVerdict Click(TargetInfo target) => SafetyRules.Judge(new ClickAction(Here, MouseButton.Left, 1, KeyModifiers.None), target);

    private static SafetyVerdict Keys(string keys, TargetInfo target) => SafetyRules.Judge(new KeyAction(KeyCombo.Parse(keys, out _)!, 1), target);

    [Theory]
    [InlineData("Send")]
    [InlineData("Send (Ctrl+Enter)")]
    [InlineData("Post")]
    [InlineData("Publish")]
    [InlineData("Submit")]
    [InlineData("Reply all")]
    [InlineData("Buy now")]
    [InlineData("Place your order")]
    [InlineData("Pay now")]
    [InlineData("Proceed to checkout")]
    [InlineData("Uninstall")]
    public void Controls_that_send_buy_or_pay_need_review(string name)
    {
        var verdict = Click(App("outlook.exe", control: name, role: "button"));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.Equal("commit-control", verdict.Rule);
        Assert.Contains(name, verdict.Summary, StringComparison.Ordinal);
        Assert.False(verdict.IsDelete);
    }

    [Theory]
    [InlineData("Delete")]
    [InlineData("Delete permanently")]
    [InlineData("Remove")]
    [InlineData("Empty Recycle Bin")]
    [InlineData("Discard")]
    [InlineData("Move to trash")]
    public void Controls_that_delete_need_review_and_count_as_deletes(string name)
    {
        var verdict = Click(App("explorer.exe", control: name, role: "button"));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.Equal("delete-control", verdict.Rule);
        Assert.True(verdict.IsDelete);
    }

    [Fact]
    public void Yes_in_a_delete_dialog_needs_review()
    {
        var verdict = Click(App("explorer.exe", title: "Delete File", control: "Yes", role: "button"));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.True(verdict.IsDelete);
    }

    [Theory]
    [InlineData("Sending options")]
    [InlineData("Resend code")]
    [InlineData("Save")]
    [InlineData("Postpone")]
    [InlineData("Paste")]
    [InlineData("Yes")]
    [InlineData(null)]
    public void Ordinary_controls_are_allowed(string? name)
    {
        Assert.Equal(VerdictKind.Allow, Click(App("notepad.exe", control: name, role: "button")).Kind);
    }

    [Fact]
    public void Right_clicks_and_hovering_are_never_reviewed()
    {
        var send = App("outlook.exe", control: "Send", role: "button");

        Assert.Equal(VerdictKind.Allow, SafetyRules.Judge(new ClickAction(Here, MouseButton.Right, 1, KeyModifiers.None), send).Kind);
        Assert.Equal(VerdictKind.Allow, SafetyRules.Judge(new MoveAction(Here), send).Kind);
    }

    [Fact]
    public void Invoking_a_send_control_through_UI_automation_is_reviewed_too()
    {
        var verdict = SafetyRules.Judge(new UiInvokeAction("e3", UiVerb.Invoke, null), App("ms-teams.exe", control: "Send", role: "button"));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.StartsWith("Press \"Send\"", verdict.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Shift_delete_is_reviewed_as_a_permanent_delete()
    {
        var verdict = Keys("shift+delete", App("explorer.exe", role: "list item"));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.Equal("permanent-delete", verdict.Rule);
        Assert.True(verdict.IsDelete);
    }

    [Fact]
    public void Delete_on_files_is_allowed_but_counted()
    {
        var files = Keys("delete", App("explorer.exe", role: "list item"));
        var text = Keys("delete", App("notepad.exe", role: "document"));

        Assert.Equal(VerdictKind.Allow, files.Kind);
        Assert.True(files.IsDelete);
        Assert.False(text.IsDelete);
    }

    [Theory]
    [InlineData("outlook.exe", "Inbox", "ctrl+enter", null)]
    [InlineData("slack.exe", "general", "enter", "edit")]
    [InlineData("whatsapp.exe", "WhatsApp", "enter", "document")]
    [InlineData("msedge.exe", "Inbox (3) - Gmail", "ctrl+enter", null)]
    [InlineData("chrome.exe", "WhatsApp Web", "enter", "edit")]
    public void Sending_shortcuts_in_mail_and_chat_need_review(string process, string title, string keys, string? role)
    {
        var verdict = Keys(keys, App(process, title, role: role));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.Equal("send-message", verdict.Rule);
    }

    [Theory]
    [InlineData("notepad.exe", "notes.txt", "enter")]
    [InlineData("msedge.exe", "Wikipedia", "enter")]
    [InlineData("slack.exe", "general", "ctrl+c")]
    public void Ordinary_keys_are_allowed(string process, string title, string keys)
    {
        Assert.Equal(VerdictKind.Allow, Keys(keys, App(process, title, role: "edit")).Kind);
    }

    [Fact]
    public void Typing_and_sending_in_chat_is_reviewed_with_the_text_shown()
    {
        var verdict = SafetyRules.Judge(new TypeTextAction("See you at 6", PressEnter: true), App("telegram.exe", role: "edit"));

        Assert.Equal(VerdictKind.Review, verdict.Kind);
        Assert.Contains("See you at 6", verdict.Summary, StringComparison.Ordinal);
        Assert.Equal(VerdictKind.Allow, SafetyRules.Judge(new TypeTextAction("See you at 6", PressEnter: false), App("telegram.exe", role: "edit")).Kind);
    }

    [Theory]
    [InlineData("WindowsTerminal.exe", "PowerShell")]
    [InlineData("cmd.exe", "Command Prompt")]
    [InlineData("explorer.exe", "Run")]
    public void Typing_a_command_or_pressing_enter_in_a_terminal_is_reviewed(string process, string title)
    {
        var typed = SafetyRules.Judge(new TypeTextAction("Remove-Item -Recurse C:\\data", false), App(process, title));
        var pasted = SafetyRules.Judge(new PasteTextAction("format c:"), App(process, title));
        var enter = Keys("enter", App(process, title));

        Assert.Equal(["terminal-command", "terminal-command", "terminal-command"], new[] { typed.Rule, pasted.Rule, enter.Rule });
        Assert.Contains("Remove-Item", typed.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void Card_and_ID_numbers_are_blocked_wherever_they_would_go()
    {
        var notepad = App("notepad.exe");

        Assert.Equal(VerdictKind.Block, SafetyRules.Judge(new TypeTextAction("4111 1111 1111 1111", false), notepad).Kind);
        Assert.Equal(VerdictKind.Block, SafetyRules.Judge(new PasteTextAction("PAN ABCPE1234F"), notepad).Kind);
        Assert.Equal(VerdictKind.Block, SafetyRules.Judge(new UiInvokeAction("e1", UiVerb.SetValue, "234123412346"), notepad).Kind);
    }

    [Theory]
    [InlineData("PowerShell")]
    [InlineData("Registry Editor")]
    [InlineData("Terminal")]
    public void Opening_system_tools_is_reviewed(string name)
    {
        Assert.Equal(VerdictKind.Review, SafetyRules.Judge(new LaunchAppAction(name), TargetInfo.Nothing).Kind);
        Assert.Equal(VerdictKind.Review, SafetyRules.Judge(new WindowsSearchAction(name, OpenTopResult: true), TargetInfo.Nothing).Kind);
        Assert.Equal(VerdictKind.Allow, SafetyRules.Judge(new WindowsSearchAction(name, OpenTopResult: false), TargetInfo.Nothing).Kind);
    }

    [Fact]
    public void Reading_and_looking_are_always_allowed()
    {
        var send = App("outlook.exe", control: "Send", role: "button");
        foreach (AgentAction action in new AgentAction[] { new UiSnapshotAction(), new GetContextAction(), new ScreenshotAction(null, null), new WaitAction(TimeSpan.FromSeconds(1), false), new ScrollAction(Here, ScrollDirection.Down, 3, KeyModifiers.None) })
        {
            Assert.Equal(VerdictKind.Allow, SafetyRules.Judge(action, send).Kind);
        }
    }
}

public class DeleteLimiterTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Three_deletes_in_a_minute_then_each_needs_review()
    {
        var limiter = new DeleteLimiter();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(VerdictKind.Allow, limiter.Next(S(i)));
            limiter.Record(S(i));
        }

        Assert.Equal(VerdictKind.Review, limiter.Next(S(10)));
        Assert.Equal(VerdictKind.Allow, limiter.Next(S(62))); // the first ones have aged out of the minute
    }

    [Fact]
    public void Ten_deletes_in_a_session_block_the_rest_until_reset()
    {
        var limiter = new DeleteLimiter();
        for (var i = 0; i < 10; i++)
        {
            limiter.Record(S(i * 70)); // spread out, so the per-minute rule never triggers
        }

        Assert.Equal(VerdictKind.Block, limiter.Next(S(10_000)));
        limiter.Reset();
        Assert.Equal(VerdictKind.Allow, limiter.Next(S(10_001)));
    }
}

public class EscEscDetectorTests
{
    [Fact]
    public void Two_escapes_within_a_second_stop()
    {
        var esc = new EscEscDetector();

        Assert.False(esc.Press(TimeSpan.FromMilliseconds(100)));
        Assert.True(esc.Press(TimeSpan.FromMilliseconds(900)));
        Assert.False(esc.Press(TimeSpan.FromMilliseconds(1000))); // a third starts a new pair
    }

    [Fact]
    public void Slow_escapes_or_another_key_between_dont()
    {
        var esc = new EscEscDetector();

        esc.Press(TimeSpan.Zero);
        Assert.False(esc.Press(TimeSpan.FromMilliseconds(1200)));
        esc.OtherKey();
        Assert.False(esc.Press(TimeSpan.FromMilliseconds(1500)));
    }
}

public class InputArbiterTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public async Task Your_input_pauses_saraj_only_while_it_acts()
    {
        var arbiter = new InputArbiter(() => null);
        var changes = new List<PauseReason>();
        arbiter.Changed += (_, r) => changes.Add(r);

        arbiter.UserInput(S(1)); // not acting: nothing happens
        Assert.Equal(PauseReason.None, arbiter.Paused);

        using (arbiter.Acting())
        {
            arbiter.UserInput(S(2));
            Assert.Equal(PauseReason.YourInput, arbiter.Paused);
            var waiting = arbiter.WaitUntilRunningAsync(CancellationToken.None);
            Assert.False(waiting.IsCompleted);

            arbiter.Tick(S(60)); // no auto-resume configured
            Assert.False(waiting.IsCompleted);

            arbiter.Continue();
            await waiting.WaitAsync(TimeSpan.FromSeconds(1));
        }

        Assert.Equal([PauseReason.YourInput, PauseReason.None], changes);
        Assert.False(arbiter.IsBusy);
    }

    [Fact]
    public void With_auto_resume_it_picks_up_after_you_have_been_idle()
    {
        var arbiter = new InputArbiter(() => S(3));
        using var acting = arbiter.Acting();

        arbiter.UserInput(S(10));
        arbiter.UserInput(S(11));
        arbiter.Tick(S(13.5));
        Assert.Equal(PauseReason.YourInput, arbiter.Paused);
        arbiter.Tick(S(14.1));
        Assert.Equal(PauseReason.None, arbiter.Paused);
    }

    [Fact]
    public void Talking_pauses_and_it_resumes_shortly_after_you_stop()
    {
        var arbiter = new InputArbiter(() => null);
        using var acting = arbiter.Acting();

        arbiter.SpeechStarted();
        Assert.Equal(PauseReason.YourVoice, arbiter.Paused);
        arbiter.Tick(S(5)); // still talking
        Assert.Equal(PauseReason.YourVoice, arbiter.Paused);
        arbiter.SpeechEnded(S(6));
        arbiter.Tick(S(7));
        Assert.Equal(PauseReason.YourVoice, arbiter.Paused);
        arbiter.Tick(S(7.6));
        Assert.Equal(PauseReason.None, arbiter.Paused);
    }

    [Fact]
    public void Using_the_mouse_while_paused_by_voice_waits_for_you()
    {
        var arbiter = new InputArbiter(() => null);
        using var acting = arbiter.Acting();

        arbiter.SpeechStarted();
        arbiter.SpeechEnded(S(1));
        arbiter.UserInput(S(1.2));
        arbiter.Tick(S(5));

        Assert.Equal(PauseReason.YourInput, arbiter.Paused);
    }

    [Fact]
    public void Escape_twice_stops_and_releases_anything_waiting()
    {
        var arbiter = new InputArbiter(() => null);
        var stops = new List<string>();
        arbiter.StopRequested += (_, why) => stops.Add(why);
        using var acting = arbiter.Acting();

        arbiter.UserKey(S(1), isEscape: true); // first Esc is ordinary input: it pauses
        Assert.Equal(PauseReason.YourInput, arbiter.Paused);
        arbiter.UserKey(S(1.4), isEscape: true);

        Assert.Equal(["you pressed Esc twice"], stops);
        Assert.Equal(PauseReason.None, arbiter.Paused);
        Assert.True(arbiter.WaitUntilRunningAsync(CancellationToken.None).IsCompleted);
    }

    [Fact]
    public void Input_between_two_actions_still_pauses_the_task_until_it_ends()
    {
        var now = S(10);
        var arbiter = new InputArbiter(() => null, () => now);
        arbiter.Acting().Dispose(); // an action just finished at 10 s

        arbiter.UserInput(S(12)); // the model is planning the next step
        Assert.Equal(PauseReason.YourInput, arbiter.Paused);
        arbiter.Continue();

        arbiter.UserInput(S(20)); // long after: the task has lapsed
        Assert.Equal(PauseReason.None, arbiter.Paused);

        now = S(30);
        arbiter.Acting().Dispose();
        arbiter.TaskEnded(); // the model answered: the task is over
        arbiter.UserInput(S(31));
        Assert.Equal(PauseReason.None, arbiter.Paused);
    }

    [Fact]
    public void Escape_twice_when_idle_does_nothing()
    {
        var arbiter = new InputArbiter(() => null);
        var stops = 0;
        arbiter.StopRequested += (_, _) => stops++;

        arbiter.UserKey(S(1), true);
        arbiter.UserKey(S(1.2), true);

        Assert.Equal(0, stops);
    }
}

public class SpokenAnswerTests
{
    [Theory]
    [InlineData("Yes", SpokenCommand.Yes)]
    [InlineData("yeah, go ahead.", SpokenCommand.Yes)]
    [InlineData("Okay send it", SpokenCommand.Yes)]
    [InlineData("haan", SpokenCommand.Yes)]
    [InlineData("No.", SpokenCommand.No)]
    [InlineData("yes... no wait", SpokenCommand.No)] // any no wins
    [InlineData("Don't send that", SpokenCommand.No)]
    [InlineData("cancel", SpokenCommand.No)]
    [InlineData("yesterday was busy", SpokenCommand.None)]
    [InlineData("what does it say?", SpokenCommand.None)]
    [InlineData("", SpokenCommand.None)]
    [InlineData(null, SpokenCommand.None)]
    public void Review_answers_need_a_clear_yes(string? said, SpokenCommand expected)
    {
        Assert.Equal(expected, SpokenAnswer.Review(said));
    }

    [Theory]
    [InlineData("Stop!", SpokenCommand.Stop)]
    [InlineData("okay that's enough", SpokenCommand.Stop)]
    [InlineData("don't do that", SpokenCommand.Stop)]
    [InlineData("Continue", SpokenCommand.Continue)]
    [InlineData("you can carry on", SpokenCommand.Continue)]
    [InlineData("stop, no, continue", SpokenCommand.Stop)]
    [InlineData("open the stopwatch app", SpokenCommand.None)]
    [InlineData("make it bigger", SpokenCommand.None)]
    public void Stop_wins_over_continue(string said, SpokenCommand expected)
    {
        Assert.Equal(expected, SpokenAnswer.Control(said));
    }
}
