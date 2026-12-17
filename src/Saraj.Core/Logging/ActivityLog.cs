using System.Globalization;

namespace Saraj.Core.Logging;

/// <summary>One line of the activity log: what Saraj did or was stopped from doing.</summary>
public sealed record ActivityEntry(DateTimeOffset Time, string Level, string Message);

/// <summary>
/// The activity log is the part of Saraj's logs about acting: actions, safety rules, reviews and answers, pauses,
/// stops, drawings and memory changes. Like the rest of the log it holds no typed text, transcripts or keys.
/// </summary>
public static class ActivityLog
{
    private static readonly string[] Prefixes =
    [
        "Action", "Actions paused", "Actions stopped", "Safety rule", "Review", "The user approved", "The user declined",
        "An action needed approval", "Second check", "Drew ", "Drawing ", "Teach mode", "Do mode", "Memory", "Remembered",
        "Forgot", "Hand-off", "Watching for your mouse", "Stopped watching", "Screen sharing",
    ];

    public static bool IsActivity(string message) => Prefixes.Any(p => message.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Activity lines from the log files in a folder, newest first, at most <paramref name="max"/>.</summary>
    public static IReadOnlyList<ActivityEntry> Read(string directory, int max = 2000)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var result = new List<ActivityEntry>();
        foreach (var file in Directory.EnumerateFiles(directory, "saraj-*.log").OrderDescending())
        {
            string[] lines;
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                lines = reader.ReadToEnd().Split('\n');
            }
            catch (IOException)
            {
                continue;
            }

            for (var i = lines.Length - 1; i >= 0 && result.Count < max; i--)
            {
                if (Parse(lines[i].TrimEnd('\r')) is { } entry && IsActivity(entry.Message))
                {
                    result.Add(entry);
                }
            }

            if (result.Count >= max)
            {
                break;
            }
        }

        return result;
    }

    /// <summary>Reads "2026-12-18T10:00:00.000+05:30 INFO  message"; null for continuation lines.</summary>
    public static ActivityEntry? Parse(string line)
    {
        if (line.Length < 36 || !DateTimeOffset.TryParseExact(line[..29], "yyyy-MM-ddTHH:mm:ss.fffzzz", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return null;
        }

        var level = line[30..35].Trim();
        return new ActivityEntry(time, level, line[36..].Trim());
    }
}
