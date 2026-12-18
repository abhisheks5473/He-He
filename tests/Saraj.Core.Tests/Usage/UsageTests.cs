using Saraj.Core.Agent;
using Saraj.Core.Bench;
using Saraj.Core.Settings;
using Saraj.Core.Usage;

namespace Saraj.Core.Tests.Usage;

public class CostTests
{
    private static readonly ModelPrice Gemini = UsageSettings.DefaultPrices().Single(p => p.Model == "gemini-live-1");

    private static ModelPrice Price(string model) => UsageSettings.DefaultPrices().Single(p => p.Model == model);

    private static UsageReport Live(long prompt, long response, Dictionary<string, long>? promptKinds = null, Dictionary<string, long>? replyKinds = null, long thoughts = 0, long toolUse = 0) =>
        new(prompt, response, prompt + response, promptKinds ?? [], replyKinds ?? [], thoughts, toolUse);

    [Fact]
    public void Live_tokens_are_priced_by_kind()
    {
        // 1M audio in ($3) + 1M image in ($1) + 1M text in ($0.75) + 1M audio out ($12) + 1M text out ($4.50).
        var usage = Live(3_000_000, 2_000_000,
            new() { ["AUDIO"] = 1_000_000, ["IMAGE"] = 1_000_000, ["TEXT"] = 1_000_000 },
            new() { ["AUDIO"] = 1_000_000, ["TEXT"] = 1_000_000 });

        Assert.Equal(21.25m, CostCalculator.Live(usage, Gemini));
    }

    [Fact]
    public void Unsorted_thinking_and_tool_tokens_are_charged_as_text()
    {
        // 25 prompt tokens with no kind count as text input; thinking as text output; tool-use prompt as text input.
        var usage = Live(1_000_025, 0, new() { ["VIDEO"] = 1_000_000 }, thoughts: 1_000_000, toolUse: 1_000_000);

        var expected = (1_000_000 * 1.00m + 25 * 0.75m + 1_000_000 * 4.50m + 1_000_000 * 0.75m) / 1_000_000m;
        Assert.Equal(expected, CostCalculator.Live(usage, Gemini));
    }

    [Fact]
    public void Claude_requests_count_cache_reads_and_writes_at_their_own_prices()
    {
        var usage = new TurnUsage(InputTokens: 10_000, OutputTokens: 1_000, CacheReadTokens: 50_000, CacheWriteTokens: 4_000);

        // Opus 5.5: $4 in, $20 out, $0.20 cache read, $5 cache write, per million.
        Assert.Equal((10_000 * 4m + 1_000 * 20m + 50_000 * 0.20m + 4_000 * 5m) / 1_000_000m, CostCalculator.Turn(usage, Price("claude-opus-5-5")));
    }

    [Fact]
    public void Haiku_prompts_over_100k_tokens_cost_five_times_as_much()
    {
        var haiku = Price("claude-haiku-5-5");
        var shortPrompt = new TurnUsage(90_000, 1_000, 10_000, 0);
        var longPrompt = new TurnUsage(90_000, 1_000, 10_001, 0);

        Assert.Equal((90_000 * 0.10m + 1_000 * 0.50m + 10_000 * 0.01m) / 1_000_000m, CostCalculator.Turn(shortPrompt, haiku));
        Assert.Equal((90_000 * 0.10m + 1_000 * 0.50m + 10_001 * 0.01m) / 1_000_000m * 5, CostCalculator.Turn(longPrompt, haiku));
    }

    [Fact]
    public void A_live_turn_counts_its_last_report_not_the_sum_of_its_reports()
    {
        var meter = new SessionMeter(TimeSpan.Zero);
        meter.LiveReport(Live(100_000, 0), Gemini, "gemini-live-1");
        meter.LiveReport(Live(200_000, 0), Gemini, "gemini-live-1");
        meter.LiveReport(Live(300_000, 0), Gemini, "gemini-live-1"); // the turn's total
        Assert.Equal(0.225m, meter.Cost);

        meter.LiveTurnEnded();
        meter.LiveReport(Live(400_000, 0), Gemini, "gemini-live-1"); // the next turn, its whole context again
        meter.LiveTurnEnded();
        meter.LiveTurnEnded(); // a second end with no report adds nothing

        Assert.Equal(0.225m + 0.30m, meter.Cost);
        Assert.Equal(700_000, meter.Tokens);
    }

