using System.Diagnostics;
using System.Net;
using System.Threading.Channels;
using Saraj.Core.Agent;
using Saraj.Core.Logging;
using Saraj.Providers.Transport;

namespace Saraj.Providers.Gemini;

/// <summary>
/// A live session on the Gemini Live API. Microphone audio is sent in 40 ms pieces, frames as they come (one
/// waiting at most), text and tool results in order. When the provider announces it will close the connection
/// (goAway), or the connection drops, the session reconnects with its latest resumption handle and carries on.
/// Events are raised on a background thread, one at a time, in the order messages arrive.
/// </summary>
public sealed class GeminiLiveSession : ILiveSession
{
    /// <summary>40 ms of 16 kHz mono 16-bit audio.</summary>
    public const int AudioBatchBytes = 1280;

    private readonly GeminiLiveOptions options;
    private readonly ILiveEndpointSource endpoints;
    private readonly Func<ILiveTransport> transports;
    private readonly TimeProvider time;
    private readonly Channel<Outgoing> outgoing = Channel.CreateUnbounded<Outgoing>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource lifetime = new();
    private readonly Lock audioLock = new();
    private readonly byte[] audioBatch = new byte[AudioBatchBytes];
    private int audioBatchLength;
    private int framesQueued;
    private string? resumptionHandle;
    private Task? runTask;
    private int ended;
    private int closeStarted;
    private int disposed;
    private volatile bool closing;
    private volatile bool turnInProgress;
    private volatile LiveSessionState state = LiveSessionState.Idle;

    public GeminiLiveSession(GeminiLiveOptions options, ILiveEndpointSource endpoints, Func<ILiveTransport> transports, TimeProvider? time = null)
    {
        this.options = options;
        this.endpoints = endpoints;
        this.transports = transports;
        this.time = time ?? TimeProvider.System;
    }

    public event EventHandler<LiveSessionState>? StateChanged;

    public event EventHandler<AudioChunk>? AudioReceived;

    public event EventHandler<TranscriptPiece>? Transcript;

    public event EventHandler? Interrupted;

    public event EventHandler? TurnComplete;

    public event EventHandler<ToolCall>? ToolCallRequested;

    public event EventHandler<IReadOnlyList<string>>? ToolCallsCancelled;

    public event EventHandler<UsageReport>? Usage;

    public event EventHandler<SessionEnded>? Ended;

    public LiveSessionState State => state;

