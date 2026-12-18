using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using Saraj.Core.Agent;
using Saraj.Providers.Gemini;
using Saraj.Providers.Transport;

namespace Saraj.Providers.Tests;

/// <summary>The session against a fake provider: setup, streaming, events, reconnects and endings.</summary>
public sealed class GeminiLiveSessionTests : IAsyncDisposable
{
    private readonly FakeLiveServer server = new();
    private readonly FixedEndpoint endpoint = new();
    private readonly GeminiLiveSession session;
    private readonly ConcurrentQueue<string> events = new();
    private readonly TaskCompletionSource<SessionEnded> ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public GeminiLiveSessionTests()
    {
        session = NewSession();
    }

    private GeminiLiveSession NewSession(TimeSpan? setupTimeout = null, TimeSpan[]? reconnectDelays = null, TimeSpan? goAwayMargin = null)
    {
        var s = new GeminiLiveSession(new GeminiLiveOptions { SystemInstruction = "You are a test." }, endpoint, server.Create)
        {
            SetupTimeout = setupTimeout ?? TimeSpan.FromSeconds(5),
            ReconnectDelays = reconnectDelays ?? [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)],
            GoAwayMargin = goAwayMargin ?? TimeSpan.FromSeconds(10),
        };
        s.StateChanged += (_, state) => events.Enqueue($"state:{state}");
        s.AudioReceived += (_, chunk) => events.Enqueue($"audio:{chunk.Pcm16.Length}@{chunk.SampleRate}");
        s.Transcript += (_, piece) => events.Enqueue($"{piece.Speaker}:{piece.Text}");
        s.Interrupted += (_, _) => events.Enqueue("interrupted");
        s.TurnComplete += (_, _) => events.Enqueue("turn-complete");
        s.ToolCallRequested += (_, call) => events.Enqueue($"tool:{call.Id}:{call.Name}");
        s.ToolCallsCancelled += (_, ids) => events.Enqueue($"cancel:{string.Join(",", ids)}");
        s.Usage += (_, usage) => events.Enqueue($"usage:{usage.TotalTokens}");
        s.Ended += (_, reason) =>
        {
            events.Enqueue($"ended:{reason.Reason}");
            ended.TrySetResult(reason);
        };
        return s;
    }

    public async ValueTask DisposeAsync() => await session.DisposeAsync();

    private async Task<FakeConnection> StartAsync()
    {
        var accept = server.AcceptAsync();
        await session.StartAsync();
        return (await accept).Connection;
    }

    private static string? ResumeHandle(JsonDocument setup) =>
        setup.RootElement.GetProperty("setup").GetProperty("sessionResumption").TryGetProperty("handle", out var h) ? h.GetString() : null;

    [Fact]
    public async Task Start_connects_with_the_endpoint_sends_setup_first_and_goes_live()
    {
        var accept = server.AcceptAsync();
        await session.StartAsync();
        var (connection, setup) = await accept;

        Assert.Equal(LiveSessionState.Live, session.State);
        Assert.Equal(FixedEndpoint.Address, connection.Uri);
        Assert.Equal("Token test-token", connection.Headers["Authorization"]);
        Assert.Equal("models/gemini-live-1", setup.RootElement.GetProperty("setup").GetProperty("model").GetString());
        Assert.Null(ResumeHandle(setup));
        Assert.Equal(["state:Connecting", "state:Live"], events);
    }

    [Fact]
    public async Task Microphone_audio_goes_out_in_40_ms_pieces_and_end_of_stream_flushes_the_rest()
    {
        var connection = await StartAsync();

        for (var i = 0; i < 10; i++)
        {
            session.SendAudio(new byte[320]); // 10 ms each.
        }

        for (var i = 0; i < 2; i++)
        {
            using var piece = await connection.NextFromClientAsync();
            Assert.Equal(GeminiLiveSession.AudioBatchBytes, piece.RootElement.GetProperty("realtimeInput").GetProperty("audio").GetProperty("data").GetBytesFromBase64().Length);
        }

        Assert.False(connection.HasPendingFromClient);
        session.EndAudioStream();

        using (var rest = await connection.NextFromClientAsync())
        {
            Assert.Equal(640, rest.RootElement.GetProperty("realtimeInput").GetProperty("audio").GetProperty("data").GetBytesFromBase64().Length);
        }

        using var end = await connection.NextFromClientAsync();
        Assert.True(end.RootElement.GetProperty("realtimeInput").GetProperty("audioStreamEnd").GetBoolean());
    }

    [Fact]
    public async Task On_a_slow_network_only_the_newest_waiting_frame_is_kept()
    {
        var connection = await StartAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.SendGate = gate;

        session.SendText("first");
        await Task.Delay(50); // The text is now stuck in the slow send.
        session.SendFrame([1]);
        session.SendFrame([2]);
        session.SendFrame([3]);
        connection.SendGate = null;
        gate.SetResult();

        using (var text = await connection.NextFromClientAsync())
        {
            Assert.Equal("first", text.RootElement.GetProperty("realtimeInput").GetProperty("text").GetString());
        }

        using (var frame = await connection.NextFromClientAsync())
        {
            Assert.Equal([1], frame.RootElement.GetProperty("realtimeInput").GetProperty("video").GetProperty("data").GetBytesFromBase64());
        }

        await Task.Delay(50);
        Assert.False(connection.HasPendingFromClient);

        // Once sent, the next frame goes out again.
        session.SendFrame([4]);
        using var next = await connection.NextFromClientAsync();
        Assert.Equal([4], next.RootElement.GetProperty("realtimeInput").GetProperty("video").GetProperty("data").GetBytesFromBase64());
    }

    [Fact]
    public async Task Server_messages_become_events_in_order()
    {
        var connection = await StartAsync();

        connection.SendGolden("server/transcripts.json");
        connection.SendGolden("server/model-audio.json");
        connection.SendGolden("server/interrupted.json");
        connection.SendGolden("server/tool-call.json");
        connection.SendGolden("server/tool-cancel.json");
        connection.SendGolden("server/turn-complete.json");
        connection.SendGolden("server/usage.json");

        await Wait.UntilAsync(() => events.Contains("usage:1500"));
        Assert.Equal(
            [
                "state:Connecting", "state:Live",
                "User:what's this", "Saraj:That's your",
                "audio:4@24000", "audio:2@24000",
                "interrupted",
                "tool:call-1:click", "tool:call-2:stop",
                "cancel:call-1,call-3",
                "turn-complete",
                "usage:1500",
            ],
            events);
    }

    [Fact]
    public async Task A_turns_final_usage_comes_before_its_end_so_it_counts_for_that_turn()
    {
        var connection = await StartAsync();
        connection.SendGolden("server/turn-complete-with-usage.json");

        await Wait.UntilAsync(() => events.Contains("turn-complete"));
        Assert.Equal(["state:Connecting", "state:Live", "usage:1000", "turn-complete"], events);
    }

    [Fact]
    public async Task Tool_results_are_sent_back_with_the_call_id()
    {
        var connection = await StartAsync();

        session.SendToolResult(new ToolResult("call-1", "click", new Dictionary<string, object?> { ["ok"] = true }));

        using var response = await connection.NextFromClientAsync();
        var first = response.RootElement.GetProperty("toolResponse").GetProperty("functionResponses")[0];
        Assert.Equal("call-1", first.GetProperty("id").GetString());
        Assert.True(first.GetProperty("response").GetProperty("ok").GetBoolean());
    }

    [Fact]
    public async Task Go_away_while_idle_reconnects_at_once_with_the_latest_handle()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h1", "resumable": true } }""");
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h2", "resumable": true } }""");

        var reconnect = server.AcceptAsync();
        first.SendGolden("server/go-away.json");
        var (second, setup) = await reconnect;

        Assert.Equal("h2", ResumeHandle(setup));
        Assert.Equal(1000, first.ClosedByClient);
        await Wait.UntilAsync(() => session.State == LiveSessionState.Live && events.Count(e => e == "state:Live") == 2);
        Assert.Contains("state:Reconnecting", events);
        Assert.Equal(2, endpoint.Calls); // A fresh token for the new connection.

        session.SendText("still there?");
        using var text = await second.NextNonAudioAsync();
        Assert.Equal("still there?", text.RootElement.GetProperty("realtimeInput").GetProperty("text").GetString());
        Assert.False(ended.Task.IsCompleted);
    }

    [Fact]
    public async Task Go_away_mid_reply_waits_for_the_turn_to_finish()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h1", "resumable": true } }""");
        first.SendGolden("server/model-audio.json");
        first.SendGolden("server/go-away.json");
        await Wait.UntilAsync(() => events.Count(e => e.StartsWith("audio:", StringComparison.Ordinal)) == 2);
        await Task.Delay(100);

        Assert.Single(server.Connections);
        Assert.Null(first.ClosedByClient);

        var reconnect = server.AcceptAsync();
        first.SendGolden("server/turn-complete.json");
        var (_, setup) = await reconnect;

        Assert.Equal("h1", ResumeHandle(setup));
        Assert.Equal(1000, first.ClosedByClient);
    }

    [Fact]
    public async Task Go_away_mid_reply_reconnects_by_the_deadline_if_the_reply_runs_on()
    {
        await using var s = NewSession(goAwayMargin: TimeSpan.FromSeconds(10));
        var accept = server.AcceptAsync();
        await s.StartAsync();
        var (first, _) = await accept;
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h1", "resumable": true } }""");
        first.SendGolden("server/model-audio.json");

        var reconnect = server.AcceptAsync();
        first.Send("""{ "goAway": { "timeLeft": "10.2s" } }""");
        var (_, setup) = await reconnect; // About 200 ms later, with no turn end.

        Assert.Equal("h1", ResumeHandle(setup));
    }

    [Fact]
    public async Task A_dropped_connection_resumes_with_the_handle()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h9", "resumable": true } }""");
        await Task.Delay(50);

        var reconnect = server.AcceptAsync();
        first.Close(1006, "connection reset");
        var (_, setup) = await reconnect;

        Assert.Equal("h9", ResumeHandle(setup));
        await Wait.UntilAsync(() => session.State == LiveSessionState.Live);
        Assert.False(ended.Task.IsCompleted);
    }

    [Fact]
    public async Task Audio_during_a_reconnect_is_dropped_but_text_waits_for_the_new_connection()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h9", "resumable": true } }""");
        await Task.Delay(50);
        first.Close(1011, "Internal error encountered.");

        var second = await server.NextConnectionAsync();
        using var setup = await second.NextFromClientAsync();
        Assert.Equal(LiveSessionState.Reconnecting, session.State);
        session.SendAudio(new byte[GeminiLiveSession.AudioBatchBytes]);
        session.SendFrame([9]);
        session.SendText("after the gap");
        second.Send("""{ "setupComplete": {} }""");

        using var message = await second.NextFromClientAsync();
        Assert.Equal("after the gap", message.RootElement.GetProperty("realtimeInput").GetProperty("text").GetString());
        await Task.Delay(50);
        Assert.False(second.HasPendingFromClient);
    }

    [Fact]
    public async Task A_drop_before_any_handle_ends_the_session()
    {
        var first = await StartAsync();

        first.Close(1006, "connection reset");

        var reason = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionEndReason.ConnectionLost, reason.Reason);
        Assert.Single(server.Connections);
        Assert.Equal(LiveSessionState.Ended, session.State);
    }

    [Fact]
    public async Task Idle_close_ends_the_session_without_reconnecting()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h1", "resumable": true } }""");

        first.Close(1008, "Session closed due to client inactivity.");

        Assert.Equal(SessionEndReason.Idle, (await ended.Task.WaitAsync(TimeSpan.FromSeconds(5))).Reason);
        Assert.Single(server.Connections);
    }

    [Fact]
    public async Task Failed_reconnects_end_the_session_after_the_last_attempt()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h1", "resumable": true } }""");
        await Task.Delay(50);
        server.Refuse = () => new TransportConnectException("no route", statusCode: null);

        first.Close(1006, "connection reset");

        var reason = await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(SessionEndReason.ConnectionLost, reason.Reason);
        Assert.Equal(3, server.Connections.Count); // The first, then two attempts.
    }

    [Fact]
    public async Task A_refused_key_while_reconnecting_ends_at_once_with_the_reason()
    {
        var first = await StartAsync();
        first.Send("""{ "sessionResumptionUpdate": { "newHandle": "h1", "resumable": true } }""");
        await Task.Delay(50);
        server.Refuse = () => new TransportConnectException("403", HttpStatusCode.Forbidden);

        first.Close(1006, "connection reset");

        Assert.Equal(SessionEndReason.NotAuthorized, (await ended.Task.WaitAsync(TimeSpan.FromSeconds(5))).Reason);
        Assert.Equal(2, server.Connections.Count);
    }

    [Fact]
    public async Task Setup_rejected_by_close_throws_with_the_reason()
    {
        var start = session.StartAsync();
        var connection = await server.NextConnectionAsync();
        using var setup = await connection.NextFromClientAsync();

        connection.Close(1007, "Request contains an invalid argument.");

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => start);
        Assert.Equal(SessionEndReason.Rejected, ex.Ended.Reason);
        Assert.Equal(LiveSessionState.Ended, session.State);
        Assert.True(connection.Disposed);
    }

    [Fact]
    public async Task Setup_error_message_throws_with_the_provider_text()
    {
        var start = session.StartAsync();
        var connection = await server.NextConnectionAsync();
        using var setup = await connection.NextFromClientAsync();

        connection.SendGolden("server/error.json");

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => start);
        Assert.Contains("media_resolution", ex.Ended.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden, SessionEndReason.NotAuthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, SessionEndReason.ProviderBusy)]
    [InlineData(null, SessionEndReason.ConnectionLost)]
    public async Task A_refused_connection_throws_a_reason_for_the_user(HttpStatusCode? status, SessionEndReason expected)
    {
        server.Refuse = () => new TransportConnectException("refused", status);

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => session.StartAsync());

        Assert.Equal(expected, ex.Ended.Reason);
    }

    [Fact]
    public async Task No_setup_reply_times_out()
    {
        await using var s = NewSession(setupTimeout: TimeSpan.FromMilliseconds(200));

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => s.StartAsync());

        Assert.Equal(SessionEndReason.ConnectionLost, ex.Ended.Reason);
        Assert.Contains("didn't answer", ex.Ended.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Close_says_goodbye_ends_once_and_can_be_repeated()
    {
        var connection = await StartAsync();

        await session.CloseAsync();
        await session.CloseAsync();

        Assert.Equal(1000, connection.ClosedByClient);
        Assert.Equal(SessionEndReason.Closed, (await ended.Task).Reason);
        Assert.Single(events, e => e.StartsWith("ended:", StringComparison.Ordinal));
        Assert.Equal(LiveSessionState.Ended, session.State);

        session.SendText("ignored");
        session.SendAudio(new byte[GeminiLiveSession.AudioBatchBytes]);
    }

    [Fact]
    public async Task Sends_before_start_are_ignored()
    {
        session.SendAudio(new byte[GeminiLiveSession.AudioBatchBytes]);
        session.SendText("too early");
        var connection = await StartAsync();

        await Task.Delay(50);
        Assert.False(connection.HasPendingFromClient);
    }
}
