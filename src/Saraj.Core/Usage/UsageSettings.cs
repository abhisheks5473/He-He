namespace Saraj.Core.Usage;

/// <summary>
/// What one model costs, in US dollars per million tokens. Saraj works its cost out from the token counts the
/// provider reports and these prices; the provider's bill is what counts, so the prices are yours to correct.
/// </summary>
public sealed class ModelPrice
{
    /// <summary>The model id, exactly as Saraj sends it, such as "claude-opus-5-5".</summary>
    public string Model { get; set; } = "";

    public decimal InputText { get; set; }

    public decimal InputAudio { get; set; }

    /// <summary>Screen frames and screenshots.</summary>
    public decimal InputImage { get; set; }

    public decimal OutputText { get; set; }

    public decimal OutputAudio { get; set; }

    /// <summary>Tokens read from the provider's prompt cache.</summary>
    public decimal CacheRead { get; set; }

    /// <summary>Tokens written to the provider's prompt cache.</summary>
    public decimal CacheWrite { get; set; }

    /// <summary>Some models charge more for a long prompt: above this many prompt tokens, every price is multiplied by <see cref="LongPromptFactor"/>.</summary>
    public long? LongPromptOver { get; set; }

    public decimal LongPromptFactor { get; set; } = 1m;

    public ModelPrice Copy() => (ModelPrice)MemberwiseClone();

    internal ModelPrice Normalize()
    {
        Model = (Model ?? "").Trim();
        InputText = Clamp(InputText);
        InputAudio = Clamp(InputAudio);
        InputImage = Clamp(InputImage);
        OutputText = Clamp(OutputText);
        OutputAudio = Clamp(OutputAudio);
        CacheRead = Clamp(CacheRead);
        CacheWrite = Clamp(CacheWrite);
        LongPromptFactor = LongPromptFactor is < 1m or > 100m ? 1m : LongPromptFactor;
        LongPromptOver = LongPromptOver is > 0 ? LongPromptOver : null;
        return this;
    }

    private static decimal Clamp(decimal price) => price is < 0m or > 10_000m ? 0m : price;
}

/// <summary>Budgets, reminders, battery saving and the price table.</summary>
public sealed class UsageSettings
{
    /// <summary>When the default prices were last checked against the providers' pricing pages.</summary>
    public const string PricesCheckedOn = "2026-12-18";

    /// <summary>Most a day may cost, in US dollars; null for no daily budget. Days start at local midnight.</summary>
    public decimal? DailyBudget { get; set; }

    /// <summary>Most a week may cost, in US dollars; null for no weekly budget. Weeks start on Monday.</summary>
    public decimal? WeeklyBudget { get; set; }

    /// <summary>At 100%, end the session instead of asking whether to go over.</summary>
    public bool HardCap { get; set; }

    /// <summary>A reminder every this many minutes of one session; 0 for none.</summary>
    public int ReminderMinutes { get; set; } = 30;

    /// <summary>Send fewer screen frames while Windows battery saver is on.</summary>
    public bool SaveBattery { get; set; } = true;

    public List<ModelPrice> Prices { get; set; } = DefaultPrices();

    public static readonly IReadOnlyList<int> ReminderChoices = [0, 15, 30, 60];

    /// <summary>
    /// Prices on 2026-12-18 from the providers' pricing pages. Gemini's cache price isn't used: a cached prompt is
    /// counted at the full input price, so Saraj errs on the high side.
    /// </summary>
    public static List<ModelPrice> DefaultPrices() =>
    [
        new() { Model = "gemini-live-1", InputText = 0.75m, InputAudio = 3.00m, InputImage = 1.00m, OutputText = 4.50m, OutputAudio = 12.00m, CacheRead = 0.75m, CacheWrite = 0.75m },
        Claude("claude-opus-5-5", 4m, 20m, cacheRead: 0.20m, cacheWrite: 5m),
        Claude("claude-sonnet-5-5", 2m, 10m, cacheRead: 0.10m, cacheWrite: 2.50m),
        Claude("claude-haiku-5-5", 0.10m, 0.50m, cacheRead: 0.01m, cacheWrite: 0.125m, longOver: 100_000, longFactor: 5m),
        Claude("claude-fable-5-2", 8m, 40m, cacheRead: 0.20m, cacheWrite: 10m),
    ];

    /// <summary>The price for a model, or null when the table has none (its cost then can't be counted).</summary>
    public ModelPrice? PriceFor(string model) =>
        Prices.FirstOrDefault(p => string.Equals(p.Model, model, StringComparison.OrdinalIgnoreCase));

    public UsageSettings Copy()
    {
        var copy = (UsageSettings)MemberwiseClone();
        copy.Prices = Prices.Select(p => p.Copy()).ToList();
        return copy;
    }

    public UsageSettings Normalize()
    {
        DailyBudget = Budget(DailyBudget);
        WeeklyBudget = Budget(WeeklyBudget);
        ReminderMinutes = ReminderChoices.Contains(ReminderMinutes) ? ReminderMinutes : 30;
        var prices = (Prices ?? []).Where(p => p is not null).Select(p => p.Normalize()).Where(p => p.Model.Length > 0).ToList();

        // One row per model, and every default model present, so a hand-edited file can't lose one.
        prices = prices.GroupBy(p => p.Model, StringComparer.OrdinalIgnoreCase).Select(g => g.Last()).ToList();
        foreach (var missing in DefaultPrices().Where(d => !prices.Any(p => string.Equals(p.Model, d.Model, StringComparison.OrdinalIgnoreCase))))
        {
            prices.Add(missing);
        }

        Prices = prices;
        return this;
    }

    private static decimal? Budget(decimal? dollars) => dollars is > 0m and <= 100_000m ? decimal.Round(dollars.Value, 2, MidpointRounding.AwayFromZero) : null;

    private static ModelPrice Claude(string model, decimal input, decimal output, decimal cacheRead, decimal cacheWrite, long? longOver = null, decimal longFactor = 1m) => new()
    {
        Model = model,
        InputText = input,
        InputAudio = input,
        InputImage = input, // Claude counts image tokens as input tokens
        OutputText = output,
        OutputAudio = output,
        CacheRead = cacheRead,
        CacheWrite = cacheWrite,
        LongPromptOver = longOver,
        LongPromptFactor = longFactor,
    };
}