    [Fact]
    public void Requests_add_up_and_a_model_without_a_price_is_flagged()
    {
        var meter = new SessionMeter(TimeSpan.FromMinutes(1));
        meter.Add(new TurnUsage(1_000_000, 0, 0, 0), Price("claude-sonnet-5-5"), "claude-sonnet-5-5");
        meter.Add(new TurnUsage(1_000_000, 0, 0, 0), null, "some-new-model");

        Assert.Equal(2m, meter.Cost);
        Assert.True(meter.MissingPrice);
        Assert.Equal("some-new-model", meter.MissingModel);
        Assert.Null(meter.PerMinute(TimeSpan.FromMinutes(1.2)));
        Assert.Equal(0.5m, meter.PerMinute(TimeSpan.FromMinutes(5)));
        Assert.Equal(TimeSpan.FromMinutes(4), meter.Elapsed(TimeSpan.FromMinutes(5)));
    }

    [Theory]
    [InlineData(0, "$0.00")]
    [InlineData(0.0042, "$0.004")]
    [InlineData(0.42, "$0.42")]
    [InlineData(12.3, "$12.30")]
    public void Dollars_are_written_plainly(double dollars, string expected) => Assert.Equal(expected, Money.Format((decimal)dollars));

    [Fact]
    public void Durations_and_hours_left_are_written_plainly()
    {
        Assert.Equal("4:05", Money.Clock(TimeSpan.FromSeconds(245)));
        Assert.Equal("1:02:09", Money.Clock(new TimeSpan(1, 2, 9)));
        Assert.Equal("about 40 minutes", Money.Hours(40 / 60.0));
        Assert.Equal("about 1 hour", Money.Hours(1.4));
        Assert.Equal("about 3.5 hours", Money.Hours(3.5));
        Assert.Equal("30 minutes", Money.Span(TimeSpan.FromMinutes(30)));
        Assert.Equal("1 hour", Money.Span(TimeSpan.FromMinutes(60.2)));
        Assert.Equal("1 hour 30 minutes", Money.Span(TimeSpan.FromMinutes(90)));
        Assert.Equal("2 hours 1 minute", Money.Span(TimeSpan.FromMinutes(121)));
    }
}

public class UsageSettingsTests
{
    [Fact]
    public void Bad_values_are_brought_back_into_range_and_default_models_kept()
    {
        var settings = new UsageSettings
        {
            DailyBudget = -5,
            WeeklyBudget = 12.345m,
            ReminderMinutes = 7,
            Prices =
            [
                new ModelPrice { Model = " claude-opus-5-5 ", InputText = 3m, OutputText = -1m },
                new ModelPrice { Model = "" },
                new ModelPrice { Model = "my-model", InputText = 1m, LongPromptFactor = 0m },
            ],
        }.Normalize();

        Assert.Null(settings.DailyBudget);
        Assert.Equal(12.35m, settings.WeeklyBudget); // money rounding: half a cent goes up
        Assert.Equal(30, settings.ReminderMinutes);
        Assert.Equal(3m, settings.PriceFor("CLAUDE-OPUS-5-5")!.InputText);
        Assert.Equal(0m, settings.PriceFor("claude-opus-5-5")!.OutputText);
        Assert.Equal(1m, settings.PriceFor("my-model")!.LongPromptFactor);
        Assert.NotNull(settings.PriceFor("gemini-live-1"));
        Assert.Null(settings.PriceFor("unknown"));
    }

    [Fact]
    public void Usage_settings_survive_a_save_and_load()
    {
        var path = Path.Combine(Path.GetTempPath(), $"saraj-usage-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(path);
            var settings = new SarajSettings();
            settings.Usage.DailyBudget = 5m;
            settings.Usage.HardCap = true;
            settings.Usage.PriceFor("gemini-live-1")!.OutputAudio = 11m;
            store.Save(settings);

            var loaded = store.Load().Settings;
            Assert.Equal(5m, loaded.Usage.DailyBudget);
            Assert.True(loaded.Usage.HardCap);
            Assert.Equal(11m, loaded.Usage.PriceFor("gemini-live-1")!.OutputAudio);
            Assert.Equal(UsageSettings.DefaultPrices().Count, loaded.Usage.Prices.Count);
        }
        finally
        {
            File.Delete(path);
        }
    }
}

