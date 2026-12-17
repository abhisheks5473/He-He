using Saraj.Core.Logging;

namespace Saraj.Core.Tests.Logging;

public sealed class ActivityLogTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "saraj-log-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Only_activity_lines_are_shown_newest_first()
    {
        using (var sink = new FileLogSink(folder))
        {
            var t = new DateTimeOffset(2026, 12, 18, 9, 0, 0, TimeSpan.FromHours(5.5));
            sink.Write(t, LogLevel.Info, "Saraj 1.0 starting.");
            sink.Write(t.AddSeconds(1), LogLevel.Info, "Action: Left click x1 at 10,10.");
            sink.Write(t.AddSeconds(2), LogLevel.Info, "Safety rule commit-control: asking the user.");
            sink.Write(t.AddSeconds(3), LogLevel.Error, "Something broke.\nat Saraj.Something()");
            sink.Write(t.AddSeconds(4), LogLevel.Info, "The user declined the action.");
        }

        var entries = ActivityLog.Read(folder);

        Assert.Equal(["The user declined the action.", "Safety rule commit-control: asking the user.", "Action: Left click x1 at 10,10."], entries.Select(e => e.Message));
        Assert.Equal("INFO", entries[0].Level);
        Assert.Equal(4, entries[0].Time.Second);
    }

    [Fact]
    public void Clear_deletes_the_files_and_logging_carries_on()
    {
        using var sink = new FileLogSink(folder);
        sink.Write(DateTimeOffset.Now, LogLevel.Info, "Action: one");

        Assert.Equal(1, sink.Clear());
        Assert.Empty(Directory.GetFiles(folder));
        sink.Write(DateTimeOffset.Now, LogLevel.Info, "Action: two");
        Assert.Equal("Action: two", Assert.Single(ActivityLog.Read(folder)).Message);
    }

    [Fact]
    public void A_shorter_retention_removes_old_files_at_once()
    {
        using var sink = new FileLogSink(folder, retentionDays: 90);
        var now = DateTimeOffset.Now;
        sink.Write(now.AddDays(-40), LogLevel.Info, "Action: old");
        sink.Write(now, LogLevel.Info, "Action: new");

        sink.ApplyRetention(30, now);

        Assert.Equal(["Action: new"], ActivityLog.Read(folder).Select(e => e.Message));
    }

    [Fact]
    public void Lines_that_aren_t_log_lines_are_skipped()
    {
        Assert.Null(ActivityLog.Parse("at Saraj.Something()"));
        Assert.Null(ActivityLog.Parse(""));
        Assert.Equal("Action: x", ActivityLog.Parse("2026-12-18T09:00:00.000+05:30 INFO  Action: x")!.Message);
    }
}
