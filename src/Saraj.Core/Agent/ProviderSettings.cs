namespace Saraj.Core.Agent;

/// <summary>Which AI provider Saraj talks to.</summary>
public enum ProviderKind
{
    /// <summary>Streams voice and screen to a live model (Gemini Live). The default.</summary>
    GeminiLive,

    /// <summary>Turn by turn with screenshots (Claude). Typing only; slower, no voice replies.</summary>
    ClaudeTurns,
}

/// <summary>How much detail each screen frame gets on the live provider. More detail reads small text better and costs more.</summary>
public enum FrameDetail
{
    Low,
    Medium,
    High,
}

/// <summary>The model speed preset. Fastest trades some detail and deliberation for quicker replies.</summary>
public enum ModelSpeed
{
    Default,
    Fastest,
}

/// <summary>Provider settings saved in settings.json under "provider". API keys are never stored here.</summary>
public sealed class ProviderSettings
{
    public const string DefaultLiveModel = "gemini-live-1";
    public const string DefaultClaudeModel = "claude-opus-5-5";

    public ProviderKind Provider { get; set; } = ProviderKind.GeminiLive;

    /// <summary>Live model ID, changeable without a new build when the provider releases a new one.</summary>
    public string LiveModel { get; set; } = DefaultLiveModel;

    /// <summary>A prebuilt voice name for replies; null uses the model's default voice.</summary>
    public string? LiveVoice { get; set; }

    public FrameDetail FrameDetail { get; set; } = FrameDetail.High;

    /// <summary>Applied when the next session starts.</summary>
    public ModelSpeed Speed { get; set; } = ModelSpeed.Default;

    public string ClaudeModel { get; set; } = DefaultClaudeModel;

    /// <summary>Your own standing instructions, added after Saraj's own (milestone 8 adds an editor).</summary>
    public string? CustomInstructions { get; set; }

    /// <summary>A copy to change and save, so the saved settings are replaced as a whole.</summary>
    public ProviderSettings Copy() => (ProviderSettings)MemberwiseClone();

    public ProviderSettings Normalize()
    {
        LiveModel = Clean(LiveModel) ?? DefaultLiveModel;
        ClaudeModel = Clean(ClaudeModel) ?? DefaultClaudeModel;
        LiveVoice = Clean(LiveVoice);
        CustomInstructions = string.IsNullOrWhiteSpace(CustomInstructions) ? null : CustomInstructions.Trim();
        if (!Enum.IsDefined(Provider))
        {
            Provider = ProviderKind.GeminiLive;
        }

        if (!Enum.IsDefined(Speed))
        {
            Speed = ModelSpeed.Default;
        }

        if (!Enum.IsDefined(FrameDetail))
        {
            FrameDetail = FrameDetail.High;
        }

        return this;
    }

    private static string? Clean(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) || trimmed.Any(char.IsWhiteSpace) ? null : trimmed;
    }
}

/// <summary>
/// What the Fastest preset changes, on the same model: one step less screen detail, a shorter pause before the live
/// model answers, and less deliberation on the turn-based provider. The model's own thinking settings on the live API
/// aren't changed, because Saraj couldn't confirm which ones it accepts.
/// </summary>
public static class ModelSpeedPreset
{
    public const int FastestEndOfSpeechMs = 500;

    public static FrameDetail LiveDetail(ProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Speed == ModelSpeed.Fastest && settings.FrameDetail == FrameDetail.High ? FrameDetail.Medium : settings.FrameDetail;
    }

    public static int EndOfSpeechMs(ProviderSettings settings, int configured)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Speed == ModelSpeed.Fastest ? Math.Min(configured, FastestEndOfSpeechMs) : configured;
    }

    /// <summary>Low effort for the turn-based model when Fastest is chosen.</summary>
    public static bool LowEffort(ProviderSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Speed == ModelSpeed.Fastest;
    }
}
