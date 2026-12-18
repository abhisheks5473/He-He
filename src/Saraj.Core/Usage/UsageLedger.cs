using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Saraj.Core.Usage;

/// <summary>What one day cost, and how long sessions ran, on this PC.</summary>
public sealed class UsageDay
{
    /// <summary>The local date, as yyyy-MM-dd.</summary>
    public string Date { get; set; } = "";

    public decimal Dollars { get; set; }

    public double Seconds { get; set; }
}

/// <summary>What Saraj has already done about one budget in one period, so it doesn't repeat itself.</summary>
public sealed class BudgetPeriodState
{
    /// <summary>The highest percentage a notice was shown for.</summary>
    public int LastNotice { get; set; }

    /// <summary>The 50% question was answered.</summary>
    public bool HalfAsked { get; set; }

    /// <summary>You chose to go over the budget.</summary>
    public bool OverApproved { get; set; }
}

/// <summary>
/// Spending per day and per budget period, kept in usage.json beside the logs. It holds only sums of dollars and
/// seconds, never what was said or shown. Days older than 120 are dropped.
/// </summary>
public sealed class UsageLedger
{
    public const int KeepDays = 120;
    private const int Version = 1;

    private readonly Lock gate = new();
    private readonly Dictionary<string, UsageDay> days = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BudgetPeriodState> periods = new(StringComparer.Ordinal);

    /// <summary>Raised after every change, so the owner can save.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<UsageDay> Days
    {
        get
        {
            lock (gate)
            {
                return days.Values.OrderBy(d => d.Date, StringComparer.Ordinal).Select(d => new UsageDay { Date = d.Date, Dollars = d.Dollars, Seconds = d.Seconds }).ToList();
            }
        }
    }

    public static string DayKey(DateTimeOffset local) => local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The Monday that starts the week holding this date.</summary>
    public static DateOnly WeekStart(DateTimeOffset local)
    {
        var date = DateOnly.FromDateTime(local.Date);
        var back = ((int)date.DayOfWeek + 6) % 7; // Monday 0 … Sunday 6
        return date.AddDays(-back);
    }

    /// <summary>The key of the budget period holding this time, such as "day:2026-12-18" or "week:2026-12-14".</summary>
    public static string PeriodKey(BudgetPeriod period, DateTimeOffset local) => period == BudgetPeriod.Day
        ? "day:" + DayKey(local)
        : "week:" + WeekStart(local).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Adds cost and time to the day holding <paramref name="local"/>. A small negative correction is allowed; a day never drops below zero.</summary>
    public void Add(DateTimeOffset local, decimal dollars, TimeSpan time)
    {
        if (dollars == 0 && time <= TimeSpan.Zero)
        {
            return;
        }

        lock (gate)
        {
            var key = DayKey(local);
            if (!days.TryGetValue(key, out var day))
            {
                day = new UsageDay { Date = key };
                days[key] = day;
            }

            day.Dollars = Math.Max(0, day.Dollars + dollars);
            day.Seconds += Math.Max(0, time.TotalSeconds);
            Prune(local);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public decimal SpentOn(DateTimeOffset local)
    {
        lock (gate)
        {
            return days.TryGetValue(DayKey(local), out var day) ? day.Dollars : 0;
        }
    }

    public decimal Spent(BudgetPeriod period, DateTimeOffset local)
    {
        if (period == BudgetPeriod.Day)
        {
            return SpentOn(local);
        }

        var start = WeekStart(local);
        decimal total = 0;
        lock (gate)
        {
            for (var i = 0; i < 7; i++)
            {
                if (days.TryGetValue(start.AddDays(i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out var day))
                {
                    total += day.Dollars;
                }
            }
        }

        return total;
    }

    /// <summary>Dollars per minute of session time over the last <paramref name="lookbackDays"/> days; null with under 5 minutes to go on.</summary>
    public decimal? CostPerMinute(DateTimeOffset local, int lookbackDays = 7)
    {
        decimal dollars = 0;
        double seconds = 0;
        var today = DateOnly.FromDateTime(local.Date);
        lock (gate)
        {
            for (var i = 0; i < lookbackDays; i++)
            {
                if (days.TryGetValue(today.AddDays(-i).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), out var day))
                {
                    dollars += day.Dollars;
                    seconds += day.Seconds;
                }
            }
        }

        return seconds < 300 ? null : dollars / (decimal)(seconds / 60);
    }

    /// <summary>The state for one budget period. Changes to it are kept once <see cref="Touch"/> is called.</summary>
    public BudgetPeriodState State(string periodKey)
    {
        lock (gate)
        {
            if (!periods.TryGetValue(periodKey, out var state))
            {
                state = new BudgetPeriodState();
                periods[periodKey] = state;
            }

            return state;
        }
    }

    /// <summary>Call after changing a <see cref="BudgetPeriodState"/>, to save it.</summary>
    public void Touch() => Changed?.Invoke(this, EventArgs.Empty);

    /// <summary>Forgets all recorded spending and budget answers.</summary>
    public void Clear()
    {
        lock (gate)
        {
            days.Clear();
            periods.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public string ToJson()
    {
        lock (gate)
        {
            return JsonSerializer.Serialize(new Stored
            {
                Version = Version,
                Days = days.Values.OrderBy(d => d.Date, StringComparer.Ordinal).ToList(),
                Periods = new Dictionary<string, BudgetPeriodState>(periods, StringComparer.Ordinal),
            }, Options);
        }
    }

    /// <summary>Reads a saved ledger; anything unreadable gives an empty one.</summary>
    public static UsageLedger FromJson(string? json)
    {
        var ledger = new UsageLedger();
        if (string.IsNullOrWhiteSpace(json))
        {
            return ledger;
        }

        try
        {
            var stored = JsonSerializer.Deserialize<Stored>(json, Options);
            foreach (var day in stored?.Days ?? [])
            {
                if (day is not null && DateOnly.TryParseExact(day.Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                {
                    ledger.days[day.Date] = new UsageDay { Date = day.Date, Dollars = Math.Max(0, day.Dollars), Seconds = Math.Max(0, day.Seconds) };
                }
            }

            foreach (var (key, state) in stored?.Periods ?? [])
            {
                if (state is not null && (key.StartsWith("day:", StringComparison.Ordinal) || key.StartsWith("week:", StringComparison.Ordinal)))
                {
                    ledger.periods[key] = state;
                }
            }
        }
        catch (JsonException)
        {
            // An unreadable file starts a fresh ledger.
        }

        return ledger;
    }

    private void Prune(DateTimeOffset local)
    {
        var oldest = DateOnly.FromDateTime(local.Date).AddDays(-KeepDays).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        foreach (var key in days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToList())
        {
            days.Remove(key);
        }

        foreach (var key in periods.Keys.Where(k => string.CompareOrdinal(k[(k.IndexOf(':') + 1)..], oldest) < 0).ToList())
        {
            periods.Remove(key);
        }
    }

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    private sealed class Stored
    {
        public int Version { get; set; }

        public List<UsageDay>? Days { get; set; }

        public Dictionary<string, BudgetPeriodState>? Periods { get; set; }
    }
}
