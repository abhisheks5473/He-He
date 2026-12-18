using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using Saraj.App.Overlay;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Audio;
using Saraj.Core.Logging;
using Saraj.Core.Overlay;
using Saraj.Core.Safety;
using Saraj.Core.Settings;
using Saraj.Platform.Audio;
using Saraj.Platform.Capture;
using Saraj.Platform.Display;
using Saraj.Platform.Input;
using Saraj.Platform.Security;
using Saraj.Platform.Session;
using Saraj.Providers.Claude;
using Saraj.Providers.Gemini;
using Saraj.Providers.Transport;

namespace Saraj.App.Agent;

/// <summary>What the panel should show about the conversation.</summary>
/// <param name="Status">A short line about the connection, or a problem.</param>
/// <param name="IsProblem">True when something needs the user's attention.</param>
/// <param name="NeedsSettings">True when the fix is in Settings → Connection.</param>
/// <param name="Review">An action waiting for your approval, shown as a card.</param>
/// <param name="Paused">Why Saraj isn't acting right now, if it's paused.</param>
/// <param name="Acting">True while Saraj is in the middle of a task (Stop shows).</param>
internal sealed record ConversationView(
    string Status,
    string? You,
    string? Saraj,
    bool IsProblem = false,
    bool NeedsSettings = false,
    ReviewRequest? Review = null,
    PauseReason Paused = PauseReason.None,
    bool Acting = false,
    Saraj.Core.Usage.BudgetCheck? Budget = null);

/// <summary>
/// Runs the conversation with the chosen provider. On the live provider, one session carries both voice and typing:
/// microphone audio (through the echo gate), screen frames (at most one a second, unchanged frames skipped) and
/// typed text go out; reply audio is played and transcripts are shown. The session starts when you start voice or
/// send text, and ends when the panel closes, Windows locks, or after a few minutes of quiet.
/// On the turn-based provider, each typed question goes with a fresh screenshot and the reply is shown as text.
/// </summary>
internal sealed class ConversationController : IAsyncDisposable
{
    /// <summary>A session with no speech, typing or reply for this long is closed to save cost.</summary>
    public static readonly TimeSpan QuietLimit = TimeSpan.FromMinutes(3);

    /// <summary>Microphone audio kept while connecting, so the words that start a session aren't lost.</summary>
    private const int ConnectingPreRollBytes = 16000 * 2 * 6;

    /// <summary>Audio kept with no session, so the start of the words that wake one up is sent too.</summary>
    private const int IdlePreRollBytes = 16000 * 2 / 2;

    /// <summary>Most tool-call rounds for one typed request on the turn-based provider.</summary>
    private const int MaxClaudeSteps = 25;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private readonly Func<SarajSettings> settings;
    private readonly Func<bool> voiceWanted;
    private readonly VoiceEngine voice;
    private readonly ScreenStreamer streamer;
    private readonly ActionRunner actions;
    private readonly EchoGate echoGate = new();
    private readonly TranscriptLog transcript = new();
    private readonly LatencyTracker latency = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Lock gate = new();
    private readonly Lock preRollGate = new();
    private readonly List<byte[]> preRoll = [];
    private readonly Timer quietTimer;
    private readonly GeminiKeyEndpoint geminiEndpoint;
    private GeminiLiveSession? live;
    private Task? starting;
    private ClaudeTurnSession? turns;
    private CancellationTokenSource claudeStop = new();
    private readonly Timer tickTimer;
    private InputHooks? hooks;
    private int reviewTextStart;
    private int controlTextStart;
    private readonly OverlayBoard board;
    private readonly Saraj.Core.Memory.MemoryBook memory;
    private readonly Timer answerTimer;
    private BadgeState badge;
    private volatile bool claudeBusy;
    private int preRollBytes;
    private bool locked;
    private UsageReport? lastUsage;
    private int usageReports;
    private string? status;
    private readonly UsageCoordinator meter;
    private bool mutedForBudget;

    /// <summary>Keeps a live task going when the model's turn ends before it calls task_done.</summary>
    private readonly TaskLoop task = new();

    /// <summary>What Saraj said in the current turn (guarded by <see cref="transcript"/>), to tell whether it asked you something.</summary>
    private readonly System.Text.StringBuilder turnWords = new();
    private PauseReason lastPause;

    /// <summary>Frames sent to the current live session (reset when one starts).</summary>
    private int framesThisSession;

    /// <summary>For the step timings in the log: when the last tool result went back, and when the last step turn went out.</summary>
    private TimeSpan lastResultAt;
    private long stepTurnAtTicks;

    /// <summary>Frames per second while Windows battery saver is on (and Saraj is set to save battery).</summary>
    public const double BatteryFramesPerSecond = 0.5;

