using Saraj.Core.Agent;

namespace Saraj.Core.Tests.Agent;

public class TaskLoopTests
{
    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>
    /// One action as it happens live: the call, the model's turn ending, the result going back silently, and the step
    /// turn that follows a second later (asserted).
    /// </summary>
    private static void Act(TaskLoop loop, double at, string? said = "Opening Settings.")
    {
        loop.ToolCalled(acting: true, looking: false, S(at));
        loop.ModelActive(S(at));
        loop.TurnComplete(S(at), said);
        loop.ResultSent(S(at + 0.5), silent: true);
        Assert.Equal(TaskLoopStep.Step, loop.Check(S(at + 1), blocked: false));
    }

    /// <summary>The model answers a step turn in words only, without a tool call.</summary>
    private static void ReplyWithoutActing(TaskLoop loop, double at, string said = "Let me look.")
    {
        loop.ModelActive(S(at));
        loop.TurnComplete(S(at), said);
    }

    [Fact]
    public void Without_a_task_nothing_is_ever_sent()
    {
        var loop = new TaskLoop();
        loop.ModelActive(S(0));
        loop.TurnComplete(S(1), "Here's what I see.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(30), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void A_step_turn_follows_an_action_once_the_model_is_idle()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.ModelActive(S(10));
        loop.ResultSent(S(11), silent: true); // still talking: its turn is open

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(11.5), blocked: false));
        loop.TurnComplete(S(12), "Clicking Personalization.");
        Assert.Equal(TaskLoopStep.Step, loop.Check(S(12.1), blocked: false));
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(12.2), blocked: false)); // one step turn per step
    }

    [Fact]
    public void The_step_turn_leaves_a_moment_for_the_fresh_frame()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "");
        loop.ResultSent(S(10.5), silent: true);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(10.6), blocked: false));
        Assert.Equal(TaskLoopStep.Step, loop.Check(S(10.5) + TaskLoop.StepDelay, blocked: false));
    }

    [Fact]
    public void A_look_outside_a_task_gets_its_step_turn_but_no_reminders()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: false, looking: true, S(1));
        loop.TurnComplete(S(1), "");
        loop.ResultSent(S(2), silent: true);

        Assert.Equal(TaskLoopStep.Step, loop.Check(S(3), blocked: false)); // so the model can answer from what it saw
        ReplyWithoutActing(loop, 4, "It says Untitled.");
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(30), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void Calls_made_together_get_one_step_turn_after_the_last_result()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "");
        loop.ResultSent(S(11), silent: true);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(12), blocked: false));
        loop.ResultSent(S(13), silent: true);
        Assert.Equal(TaskLoopStep.Step, loop.Check(S(14), blocked: false));
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(14.5), blocked: false));
    }

    [Fact]
    public void A_step_turn_waits_while_something_blocks_it()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "");
        loop.ResultSent(S(10.5), silent: true);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(11), blocked: true)); // Saraj's reply still playing, say
        Assert.Equal(TaskLoopStep.Step, loop.Check(S(15), blocked: false));
    }

    [Fact]
    public void A_step_turn_does_not_wait_for_narration_but_a_reminder_does()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "Opening Settings.");
        loop.ResultSent(S(10.5), silent: true);

        Assert.Equal(TaskLoopStep.Step, loop.Check(S(11), blocked: false, replyPlaying: true));

        ReplyWithoutActing(loop, 12, "Let me see.");
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(14), blocked: false, replyPlaying: true));
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(14) + TaskLoop.Recheck, blocked: false));
    }

    [Fact]
    public void A_turn_whose_end_never_arrives_does_not_hold_the_step_forever()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.ModelActive(S(10));
        loop.ResultSent(S(11), silent: true);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(12), blocked: false));
        Assert.Equal(TaskLoopStep.Step, loop.Check(S(10) + TaskLoop.SilentTurnLimit, blocked: false));
    }

    [Fact]
    public void Your_words_replace_a_pending_step_turn()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "");
        loop.ResultSent(S(10.5), silent: true);
        loop.UserSpoke(S(10.6)); // your turn carries the frames, and the model answers you

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20), blocked: false));
    }

    [Fact]
    public void Answering_a_step_in_words_only_brings_a_reminder()
    {
        var loop = new TaskLoop();
        Act(loop, 10);
        ReplyWithoutActing(loop, 12);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(13), blocked: false));
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(12) + TaskLoop.QuietAfterTurn, blocked: false));
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(30), blocked: false)); // one reminder per quiet spell
    }

    [Fact]
    public void Nothing_is_sent_while_a_call_is_still_running()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "Clicking it now.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
    }

    [Fact]
    public void A_question_waits_for_the_users_answer()
    {
        var loop = new TaskLoop();
        Act(loop, 10);
        ReplyWithoutActing(loop, 12, "There are two accounts. Which one should I use? ");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
        Assert.True(loop.Active);
    }

    [Fact]
    public void When_the_user_speaks_reminders_wait_until_the_model_acts_again()
    {
        var loop = new TaskLoop();
        Act(loop, 10);
        loop.UserSpoke(S(11.5));
        ReplyWithoutActing(loop, 13, "Sure, I'll wait.");

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));

        Act(loop, 70); // the model acts again
        ReplyWithoutActing(loop, 72);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(80), blocked: false));
    }

    [Fact]
    public void Two_reminders_without_a_step_end_the_task()
    {
        var loop = new TaskLoop();
        Act(loop, 10);
        ReplyWithoutActing(loop, 12);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20), blocked: false));

        ReplyWithoutActing(loop, 25);
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(30), blocked: false));

        ReplyWithoutActing(loop, 35, "Still looking.");
        Assert.Equal(TaskLoopStep.GiveUpNoProgress, loop.Check(S(40), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void A_step_after_a_reminder_resets_the_count()
    {
        var loop = new TaskLoop();
        for (var at = 10; at < 70; at += 20)
        {
            Act(loop, at);
            ReplyWithoutActing(loop, at + 2);
            Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(at + 10), blocked: false));
        }
    }

    [Fact]
    public void A_reminder_waits_while_something_blocks_it()
    {
        var loop = new TaskLoop();
        Act(loop, 10);
        ReplyWithoutActing(loop, 12);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20), blocked: true));
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20.2), blocked: false)); // checked again a moment later
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20) + TaskLoop.Recheck, blocked: false));
    }

    [Fact]
    public void Task_done_ends_the_task_and_an_earlier_actions_result_prompts_nothing()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));  // the last click ...
        loop.ToolCalled(acting: false, looking: false, S(10)); // ... and task_done, together
        loop.End();
        loop.ResultSent(S(10.1));
        loop.TurnComplete(S(10.5), "Done, you're in light mode now.");
        loop.ResultSent(S(11), silent: true);

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
        Assert.False(loop.Active);

        Act(loop, 70); // a new task later works as usual
    }

    [Fact]
    public void After_stop_the_stopped_calls_results_prompt_nothing()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "");
        loop.End(); // Stop
        loop.ResultSent(S(10.2), silent: true); // "Stopped by the user"

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(60), blocked: false));
    }

    [Fact]
    public void Continue_after_taking_over_wakes_the_model()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(10));
        loop.TurnComplete(S(10), "");
        loop.ResultSent(S(10.5), silent: true); // "Paused part-way: the user took over"
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(20), blocked: true)); // paused while the user has the mouse

        loop.Continued(S(40));

        Assert.Equal(TaskLoopStep.Resume, loop.Check(S(41), blocked: false));
        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(42), blocked: false)); // the resume turn replaces the step turn
    }

    [Fact]
    public void Continue_said_aloud_is_left_to_the_model_which_heard_it()
    {
        var loop = new TaskLoop();
        Act(loop, 10);
        loop.UserSpoke(S(40));
        loop.Continued(S(40.5));

        Assert.Equal(TaskLoopStep.Nothing, loop.Check(S(41), blocked: false));

        // If the model only answers in words, the usual reminder follows.
        ReplyWithoutActing(loop, 42, "OK, carrying on.");
        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(42) + TaskLoop.QuietAfterTurn, blocked: false));
    }

    [Fact]
    public void A_very_long_task_stops_for_the_user()
    {
        var loop = new TaskLoop();
        for (var i = 0; i < TaskLoop.MaxSteps; i++)
        {
            Act(loop, 10 + (2 * i));
        }

        ReplyWithoutActing(loop, 500);
        Assert.Equal(TaskLoopStep.GiveUpTooLong, loop.Check(S(1000), blocked: false));
        Assert.False(loop.Active);
    }

    [Fact]
    public void A_new_session_starts_clean()
    {
        var loop = new TaskLoop();
        loop.ToolCalled(acting: true, looking: false, S(1)); // never answered: the session dropped
        loop.Reset();
        Act(loop, 10);
        ReplyWithoutActing(loop, 12);

        Assert.Equal(TaskLoopStep.Nudge, loop.Check(S(20), blocked: false));
    }
}
