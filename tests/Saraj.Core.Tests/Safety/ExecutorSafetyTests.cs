using Saraj.Core.Actions;
using Saraj.Core.Safety;
using Saraj.Core.Tests.Actions;

namespace Saraj.Core.Tests.Safety;

/// <summary>The executor never sends input for a reviewed action without a yes, or for a blocked one at all.</summary>
public class ExecutorSafetyTests
{
    private static readonly ScreenPoint Button = new(100, 100);

    private static Rig SendButton(bool withReview = true)
    {
        var rig = new Rig(withReview: withReview);
        rig.Desktop.Target = new TargetInfo(@"C:\Apps\outlook.exe", "Re: Plans", false, false, false) { ControlName = "Send", ControlRole = "button" };
        return rig;
    }

    [Fact]
    public async Task A_reviewed_click_waits_for_approval_then_clicks()
    {
        var rig = SendButton();

        var result = await rig.Run(new ClickAction(Button, MouseButton.Left, 1, KeyModifiers.None));

        Assert.True(result.Ok);
        var asked = Assert.Single(rig.Review.Asked);
        Assert.Equal("Click \"Send\" in outlook (\"Re: Plans\")", asked.Summary);
        Assert.Equal("commit-control", asked.Rule);
        Assert.Equal(["move 100,100", "down Left", "up Left"], rig.InputEvents);
    }

    [Fact]
    public async Task Saying_no_sends_no_input_and_tells_the_model()
    {
        var rig = SendButton();
        rig.Review.Answers.Enqueue(false);

        var result = await rig.Run(new ClickAction(Button, MouseButton.Left, 1, KeyModifiers.None));

        Assert.False(result.Ok);
        Assert.Contains("said no", result.Message, StringComparison.Ordinal);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Without_a_way_to_ask_reviewed_actions_are_refused()
    {
        var rig = SendButton(withReview: false);

        var result = await rig.Run(new ClickAction(Button, MouseButton.Left, 1, KeyModifiers.None));

        Assert.False(result.Ok);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Card_numbers_are_never_typed_and_never_asked_about()
    {
        var rig = new Rig();

        var result = await rig.Run(new TypeTextAction("4111 1111 1111 1111", PressEnter: false));

        Assert.False(result.Ok);
        Assert.Contains("payment card", result.Message, StringComparison.Ordinal);
        Assert.Equal("The text contains what looks like a payment card number. Type it yourself.", result.Notice);
        Assert.Empty(rig.Review.Asked);
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Hard_blocks_come_before_any_review()
    {
        var rig = SendButton();
        rig.Desktop.Target = rig.Desktop.Target with { Elevated = true };

        var result = await rig.Run(new ClickAction(Button, MouseButton.Left, 1, KeyModifiers.None));

        Assert.False(result.Ok);
        Assert.Empty(rig.Review.Asked); // no point asking about something Windows won't allow
        Assert.Empty(rig.InputEvents);
    }

    [Fact]
    public async Task Repeated_deletes_are_reviewed_then_blocked()
    {
        var rig = new Rig();
        rig.Desktop.Target = new TargetInfo(@"C:\Windows\explorer.exe", "Downloads", false, false, false) { ControlRole = "list item" };
        var delete = new KeyAction(KeyCombo.Parse("delete", out _)!, 1);

        for (var i = 0; i < 3; i++)
        {
            rig.Now = TimeSpan.FromSeconds(i);
            Assert.True((await rig.Run(delete)).Ok);
        }

        Assert.Empty(rig.Review.Asked); // Delete to the Recycle Bin is fine a few times
        rig.Now = TimeSpan.FromSeconds(5);
        Assert.True((await rig.Run(delete)).Ok);
        Assert.Equal("repeated-delete", Assert.Single(rig.Review.Asked).Rule);

        for (var i = 0; i < 10; i++)
        {
            rig.Now = TimeSpan.FromMinutes(2 + i);
            await rig.Run(delete);
        }

        var blocked = await rig.Run(delete);
        Assert.False(blocked.Ok);
        Assert.Contains("blocked until the session ends", blocked.Message, StringComparison.Ordinal);
        Assert.NotNull(blocked.Notice);
    }

    [Fact]
    public async Task Declined_deletes_are_not_counted()
    {
        var rig = new Rig();
        rig.Desktop.Target = new TargetInfo(@"C:\Windows\explorer.exe", "Downloads", false, false, false) { ControlName = "Delete", ControlRole = "button" };
        rig.Review.Answers.Enqueue(false);

        await rig.Run(new ClickAction(Button, MouseButton.Left, 1, KeyModifiers.None));
        await rig.Run(new ClickAction(Button, MouseButton.Left, 1, KeyModifiers.None));

        Assert.Equal(1, rig.Deletes.Total);
    }

    [Fact]
    public async Task Typing_a_command_into_a_terminal_shows_the_command_for_approval()
    {
        var rig = new Rig();
        rig.Desktop.Target = new TargetInfo(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", "Windows PowerShell", false, false, false);

        await rig.Run(new TypeTextAction("Get-ChildItem", PressEnter: false));

        Assert.Contains("Get-ChildItem", Assert.Single(rig.Review.Asked).Summary, StringComparison.Ordinal);
    }
}
