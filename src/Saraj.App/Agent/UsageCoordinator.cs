using System.Diagnostics;
using System.IO;
using Saraj.Core;
using Saraj.Core.Agent;
using Saraj.Core.Logging;
using Saraj.Core.Settings;
using Saraj.Core.Usage;

namespace Saraj.App.Agent;

/// <summary>What the panel shows about the session in progress: time, cost and cost per minute.</summary>
internal sealed record MeterView(TimeSpan Elapsed, decimal Cost, decimal? PerMinute, string? MissingPriceFor)
{
    public string Text => $"{Money.Clock(Elapsed)} · {Money.Format(Cost)}" +
        (PerMinute is { } rate ? $" · {Money.Format(rate)}/min" : "") +
        (MissingPriceFor is null ? "" : " · price unknown");
}

/// <summary>
/// The usage meter: times each session, adds up its cost from the provider's token counts, records it per day,
/// and applies the budget rules before a session starts and about once a minute during one. It also gives the
/// long-session reminders. Costs outside a session (the text chat, a second check) go straight to today's total.
/// </summary>
internal sealed class UsageCoordinator : IDisposable
{
    /// <summary>A Claude "session" (questions while the panel is open) ends after this long without a question.</summary>
    public static readonly TimeSpan TurnSessionQuiet = TimeSpan.FromMinutes(3);

    private static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(1);

    private readonly Func<SarajSettings> settings;
    private readonly string ledgerPath;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Lock gate = new();
    private readonly Lock saveGate = new();
    private readonly Timer tick;
    private SessionMeter? session;
    private string sessionModel = "";
    private bool endsWhenQuiet;
    private TimeSpan lastActivity;
    private TimeSpan nextCheck;
    private TimeSpan nextReminder;
    private decimal recordedCost;
    private TimeSpan recordedTime;

