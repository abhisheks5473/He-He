namespace Saraj.Core.Usage;

public enum BudgetPeriod
{
    Day,
    Week,
}

/// <summary>What Saraj should do after a budget check, from nothing to ending the session.</summary>
public enum BudgetStep
{
    None,

    /// <summary>A short notice that closes by itself after 20 seconds.</summary>
    Notice,

    /// <summary>The first time at 50% or more in a period: pause work and listening, and ask whether to go on.</summary>
    AskHalf,

    /// <summary>At 100%: ask before spending more.</summary>
    AskOver,

    /// <summary>At 100% with the hard cap on: end the session and don't start another this period.</summary>
    EndAtCap,
}

/// <summary>Where one budget stands.</summary>
/// <param name="HoursLeft">Estimated session hours left at the recent cost per minute; null when there's no rate yet.</param>
public sealed record BudgetStanding(BudgetPeriod Period, decimal Spent, decimal Budget, int Percent, double? HoursLeft)
{
    public string Name => BudgetWatcher.Name(Period);
}

/// <summary>The outcome of a check: what to do, and the sentence to show.</summary>
public sealed record BudgetCheck(BudgetStep Step, string Message, BudgetStanding? Standing = null)
{
    public static readonly BudgetCheck Nothing = new(BudgetStep.None, "");

    /// <summary>The budget periods a question covers; its answer is kept for each.</summary>
    public IReadOnlyList<string> PeriodKeys { get; init; } = [];
}

/// <summary>
/// The budget rules. Notices at 10, 20, 30 and 40 percent; the first time at 50% or more in a period, Saraj pauses
/// and asks, once per period; after you go on, notices at 60, 70, 80 and 90 percent; at 100% it asks before spending
/// more, or ends the session if the hard cap is on. A question stays until you answer it: nothing restarts by itself,
/// even if the period ends while it waits. Checked before a session starts and about once a minute during one.
/// </summary>
public sealed class BudgetWatcher(UsageLedger ledger)
{
    private static readonly int[] EarlyNotices = [10, 20, 30, 40];
    private static readonly int[] LateNotices = [60, 70, 80, 90];

    private readonly Lock gate = new();
    private BudgetCheck? pending;

    /// <summary>The question waiting for your answer, if any. While it waits, no session starts.</summary>
    public BudgetCheck? Pending
    {
        get
        {
            lock (gate)
            {
                return pending;
            }
        }
    }

    public static string Name(BudgetPeriod period) => period == BudgetPeriod.Day ? "today's budget" : "this week's budget";

    /// <summary>Where each budget you set stands now.</summary>
    public IReadOnlyList<BudgetStanding> Standings(UsageSettings settings, DateTimeOffset now, decimal? costPerMinute)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var list = new List<BudgetStanding>();
        foreach (var (period, budget) in Budgets(settings))
        {
            var spent = ledger.Spent(period, now);
            var percent = (int)Math.Floor(spent / budget * 100);
            double? hours = costPerMinute is > 0m ? (double)(Math.Max(0, budget - spent) / costPerMinute.Value / 60) : null;
            list.Add(new BudgetStanding(period, spent, budget, percent, hours));
        }

