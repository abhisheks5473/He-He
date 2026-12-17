using System.Buffers;
using System.Net;
using System.Net.WebSockets;

namespace Saraj.Providers.Transport;

/// <summary>One received message, or the connection closing.</summary>
public readonly record struct TransportMessage(byte[]? Payload, int CloseCode = 0, string? CloseReason = null)
{
    public bool IsClose => Payload is null;

    public static TransportMessage Closed(int code, string? reason) => new(null, code, reason);
}

/// <summary>The connection was refused before it opened. <see cref="StatusCode"/> is the HTTP status when known.</summary>
public sealed class TransportConnectException : Exception
{
    public TransportConnectException(string message, HttpStatusCode? statusCode, Exception? inner = null)
        : base(message, inner) => StatusCode = statusCode;

    public TransportConnectException()
    {
    }

    public TransportConnectException(string message)
        : base(message)
    {
    }

    public TransportConnectException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public HttpStatusCode? StatusCode { get; }
}

/// <summary>
/// One WebSocket connection, small enough to fake in tests. Messages are whole JSON documents in UTF-8;
/// text and binary frames are treated the same, because the provider may send either.
/// </summary>
public interface ILiveTransport : IAsyncDisposable
{
    Task ConnectAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken);

    Task SendAsync(ReadOnlyMemory<byte> utf8Json, CancellationToken cancellationToken);

    /// <summary>The next whole message, or a close (code 1006 when the connection dropped without one).</summary>
    Task<TransportMessage> ReceiveAsync(CancellationToken cancellationToken);

    Task CloseAsync(int code, string reason, CancellationToken cancellationToken);
}

/// <summary><see cref="ILiveTransport"/> on <see cref="ClientWebSocket"/>.</summary>
public sealed class WebSocketTransport : ILiveTransport
{
    /// <summary>Largest message accepted; reply audio chunks are far smaller.</summary>
    public const int MaxMessageBytes = 16 * 1024 * 1024;

    private readonly ClientWebSocket socket = new();
    private readonly SemaphoreSlim sendLock = new(1, 1);

    public WebSocketTransport()
    {
        socket.Options.CollectHttpResponseDetails = true;
        // Ping every 15 s and give up after 10 s without an answer, so a dead network is noticed in under half a
        // minute instead of waiting for TCP to time out.
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
        socket.Options.KeepAliveTimeout = TimeSpan.FromSeconds(10);
    }

    public async Task ConnectAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        foreach (var (name, value) in headers)
        {
            socket.Options.SetRequestHeader(name, value);
        }

        try
        {
            await socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
        }
        catch (WebSocketException ex)
        {
            var status = socket.HttpStatusCode == 0 ? (HttpStatusCode?)null : socket.HttpStatusCode;
            throw new TransportConnectException(ex.Message, status, ex);
        }
    }

    public async Task SendAsync(ReadOnlyMemory<byte> utf8Json, CancellationToken cancellationToken)
    {
        await sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await socket.SendAsync(utf8Json, WebSocketMessageType.Text, endOfMessage: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            sendLock.Release();
        }
    }

    public async Task<TransportMessage> ReceiveAsync(CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var length = 0;
        try
        {
            while (true)
            {
                if (length == buffer.Length)
                {
                    if (buffer.Length >= MaxMessageBytes)
                    {
                        return TransportMessage.Closed(1009, "Message too big.");
                    }

                    var bigger = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    Buffer.BlockCopy(buffer, 0, bigger, 0, length);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = bigger;
                }

                ValueWebSocketReceiveResult result;
                try
                {
                    result = await socket.ReceiveAsync(buffer.AsMemory(length), cancellationToken).ConfigureAwait(false);
                }
                catch (WebSocketException ex)
                {
                    return TransportMessage.Closed(1006, ex.Message);
                }

                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return TransportMessage.Closed((int?)socket.CloseStatus ?? 1005, socket.CloseStatusDescription);
                }

                length += result.Count;
                if (result.EndOfMessage)
                {
                    return new TransportMessage(buffer.AsSpan(0, length).ToArray());
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public async Task CloseAsync(int code, string reason, CancellationToken cancellationToken)
    {
        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try
            {
                await socket.CloseOutputAsync((WebSocketCloseStatus)code, reason, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // Already gone.
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        socket.Dispose();
        sendLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