public class UsageLedgerTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);

    private static DateTimeOffset On(int month, int day, int hour = 12) => new(2026, month, day, hour, 0, 0, India);

    [Fact]
    public void Weeks_start_on_Monday()
    {
        Assert.Equal(new DateOnly(2026, 12, 14), UsageLedger.WeekStart(On(12, 14))); // Monday
        Assert.Equal(new DateOnly(2026, 12, 14), UsageLedger.WeekStart(On(12, 20))); // Sunday
        Assert.Equal(new DateOnly(2026, 12, 21), UsageLedger.WeekStart(On(12, 21)));
        Assert.Equal("week:2026-12-14", UsageLedger.PeriodKey(BudgetPeriod.Week, On(12, 18)));
        Assert.Equal("day:2026-12-18", UsageLedger.PeriodKey(BudgetPeriod.Day, On(12, 18)));
    }

    [Fact]
    public void Spending_adds_up_by_day_and_week()
    {
        var ledger = new UsageLedger();
        ledger.Add(On(12, 13), 9m, TimeSpan.FromMinutes(10)); // the Sunday before
        ledger.Add(On(12, 14), 1m, TimeSpan.FromMinutes(10));
        ledger.Add(On(12, 18, 9), 2m, TimeSpan.FromMinutes(10));
        ledger.Add(On(12, 18, 21), 0.5m, TimeSpan.FromMinutes(10));
        ledger.Add(On(12, 18, 22), -0.1m, TimeSpan.Zero); // a small correction

        Assert.Equal(2.4m, ledger.Spent(BudgetPeriod.Day, On(12, 18)));
        Assert.Equal(3.4m, ledger.Spent(BudgetPeriod.Week, On(12, 18)));
        Assert.Equal(0m, ledger.Spent(BudgetPeriod.Day, On(12, 19)));
    }

    [Fact]
    public void Cost_per_minute_needs_five_minutes_of_sessions()
    {
        var ledger = new UsageLedger();
        ledger.Add(On(12, 18), 0.4m, TimeSpan.FromMinutes(4));
        Assert.Null(ledger.CostPerMinute(On(12, 18)));

        ledger.Add(On(12, 17), 0.6m, TimeSpan.FromMinutes(6));
        Assert.Equal(0.1m, ledger.CostPerMinute(On(12, 18)));
        Assert.Equal(0.1m, ledger.CostPerMinute(On(12, 18), lookbackDays: 2));
        Assert.Null(ledger.CostPerMinute(On(12, 18), lookbackDays: 1));
    }

    [Fact]
    public void Old_days_are_dropped_and_the_ledger_round_trips()
    {
        var ledger = new UsageLedger();
        ledger.Add(On(6, 1), 3m, TimeSpan.FromMinutes(30));
        ledger.State("day:2026-06-01").HalfAsked = true;
        ledger.Add(On(12, 18), 1.25m, TimeSpan.FromMinutes(12));
        ledger.State("day:2026-12-18").LastNotice = 20;

        Assert.Equal(["2026-12-18"], ledger.Days.Select(d => d.Date));

        var copy = UsageLedger.FromJson(ledger.ToJson());
        Assert.Equal(1.25m, copy.SpentOn(On(12, 18)));
        Assert.Equal(20, copy.State("day:2026-12-18").LastNotice);
        Assert.Empty(UsageLedger.FromJson("{ not json").Days);
        Assert.Empty(UsageLedger.FromJson("""{"Days":[{"Date":"yesterday","Dollars":5}]}""").Days);
    }
}

