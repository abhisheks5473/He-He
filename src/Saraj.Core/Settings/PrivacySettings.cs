namespace Saraj.Core.Settings;

/// <summary>How long Saraj keeps its local logs (which hold the activity log: actions, rules, reviews; never transcripts).</summary>
public sealed class PrivacySettings
{
    public static readonly IReadOnlyList<int> RetentionChoices = [7, 30, 90];

    public int LogRetentionDays { get; set; } = 30;

    public PrivacySettings Normalize()
    {
        if (!RetentionChoices.Contains(LogRetentionDays))
        {
            LogRetentionDays = 30;
        }

        return this;
    }
}
