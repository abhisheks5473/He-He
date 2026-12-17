namespace Saraj.Core.Audio;

/// <summary>Voice settings saved in settings.json under "voice".</summary>
public sealed class VoiceSettings
{
    public const int MinEndOfSpeechMs = 300;

    public const int MaxEndOfSpeechMs = 2000;

    /// <summary>Microphone device id. Null uses the Windows default communications microphone.</summary>
    public string? MicrophoneId { get; set; }

    /// <summary>
    /// Uses Windows' communications processing (echo cancellation and noise suppression) when the
    /// microphone driver offers it.
    /// </summary>
    public bool EchoCancellation { get; set; } = true;

    /// <summary>How long a pause ends what you're saying, in milliseconds.</summary>
    public int EndOfSpeechMs { get; set; } = 700;

    /// <summary>
    /// Opt-in: a finger snap or clap approves a pending review. It never starts anything by itself.
    /// </summary>
    public bool SnapToApprove { get; set; }

    public VoiceSettings Normalize()
    {
        EndOfSpeechMs = Math.Clamp(EndOfSpeechMs, MinEndOfSpeechMs, MaxEndOfSpeechMs);
        MicrophoneId = string.IsNullOrWhiteSpace(MicrophoneId) ? null : MicrophoneId.Trim();
        return this;
    }
}
