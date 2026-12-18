namespace Saraj.Core.Agent;

/// <summary>What the task loop wants done when it's checked.</summary>
public enum TaskLoopStep
{
    /// <summary>Nothing to do now.</summary>
    Nothing,

    /// <summary>
    /// An action or look finished and its result went back silently: send <see cref="TaskLoop.StepText"/>, a turn that
    /// carries the frames sent since the last turn, so the model sees what its step did.
    /// </summary>
    Step,

    /// <summary>Send a fresh frame and remind the model to carry on (<see cref="TaskLoop.NudgeText"/>).</summary>
    Nudge,

    /// <summary>The user handed control back after taking over: send a fresh frame and <see cref="TaskLoop.ContinueText"/>.</summary>
    Resume,

    /// <summary>The model made no progress after the reminders; the task is dropped and the user told.</summary>
    GiveUpNoProgress,

    /// <summary>The task reached <see cref="TaskLoop.MaxSteps"/>; it's paused for the user to say carry on.</summary>
    GiveUpTooLong,
}

/// <summary>
/// Keeps a live task going, and lets the model see what each step did.
/// <para>
/// On the live provider, frames reach the model only inside a user turn: a turn (your speech, or text) carries "all
/// video since the last turn", while a tool result carries none. So the result of each action or look goes back
/// silently, and once the model is idle this loop asks for a short automatic text turn (<see cref="StepText"/>). That
/// turn brings the fresh frames, and the model takes its next step from them. Without it, the model acted on the
/// picture from your last words and stopped after a step or two.
/// </para>
/// <para>
/// A task starts with the first tool call that changes something (a click, keys, an app opening) and ends when the
/// model calls task_done, you stop Saraj, or the session ends. If the model's turn ends during a task without a tool
/// call, Saraj reminds it to carry on (<see cref="NudgeText"/>). When you speak or type during a task, reminders wait
/// until the model acts again, so a side question or "hold on" is never talked over; a turn that ends with a question
/// waits for your answer too. After <see cref="MaxNudgesInARow"/> reminders with no step taken, or once a task reaches
/// <see cref="MaxSteps"/> steps, reminders stop and the user is told. Thread-safe.
/// </para>
/// </summary>
public sealed class TaskLoop
{
    /// <summary>Reminders in a row without a tool call before the loop gives up.</summary>
    public const int MaxNudgesInARow = 2;

    /// <summary>Tool calls in one task after which Saraj stops reminding the model and leaves it to the user.</summary>
    public const int MaxSteps = 60;

    public const string StepText =
        "(Saraj, automatic) Your last step is done: its result is in the tool response, and the latest frame shows the screen now. " +
        "Look at the frame, then do the next step. When the whole task is finished, say so briefly and call task_done; if you were only asked a question, answer it.";

    public const string NudgeText =
        "(Saraj, automatic) The task isn't finished yet: you haven't called task_done. The latest frame shows the screen now. " +
        "Do the next step without waiting to be asked. If the task is finished, or you need the user, say so briefly and call task_done.";

    public const string ContinueText =
        "(Saraj, automatic) The user handed the mouse and keyboard back. The latest frame shows the screen now: check what changed, " +
        "then carry on with the task.";

    /// <summary>A pause after a step's result before its turn is sent, so the fresh frame is in first.</summary>
    public static readonly TimeSpan StepDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>Quiet after the model's turn ends (and its last tool result is back) before a reminder.</summary>
    public static readonly TimeSpan QuietAfterTurn = TimeSpan.FromSeconds(1.5);

    /// <summary>Quiet after a tool result goes back while the model's turn had already ended, in case it doesn't reply.</summary>
    public static readonly TimeSpan QuietAfterResult = TimeSpan.FromSeconds(4);

    /// <summary>A Continue this soon after you spoke was said aloud: the model heard it, so no reminder at once.</summary>
    public static readonly TimeSpan HeardContinue = TimeSpan.FromSeconds(5);

    /// <summary>While something blocks a reminder (Saraj still speaking, you talking), check again this often.</summary>
    public static readonly TimeSpan Recheck = TimeSpan.FromMilliseconds(500);

    /// <summary>A model turn with no audio, words or tool call for this long counts as over, even if its end never arrived.</summary>
    public static readonly TimeSpan SilentTurnLimit = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan ResumeDelay = TimeSpan.FromMilliseconds(300);

    private readonly Lock gate = new();
    private bool active;
    private int steps;
    private int nudgesInARow;
    private int inFlight;
    private bool turnOpen;
    private TimeSpan lastModelActivity;
    private bool waitingForUser;
    private bool resumePending;
    private bool stepPending;
    private bool ignoreEarlierResults;
    private TimeSpan stepDueAt;
    private TimeSpan? dueAt;
    private TimeSpan? userSpokeAt;

    /// <summary>A task is under way and the model hasn't called task_done.</summary>
    public bool Active
    {
        get
        {
            lock (gate)
            {
                return active;
            }
        }
    }

    /// <summary>Tool calls so far in this task.</summary>
    public int Steps
    {
        get
        {
            lock (gate)
            {
                return steps;
            }
        }
    }

    /// <summary>
    /// A tool call arrived. <paramref name="acting"/>: it changes something (starts a task). <paramref name="looking"/>:
    /// it only reads the screen (counts as progress during a task). Other tools (drawing, memory) are just tracked.
    /// </summary>
    public void ToolCalled(bool acting, bool looking, TimeSpan now = default)
    {
        lock (gate)
        {
            inFlight++;
            dueAt = null;
            turnOpen = true;
            lastModelActivity = now;
            ignoreEarlierResults = false;
            if (acting)
            {
                active = true;
                waitingForUser = false;
            }

            if (active && (acting || looking))
            {
                steps++;
                nudgesInARow = 0;
            }
        }
    }

