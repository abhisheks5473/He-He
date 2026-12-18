using Saraj.Core.Agent;

namespace Saraj.Core.Tests.Agent;

public class TaskLoopTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>One acting step: the call, the model's turn ending, then its result going back.</summary>
    private static void Step(TaskLoop loop, double at, string? said = "Opening Settings.")
    {
        loop.ToolCalled(acting: true, looking: false);
        loop.ModelActive();
        loop.TurnComplete(S(at), said);
        loop.ResultSent(S(at + 0.5));
    }

    [Fact]
    public void Without_a_task_nothing_is_ever_sent()
    {
        var loop = new TaskLoop();
        loop.ModelActive();
        loop.TurnComplete(S(1), "Here's what I see.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(30), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void Looking_alone_does_not_start_a_task()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: false, looking: true);
        loop.ResultSent(S(1));
        loop.TurnComplete(S(2), "It says Untitled.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(30), blocked: false));
    }

    [Fact]
    public void A_task_that_goes_quiet_before_task_done_gets_a_reminder()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);

        // The result went back after the turn ended: the model gets a few seconds to reply to it first.
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(12), blocked: false));
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(10.5) + TaskLoop.QuietAfterResult, blocked: false));
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(30), blocked: false)); // one reminder per quiet spell
    }

    [Fact]
    public void A_turn_ending_after_the_result_is_back_is_reminded_sooner()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false);
        loop.ResultSent(S(10));
        loop.ModelActive(); // the model replies to the result ...
        loop.TurnComplete(S(11), "I've opened Settings.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(12), blocked: false));
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(11) + TaskLoop.QuietAfterTurn, blocked: false));
    }

    [Fact]
    public void Nothing_is_sent_while_a_call_is_still_running()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false);
        loop.TurnComplete(S(10), "Clicking it now.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
    }

    [Fact]
    public void A_question_waits_for_the_users_answer()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false);
        loop.ResultSent(S(10));
        loop.TurnComplete(S(11), "There are two accounts. Which one should I use? ");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
        Assert.True(loop.Active);
    }

    [Fact]
    public void When_the_user_speaks_reminders_wait_until_the_model_acts_again()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);
        loop.UserSpoke(S(11));
        loop.ModelActive();
        loop.TurnComplete(S(13), "Sure, I'll wait.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));

        Step(loop, at: 70); // the model acts again
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(80), blocked: false));
    }

    [Fact]
    public void Two_reminders_without_a_step_end_the_task()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20), blocked: false));

        loop.ModelActive();
        loop.TurnComplete(S(25), "Let me look.");
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(30), blocked: false));

        loop.ModelActive();
        loop.TurnComplete(S(35), "Still looking.");
        Assert.Equal(TaskLoopStep.GiveUpNoProgress, loop.Check(S(40), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void A_step_after_a_reminder_resets_the_count()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20), blocked: false));
        Step(loop, at: 25);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(35), blocked: false));
        Step(loop, at: 40);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(50), blocked: false));
    }

    [Fact]
    public void A_reminder_waits_while_something_blocks_it()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20), blocked: true)); // Saraj still speaking, say
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20.2), blocked: false)); // checked again a moment later
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20) + TaskLoop.Recheck, blocked: false));
    }

    [Fact]
    public void Task_done_ends_the_reminders()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);
        loop.ToolCalled(acting: false, looking: false); // task_done
        loop.End();
        loop.ResultSent(S(11));

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void Continue_after_taking_over_wakes_the_model()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20), blocked: true)); // paused while the user has the mouse

        loop.Continued(S(40));

        Assert.Equal(TaskLoopStep.Resume, loop.Check(S(41), blocked: false));
    }

    [Fact]
    public void Continue_said_aloud_is_left_to_the_model_which_heard_it()
    {
        var loop = new TaskLoop();
        Step(loop, at: 10);
        loop.UserSpoke(S(40));
        loop.Continued(S(40.5));

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(41), blocked: false));

        // If the model only answers in words, the usual reminder follows.
        loop.ModelActive();
        loop.TurnComplete(S(42), "OK, carrying on.");
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(42) + TaskLoop.QuietAfterTurn, blocked: false));
    }

    [Fact]
    public void A_very_long_task_stops_for_the_user()
    {
        var loop = new TaskLoop();
        for (var i = 0; i < TaskLoop.MaxSteps; i++)
        {
            Step(loop, at: 10 + i);
        }

        Assert.Equal(TaskLoopStep.GiveUpTooLong, loop.Check(S(1000), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void A_new_session_starts_clean()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false); // never answered: the session dropped
        loop.Reset();
        Step(loop, at: 10);

        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20), blocked: false));
    }
}
