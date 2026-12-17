namespace Saraj.Core.Agent;

/// <summary>Summary of measured reply delays, in milliseconds.</summary>
public readonly record struct LatencySummary(int Count, double MedianMs, double P90Ms, double BestMs, double WorstMs);

/// <summary>
/// Measures how long Saraj takes to start answering: from the moment you finished (the end of your words, or
/// pressing Enter) to the first reply audio or text. Times come from the caller's monotonic clock.
/// </summary>
public sealed class LatencyTracker
{
    private readonly Queue<double> samples = new();
    private readonly int keep;
    private TimeSpan? waitingSince;

    public LatencyTracker(int keep = 50)
    {
        this.keep = keep;
    }

    public bool Waiting => waitingSince is not null;

    /// <summary>You finished asking at <paramref name="at"/>. A later call replaces an earlier unanswered one.</summary>
    public void UserFinished(TimeSpan at) => waitingSince = at;

    /// <summary>The reply started. Returns the delay, or null when nothing was waiting (a reply already counted).</summary>
    public double? ReplyStarted(TimeSpan at)
    {
        if (waitingSince is not { } since)
        {
            return null;
        }

        waitingSince = null;
        var ms = Math.Max(0, (at - since).TotalMilliseconds);
        samples.Enqueue(ms);
        while (samples.Count > keep)
        {
            samples.Dequeue();
        }

        return ms;
    }

    /// <summary>You started talking again or the session ended: stop waiting.</summary>
    public void Cancel() => waitingSince = null;

    public LatencySummary? Summary()
    {
        if (samples.Count == 0)
        {
            return null;
        }

        var sorted = samples.Order().ToArray();
        return new LatencySummary(sorted.Length, Percentile(sorted, 0.5), Percentile(sorted, 0.9), sorted[0], sorted[^1]);
    }

    /// <summary>Linear interpolation between closest ranks.</summary>
    internal static double Percentile(double[] sorted, double p)
    {
        if (sorted.Length == 1)
        {
            return sorted[0];
        }

        var rank = p * (sorted.Length - 1);
        var low = (int)Math.Floor(rank);
        var high = Math.Min(low + 1, sorted.Length - 1);
        return sorted[low] + ((sorted[high] - sorted[low]) * (rank - low));
    }
}
