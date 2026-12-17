using Saraj.Core.Agent;

namespace Saraj.Core.Tests.Agent;

public class TranscriptLogTests
{
    [Fact]
    public void Pieces_from_one_speaker_join_until_the_other_speaks()
    {
        var log = new TranscriptLog();

        log.Add(new TranscriptPiece(Speaker.User, "what's"));
        log.Add(new TranscriptPiece(Speaker.User, " on my  screen"));
        log.Add(new TranscriptPiece(Speaker.Saraj, "A spreadsheet"));
        log.Add(new TranscriptPiece(Speaker.Saraj, " of sales."));

        Assert.Equal(
            [new TranscriptLog.Entry(Speaker.User, "what's on my screen"), new TranscriptLog.Entry(Speaker.Saraj, "A spreadsheet of sales.")],
            log.Entries);
    }

    [Fact]
    public void A_finished_turn_starts_a_new_line_next_time()
    {
        var log = new TranscriptLog();
        log.Add(new TranscriptPiece(Speaker.Saraj, "First answer."));
        log.EndTurn();

        log.Add(new TranscriptPiece(Speaker.Saraj, "Second answer."));

        Assert.Equal(2, log.Entries.Count);
        Assert.Equal("Second answer.", log.Last(Speaker.Saraj));
    }

    [Fact]
    public void Typed_text_and_whole_replies_are_lines_of_their_own()
    {
        var log = new TranscriptLog();
        log.Add(new TranscriptPiece(Speaker.User, "spoken"));

        log.AddTyped("  typed follow-up ");
        log.Add(new TranscriptPiece(Speaker.User, "more speech"));
        log.AddReply("Whole reply.");

        Assert.Equal(["spoken", "typed follow-up", "more speech", "Whole reply."], log.Entries.Select(e => e.Text));
        Assert.Equal("more speech", log.Last(Speaker.User));
    }

    [Fact]
    public void Old_lines_fall_off_and_empty_pieces_are_ignored()
    {
        var log = new TranscriptLog(maxLines: 2);
        log.AddTyped("one");
        log.AddTyped("two");
        log.AddTyped("three");
        log.Add(new TranscriptPiece(Speaker.Saraj, ""));

        Assert.Equal(["two", "three"], log.Entries.Select(e => e.Text));
        Assert.Null(log.Last(Speaker.Saraj));
    }
}

public class LatencyTrackerTests
{
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms);

    [Fact]
    public void Measures_from_finishing_to_the_first_reply_only()
    {
        var tracker = new LatencyTracker();
        tracker.UserFinished(Ms(1000));

        Assert.Equal(850, tracker.ReplyStarted(Ms(1850)));
        Assert.Null(tracker.ReplyStarted(Ms(1900))); // Later audio of the same reply.
        Assert.False(tracker.Waiting);
    }

    [Fact]
    public void Cancel_and_restart_measure_the_last_question()
    {
        var tracker = new LatencyTracker();
        tracker.UserFinished(Ms(0));
        tracker.Cancel();
        Assert.Null(tracker.ReplyStarted(Ms(500)));

        tracker.UserFinished(Ms(1000));
        tracker.UserFinished(Ms(2000));
        Assert.Equal(300, tracker.ReplyStarted(Ms(2300)));
    }

    [Fact]
    public void Summary_gives_median_p90_best_and_worst()
    {
        var tracker = new LatencyTracker();
        foreach (var ms in new[] { 900.0, 1100, 1000, 1300, 700, 2000, 800, 1200, 1000, 950 })
        {
            tracker.UserFinished(Ms(0));
            tracker.ReplyStarted(Ms(ms));
        }

        var summary = tracker.Summary()!.Value;

        Assert.Equal(10, summary.Count);
        Assert.Equal(1000, summary.MedianMs);
        Assert.Equal(1370, summary.P90Ms, precision: 6);
        Assert.Equal(700, summary.BestMs);
        Assert.Equal(2000, summary.WorstMs);
        Assert.Null(new LatencyTracker().Summary());
    }
}
