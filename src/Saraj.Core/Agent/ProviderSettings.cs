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

    public string ClaudeModel { get; set; } = DefaultClaudeModel;

    /// <summary>Your own standing instructions, added after Saraj's own (milestone 8 adds an editor).</summary>
    public string? CustomInstructions { get; set; }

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
