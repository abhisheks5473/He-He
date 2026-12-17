namespace Saraj.Core.Logging;

public enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
}

public interface ILogSink
{
    void Write(DateTimeOffset time, LogLevel level, string message);
}

/// <summary>
/// App diagnostics log. Never pass API keys, typed text, transcripts or screen content to it:
/// it is for troubleshooting Saraj itself. The user-facing action log is separate.
/// </summary>
public static class Log
{
    private static ILogSink? sink;

    public static void Initialize(ILogSink logSink) => sink = logSink;

    /// <summary>Deletes the log files (Settings → Privacy → Clear logs). Returns how many were deleted.</summary>
    public static int ClearFiles() => (sink as FileLogSink)?.Clear() ?? 0;

    /// <summary>Applies a new retention period now.</summary>
    public static void ApplyRetention(int days) => (sink as FileLogSink)?.ApplyRetention(days);

    public static void Debug(string message) => Write(LogLevel.Debug, message);

    public static void Info(string message) => Write(LogLevel.Info, message);

    public static void Warn(string message) => Write(LogLevel.Warn, message);

    public static void Error(string message, Exception? exception = null) =>
        Write(LogLevel.Error, exception is null ? message : $"{message}{Environment.NewLine}{exception}");

    private static void Write(LogLevel level, string message)
    {
        try
        {
            sink?.Write(DateTimeOffset.Now, level, message);
        }
        catch (IOException)
        {
            // Logging must never take the app down.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
