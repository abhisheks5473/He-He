using Saraj.Core.Actions;

namespace Saraj.Core.Safety;

/// <summary>What you said, as far as Saraj's controls are concerned.</summary>
public enum SpokenCommand
{
    None,
    Yes,
    No,
    Continue,
    Stop,
}

/// <summary>
/// Reads approvals and controls from what you said (the provider's transcript of your speech). Matching is by whole
/// words, and "no" wins over "yes" in the same sentence, so a hesitant answer never approves anything.
/// </summary>
public static class SpokenAnswer
{
    private static readonly string[] NoWords = ["no", "nope", "nah", "cancel", "don t", "do not", "dont", "wait", "hold on", "nahi", "mat"];
    private static readonly string[] YesWords = ["yes", "yeah", "yep", "yup", "sure", "approve", "approved", "go ahead", "do it", "send it", "confirm", "ok", "okay", "haan", "ha ji", "theek hai"];
    private static readonly string[] StopWords = ["stop", "stop it", "cancel", "that s enough", "enough", "ruko", "bas"];
    private static readonly string[] ContinueWords = ["continue", "go on", "carry on", "resume", "keep going", "go ahead"];

    /// <summary>An answer to a pending review: Yes, No, or None when it's neither.</summary>
    public static SpokenCommand Review(string? said)
    {
        var words = Words(said);
        if (words.Length == 0)
        {
            return SpokenCommand.None;
        }

        return Has(words, NoWords) || Has(words, StopWords) ? SpokenCommand.No : Has(words, YesWords) ? SpokenCommand.Yes : SpokenCommand.None;
    }

    /// <summary>Stop or Continue while Saraj is acting or paused; None otherwise.</summary>
    public static SpokenCommand Control(string? said)
    {
        var words = Words(said);
        if (words.Length == 0)
        {
            return SpokenCommand.None;
        }

        return Has(words, StopWords) || Has(words, ["don t", "dont"]) ? SpokenCommand.Stop : Has(words, ContinueWords) ? SpokenCommand.Continue : SpokenCommand.None;
    }

    private static string Words(string? said)
    {
        var normalized = AppMatcher.Normalize(said);
        return normalized.Length == 0 ? "" : " " + normalized + " ";
    }

    private static bool Has(string words, IEnumerable<string> phrases) => phrases.Any(p => words.Contains(" " + p + " ", StringComparison.Ordinal));
}