public class BudgetWatcherTests
{
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);
    private static readonly DateTimeOffset Friday = new(2026, 12, 18, 10, 0, 0, India);

    private static (UsageLedger Ledger, BudgetWatcher Watcher, UsageSettings Settings) Daily(decimal budget, bool hardCap = false)
    {
        var ledger = new UsageLedger();
        return (ledger, new BudgetWatcher(ledger), new UsageSettings { DailyBudget = budget, HardCap = hardCap });
    }

    /// <summary>Spends up to <paramref name="total"/> for the day and checks.</summary>
    private static BudgetCheck SpendTo(UsageLedger ledger, BudgetWatcher watcher, UsageSettings settings, decimal total, DateTimeOffset? when = null)
    {
        var now = when ?? Friday;
        ledger.Add(now, total - ledger.SpentOn(now), TimeSpan.FromMinutes(1));
        return watcher.Check(settings, now, null);
    }

    [Fact]
    public void A_simulated_day_triggers_each_notice_and_question_once()
    {
        var (ledger, watcher, settings) = Daily(10m);
        var steps = new List<string>();
        foreach (var spent in new[] { 0.5m, 1m, 1.5m, 3.2m, 3.9m, 4.2m, 5.1m })
        {
            var check = SpendTo(ledger, watcher, settings, spent);
            steps.Add($"{spent}:{check.Step}:{check.Standing?.Percent}");
        }

        Assert.Equal(["0.5:None:", "1:Notice:10", "1.5:None:", "3.2:Notice:32", "3.9:None:", "4.2:Notice:42", "5.1:AskHalf:51"], steps);
        Assert.Equal(BudgetStep.AskHalf, watcher.Pending!.Step);
        Assert.Equal("You've used 51% of today's budget ($5.10 of $10.00). Saraj has paused. Keep going?", watcher.Pending.Message);

        // Nothing else is reported, and nothing may start, while the question waits.
        Assert.Equal(BudgetStep.None, SpendTo(ledger, watcher, settings, 6.5m).Step);
        Assert.NotNull(watcher.BlocksStart(settings, Friday));

        watcher.Answer(keepGoing: true);
        Assert.Null(watcher.Pending);
        Assert.Null(watcher.BlocksStart(settings, Friday));
        Assert.Equal(BudgetStep.None, SpendTo(ledger, watcher, settings, 5.5m).Step); // no notice for the level just asked about
        Assert.Equal(60, SpendTo(ledger, watcher, settings, 6.6m).Standing!.Percent / 10 * 10);
        Assert.Equal(BudgetStep.Notice, SpendTo(ledger, watcher, settings, 7m).Step);
        Assert.Equal(BudgetStep.Notice, SpendTo(ledger, watcher, settings, 9.95m).Step); // 90, skipping 80
        Assert.Equal(BudgetStep.None, SpendTo(ledger, watcher, settings, 9.99m).Step);

        var over = SpendTo(ledger, watcher, settings, 10m);
        Assert.Equal(BudgetStep.AskOver, over.Step);
        Assert.Equal("You've reached today's budget ($10.00 of $10.00). Going on costs more than you planned. Keep going anyway?", over.Message);
        watcher.Answer(keepGoing: true);
        Assert.Equal(BudgetStep.None, SpendTo(ledger, watcher, settings, 14m).Step);
    }

    [Fact]
    public void The_half_question_is_asked_once_per_period_whatever_the_answer()
    {
        var (ledger, watcher, settings) = Daily(10m);
        Assert.Equal(BudgetStep.AskHalf, SpendTo(ledger, watcher, settings, 5m).Step);
        watcher.Answer(keepGoing: false);
        Assert.Equal(BudgetStep.None, SpendTo(ledger, watcher, settings, 5.5m).Step);

        // A new day is a new period.
        var saturday = Friday.AddDays(1);
        Assert.Equal(BudgetStep.Notice, SpendTo(ledger, watcher, settings, 2m, saturday).Step);
        Assert.Equal(BudgetStep.AskHalf, SpendTo(ledger, watcher, settings, 5m, saturday).Step);
    }

    [Fact]
    public void A_question_waits_even_if_the_period_ends_while_it_waits()
    {
        var (ledger, watcher, settings) = Daily(10m);
        SpendTo(ledger, watcher, settings, 6m);
        var nextDay = Friday.AddDays(1);

        Assert.Equal(BudgetStep.None, watcher.Check(settings, nextDay, null).Step);
        Assert.NotNull(watcher.Pending);
        Assert.NotNull(watcher.BlocksStart(settings, nextDay));
    }

    [Fact]
    public void Saying_no_to_going_over_means_asking_again_before_the_next_session()
    {
        var (ledger, watcher, settings) = Daily(2m);
        Assert.Equal(BudgetStep.AskOver, SpendTo(ledger, watcher, settings, 2.5m).Step); // straight past 50%: the bigger question
        watcher.Answer(keepGoing: false);
        Assert.Equal(BudgetStep.AskOver, watcher.Check(settings, Friday, null).Step);
        watcher.Answer(keepGoing: true);
        Assert.Equal(BudgetStep.None, watcher.Check(settings, Friday, null).Step);
    }

    [Fact]
    public void The_hard_cap_ends_the_session_and_blocks_new_ones_until_the_period_ends()
    {
        var (ledger, watcher, settings) = Daily(1m, hardCap: true);
        var check = SpendTo(ledger, watcher, settings, 1m);

        Assert.Equal(BudgetStep.EndAtCap, check.Step);
        Assert.Null(watcher.Pending);
        Assert.Equal("Today's budget ($1.00) is used up, so Saraj won't start a session until tomorrow. You can raise it in Settings → Usage.", watcher.BlocksStart(settings, Friday));
        Assert.Null(watcher.BlocksStart(settings, Friday.AddDays(1)));
    }

    [Fact]
    public void One_question_covers_both_budgets_when_both_need_it()
    {
        var ledger = new UsageLedger();
        var watcher = new BudgetWatcher(ledger);
        var settings = new UsageSettings { DailyBudget = 10m, WeeklyBudget = 11m };
        ledger.Add(Friday, 5.5m, TimeSpan.FromMinutes(30));

        var check = watcher.Check(settings, Friday, null);
        Assert.Equal(BudgetStep.AskHalf, check.Step);
        Assert.Equal(["day:2026-12-18", "week:2026-12-14"], check.PeriodKeys);

        watcher.Answer(keepGoing: true);
        Assert.Equal(BudgetStep.None, watcher.Check(settings, Friday, null).Step);
    }

    [Fact]
    public void Notices_estimate_the_hours_left_from_the_recent_rate()
    {
        var (ledger, watcher, settings) = Daily(10m);
        ledger.Add(Friday, 2m, TimeSpan.FromMinutes(40));

        var check = watcher.Check(settings, Friday, costPerMinute: 0.02m); // $8 left at $1.20 an hour

        Assert.Equal("You've used 20% of today's budget ($2.00 of $10.00), about 6.7 hours left at your recent rate.", check.Message);
        Assert.Equal(400 / 60.0, check.Standing!.HoursLeft!.Value, 6);
    }

    [Fact]
    public void No_budget_means_no_checks()
    {
        var ledger = new UsageLedger();
        ledger.Add(Friday, 500m, TimeSpan.FromHours(10));
        var watcher = new BudgetWatcher(ledger);

        Assert.Equal(BudgetStep.None, watcher.Check(new UsageSettings(), Friday, null).Step);
        Assert.Null(watcher.BlocksStart(new UsageSettings { HardCap = true }, Friday));
        Assert.Empty(watcher.Standings(new UsageSettings(), Friday, null));
    }
}

