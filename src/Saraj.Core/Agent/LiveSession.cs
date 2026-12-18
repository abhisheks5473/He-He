using System.Text.Json;

namespace Saraj.Core.Agent;

/// <summary>Where a live session stands.</summary>
public enum LiveSessionState
{
    Idle,
    Connecting,
    Live,
    Reconnecting,
    Ended,
}

/// <summary>Who said something in a transcript.</summary>
public enum Speaker
{
    User,
    Saraj,
}

/// <summary>A piece of transcript. Providers send these in small pieces as speech goes on.</summary>
public readonly record struct TranscriptPiece(Speaker Speaker, string Text);

/// <summary>Reply audio: 16-bit mono PCM at <see cref="SampleRate"/> (24 kHz on the live provider).</summary>
public readonly record struct AudioChunk(byte[] Pcm16, int SampleRate);

/// <summary>
/// A tool the model may call. <see cref="Parameters"/> is a JSON schema object (OpenAPI subset) or null for none.
/// Non-blocking tools let the model keep talking while the tool runs.
/// </summary>
public sealed record ToolDeclaration(string Name, string Description, JsonElement? Parameters = null, bool NonBlocking = false);

/// <summary>A tool (function) call from the model. <see cref="Arguments"/> is a JSON object.</summary>
/// <param name="Toolset">The provider's toolset the call belongs to ("computer" for Claude's computer-use members), or null.</param>
public sealed record ToolCall(string Id, string Name, JsonElement Arguments, string? Toolset = null);

/// <summary>How a tool result should be woven into what the model is doing (live provider only).</summary>
public enum ToolResultTiming
{
    /// <summary>The provider's default.</summary>
    Default,

    /// <summary>Tell the model at once, interrupting what it is saying.</summary>
    Interrupt,

    /// <summary>Tell the model when it has finished speaking.</summary>
    WhenIdle,

    /// <summary>Add it to the conversation without prompting a reply.</summary>
    Silent,
}

/// <summary>The answer to a <see cref="ToolCall"/>. <see cref="Result"/> is serialized as a JSON object.</summary>
public sealed record ToolResult(string Id, string Name, IReadOnlyDictionary<string, object?> Result, ToolResultTiming Timing = ToolResultTiming.Default);

/// <summary>
/// Token counts reported by the provider for one turn (the last report of a turn is that turn's total). Per-modality
/// counts are keyed by names such as "AUDIO" or "IMAGE". Thinking and tool-use prompt tokens are billed on top.
/// </summary>
public sealed record UsageReport(
    long PromptTokens,
    long ResponseTokens,
    long TotalTokens,
    IReadOnlyDictionary<string, long> PromptByModality,
    IReadOnlyDictionary<string, long> ResponseByModality,
    long ThoughtsTokens = 0,
    long ToolUsePromptTokens = 0,
    long CachedTokens = 0);

/// <summary>Why a session ended.</summary>
public enum SessionEndReason
{
    /// <summary>Saraj or the user closed it.</summary>
    Closed,

    /// <summary>The provider closed it after about 2 minutes without input.</summary>
    Idle,

    /// <summary>The key was refused or the account isn't allowed to use the model.</summary>
    NotAuthorized,

    /// <summary>Quota, rate limit or the provider being busy.</summary>
    ProviderBusy,

    /// <summary>The connection dropped and couldn't be resumed.</summary>
    ConnectionLost,

    /// <summary>The provider rejected a message (a bug, or a setting the model doesn't support).</summary>
    Rejected,
}

/// <summary>A session ended. <see cref="Message"/> is written for the user.</summary>
public sealed record SessionEnded(SessionEndReason Reason, string Message, string? Detail = null);

/// <summary>
/// A streaming conversation with a live model: microphone audio and screen frames go in continuously; audio,
/// transcripts and tool calls come back while the stream keeps running. Sends never block: they are queued.
/// Events may be raised on any thread.
/// </summary>
public interface ILiveSession : IAsyncDisposable
{
    LiveSessionState State { get; }

    event EventHandler<LiveSessionState>? StateChanged;

    event EventHandler<AudioChunk>? AudioReceived;

    event EventHandler<TranscriptPiece>? Transcript;

    /// <summary>The model stopped its reply because you spoke. Drop any reply audio still queued.</summary>
    event EventHandler? Interrupted;

    /// <summary>The model finished its turn.</summary>
    event EventHandler? TurnComplete;

    event EventHandler<ToolCall>? ToolCallRequested;

    /// <summary>These tool calls are no longer wanted; undo or skip them if not yet done.</summary>
    event EventHandler<IReadOnlyList<string>>? ToolCallsCancelled;

    event EventHandler<UsageReport>? Usage;

    event EventHandler<SessionEnded>? Ended;

    /// <summary>Connects and completes setup. Throws <see cref="LiveSessionException"/> when the provider refuses.</summary>
    Task StartAsync(CancellationToken cancellationToken = default);

    /// <summary>16 kHz mono 16-bit PCM from the microphone.</summary>
    void SendAudio(ReadOnlySpan<byte> pcm16);

    /// <summary>Tells the provider the microphone paused (muted), so it doesn't wait for more speech.</summary>
    void EndAudioStream();

    /// <summary>A JPEG screen frame. At most one a second.</summary>
    void SendFrame(byte[] jpeg);

    void SendText(string text);

    void SendToolResult(ToolResult result);

    /// <summary>Closes the session. Safe to call more than once.</summary>
    Task CloseAsync();
}

/// <summary>The provider refused to start a session; <see cref="Ended"/> says why in words for the user.</summary>
public sealed class LiveSessionException : Exception
{
    public LiveSessionException(SessionEnded ended)
        : base(ended.Message) => Ended = ended;

    public LiveSessionException()
        : this(new SessionEnded(SessionEndReason.ConnectionLost, "The session couldn't start."))
    {
    }

    public LiveSessionException(string message)
        : this(new SessionEnded(SessionEndReason.ConnectionLost, message))
    {
    }

    public LiveSessionException(string message, Exception innerException)
        : base(message, innerException) => Ended = new SessionEnded(SessionEndReason.ConnectionLost, message, innerException.Message);

    public SessionEnded Ended { get; }
}