    /// <summary>How long to wait for the provider to accept the setup.</summary>
    public TimeSpan SetupTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Waits between reconnect attempts after a dropped connection; its length is the number of attempts.</summary>
    public IReadOnlyList<TimeSpan> ReconnectDelays { get; init; } = [TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)];

    /// <summary>Queued audio or frames older than this are dropped instead of sent late (after a reconnect).</summary>
    public TimeSpan MaxMediaAge { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>When a goAway arrives mid-reply, reconnect no later than this before the connection's end.</summary>
    public TimeSpan GoAwayMargin { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Connections opened so far, including reconnects.</summary>
    public int Connections { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (state != LiveSessionState.Idle)
        {
            throw new InvalidOperationException("A session starts once.");
        }

        SetState(LiveSessionState.Connecting);
        ILiveTransport transport;
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
            transport = await ConnectAsync(linked.Token).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Exchange(ref ended, 1);
            SetState(LiveSessionState.Ended);
            throw;
        }

        SetState(LiveSessionState.Live);
        runTask = Task.Run(() => RunAsync(transport), CancellationToken.None);
    }

    public void SendAudio(ReadOnlySpan<byte> pcm16)
    {
        if (state != LiveSessionState.Live)
        {
            return;
        }

        lock (audioLock)
        {
            while (!pcm16.IsEmpty)
            {
                var take = Math.Min(pcm16.Length, AudioBatchBytes - audioBatchLength);
                pcm16[..take].CopyTo(audioBatch.AsSpan(audioBatchLength));
                audioBatchLength += take;
                pcm16 = pcm16[take..];
                if (audioBatchLength == AudioBatchBytes)
                {
                    Enqueue(new Outgoing(GeminiProtocol.Audio(audioBatch), OutgoingKind.Audio, time.GetTimestamp()));
                    audioBatchLength = 0;
                }
            }
        }
    }

    public void EndAudioStream()
    {
        if (state != LiveSessionState.Live)
        {
            return;
        }

        lock (audioLock)
        {
            if (audioBatchLength > 0)
            {
                Enqueue(new Outgoing(GeminiProtocol.Audio(audioBatch.AsSpan(0, audioBatchLength)), OutgoingKind.Audio, time.GetTimestamp()));
                audioBatchLength = 0;
            }

            Enqueue(new Outgoing(GeminiProtocol.AudioStreamEnd(), OutgoingKind.Control, time.GetTimestamp()));
        }
    }

    public void SendFrame(byte[] jpeg)
    {
        if (state != LiveSessionState.Live)
        {
            return;
        }

        // Keep at most one frame waiting: a newer frame is worth more than an older one sent late.
        if (Interlocked.CompareExchange(ref framesQueued, 1, 0) != 0)
        {
            return;
        }

        Enqueue(new Outgoing(GeminiProtocol.Video(jpeg), OutgoingKind.Frame, time.GetTimestamp()));
    }

    public void SendText(string text)
    {
        if (!string.IsNullOrWhiteSpace(text) && state is LiveSessionState.Live or LiveSessionState.Reconnecting)
        {
            Enqueue(new Outgoing(GeminiProtocol.Text(text.Trim()), OutgoingKind.Control, time.GetTimestamp()));
        }
    }

    public void SendToolResult(ToolResult result)
    {
        if (state is LiveSessionState.Live or LiveSessionState.Reconnecting)
        {
            Enqueue(new Outgoing(GeminiProtocol.ToolResponse(result), OutgoingKind.Control, time.GetTimestamp()));
        }
    }

    public async Task CloseAsync()
    {
        if (Interlocked.Exchange(ref closeStarted, 1) == 0)
        {
            closing = true;
            await lifetime.CancelAsync().ConfigureAwait(false);
        }

        if (runTask is not null)
        {
            await runTask.ConfigureAwait(false);
        }

        End(new SessionEnded(SessionEndReason.Closed, "Session ended."));
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync().ConfigureAwait(false);
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            lifetime.Dispose();
        }
    }

    /// <summary>Opens a connection and completes setup, resuming the conversation when there is a handle.</summary>
    private async Task<ILiveTransport> ConnectAsync(CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var endpoint = await endpoints.GetAsync(cancellationToken).ConfigureAwait(false);
        var transport = transports();
        try
        {
            try
            {
                await transport.ConnectAsync(endpoint.Uri, endpoint.Headers, cancellationToken).ConfigureAwait(false);
            }
            catch (TransportConnectException ex)
            {
                throw new LiveSessionException(ConnectFailure(ex));
            }

            var connected = watch.Elapsed;
            Connections++;
            var resuming = resumptionHandle is not null;
            await transport.SendAsync(GeminiProtocol.Setup(options, resumptionHandle), cancellationToken).ConfigureAwait(false);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(SetupTimeout);
            while (true)
            {
                TransportMessage reply;
                try
                {
                    reply = await transport.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new LiveSessionException(new SessionEnded(SessionEndReason.ConnectionLost, "The provider didn't answer the session setup in time."));
                }

                if (reply.IsClose)
                {
                    throw new LiveSessionException(Classify(reply.CloseCode, reply.CloseReason, duringSetup: true));
                }

                var message = GeminiProtocol.Parse(reply.Payload);
                if (message.Error is not null)
                {
                    throw new LiveSessionException(ClassifyText(message.Error) ?? new SessionEnded(SessionEndReason.Rejected, "The provider refused the session setup.", message.Error));
                }

                Handle(message);
                if (message.SetupComplete)
                {
                    Log.Info($"Live: connected to {options.Model} with {endpoint.AuthKind}{(resuming ? ", resumed" : "")} " +
                        $"(connect {connected.TotalMilliseconds:0} ms, setup {(watch.Elapsed - connected).TotalMilliseconds:0} ms).");
                    return transport;
                }
            }
        }
        catch
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Runs connection after connection until the session ends.</summary>
    private async Task RunAsync(ILiveTransport transport)
    {
        while (true)
        {
            var outcome = await RunConnectionAsync(transport).ConfigureAwait(false);
            await transport.DisposeAsync().ConfigureAwait(false);
            if (closing)
            {
                return;
            }

            if (outcome.Ended is { } final)
            {
                End(final);
                return;
            }

            var next = await ReconnectAsync(outcome.Planned).ConfigureAwait(false);
            if (next is null)
            {
                return;
            }

            transport = next;
        }
    }

    private async Task<ILiveTransport?> ReconnectAsync(bool planned)
    {
        SetState(LiveSessionState.Reconnecting);
        SessionEnded? last = null;
        var delays = planned ? [TimeSpan.Zero, .. ReconnectDelays] : ReconnectDelays;
        foreach (var delay in delays)
        {
            try
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, time, lifetime.Token).ConfigureAwait(false);
                }

                var transport = await ConnectAsync(lifetime.Token).ConfigureAwait(false);
                SetState(LiveSessionState.Live);
                return transport;
            }
            catch (OperationCanceledException) when (closing)
            {
                return null;
            }
            catch (LiveSessionException ex)
            {
                last = ex.Ended;
                Log.Warn($"Live: reconnect failed: {ex.Ended.Reason} {ex.Ended.Detail ?? ex.Ended.Message}");
                if (ex.Ended.Reason is SessionEndReason.NotAuthorized or SessionEndReason.Rejected)
                {
                    break;
                }
            }
        }

        if (!closing)
        {
            End(last is { Reason: SessionEndReason.NotAuthorized or SessionEndReason.Rejected or SessionEndReason.ProviderBusy }
                ? last
                : new SessionEnded(SessionEndReason.ConnectionLost, "The connection to the provider dropped and couldn't be restored.", last?.Detail));
        }

        return null;
    }

    private async Task<(bool Planned, SessionEnded? Ended)> RunConnectionAsync(ILiveTransport transport)
    {
        using var connection = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var sender = SendLoopAsync(transport, connection.Token);
        var goAwayAt = (long?)null;
        try
        {
            while (true)
            {
                TransportMessage received;
                try
                {
                    received = await transport.ReceiveAsync(connection.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (closing)
                {
                    await transport.CloseAsync(1000, "Session ended.", CancellationToken.None).ConfigureAwait(false);
                    return (false, null);
                }
                catch (OperationCanceledException)
                {
                    // The goAway deadline passed mid-reply.
                    return (true, null);
                }

                if (received.IsClose)
                {
                    Log.Info($"Live: connection closed ({received.CloseCode} {received.CloseReason}).");
                    var verdict = Classify(received.CloseCode, received.CloseReason, duringSetup: false);
                    var transient = verdict.Reason == SessionEndReason.ConnectionLost && resumptionHandle is not null;
                    return transient ? (false, null) : (false, verdict);
                }

                ServerMessage message;
                try
                {
                    message = GeminiProtocol.Parse(received.Payload);
                }
                catch (System.Text.Json.JsonException ex)
                {
                    Log.Warn($"Live: unreadable message skipped ({ex.Message}).");
                    continue;
                }

                if (message.Error is not null)
                {
                    return (false, ClassifyText(message.Error) ?? new SessionEnded(SessionEndReason.Rejected, "The provider reported an error.", message.Error));
                }

                Handle(message);
                if (message.GoAway is { } left)
                {
                    Log.Info($"Live: provider will close this connection in {left.TotalSeconds:0} s; reconnecting with the resumption handle.");
                    if (resumptionHandle is null)
                    {
                        Log.Warn("Live: no resumption handle yet; the conversation will restart on the new connection.");
                    }

                    var wait = left - GoAwayMargin;
                    goAwayAt = time.GetTimestamp();
                    if (!turnInProgress || wait <= TimeSpan.Zero)
                    {
                        await transport.CloseAsync(1000, "Reconnecting.", CancellationToken.None).ConfigureAwait(false);
                        return (true, null);
                    }

                    connection.CancelAfter(wait);
                }

                if (goAwayAt is not null && !turnInProgress)
                {
                    await transport.CloseAsync(1000, "Reconnecting.", CancellationToken.None).ConfigureAwait(false);
                    return (true, null);
                }
            }
        }
        finally
        {
            await connection.CancelAsync().ConfigureAwait(false);
            await sender.ConfigureAwait(false);
        }
    }

    private async Task SendLoopAsync(ILiveTransport transport, CancellationToken cancellationToken)
    {
        try
        {
            while (await outgoing.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                while (outgoing.Reader.TryPeek(out var item))
                {
                    if (item.Kind != OutgoingKind.Control && time.GetElapsedTime(item.QueuedAt) > MaxMediaAge)
                    {
                        outgoing.Reader.TryRead(out _);
                        if (item.Kind == OutgoingKind.Frame)
                        {
                            Interlocked.Exchange(ref framesQueued, 0);
                        }

                        continue;
                    }

                    await transport.SendAsync(item.Json, cancellationToken).ConfigureAwait(false);
                    outgoing.Reader.TryRead(out _);
                    if (item.Kind == OutgoingKind.Frame)
                    {
                        Interlocked.Exchange(ref framesQueued, 0);
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Connection over; whatever is still queued goes on the next one.
        }
        catch (Exception ex) when (ex is System.Net.WebSockets.WebSocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The receive side sees the drop and decides what happens next.
            Log.Debug($"Live: send stopped ({ex.Message}).");
        }
    }

    private void Handle(ServerMessage message)
    {
        if (message.ResumptionHandle is not null)
        {
            resumptionHandle = message.ResumptionHandle;
        }

        foreach (var chunk in message.Audio)
        {
            turnInProgress = true;
            AudioReceived?.Invoke(this, chunk);
        }

        if (!string.IsNullOrEmpty(message.InputTranscript))
        {
            Transcript?.Invoke(this, new TranscriptPiece(Speaker.User, message.InputTranscript));
        }

        if (!string.IsNullOrEmpty(message.OutputTranscript))
        {
            turnInProgress = true;
            Transcript?.Invoke(this, new TranscriptPiece(Speaker.Saraj, message.OutputTranscript));
        }

        if (message.Interrupted)
        {
            turnInProgress = false;
            Interrupted?.Invoke(this, EventArgs.Empty);
        }

        foreach (var call in message.ToolCalls)
        {
            ToolCallRequested?.Invoke(this, call);
        }

        if (message.CancelledToolCalls.Count > 0)
        {
            ToolCallsCancelled?.Invoke(this, message.CancelledToolCalls);
        }

        // Usage first: the message that ends a turn carries that turn's final token count.
        if (message.Usage is { } usage)
        {
            Usage?.Invoke(this, usage);
        }

        if (message.TurnComplete)
        {
            turnInProgress = false;
            TurnComplete?.Invoke(this, EventArgs.Empty);
        }

        if (message.Unknown.Count > 0)
        {
            Log.Debug($"Live: ignored message parts: {string.Join(", ", message.Unknown)}.");
        }
    }

    private void Enqueue(Outgoing item)
    {
        if (!outgoing.Writer.TryWrite(item) && item.Kind == OutgoingKind.Frame)
        {
            Interlocked.Exchange(ref framesQueued, 0);
        }
    }

    private void SetState(LiveSessionState next)
    {
        if (state == next || (state == LiveSessionState.Ended && next != LiveSessionState.Ended))
        {
            return;
        }

        state = next;
        StateChanged?.Invoke(this, next);
    }

    private void End(SessionEnded reason)
    {
        if (Interlocked.Exchange(ref ended, 1) != 0)
        {
            return;
        }

        outgoing.Writer.TryComplete();
        SetState(LiveSessionState.Ended);
        Log.Info($"Live: session ended: {reason.Reason}{(reason.Detail is null ? "" : $" ({reason.Detail})")}.");
        Ended?.Invoke(this, reason);
    }

    internal static SessionEnded ConnectFailure(TransportConnectException ex) => ex.StatusCode switch
    {
        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
            new(SessionEndReason.NotAuthorized, "Google refused this API key for the live model. Check it in Settings → Connection.", ex.Message),
        HttpStatusCode.TooManyRequests =>
            new(SessionEndReason.ProviderBusy, "Google says this key is over its rate limit or quota. Try again shortly.", ex.Message),
        HttpStatusCode.NotFound =>
            new(SessionEndReason.Rejected, "Google didn't recognise the live service address. Saraj may need an update.", ex.Message),
        null => new(SessionEndReason.ConnectionLost, "Couldn't reach Google. Check your internet connection.", ex.Message),
        _ => new(SessionEndReason.ConnectionLost, $"Google refused the connection ({(int)ex.StatusCode}).", ex.Message),
    };

    /// <summary>What a close means. ConnectionLost is the only reason worth reconnecting for.</summary>
    internal static SessionEnded Classify(int code, string? reason, bool duringSetup)
    {
        if (ClassifyText(reason) is { } byText)
        {
            return byText;
        }

        return code switch
        {
            1007 or 1008 => new(SessionEndReason.Rejected, duringSetup
                ? "The provider refused the session settings. The model name may be wrong; check Settings → Connection."
                : "The provider closed the session after rejecting a message.", $"{code} {reason}"),
            1009 => new(SessionEndReason.Rejected, "A message was too big for the provider.", $"{code} {reason}"),
            _ => new(SessionEndReason.ConnectionLost, "The connection to the provider dropped.", $"{code} {reason}"),
        };
    }

    internal static SessionEnded? ClassifyText(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return null;
        }

        bool Has(string text) => reason.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (Has("inactivity"))
        {
            return new(SessionEndReason.Idle, "Session closed after two minutes without input.", reason);
        }

        if (Has("API key") || Has("PERMISSION_DENIED") || Has("unauthenticated") || Has("permission"))
        {
            return new(SessionEndReason.NotAuthorized, "Google refused this API key for the live model. Check it in Settings → Connection.", reason);
        }

        if (Has("quota") || Has("RESOURCE_EXHAUSTED") || Has("rate limit"))
        {
            return new(SessionEndReason.ProviderBusy, "Google says this key is over its rate limit or quota. Try again shortly.", reason);
        }

        if (Has("not found") && Has("model"))
        {
            return new(SessionEndReason.Rejected, "Google doesn't offer that live model to this key. Check the model name in Settings → Connection.", reason);
        }

        return null;
    }

    private enum OutgoingKind
    {
        Control,
        Audio,
        Frame,
    }

    private readonly record struct Outgoing(byte[] Json, OutgoingKind Kind, long QueuedAt);
}