    /// <param name="voiceWanted">True when the panel is listening (not a Settings microphone test).</param>
    /// <param name="saveBattery">True while battery saver is on and Saraj should send fewer frames.</param>
    public ConversationController(Func<SarajSettings> settings, VoiceEngine voice, SessionWatcher session, Func<bool> voiceWanted, OverlayBoard board, Saraj.Core.Memory.MemoryBook memory, UsageCoordinator meter, Func<bool> saveBattery)
    {
        this.memory = memory;
        this.settings = settings;
        this.board = board;
        this.voiceWanted = voiceWanted;
        this.voice = voice;
        this.meter = meter;
        meter.QuestionChanged += (_, question) => OnBudgetQuestion(question);
        meter.EndRequested += (_, why) => EndForBudget(why);
        streamer = new ScreenStreamer(() => saveBattery() ? settings().Capture.WithAtMost(BatteryFramesPerSecond) : settings().Capture);
        streamer.FrameSent += (_, frame) =>
        {
            actions!.NoteFrame(frame.Geometry);
            if (live is { State: LiveSessionState.Live } session)
            {
                session.SendFrame(frame.Jpeg);
                Interlocked.Increment(ref framesThisSession);
            }
        };
        actions = new ActionRunner(settings, streamer, clock, SecondCheck, RecentWords, board, memory);
        actions.TextChatRequested += (_, topic) => TextChatRequested?.Invoke(this, topic);
        answerTimer = new Timer(_ => board.Remove(OverlayBoard.AnswerId), null, Timeout.Infinite, Timeout.Infinite);
        actions.Activity += (_, activity) => Publish(activity.Text, problem: activity.IsProblem);
        actions.Reviews.Changed += (_, review) => OnReviewChanged(review);
        actions.TaskDone += (_, outcome) =>
        {
            task.End();
            Publish(outcome switch { TaskOutcome.NeedUser => "Waiting for you.", TaskOutcome.Stuck => "Saraj couldn't finish that.", _ => "Done." });
        };
        actions.Arbiter.Changed += (_, reason) =>
        {
            // Continue after you took over the mouse or keyboard: the model is told, since nothing else would wake it.
            if (reason != PauseReason.None)
            {
                lastPause = reason;
            }
            else if (lastPause == PauseReason.YourInput)
            {
                lastPause = PauseReason.None;
                task.Continued(clock.Elapsed);
            }

            Publish(null);
        };
        actions.Arbiter.StopRequested += (_, why) =>
        {
            task.End();
            Interlocked.Exchange(ref claudeStop, new CancellationTokenSource()).Cancel();
            Publish($"Stopped ({why}).");
        };
        tickTimer = new Timer(_ =>
        {
            actions.Arbiter.Tick(clock.Elapsed);
            UpdateBadge();
            CheckTask();
        }, null, 100, 100);
        voice.Snap += (_, _) => actions.Reviews.Approve("with a snap", deliberate: false);
        geminiEndpoint = new GeminiKeyEndpoint(() => ReadKey(SecretKind.GeminiApiKey), Http);
        quietTimer = new Timer(_ => OnQuiet(), null, Timeout.Infinite, Timeout.Infinite);

        voice.AudioCaptured += OnAudioCaptured;
        voice.StateChanged += OnVoiceStateChanged;
        voice.SpeechStarted += OnSpeechStarted;
        voice.SpeechEnded += OnSpeechEnded;
        session.LockChanged += (_, isLocked) => OnLockChanged(isLocked);
        locked = session.IsLocked;
    }

    /// <summary>Raised on a background thread whenever there is something new to show.</summary>
    public event EventHandler<ConversationView>? Updated;

    /// <summary>The activity badge should change. Raised on a background thread.</summary>
    public event EventHandler<BadgeState>? BadgeChanged;

    /// <summary>The model opened the text chat window (with an optional topic).</summary>
    public event EventHandler<string?>? TextChatRequested;

    public ProviderKind Provider => settings().Provider.Provider;

    public bool IsLive => live is { State: LiveSessionState.Live or LiveSessionState.Reconnecting or LiveSessionState.Connecting };

    public LatencySummary? Latency => latency.Summary();

    /// <summary>Starts a live session if one isn't running. Does nothing on the turn-based provider.</summary>
    public Task EnsureLiveAsync()
    {
        if (Provider != ProviderKind.GeminiLive || locked)
        {
            return Task.CompletedTask;
        }

        lock (gate)
        {
            if (live is not null)
            {
                return starting ?? Task.CompletedTask;
            }
        }

        // Budgets are checked before anything is sent: a hard cap or a question waiting stops the session starting.
        if (meter.BeforeStart() is { } blocked)
        {
            ClearPreRoll();
            Publish(blocked, problem: meter.Watcher.Pending is null);
            return Task.CompletedTask;
        }

        lock (gate)
        {
            if (live is not null)
            {
                return starting ?? Task.CompletedTask;
            }

            starting = StartLiveAsync();
            return starting;
        }
    }

    /// <summary>Your answer to the budget question in the panel. Saraj doesn't restart by itself either way.</summary>
    public async Task AnswerBudgetAsync(bool keepGoing)
    {
        meter.Answer(keepGoing);
        if (keepGoing && mutedForBudget)
        {
            await voice.UnmuteAsync();
        }

        mutedForBudget = false;
        Publish(keepGoing ? "Go ahead: speak or type to carry on." : "Stopped for now. Speak or type when you want Saraj again.");
    }