    /// <summary>
    /// A tool call's result went back to the model. <paramref name="silent"/>: it went back without prompting a reply
    /// (an action or a look), so a step turn should follow once nothing else is running.
    /// </summary>
    public void ResultSent(TimeSpan now, bool silent = false)
    {
        lock (gate)
        {
            inFlight = Math.Max(0, inFlight - 1);
            if (silent && !ignoreEarlierResults)
            {
                stepPending = true;
            }

            if (inFlight > 0)
            {
                return;
            }

            if (stepPending)
            {
                stepDueAt = now + StepDelay;
                dueAt = null;
            }
            else if (active && !turnOpen && !waitingForUser)
            {
                dueAt = now + QuietAfterResult;
            }
        }
    }

    /// <summary>The model is replying (audio or words): no reminder while it's busy.</summary>
    public void ModelActive(TimeSpan now = default)
    {
        lock (gate)
        {
            turnOpen = true;
            lastModelActivity = now;
            dueAt = null;
        }
    }

    /// <summary>The model's turn ended. <paramref name="saidThisTurn"/> is what it said in the turn, if anything.</summary>
    public void TurnComplete(TimeSpan now, string? saidThisTurn)
    {
        lock (gate)
        {
            turnOpen = false;
            if (!active || inFlight > 0 || waitingForUser || stepPending)
            {
                return;
            }

            // A question for you ("Which one do you mean?") waits for your answer.
            if (saidThisTurn?.TrimEnd().EndsWith('?') == true)
            {
                waitingForUser = true;
                dueAt = null;
                return;
            }

            dueAt = now + QuietAfterTurn;
        }
    }

    /// <summary>
    /// You spoke or typed: your turn carries the latest frames and the model answers you, so no step turn is needed;
    /// reminders wait until the model acts again.
    /// </summary>
    public void UserSpoke(TimeSpan now)
    {
        lock (gate)
        {
            userSpokeAt = now;
            stepPending = false;
            if (active)
            {
                waitingForUser = true;
                dueAt = null;
                resumePending = false;
            }
        }
    }

    /// <summary>
    /// You handed control back after taking over the mouse or keyboard (Continue). If you said it aloud, the model heard
    /// you and replies itself; otherwise Saraj tells it.
    /// </summary>
    public void Continued(TimeSpan now)
    {
        lock (gate)
        {
            if (!active)
            {
                return;
            }

            waitingForUser = false;
            if (userSpokeAt is { } spoke && now - spoke < HeardContinue)
            {
                return;
            }

            resumePending = true;
            dueAt = now + ResumeDelay;
        }
    }

    /// <summary>
    /// The model called task_done, you stopped Saraj, or the session ended. Results of calls made before now don't
    /// prompt another step.
    /// </summary>
    public void End()
    {
        lock (gate)
        {
            active = false;
            steps = 0;
            nudgesInARow = 0;
            waitingForUser = false;
            resumePending = false;
            stepPending = false;
            ignoreEarlierResults = true;
            dueAt = null;
        }
    }

    /// <summary>The session ended: nothing is in flight any more either.</summary>
    public void Reset()
    {
        lock (gate)
        {
            End();
            ignoreEarlierResults = false;
            inFlight = 0;
            turnOpen = false;
            userSpokeAt = null;
        }
    }

    /// <summary>
    /// What to do now. <paramref name="blocked"/>: something rules out sending at this moment (you're talking, actions
    /// are paused, a budget question is open); it waits. <paramref name="replyPlaying"/>: Saraj's last reply is still
    /// being spoken. A step turn goes out anyway (its reply is queued behind), so a task doesn't wait on narration;
    /// reminders and resumes wait for it to finish.
    /// </summary>
    public TaskLoopStep Check(TimeSpan now, bool blocked, bool replyPlaying = false)
    {
        lock (gate)
        {
            var busy = inFlight > 0 || (turnOpen && now - lastModelActivity < SilentTurnLimit);
            if (resumePending && active)
            {
                if (blocked || replyPlaying || busy || dueAt is not { } resumeAt || now < resumeAt)
                {
                    return TaskLoopStep.Nothing;
                }

                resumePending = false;
                stepPending = false;
                dueAt = null;
                nudgesInARow = 0;
                return TaskLoopStep.Resume;
            }

            if (stepPending)
            {
                if (blocked || busy || now < stepDueAt)
                {
                    return TaskLoopStep.Nothing;
                }

                stepPending = false;
                dueAt = null;
                return TaskLoopStep.Step;
            }

            if (!active || dueAt is not { } due || now < due)
            {
                return TaskLoopStep.Nothing;
            }

            if (blocked || replyPlaying || busy)
            {
                dueAt = blocked || replyPlaying ? now + Recheck : null;
                return TaskLoopStep.Nothing;
            }

            dueAt = null;
            if (steps >= MaxSteps)
            {
                End();
                return TaskLoopStep.GiveUpTooLong;
            }

            if (nudgesInARow >= MaxNudgesInARow)
            {
                End();
                return TaskLoopStep.GiveUpNoProgress;
            }

            nudgesInARow++;
            return TaskLoopStep.Nudge;
        }
    }
}