        return list;
    }

    /// <summary>
    /// Checks the budgets and says what to do. A question (<see cref="BudgetStep.AskHalf"/> or
    /// <see cref="BudgetStep.AskOver"/>) becomes <see cref="Pending"/> until <see cref="Answer"/>; nothing else is
    /// reported while one waits. A notice is reported once per threshold and period.
    /// </summary>
    public BudgetCheck Check(UsageSettings settings, DateTimeOffset now, decimal? costPerMinute)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate)
        {
            if (pending is not null)
            {
                return BudgetCheck.Nothing;
            }

            var standings = Standings(settings, now, costPerMinute);
            if (standings.Count == 0)
            {
                return BudgetCheck.Nothing;
            }

            // The most serious step across the budgets wins; a question covers every budget that needs the same one.
            var steps = standings.Select(s => (Standing: s, Key: UsageLedger.PeriodKey(s.Period, now), Step: StepFor(s, ledger.State(UsageLedger.PeriodKey(s.Period, now)), settings.HardCap))).ToList();
            var worst = steps.MaxBy(s => s.Step);
            switch (worst.Step)
            {
                case BudgetStep.EndAtCap:
                    return new BudgetCheck(BudgetStep.EndAtCap, CapMessage(worst.Standing), worst.Standing);

                case BudgetStep.AskOver or BudgetStep.AskHalf:
                    pending = new BudgetCheck(worst.Step, worst.Step == BudgetStep.AskOver ? OverMessage(worst.Standing) : HalfMessage(worst.Standing), worst.Standing)
                    {
                        PeriodKeys = steps.Where(s => s.Step == worst.Step).Select(s => s.Key).ToList(),
                    };
                    return pending;

                case BudgetStep.Notice:
                    var state = ledger.State(worst.Key);
                    state.LastNotice = Threshold(worst.Standing.Percent, state)!.Value;
                    ledger.Touch();
                    return new BudgetCheck(BudgetStep.Notice, NoticeMessage(worst.Standing), worst.Standing);

                default:
                    return BudgetCheck.Nothing;
            }
        }
    }

    /// <summary>
    /// Your answer to the pending question. The 50% question is asked once per period whatever you answer. Going over
    /// is remembered only if you said yes; if you said no, Saraj asks again before the next session.
    /// </summary>
    public void Answer(bool keepGoing)
    {
        lock (gate)
        {
            if (pending is not { } question)
            {
                return;
            }

            foreach (var key in question.PeriodKeys)
            {
                var state = ledger.State(key);
                state.HalfAsked = true;
                if (question.Step == BudgetStep.AskOver)
                {
                    state.OverApproved |= keepGoing;
                    state.LastNotice = 100;
                }
                else
                {
                    // No notice right after the question for the level it was asked at.
                    state.LastNotice = Math.Max(state.LastNotice, Math.Min(90, (question.Standing?.Percent ?? 50) / 10 * 10));
                }
            }

            pending = null;
            ledger.Touch();
        }
    }

    /// <summary>Why a new session can't start now, or null. A hard cap that's reached, or a question that waits, stops it.</summary>
    public string? BlocksStart(UsageSettings settings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (Pending is { } question)
        {
            return "Saraj is waiting for your answer about the budget.";
        }

        if (!settings.HardCap)
        {
            return null;
        }

        var used = Standings(settings, now, null).FirstOrDefault(s => s.Spent >= s.Budget);
        return used is null ? null : CapMessage(used);
    }

    private static BudgetStep StepFor(BudgetStanding standing, BudgetPeriodState state, bool hardCap)
    {
        if (standing.Spent >= standing.Budget)
        {
            if (hardCap)
            {
                return BudgetStep.EndAtCap;
            }

            if (!state.OverApproved)
            {
                return BudgetStep.AskOver;
            }

            return BudgetStep.None;
        }

        if (standing.Percent >= 50 && !state.HalfAsked)
        {
            return BudgetStep.AskHalf;
        }

        return Threshold(standing.Percent, state) is null ? BudgetStep.None : BudgetStep.Notice;
    }

    /// <summary>The highest notice threshold reached and not yet shown; 60–90 only after the 50% question.</summary>
    private static int? Threshold(int percent, BudgetPeriodState state)
    {
        var candidates = state.HalfAsked ? EarlyNotices.Concat(LateNotices) : EarlyNotices;
        var reached = candidates.Where(t => t <= percent && t > state.LastNotice).ToList();
        return reached.Count == 0 ? null : reached.Max();
    }

    private static IEnumerable<(BudgetPeriod Period, decimal Budget)> Budgets(UsageSettings settings)
    {
        if (settings.DailyBudget is { } day)
        {
            yield return (BudgetPeriod.Day, day);
        }

        if (settings.WeeklyBudget is { } week)
        {
            yield return (BudgetPeriod.Week, week);
        }
    }

    private static string Of(BudgetStanding s) => $"{Money.Format(s.Spent)} of {Money.Format(s.Budget)}";

    private static string Left(BudgetStanding s) => s.HoursLeft is { } hours ? $", {Money.Hours(hours)} left at your recent rate" : "";

    private static string NoticeMessage(BudgetStanding s) => $"You've used {s.Percent}% of {s.Name} ({Of(s)}){Left(s)}.";

    private static string HalfMessage(BudgetStanding s) => $"You've used {s.Percent}% of {s.Name} ({Of(s)}){Left(s)}. Saraj has paused. Keep going?";

    private static string OverMessage(BudgetStanding s) => $"You've reached {s.Name} ({Of(s)}). Going on costs more than you planned. Keep going anyway?";

    private static string CapMessage(BudgetStanding s) =>
        $"{char.ToUpperInvariant(s.Name[0])}{s.Name[1..]} ({Money.Format(s.Budget)}) is used up, so Saraj won't start a session until {(s.Period == BudgetPeriod.Day ? "tomorrow" : "Monday")}. You can raise it in Settings → Usage.";
}