public class BenchScoreTests
{
    [Fact]
    public void Hits_misses_and_times_are_counted()
    {
        var score = new BenchScore(BenchMode.Grid);
        Assert.Null(score.Hit(TimeSpan.FromSeconds(1))); // nothing shown yet

        var at = TimeSpan.Zero;
        foreach (var ms in new[] { 400, 600, 500, 1000, 700 })
        {
            score.Shown(at);
            Assert.Equal((double?)ms, score.Hit(at + TimeSpan.FromMilliseconds(ms)));
            at += TimeSpan.FromSeconds(2);
        }

        score.Shown(at); // one left unclicked when time ran out
        score.Miss();
        score.Miss();
        var result = score.Result(TimeSpan.FromSeconds(30));

        Assert.Equal((6, 5, 2), (result.Shown, result.Hits, result.Misses));
        Assert.Equal(600, result.MedianMs);
        Assert.Equal(880, result.P90Ms!.Value, 6); // between 700 and 1000
        Assert.Equal(400, result.BestMs);
        Assert.Equal(10, result.HitsPerMinute);
        Assert.Contains("hits 5", result.ToLine(new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.Zero), "Saraj"), StringComparison.Ordinal);
    }

    [Fact]
    public void A_run_with_no_hits_has_no_times()
    {
        var result = new BenchScore(BenchMode.Moving).Result(TimeSpan.FromMinutes(1));
        Assert.Equal((0, (double?)null, (double?)null), (result.Hits, result.MedianMs, result.P90Ms));
        Assert.Contains("median -", result.ToLine(DateTimeOffset.UnixEpoch, "you"), StringComparison.Ordinal);
    }
}
