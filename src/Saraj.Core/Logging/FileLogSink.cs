using System.Globalization;

namespace Saraj.Core.Logging;

/// <summary>
/// Writes one log file per day (saraj-yyyyMMdd.log) and deletes files older than the retention period.
/// </summary>
public sealed class FileLogSink : ILogSink, IDisposable
{
    private const string Prefix = "saraj-";
    private const string Extension = ".log";

    private readonly string directory;
    private readonly Lock gate = new();
    private StreamWriter? writer;
    private DateOnly writerDate;

    public FileLogSink(string directory, int retentionDays = 7, DateTimeOffset? now = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(retentionDays);
        this.directory = directory;
        System.IO.Directory.CreateDirectory(directory);
        DeleteOldFiles(retentionDays, now ?? DateTimeOffset.Now);
    }

    public static string FileNameFor(DateOnly date) =>
        Prefix + date.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + Extension;

    public void Write(DateTimeOffset time, LogLevel level, string message)
    {
        var line = string.Create(
            CultureInfo.InvariantCulture,
            $"{time:yyyy-MM-ddTHH:mm:ss.fffzzz} {level.ToString().ToUpperInvariant(),-5} {message}");

        lock (gate)
        {
            var date = DateOnly.FromDateTime(time.LocalDateTime);
            if (writer is null || date != writerDate)
            {
                writer?.Dispose();
                var stream = new FileStream(
                    Path.Combine(directory, FileNameFor(date)),
                    FileMode.Append,
                    FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);
                writer = new StreamWriter(stream) { AutoFlush = true };
                writerDate = date;
            }

            writer.WriteLine(line);
        }
    }

    /// <summary>The folder the logs are in.</summary>
    public string Directory => directory;

    /// <summary>Deletes every log file now (the next line starts a new one). Returns how many were deleted.</summary>
    public int Clear()
    {
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
            var deleted = 0;
            foreach (var file in System.IO.Directory.EnumerateFiles(directory, Prefix + "*" + Extension))
            {
                try
                {
                    File.Delete(file);
                    deleted++;
                }
                catch (IOException)
                {
                    // Held open by another Saraj process; it goes when that one closes it.
                }
            }

            return deleted;
        }
    }

    /// <summary>Applies a new retention period now.</summary>
    public void ApplyRetention(int retentionDays, DateTimeOffset? now = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(retentionDays);
        lock (gate)
        {
            DeleteOldFiles(retentionDays, now ?? DateTimeOffset.Now);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            writer?.Dispose();
            writer = null;
        }
    }

    private void DeleteOldFiles(int retentionDays, DateTimeOffset now)
    {
        var cutoff = DateOnly.FromDateTime(now.LocalDateTime).AddDays(-retentionDays);
        foreach (var file in System.IO.Directory.EnumerateFiles(directory, Prefix + "*" + Extension))
        {
            var stamp = Path.GetFileNameWithoutExtension(file)[Prefix.Length..];
            if (DateOnly.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                && date < cutoff)
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // In use by another Saraj process; it will be removed next time.
                }
            }
        }
    }
}
