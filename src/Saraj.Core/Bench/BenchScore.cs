using System.Globalization;
using Saraj.Core.Agent;

namespace Saraj.Core.Bench;

public enum BenchMode
{
    /// <summary>60 seconds; one target at a time appears somewhere on a grid; time from appearing to being clicked.</summary>
    Grid,

    /// <summary>60 seconds; one target keeps moving; hits per minute.</summary>
    Moving,
}

/// <summary>A finished bench run. Times are from a target appearing to its click, in milliseconds.</summary>
public sealed record BenchResult(BenchMode Mode, TimeSpan Duration, int Shown, int Hits, int Misses, double? MedianMs, double? P90Ms, double? BestMs)
{
    public double HitsPerMinute => Duration.TotalMinutes <= 0 ? 0 : Hits / Duration.TotalMinutes;

    /// <summary>One line for the results file and the README table.</summary>
    public string ToLine(DateTimeOffset when, string who) => string.Create(CultureInfo.InvariantCulture,
        $"{when:yyyy-MM-dd HH:mm}\t{Mode}\t{who}\t{Duration.TotalSeconds:0}s\tshown {Shown}\thits {Hits}\tmisses {Misses}\t{HitsPerMinute:0.0}/min\tmedian {Ms(MedianMs)}\tp90 {Ms(P90Ms)}\tbest {Ms(BestMs)}");

    private static string Ms(double? ms) => ms is { } value ? string.Create(CultureInfo.InvariantCulture, $"{value:0} ms") : "-";
}

/// <summary>Counts a bench run. All times are offsets on one clock, so it can be tested without waiting.</summary>
public sealed class BenchScore(BenchMode mode)
{
    private readonly List<double> times = [];
    private TimeSpan? shownAt;
    private int shown;
    private int misses;

    public BenchMode Mode { get; } = mode;

    public int Hits => times.Count;

    /// <summary>A new target appeared.</summary>
    public void Shown(TimeSpan at)
    {
        shownAt = at;
        shown++;
    }

    /// <summary>The target was clicked. Returns the time it took, in milliseconds.</summary>
    public double? Hit(TimeSpan at)
    {
        if (shownAt is not { } start || at < start)
        {
            return null;
        }

        var ms = (at - start).TotalMilliseconds;
        times.Add(ms);
        shownAt = null;
        return ms;
    }

    /// <summary>A click that missed the target.</summary>
    public void Miss() => misses++;

    public BenchResult Result(TimeSpan duration)
    {
        if (times.Count == 0)
        {
            return new BenchResult(Mode, duration, shown, 0, misses, null, null, null);
        }

        var sorted = times.Order().ToArray();
        return new BenchResult(Mode, duration, shown, sorted.Length, misses,
            LatencyTracker.Percentile(sorted, 0.5), LatencyTracker.Percentile(sorted, 0.9), sorted[0]);
    }
}
