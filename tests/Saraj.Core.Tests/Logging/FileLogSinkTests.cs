using Saraj.Core.Logging;

namespace Saraj.Core.Tests.Logging;

public sealed class FileLogSinkTests : IDisposable
{
    private static readonly DateTimeOffset Today = new(2026, 12, 17, 10, 30, 0, TimeSpan.FromHours(5.5));

    private readonly TempDirectory temp = new();

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Writes_a_line_to_the_file_for_that_day()
    {
        using (var sink = new FileLogSink(temp.Path, now: Today))
        {
            sink.Write(Today, LogLevel.Info, "hello");
            sink.Write(Today, LogLevel.Error, "boom");
        }

        var lines = File.ReadAllLines(temp.File("saraj-20261217.log"));
        Assert.Equal(2, lines.Length);
        Assert.Equal("2026-12-17T10:30:00.000+05:30 INFO  hello", lines[0]);
        Assert.EndsWith("ERROR boom", lines[1], StringComparison.Ordinal);
    }

    [Fact]
    public void Starts_a_new_file_when_the_day_changes()
    {
        using (var sink = new FileLogSink(temp.Path, now: Today))
        {
            sink.Write(Today, LogLevel.Info, "first day");
            sink.Write(Today.AddDays(1), LogLevel.Info, "second day");
        }

        Assert.Single(File.ReadAllLines(temp.File("saraj-20261217.log")));
        Assert.Single(File.ReadAllLines(temp.File("saraj-20261218.log")));
    }

    [Fact]
    public void Deletes_files_older_than_the_retention_period_only()
    {
        File.WriteAllText(temp.File("saraj-20261201.log"), "old");
        File.WriteAllText(temp.File("saraj-20261209.log"), "old");
        File.WriteAllText(temp.File("saraj-20261210.log"), "kept: exactly 7 days back");
        File.WriteAllText(temp.File("saraj-20261216.log"), "recent");
        File.WriteAllText(temp.File("notes.txt"), "not a log");
        File.WriteAllText(temp.File("saraj-garbage.log"), "unparseable date");

        using var sink = new FileLogSink(temp.Path, retentionDays: 7, now: Today);

        var remaining = Directory.GetFiles(temp.Path).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(["notes.txt", "saraj-20261210.log", "saraj-20261216.log", "saraj-garbage.log"], remaining);
    }

    [Fact]
    public void Log_facade_never_throws_without_a_sink() => Log.Info("no sink configured");
}