    public UsageCoordinator(Func<SarajSettings> settings, string ledgerPath)
    {
        this.settings = settings;
        this.ledgerPath = ledgerPath;
        Ledger = Load(ledgerPath);
        Ledger.Changed += (_, _) => Save();
        Watcher = new BudgetWatcher(Ledger);
        tick = new Timer(_ => Tick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    /// <summary>A short notice to show for 20 seconds: (title, text).</summary>
    public event EventHandler<(string Title, string Text)>? Notice;

    /// <summary>A budget question appeared (pause work and listening and show it), or was answered (null).</summary>
    public event EventHandler<BudgetCheck?>? QuestionChanged;

    /// <summary>The hard cap was reached during a session: end it, with this message.</summary>
    public event EventHandler<string>? EndRequested;

    /// <summary>The session meter changed (about once a second), or the session ended (null).</summary>
    public event EventHandler<MeterView?>? MeterChanged;

    public UsageLedger Ledger { get; }

    public BudgetWatcher Watcher { get; }

    public bool InSession
    {
        get
        {
            lock (gate)
            {
                return session is not null;
            }
        }
    }

    private UsageSettings Usage => settings().Usage;

    private static DateTimeOffset Now => DateTimeOffset.Now;

    /// <summary>Dollars a minute: the last 7 days on this PC, or this session while there's too little history.</summary>
    public decimal? RecentCostPerMinute()
    {
        lock (gate)
        {
            return Ledger.CostPerMinute(Now) ?? session?.PerMinute(clock.Elapsed);
        }
    }

    /// <summary>
    /// Checks the budgets before a session starts or a paid request is sent. Null means go ahead (after any notice);
    /// otherwise the sentence saying why not: the hard cap is reached, or a question now waits for your answer.
    /// </summary>
    public string? BeforeStart()
    {
        if (Watcher.BlocksStart(Usage, Now) is { } why)
        {
            return why;
        }

        var check = Watcher.Check(Usage, Now, RecentCostPerMinute());
        switch (check.Step)
        {
            case BudgetStep.Notice:
                Notice?.Invoke(this, ("Budget", check.Message));
                return null;
            case BudgetStep.AskHalf or BudgetStep.AskOver:
                Log.Info($"Budget: asking before starting ({check.Step}, {check.Standing?.Percent}% of {check.Standing?.Name}).");
                QuestionChanged?.Invoke(this, check);
                return "Saraj is waiting for your answer about the budget.";
            case BudgetStep.EndAtCap:
                return check.Message;
            default:
                return null;
        }
    }

    /// <summary>A session started. On the turn-based provider it ends by itself after a few quiet minutes.</summary>
    public void SessionStarted(string model, bool endsWhenQuiet)
    {
        lock (gate)
        {
            lastActivity = clock.Elapsed;
            if (session is not null)
            {
                return;
            }

            session = new SessionMeter(clock.Elapsed);
            sessionModel = model;
            this.endsWhenQuiet = endsWhenQuiet;
            recordedCost = 0;
            recordedTime = clock.Elapsed;
            nextCheck = clock.Elapsed + CheckEvery;
            nextReminder = Usage.ReminderMinutes > 0 ? clock.Elapsed + TimeSpan.FromMinutes(Usage.ReminderMinutes) : TimeSpan.MaxValue;
        }

        Log.Info($"Usage: session started on {model}.");
    }

    public void LiveReport(UsageReport usage)
    {
        lock (gate)
        {
            session?.LiveReport(usage, Usage.PriceFor(sessionModel), sessionModel);
            lastActivity = clock.Elapsed;
        }
    }

    public void LiveTurnEnded()
    {
        lock (gate)
        {
            session?.LiveTurnEnded();
        }
    }

    /// <summary>A finished Claude request. Outside a session it's added straight to today's total.</summary>
    public void Add(TurnUsage usage, string model)
    {
        ArgumentNullException.ThrowIfNull(usage);
        lock (gate)
        {
            lastActivity = clock.Elapsed;
            if (session is not null)
            {
                session.Add(usage, Usage.PriceFor(model), model);
                return;
            }
        }

        if (Usage.PriceFor(model) is { } price)
        {
            Ledger.Add(Now, CostCalculator.Turn(usage, price), TimeSpan.Zero);
        }
        else
        {
            Log.Warn($"Usage: no price for {model}, so this request's cost isn't counted.");
        }
    }

    /// <summary>The session ended: its cost and time are recorded and the panel meter hides.</summary>
    public void SessionEnded()
    {
        SessionMeter? ended;
        lock (gate)
        {
            ended = session;
            if (ended is null)
            {
                return;
            }

            ended.LiveTurnEnded(); // a turn cut off mid-way still counts its last report
            FlushLocked();
            session = null;
        }

        var elapsed = ended.Elapsed(clock.Elapsed);
        Log.Info($"Usage: session ended after {Money.Clock(elapsed)}, {ended.Tokens} tokens, about {Money.Format(ended.Cost)}" +
            (ended.MissingPrice ? $" (no price for {ended.MissingModel}, so part of it isn't counted)." : "."));
        MeterChanged?.Invoke(this, null);
    }

    /// <summary>Your answer to the budget question.</summary>
    public void Answer(bool keepGoing)
    {
        var question = Watcher.Pending;
        Watcher.Answer(keepGoing);
        if (question is not null)
        {
            Log.Info($"Budget: you chose to {(keepGoing ? "keep going" : "stop for now")} ({question.Step}).");
        }

        QuestionChanged?.Invoke(this, null);
    }

    /// <summary>Forgets the spending history and budget answers.</summary>
    public void ClearHistory()
    {
        Ledger.Clear();
        Log.Info("Usage history cleared.");
    }

    public void Dispose()
    {
        tick.Dispose();
        SessionEnded();
    }

    private void Tick()
    {
        MeterView view;
        BudgetCheck? check = null;
        string? reminder = null;
        var endQuiet = false;
        lock (gate)
        {
            if (session is not { } meter)
            {
                return;
            }

            var now = clock.Elapsed;
            if (endsWhenQuiet && now - lastActivity > TurnSessionQuiet)
            {
                endQuiet = true;
            }

            if (now >= nextCheck)
            {
                nextCheck = now + CheckEvery;
                FlushLocked();
                check = Watcher.Check(Usage, Now, Ledger.CostPerMinute(Now) ?? meter.PerMinute(now));
            }

            if (now >= nextReminder)
            {
                nextReminder = now + TimeSpan.FromMinutes(Math.Max(1, Usage.ReminderMinutes));
                reminder = $"Saraj has been running for {Money.Span(meter.Elapsed(now))}; this session so far is about {Money.Format(meter.Cost)}. Close the panel to end it.";
            }

            view = new MeterView(meter.Elapsed(now), meter.Cost, meter.PerMinute(now), meter.MissingPrice ? meter.MissingModel : null);
        }

        if (endQuiet)
        {
            SessionEnded();
            return;
        }

        MeterChanged?.Invoke(this, view);
        if (reminder is not null && Usage.ReminderMinutes > 0)
        {
            Notice?.Invoke(this, ("Still running", reminder));
        }

        switch (check?.Step)
        {
            case BudgetStep.Notice:
                Notice?.Invoke(this, ("Budget", check.Message));
                break;
            case BudgetStep.AskHalf or BudgetStep.AskOver:
                Log.Info($"Budget: pausing to ask ({check.Step}, {check.Standing?.Percent}% of {check.Standing?.Name}).");
                QuestionChanged?.Invoke(this, check);
                break;
            case BudgetStep.EndAtCap:
                Log.Info($"Budget: hard cap reached ({check.Standing?.Name}); ending the session.");
                EndRequested?.Invoke(this, check.Message);
                break;
        }
    }

    /// <summary>Records cost and time since the last flush.</summary>
    private void FlushLocked()
    {
        if (session is not { } meter)
        {
            return;
        }

        var cost = meter.Cost;
        var now = clock.Elapsed;
        Ledger.Add(Now, cost - recordedCost, now - recordedTime);
        recordedCost = cost;
        recordedTime = now;
    }

    private static UsageLedger Load(string path)
    {
        try
        {
            return File.Exists(path) ? UsageLedger.FromJson(File.ReadAllText(path)) : new UsageLedger();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't read the usage history ({ex.Message}); starting a new one.");
            return new UsageLedger();
        }
    }

    private void Save()
    {
        lock (saveGate)
        {
            SaveLocked();
        }
    }

    private void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ledgerPath)!);
            var temp = ledgerPath + ".tmp";
            File.WriteAllText(temp, Ledger.ToJson());
            File.Move(temp, ledgerPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't save the usage history: {ex.Message}");
        }
    }
}