    /// <summary>You typed something and pressed Enter.</summary>
    public async Task SendTextAsync(string text)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return;
        }

        lock (transcript)
        {
            transcript.AddTyped(text);
        }
        if (Provider == ProviderKind.ClaudeTurns)
        {
            StopActing("you asked something new"); // a new request replaces a task still running
            await AskClaudeAsync(text);
            return;
        }

        if (live is null)
        {
            Publish("Connecting…");
        }

        await EnsureLiveAsync();
        var session = live;
        if (session is null)
        {
            return; // The reason is already on show.
        }

        await voice.EnsureSpeakerAsync();

        // Your text's turn carries the frames sent since the last turn. Right after the session starts there are none
        // yet, so send one first, or the model would answer without seeing the screen.
        if (Volatile.Read(ref framesThisSession) == 0)
        {
            await actions.SendFreshFrameAsync(settle: false, CancellationToken.None);
            await Task.Delay(TaskLoop.StepDelay);
        }

        latency.UserFinished(clock.Elapsed);
        task.UserSpoke(clock.Elapsed);
        session.SendText(text);
        ResetQuietTimer();
        Publish("Thinking…");
    }

    /// <summary>The panel closed: end the session so nothing streams in the background.</summary>
    public async Task PanelHiddenAsync()
    {
        StopActing("the panel closed");
        await CloseLiveAsync("Session ended when the panel closed.");
        meter.SessionEnded();
    }

    /// <summary>Provider, model or key changed: the next question starts a fresh session with them.</summary>
    public async Task RestartAsync()
    {
        StopActing("settings changed");
        actions.NewSession();
        turns?.Dispose();
        turns = null;
        await CloseLiveAsync("Connection settings changed. The next question starts a new session.");
        meter.SessionEnded();
    }

    /// <summary>
    /// Checks the chosen provider with the saved key: a live session that opens and closes at once (no audio or
    /// screen sent), or a model lookup on the turn-based provider. Returns a sentence for the user.
    /// </summary>
    public async Task<(bool Ok, string Message)> TestAsync()
    {
        var provider = settings().Provider;
        var watch = Stopwatch.StartNew();
        if (provider.Provider == ProviderKind.ClaudeTurns)
        {
            var key = ReadKey(SecretKind.AnthropicApiKey);
            if (key is null)
            {
                return (false, "No Anthropic key saved yet.");
            }

            try
            {
                var model = await ClaudeClientFactory.Create(key).Models.Retrieve(provider.ClaudeModel);
                return (true, $"Anthropic accepted the key and offers {model.ID} ({watch.ElapsedMilliseconds} ms). No tokens were used.");
            }
            catch (Anthropic.Exceptions.AnthropicApiException ex)
            {
                return (false, ClaudeTurnSession.Describe(ex).Message);
            }
            catch (HttpRequestException)
            {
                return (false, "Couldn't reach Anthropic. Check your internet connection.");
            }
        }

        if (ReadKey(SecretKind.GeminiApiKey) is null)
        {
            return (false, "No Gemini key saved yet.");
        }

        var options = new GeminiLiveOptions { Model = provider.LiveModel, Voice = provider.LiveVoice, FrameDetail = provider.FrameDetail, SystemInstruction = "Connection test." };
        await using var session = new GeminiLiveSession(options, geminiEndpoint, () => new WebSocketTransport());
        try
        {
            await session.StartAsync();
            var ms = watch.ElapsedMilliseconds;
            await session.CloseAsync();
            return (true, $"Connected to {provider.LiveModel} in {ms} ms and closed again. Nothing from your screen or microphone was sent.");
        }
        catch (LiveSessionException ex)
        {
            return (false, ex.Ended.Message + (ex.Ended.Detail is null ? "" : $" ({ex.Ended.Detail})"));
        }
    }

    public async ValueTask DisposeAsync()
    {
        voice.AudioCaptured -= OnAudioCaptured;
        voice.StateChanged -= OnVoiceStateChanged;
        voice.SpeechStarted -= OnSpeechStarted;
        voice.SpeechEnded -= OnSpeechEnded;
        StopActing("Saraj is closing");
        StopHooks();
        await tickTimer.DisposeAsync();
        await answerTimer.DisposeAsync();
        await CloseLiveAsync(null);
        actions.Dispose();
        await streamer.DisposeAsync();
        await quietTimer.DisposeAsync();
        turns?.Dispose();
        claudeStop.Dispose();
    }

    private async Task StartLiveAsync()
    {
        var all = settings();
        var provider = all.Provider;
        var options = new GeminiLiveOptions
        {
            Model = provider.LiveModel,
            Voice = provider.LiveVoice,
            FrameDetail = ModelSpeedPreset.LiveDetail(provider),
            SilenceDurationMs = ModelSpeedPreset.EndOfSpeechMs(provider, all.Voice.EndOfSpeechMs),
            SystemInstruction = StandingInstructions.Build(Abilities(), provider.CustomInstructions, DateTimeOffset.Now, memory: memory.ForInstructions()),
            Tools = ToolCatalog.LiveDeclarations(all.Actions.LiveCoordinates, act: all.Actions.Enabled, handOff: all.Actions.HandOffCommand is not null),
        };
        var session = new GeminiLiveSession(options, geminiEndpoint, () => new WebSocketTransport());
        session.AudioReceived += OnReplyAudio;
        session.Transcript += OnTranscript;
        session.Interrupted += OnInterrupted;
        session.TurnComplete += OnTurnComplete;
        session.ToolCallRequested += OnToolCall;
        session.ToolCallsCancelled += (_, ids) => actions.Cancel(ids);
        session.Usage += OnUsage;
        session.StateChanged += OnLiveStateChanged;
        session.Ended += OnLiveEnded;
        live = session;
        lastUsage = null;
        usageReports = 0;
        Publish("Connecting…");

        try
        {
            await session.StartAsync();
        }
        catch (LiveSessionException ex)
        {
            Log.Warn($"Live session didn't start: {ex.Ended.Reason} {ex.Ended.Detail}");
            lock (gate)
            {
                live = null;
                starting = null;
            }

            ClearPreRoll();
            await session.DisposeAsync();
            Publish(ex.Ended.Message, problem: true, needsSettings: ex.Ended.Reason is SessionEndReason.NotAuthorized or SessionEndReason.Rejected);
            return;
        }

        Interlocked.Exchange(ref framesThisSession, 0);
        meter.SessionStarted(provider.LiveModel, endsWhenQuiet: false);
        streamer.Start();
        actions.NewSession();
        if (all.Actions.Enabled)
        {
            StartHooks();
        }

        if (voice.State == VoiceState.Listening)
        {
            Publish("Live. Speak or type; Saraj sees your screen.");
        }

        ResetQuietTimer();
        lock (gate)
        {
            starting = null;
        }
    }

    private async Task CloseLiveAsync(string? message)
    {
        GeminiLiveSession? session;
        lock (gate)
        {
            session = live;
        }

        if (session is not null)
        {
            if (starting is { } pending)
            {
                await pending;
                if (!ReferenceEquals(live, session))
                {
                    return; // It never started; its reason is already on show.
                }
            }

            await session.CloseAsync();
            if (message is not null)
            {
                Publish(message);
            }
        }
    }

    private async Task AskClaudeAsync(string text)
    {
        var key = ReadKey(SecretKind.AnthropicApiKey);
        if (key is null)
        {
            Publish("Add your Anthropic API key in Settings → Connection to use Claude.", problem: true, needsSettings: true);
            return;
        }

        if (meter.BeforeStart() is { } blocked)
        {
            Publish(blocked, problem: meter.Watcher.Pending is null);
            return;
        }

        var all = settings();
        var provider = all.Provider;
        meter.SessionStarted(provider.ClaudeModel, endsWhenQuiet: true);
        turns ??= new ClaudeTurnSession(
            ClaudeClientFactory.Create(key),
            new ClaudeTurnOptions
            {
                Model = provider.ClaudeModel,
                SystemInstruction = StandingInstructions.Build(Abilities(), provider.CustomInstructions, DateTimeOffset.Now, memory: memory.ForInstructions()),
                ComputerUse = all.Actions.Enabled,
                Tools = ToolCatalog.ForTurns(act: all.Actions.Enabled, handOff: all.Actions.HandOffCommand is not null),
                LowEffort = ModelSpeedPreset.LowEffort(provider),
            });

        var stop = claudeStop.Token;
        claudeBusy = true;
        Publish("Looking at your screen…");
        latency.UserFinished(clock.Elapsed);
        var screenshot = locked ? null : await actions.ScreenshotForTurnAsync(stop);
        Publish("Thinking…");
        try
        {
            var reply = await turns.AskAsync(text, screenshot, stop);
            meter.Add(reply.Usage, provider.ClaudeModel);
            var ms = latency.ReplyStarted(clock.Elapsed);

            // With actions on, Claude works in steps: run its tool calls, send the results with a fresh screenshot,
            // and repeat until it answers without asking for more, or the step limit is reached.
            var steps = 0;
            if (reply.ToolCalls.Count > 0)
            {
                StartHooks();
            }

            while (reply.ToolCalls.Count > 0 && !stop.IsCancellationRequested && steps < MaxClaudeSteps)
            {
                steps++;
                ShowClaudeText(reply.Text);
                var results = await actions.RunTurnAsync(reply.ToolCalls, stop);
                Publish("Thinking…");
                reply = await turns.ContinueAsync(results, stop);
                meter.Add(reply.Usage, provider.ClaudeModel);
            }

            ShowClaudeText(reply.CutShort ? reply.Text + " …" : reply.Text);
            claudeBusy = false;
            actions.Arbiter.TaskEnded();
            if (live is null)
            {
                StopHooks();
            }

            Publish(steps >= MaxClaudeSteps
                ? $"Stopped after {MaxClaudeSteps} steps. Ask again to carry on."
                : ms is null ? "Ready." : $"Answered in {ms / 1000:0.0} s{(steps > 0 ? $", {steps} step{(steps == 1 ? "" : "s")} of actions" : "")}.");
        }
        catch (LiveSessionException ex)
        {
            latency.Cancel();
            Log.Warn($"Claude turn failed: {ex.Ended.Reason} {ex.Ended.Detail}");
            Publish(ex.Ended.Message, problem: true, needsSettings: ex.Ended.Reason is SessionEndReason.NotAuthorized or SessionEndReason.Rejected);
        }
        catch (OperationCanceledException)
        {
            latency.Cancel();
            Publish("Stopped.");
        }
        finally
        {
            claudeBusy = false;
        }
    }

    private void ShowClaudeText(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        lock (transcript)
        {
            transcript.AddReply(text);
        }

        Publish(null);
        ShowAnswer(text);
    }

    /// <summary>The optional second check, when it's on and an Anthropic key is saved.</summary>
    private ClaudeSecondCheck? SecondCheck()
    {
        var actionSettings = settings().Actions;
        if (!actionSettings.SecondCheck || ReadKey(SecretKind.AnthropicApiKey) is not { } key)
        {
            return null;
        }

        var model = actionSettings.SecondCheckModel;
        var check = new ClaudeSecondCheck(ClaudeClientFactory.Create(key), model);
        check.Used += (_, used) => meter.Add(used, model);
        return check;
    }

    /// <summary>A budget question appeared: stop acting, close the microphone and the session, and wait for your answer.</summary>
    private void OnBudgetQuestion(Saraj.Core.Usage.BudgetCheck? question)
    {
        if (question is null)
        {
            Publish(null);
            return;
        }

        StopActing("Saraj paused for your budget");
        Interlocked.Exchange(ref claudeStop, new CancellationTokenSource()).Cancel();
        if (voice.State == VoiceState.Listening)
        {
            voice.Mute();
            mutedForBudget = true;
        }

        _ = CloseLiveAsync(null);
        Publish(question.Message);
    }

    /// <summary>The hard cap was reached: end everything that costs money.</summary>
    private void EndForBudget(string why)
    {
        StopActing("the budget is used up");
        Interlocked.Exchange(ref claudeStop, new CancellationTokenSource()).Cancel();
        _ = CloseLiveAsync(null);
        meter.SessionEnded();
        Publish(why, problem: true);
    }

    /// <summary>Your last few lines, spoken or typed, for the second check.</summary>
    private string RecentWords()
    {
        lock (transcript)
        {
            return string.Join("\n", transcript.Entries.Where(e => e.Speaker == Speaker.User).TakeLast(4).Select(e => "You: " + e.Text));
        }
    }

    /// <summary>Works out the badge from what's going on, and tells the overlay when it changes.</summary>
    private void UpdateBadge()
    {
        var now = clock.Elapsed;
        var next = actions.Arbiter.Paused != PauseReason.None ? BadgeState.Paused
            : actions.Arbiter.InTask(now) ? BadgeState.Acting
            : latency.Waiting || claudeBusy ? BadgeState.Thinking
            : live is { State: LiveSessionState.Live or LiveSessionState.Reconnecting } ? BadgeState.Listening
            : BadgeState.Hidden;
        if (next != badge)
        {
            badge = next;
            BadgeChanged?.Invoke(this, next);
        }
    }

    /// <summary>Saraj's reply as floating text, when Settings → Voice asks for it. Fades out a little after the reply ends.</summary>
    private void ShowAnswer(string? text)
    {
        if (settings().Voice.Replies == ReplyStyle.Spoken || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var window = ForegroundTracker.LastOtherWindow;
        var display = window != IntPtr.Zero ? Displays.FromWindow(window).Bounds : Displays.All()[0].Bounds;
        var style = OverlayStyle.Default;
        var trimmed = text.Length > 1200 ? "…" + text[^1200..] : text;
        var (w, h) = TextMetrics.Measure(trimmed, style.FontSize, 560);
        board.Add(new TextItem(OverlayPlacement.TopCentre(w, h, display), trimmed, style, IsNote: false) { Id = OverlayBoard.AnswerId });
        answerTimer.Change(TimeSpan.FromSeconds(30), Timeout.InfiniteTimeSpan);
    }

    /// <summary>The tray's screen kill switch. Off: no frames, screenshots or close-ups until it's back on.</summary>
    public void SetScreenAllowed(bool allowed)
    {
        streamer.SetPaused(PauseReasons.User, !allowed);
        Log.Info(allowed ? "Screen sharing turned back on." : "Screen sharing turned off from the tray.");
        Publish(allowed
            ? "Saraj can see the screen again."
            : "Screen sharing is off: Saraj sees nothing until you turn it back on in the tray menu.", problem: !allowed);
    }

    /// <summary>The Stop button: ends the task, keeps the session.</summary>
    public void StopActions(string why) => actions.Arbiter.Stop(why);

    /// <summary>Continue (or Enter): Saraj carries on after you took over.</summary>
    public void ContinueActions() => actions.Arbiter.Continue();

    public bool IsPaused => actions.Arbiter.Paused != PauseReason.None;

    public bool ReviewPending => actions.Reviews.Pending is not null;

    public void ApproveReview(string how) => actions.Reviews.Approve(how);

    public void DeclineReview(string how) => actions.Reviews.Decline(how);

    /// <summary>Watches your mouse and keyboard while Saraj may act. Only whether you pressed a key (and if it was Esc) is noted.</summary>
    private void StartHooks()
    {
        lock (gate)
        {
            if (hooks is not null)
            {
                return;
            }

            try
            {
                hooks = InputHooks.Start(clock);
            }
            catch (InvalidOperationException ex)
            {
                Log.Warn($"Input hooks didn't start: {ex.Message}");
                return;
            }

            hooks.Input += (_, e) =>
            {
                // With "keep focus" on, typing into Saraj's own panel is talking to Saraj, not taking over.
                if (e.IsKey && !e.IsEscape && settings().Actions.KeepFocus && Saraj.Platform.Windowing.WindowList.Foreground().IsSaraj)
                {
                    return;
                }

                if (e.IsKey)
                {
                    actions.Arbiter.UserKey(e.At, e.IsEscape);
                }
                else
                {
                    actions.Arbiter.UserInput(e.At);
                }
            };
        }

        Log.Info("Watching for your mouse and keyboard while Saraj can act.");
    }

    private void StopHooks()
    {
        InputHooks? old;
        lock (gate)
        {
            old = hooks;
            hooks = null;
        }

        if (old is not null)
        {
            old.Dispose();
            Log.Info("Stopped watching the mouse and keyboard.");
        }
    }

    private void OnReviewChanged(ReviewRequest? review)
    {
        lock (transcript)
        {
            // Only words said after the card appeared can answer it.
            reviewTextStart = transcript.Last(Speaker.User)?.Length ?? 0;
        }

        Publish(review is null ? null : "Waiting for your approval.");
    }

    /// <summary>"Yes" or "no" for a waiting review; "stop" or "continue" during a task. Only new words count.</summary>
    private void HandleSpokenControl()
    {
        string said;
        lock (transcript)
        {
            said = transcript.Last(Speaker.User) ?? "";
        }

        if (actions.Reviews.Pending is not null)
        {
            actions.Reviews.AnswerSpoken(Since(said, reviewTextStart));
            return;
        }

        if (!actions.Arbiter.InTask(clock.Elapsed) && actions.Arbiter.Paused == PauseReason.None)
        {
            controlTextStart = said.Length;
            return;
        }

        switch (SpokenAnswer.Control(Since(said, controlTextStart)))
        {
            case SpokenCommand.Stop:
                controlTextStart = said.Length;
                actions.Arbiter.Stop("you said stop");
                break;
            case SpokenCommand.Continue:
                controlTextStart = said.Length;
                actions.Arbiter.Continue();
                break;
        }
    }

    /// <summary>The text after <paramref name="start"/>, or all of it when a new line began since.</summary>
    private static string Since(string text, int start) => start > 0 && start <= text.Length ? text[start..] : text;

    private StandingInstructions.Abilities Abilities() =>
        settings().Actions.Enabled ? StandingInstructions.Abilities.Act : StandingInstructions.Abilities.SeeAndTalk;

    /// <summary>Stops any action in progress (live or turn-based) and releases held keys and buttons.</summary>
    private void StopActing(string why)
    {
        task.End();
        actions.StopAll(why);
        var old = Interlocked.Exchange(ref claudeStop, new CancellationTokenSource());
        old.Cancel();
    }

    private async Task RunToolCallAsync(GeminiLiveSession session, ToolCall call)
    {
        // An action's or look's result goes back silently; the step turn that follows prompts the model (see TaskLoop).
        var silent = false;
        try
        {
            var result = await actions.RunLiveAsync(call, session.SendFrame);
            silent = result.Timing == ToolResultTiming.Silent && call.Name != "task_done";
            session.SendToolResult(result);
        }
        catch (Exception ex)
        {
            // Every call gets an answer, or the model would wait for it forever (and so would the task loop).
            Log.Error($"Tool call {call.Name} failed unexpectedly.", ex);
            session.SendToolResult(new ToolResult(call.Id, call.Name, new Dictionary<string, object?> { ["ok"] = false, ["result"] = "Saraj hit an error doing that. Try another way." }));
        }
        finally
        {
            lastResultAt = clock.Elapsed;
            task.ResultSent(clock.Elapsed, silent);
            CheckTask();
            ResetQuietTimer();
        }
    }

    /// <summary>Every quarter second: send a step turn after an action, or remind the model if a task went quiet before task_done.</summary>
    private void CheckTask()
    {
        var session = live;
        if (session is not { State: LiveSessionState.Live })
        {
            return;
        }

        var blocked = voice.IsSpeaking || locked || actions.Arbiter.Paused != PauseReason.None
            || actions.Reviews.Pending is not null || meter.Watcher.Pending is not null;
        switch (task.Check(clock.Elapsed, blocked, replyPlaying: voice.IsPlaying))
        {
            case TaskLoopStep.Step:
                // The action's fresh frame went out before its result; this turn carries it to the model.
                session.SendText(TaskLoop.StepText);
                Interlocked.Exchange(ref stepTurnAtTicks, clock.Elapsed.Ticks);
                Log.Info($"Step timing: step turn sent {(clock.Elapsed - lastResultAt).TotalMilliseconds:0} ms after the result.");
                ResetQuietTimer();
                break;
            case TaskLoopStep.Nudge:
                _ = RemindAsync(session, TaskLoop.NudgeText, "Carrying on with the task…");
                break;
            case TaskLoopStep.Resume:
                _ = RemindAsync(session, TaskLoop.ContinueText, "Carrying on…");
                break;
            case TaskLoopStep.GiveUpNoProgress:
                Log.Info("Task: the model took no step after two reminders; stopped reminding it.");
                Publish("Saraj stopped prompting itself to carry on. If the task isn't finished, tell it what to do next.");
                break;
            case TaskLoopStep.GiveUpTooLong:
                Log.Info($"Task: {TaskLoop.MaxSteps} steps reached; stopped reminding the model.");
                Publish($"Saraj paused after {TaskLoop.MaxSteps} steps. Say \"carry on\" if you want it to keep going.");
                break;
        }
    }

    /// <summary>Sends a fresh frame, then the reminder, so the model's next step starts from the screen as it is.</summary>
    private async Task RemindAsync(GeminiLiveSession session, string text, string newStatus)
    {
        try
        {
            await actions.SendFreshFrameAsync(settle: false, CancellationToken.None);
            if (!ReferenceEquals(live, session) || !task.Active)
            {
                return;
            }

            session.SendText(text);
            Log.Info("Task: reminded the model to carry on.");
            Publish(newStatus);
            ResetQuietTimer();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            Log.Warn($"Couldn't remind the model to carry on: {ex.Message}");
        }
    }

    private void OnAudioCaptured(object? sender, byte[] pcm)
    {
        var session = live;
        lock (preRollGate)
        {
            if (session is not { State: LiveSessionState.Live })
            {
                // Keep a little audio while there's no session (speaking wakes one), more while one connects.
                // During a reconnect audio is dropped: the provider resumes from what it already heard.
                if (session is null || session.State is LiveSessionState.Idle or LiveSessionState.Connecting)
                {
                    var limit = session is null ? IdlePreRollBytes : ConnectingPreRollBytes;
                    preRoll.Add(pcm);
                    preRollBytes += pcm.Length;
                    while (preRollBytes > limit && preRoll.Count > 1)
                    {
                        preRollBytes -= preRoll[0].Length;
                        preRoll.RemoveAt(0);
                    }
                }

                return;
            }

            foreach (var held in preRoll)
            {
                session.SendAudio(held);
            }

            ClearPreRollLocked();
        }

        echoGate.Enabled = !voice.EchoCancelled;
        foreach (var chunk in echoGate.Process(pcm, voice.IsPlaying, voice.IsSpeaking))
        {
            session.SendAudio(chunk);
        }
    }

    private void OnVoiceStateChanged(object? sender, VoiceState state)
    {
        switch (state)
        {
            case VoiceState.Listening when !voiceWanted():
                break;
            case VoiceState.Listening when Provider == ProviderKind.GeminiLive:
                _ = EnsureLiveAsync();
                break;
            case VoiceState.Listening:
                Publish("Voice needs Gemini Live. With Claude, type your question.");
                break;
            case VoiceState.Muted or VoiceState.Off or VoiceState.Unavailable:
                ClearPreRoll();
                live?.EndAudioStream();
                break;
        }
    }

    private void OnSpeechStarted(object? sender, EventArgs e)
    {
        actions.Arbiter.SpeechStarted();
        latency.Cancel();
        ResetQuietTimer();
        if (live is null && voice.State == VoiceState.Listening && voiceWanted() && Provider == ProviderKind.GeminiLive)
        {
            // The session was closed for quiet; speaking picks it up again, and the pre-roll keeps your first words.
            _ = EnsureLiveAsync();
        }
    }

    private void OnSpeechEnded(object? sender, EventArgs e)
    {
        actions.Arbiter.SpeechEnded(clock.Elapsed);
        if (live is not { State: LiveSessionState.Live })
        {
            return;
        }

        // The detector reports the end once the pause has lasted; your words ended that long before.
        latency.UserFinished(clock.Elapsed - TimeSpan.FromMilliseconds(settings().Voice.EndOfSpeechMs));
        Publish("Thinking…");
    }

    private void OnReplyAudio(object? sender, AudioChunk chunk)
    {
        task.ModelActive(clock.Elapsed);
        NoteReplyStarted();
        if (settings().Voice.Replies != ReplyStyle.TextOnly)
        {
            voice.Play(chunk.Pcm16, chunk.SampleRate);
        }

        ResetQuietTimer();
    }

    private void OnTranscript(object? sender, TranscriptPiece piece)
    {
        lock (transcript)
        {
            transcript.Add(piece);
            if (piece.Speaker == Speaker.Saraj)
            {
                turnWords.Append(piece.Text);
            }
        }

        if (piece.Speaker == Speaker.Saraj)
        {
            task.ModelActive(clock.Elapsed);
        }

        if (piece.Speaker == Speaker.Saraj && !voice.HasSpeaker)
        {
            NoteReplyStarted();
        }

        if (piece.Speaker == Speaker.User)
        {
            task.UserSpoke(clock.Elapsed);
            HandleSpokenControl();
        }
        else
        {
            string? reply;
            lock (transcript)
            {
                reply = transcript.Last(Speaker.Saraj);
            }

            ShowAnswer(reply);
        }

        ResetQuietTimer();
        Publish(null);
    }

    private void OnInterrupted(object? sender, EventArgs e)
    {
        // Your voice already paused any action (the local detector is quicker than the provider); the provider's own
        // cancellations stop the calls it dropped, and "stop" said aloud ends the task.
        voice.InterruptPlayback();
        lock (transcript)
        {
            transcript.EndTurn();
            turnWords.Clear();
        }
    }

    private void OnTurnComplete(object? sender, EventArgs e)
    {
        meter.LiveTurnEnded();
        string said;
        lock (transcript)
        {
            transcript.EndTurn();
            said = turnWords.ToString();
            turnWords.Clear();
        }

        task.TurnComplete(clock.Elapsed, said);
        CheckTask();

        // The floating answer stays a little while after the reply ends.
        if (board.Items.Any(i => i.Id == OverlayBoard.AnswerId))
        {
            answerTimer.Change(TimeSpan.FromSeconds(15), Timeout.InfiniteTimeSpan);
        }

        ResetQuietTimer();
    }

    private void OnToolCall(object? sender, ToolCall call)
    {
        if (sender is GeminiLiveSession session)
        {
            task.ToolCalled(ToolCatalog.Acting.Contains(call.Name), ToolCatalog.Looking.Contains(call.Name), clock.Elapsed);
            if (Interlocked.Exchange(ref stepTurnAtTicks, 0) is var stepAt and not 0)
            {
                Log.Info($"Step timing: the model's next call ({call.Name}) came {(clock.Elapsed - TimeSpan.FromTicks(stepAt)).TotalMilliseconds:0} ms after the step turn.");
            }

            // Runs in the background; actions and looks take turns, in the order they came.
            _ = RunToolCallAsync(session, call);
        }
    }

    private void OnUsage(object? sender, UsageReport usage)
    {
        lastUsage = usage;
        usageReports++;
        meter.LiveReport(usage);
    }

    private void OnLiveStateChanged(object? sender, LiveSessionState state)
    {
        if (state == LiveSessionState.Reconnecting)
        {
            Publish("Reconnecting…");
        }
        else if (state == LiveSessionState.Live && sender is GeminiLiveSession { Connections: > 1 })
        {
            Publish("Reconnected.");
        }
    }

    private void OnLiveEnded(object? sender, SessionEnded ended)
    {
        if (sender is not GeminiLiveSession session)
        {
            return;
        }

        lock (gate)
        {
            if (ReferenceEquals(live, session))
            {
                live = null;
            }
        }

        quietTimer.Change(Timeout.Infinite, Timeout.Infinite);
        StopActing("the session ended");
        task.Reset();
        StopHooks();
        latency.Cancel();
        ClearPreRoll();
        voice.InterruptPlayback();
        _ = streamer.StopAsync();
        meter.SessionEnded();
        if (lastUsage is { } usage)
        {
            Log.Info($"Live usage ({usageReports} reports, last): prompt {usage.PromptTokens}, response {usage.ResponseTokens}, total {usage.TotalTokens} tokens; " +
                $"prompt by kind {string.Join(", ", usage.PromptByModality.Select(p => $"{p.Key} {p.Value}"))}.");
        }

        if (latency.Summary() is { } summary)
        {
            Log.Info($"Reply delay so far: median {summary.MedianMs:0} ms, 90th percentile {summary.P90Ms:0} ms, best {summary.BestMs:0} ms, worst {summary.WorstMs:0} ms over {summary.Count} replies.");
        }

        _ = session.DisposeAsync().AsTask();
        if (ended.Reason != SessionEndReason.Closed)
        {
            Publish(ended.Message, problem: ended.Reason is not SessionEndReason.Idle, needsSettings: ended.Reason is SessionEndReason.NotAuthorized or SessionEndReason.Rejected);
        }
    }

    private void OnLockChanged(bool isLocked)
    {
        locked = isLocked;
        streamer.SetPaused(PauseReasons.Locked, isLocked);
        if (isLocked)
        {
            StopActing("Windows locked");
            _ = CloseLiveAsync("Session ended when Windows locked.");
        }
    }

    private void OnQuiet()
    {
        if (live is null || voice.IsPlaying || voice.IsSpeaking)
        {
            ResetQuietTimer();
            return;
        }

        Log.Info("Live: closing after a quiet spell.");
        _ = CloseLiveAsync(voice.State == VoiceState.Listening
            ? "Paused after 3 quiet minutes to save cost. Start talking to pick up again."
            : "Session closed after 3 quiet minutes. Type to start again.");
    }

    private void NoteReplyStarted()
    {
        if (latency.ReplyStarted(clock.Elapsed) is { } ms)
        {
            Log.Info($"Reply started {ms:0} ms after you finished.");
            Publish($"Reply started after {ms / 1000:0.0} s.");
        }
    }

    private void ResetQuietTimer()
    {
        if (live is not null)
        {
            quietTimer.Change(QuietLimit, Timeout.InfiniteTimeSpan);
        }
    }

    private void ClearPreRoll()
    {
        lock (preRollGate)
        {
            ClearPreRollLocked();
        }
    }

    private void ClearPreRollLocked()
    {
        preRoll.Clear();
        preRollBytes = 0;
    }

    private void Publish(string? newStatus, bool problem = false, bool needsSettings = false)
    {
        if (newStatus is not null)
        {
            status = newStatus;
        }

        string? you;
        string? saraj;
        lock (transcript)
        {
            you = transcript.Last(Speaker.User);
            saraj = transcript.Last(Speaker.Saraj);
        }

        UpdateBadge();
        Updated?.Invoke(this, new ConversationView(
            status ?? "", you, saraj, problem, needsSettings, actions.Reviews.Pending, actions.Arbiter.Paused, actions.Arbiter.InTask(clock.Elapsed), meter.Watcher.Pending));
    }

    private static string? ReadKey(SecretKind kind)
    {
        try
        {
            return CredentialStore.Read(kind);
        }
        catch (Win32Exception ex)
        {
            Log.Error("Couldn't read the API key from Windows Credential Manager.", ex);
            return null;
        }
    }
}
