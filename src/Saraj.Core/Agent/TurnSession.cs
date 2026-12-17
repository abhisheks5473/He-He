namespace Saraj.Core.Agent;

/// <summary>Token counts for one turn on the turn-based provider.</summary>
public sealed record TurnUsage(long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens);

/// <summary>
/// One reply. <see cref="Declined"/> is set when the model refused the request; <see cref="CutShort"/> when the
/// reply hit its length limit.
/// </summary>
public sealed record TurnReply(string Text, IReadOnlyList<ToolCall> ToolCalls, TurnUsage Usage, TimeSpan Elapsed, bool Declined = false, bool CutShort = false);

/// <summary>The result of one tool call, sent back on the next turn. <see cref="Toolset"/> echoes the call's toolset.</summary>
/// <param name="ImageJpeg">A screenshot or close-up to include, if any.</param>
public sealed record TurnToolResult(string Id, string? Toolset, bool Ok, string Text, byte[]? ImageJpeg = null);

/// <summary>
/// A conversation with a turn-based model: you send text (with a screenshot), it answers. Slower than a live
/// session and without voice replies, but it works with any key for that provider.
/// </summary>
public interface ITurnSession
{
    /// <summary>Throws <see cref="LiveSessionException"/> with a reason for the user when the provider refuses.</summary>
    Task<TurnReply> AskAsync(string text, byte[]? screenshotJpeg, CancellationToken cancellationToken = default);

    /// <summary>Sends the results of the last reply's tool calls and gets the next reply.</summary>
    Task<TurnReply> ContinueAsync(IReadOnlyList<TurnToolResult> results, CancellationToken cancellationToken = default);

    /// <summary>Starts a new conversation.</summary>
    void Reset();

    int Turns { get; }
}
