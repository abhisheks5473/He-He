using Saraj.Core.Agent;

namespace Saraj.Core.Usage;

/// <summary>Turns the provider's token counts into dollars with a <see cref="ModelPrice"/>.</summary>
public static class CostCalculator
{
    private const decimal Million = 1_000_000m;

    /// <summary>
    /// One live turn. Prompt tokens are priced by kind (text, audio, image or video); any the provider didn't sort
    /// into a kind, and tool-use prompt tokens, count as text input. Reply tokens are priced by kind, and thinking
    /// tokens as text output. Cached prompt tokens are charged at the full input price.
    /// </summary>
    public static decimal Live(UsageReport usage, ModelPrice price)
    {
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(price);

        decimal cost = 0;
        long sortedPrompt = 0;
        foreach (var (kind, tokens) in usage.PromptByModality)
        {
            sortedPrompt += tokens;
            cost += tokens * InputRate(kind, price);
        }

        cost += Math.Max(0, usage.PromptTokens - sortedPrompt) * price.InputText;
        cost += usage.ToolUsePromptTokens * price.InputText;

        long sortedReply = 0;
        foreach (var (kind, tokens) in usage.ResponseByModality)
        {
            sortedReply += tokens;
            cost += tokens * (IsAudio(kind) ? price.OutputAudio : price.OutputText);
        }

        cost += Math.Max(0, usage.ResponseTokens - sortedReply) * price.OutputText;
        cost += usage.ThoughtsTokens * price.OutputText;
        return cost / Million * LongPrompt(usage.PromptTokens + usage.ToolUsePromptTokens, price);
    }

    /// <summary>One Claude request. Its input tokens include screenshots; cache reads and writes have their own prices.</summary>
    public static decimal Turn(TurnUsage usage, ModelPrice price)
    {
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(price);
        var cost = usage.InputTokens * price.InputText
            + usage.CacheReadTokens * price.CacheRead
            + usage.CacheWriteTokens * price.CacheWrite
            + usage.OutputTokens * price.OutputText;
        return cost / Million * LongPrompt(usage.InputTokens + usage.CacheReadTokens + usage.CacheWriteTokens, price);
    }

    private static decimal LongPrompt(long promptTokens, ModelPrice price) =>
        price.LongPromptOver is { } over && promptTokens > over ? price.LongPromptFactor : 1m;

    private static decimal InputRate(string kind, ModelPrice price) => kind.ToUpperInvariant() switch
    {
        "AUDIO" => price.InputAudio,
        "IMAGE" or "VIDEO" => price.InputImage,
        _ => price.InputText,
    };

    private static bool IsAudio(string kind) => string.Equals(kind, "AUDIO", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Cost and time of one session: a live connection, or the questions to Claude while the panel is open. Live
/// providers report usage during a turn; the last report of a turn is its total, so a report replaces the one before
/// it until the turn ends. Other costs (Claude requests, the second check, the text chat) are added as they happen.
/// </summary>
public sealed class SessionMeter
{
    private readonly Lock gate = new();
    private decimal committed;
    private decimal pending;
    private long committedTokens;
    private long pendingTokens;

    public SessionMeter(TimeSpan startedAt) => StartedAt = startedAt;

    /// <summary>When the session started, on the caller's clock.</summary>
    public TimeSpan StartedAt { get; }

    /// <summary>True when a cost couldn't be counted because the price table has no row for its model.</summary>
    public bool MissingPrice { get; private set; }

    /// <summary>Models that had no price, for the message that says so.</summary>
    public string? MissingModel { get; private set; }

    public decimal Cost
    {
        get
        {
            lock (gate)
            {
                return committed + pending;
            }
        }
    }

    public long Tokens
    {
        get
        {
            lock (gate)
            {
                return committedTokens + pendingTokens;
            }
        }
    }

    /// <summary>A usage report from the live provider, for the turn in progress.</summary>
    public void LiveReport(UsageReport usage, ModelPrice? price, string model)
    {
        ArgumentNullException.ThrowIfNull(usage);
        lock (gate)
        {
            pendingTokens = usage.TotalTokens + usage.ThoughtsTokens + usage.ToolUsePromptTokens;
            if (price is null)
            {
                NoPrice(model);
                return;
            }

            pending = CostCalculator.Live(usage, price);
        }
    }

    /// <summary>The live turn ended: its last report stands.</summary>
    public void LiveTurnEnded()
    {
        lock (gate)
        {
            committed += pending;
            committedTokens += pendingTokens;
            pending = 0;
            pendingTokens = 0;
        }
    }

    /// <summary>A finished request with its own usage, such as one Claude step.</summary>
    public void Add(TurnUsage usage, ModelPrice? price, string model)
    {
        ArgumentNullException.ThrowIfNull(usage);
        lock (gate)
        {
            committedTokens += usage.InputTokens + usage.OutputTokens + usage.CacheReadTokens + usage.CacheWriteTokens;
            if (price is null)
            {
                NoPrice(model);
                return;
            }

            committed += CostCalculator.Turn(usage, price);
        }
    }

    public TimeSpan Elapsed(TimeSpan now) => now > StartedAt ? now - StartedAt : TimeSpan.Zero;

    /// <summary>Dollars a minute so far; null in the first half minute, when it would mislead.</summary>
    public decimal? PerMinute(TimeSpan now)
    {
        var minutes = (decimal)Elapsed(now).TotalMinutes;
        return minutes < 0.5m ? null : Cost / minutes;
    }

    private void NoPrice(string model)
    {
        MissingPrice = true;
        MissingModel = model;
    }
}

/// <summary>How Saraj writes dollars and durations.</summary>
public static class Money
{
    /// <summary>"$0.42", "$0.004" under a cent, "$12.30".</summary>
    public static string Format(decimal dollars) => dollars switch
    {
        0m => "$0.00",
        < 0.01m and > -0.01m => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"${dollars:0.000}"),
        _ => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"${dollars:0.00}"),
    };

    /// <summary>"4:05" under an hour, "1:02:09" after.</summary>
    public static string Clock(TimeSpan time) => time.TotalHours >= 1
        ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
        : $"{time.Minutes}:{time.Seconds:00}";

    /// <summary>"45 minutes", "1 hour", "1 hour 30 minutes", "2 hours 5 minutes".</summary>
    public static string Span(TimeSpan time)
    {
        var minutes = (int)Math.Round(time.TotalMinutes);
        var hours = minutes / 60;
        minutes %= 60;
        var h = hours == 1 ? "1 hour" : $"{hours} hours";
        var m = minutes == 1 ? "1 minute" : $"{minutes} minutes";
        return hours == 0 ? m : minutes == 0 ? h : $"{h} {m}";
    }

    /// <summary>"about 3.5 hours", "about 40 minutes".</summary>
    public static string Hours(double hours) => hours switch
    {
        >= 100 => "100+ hours",
        >= 1.95 => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"about {hours:0.#} hours"),
        >= 1 => "about 1 hour",
        _ => $"about {Math.Max(1, (int)Math.Round(hours * 60))} minutes",
    };
}
