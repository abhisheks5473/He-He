using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Saraj.Providers.Gemini;
using Saraj.Providers.Transport;

namespace Saraj.Providers.Tests;

internal static class Golden
{
    // Names use "/" (as in "server/go-away.json"). Split them, because past 260 characters Windows takes the path
    // literally and won't treat "/" as a separator.
    public static string Path(string name) => System.IO.Path.Combine([AppContext.BaseDirectory, "Golden", .. name.Split('/')]);

    public static byte[] Bytes(string name) => File.ReadAllBytes(Path(name));

    public static void AssertJsonEqual(string goldenName, byte[] actual)
    {
        var expected = JsonNode.Parse(File.ReadAllText(Path(goldenName)));
        var got = JsonNode.Parse(actual);
        Assert.True(JsonNode.DeepEquals(expected, got), $"Expected {goldenName}:\n{expected}\nbut got:\n{got}");
    }
}

/// <summary>A pretend provider. Each client connection shows up in <see cref="Connections"/>.</summary>
internal sealed class FakeLiveServer
{
    private readonly Channel<FakeConnection> opened = Channel.CreateUnbounded<FakeConnection>();
    private readonly List<FakeConnection> all = [];

    /// <summary>When set, the next connection attempts fail with it.</summary>
    public Func<TransportConnectException?> Refuse { get; set; } = () => null;

    public IReadOnlyList<FakeConnection> Connections
    {
        get
        {
            lock (all)
            {
                return [.. all];
            }
        }
    }

    public ILiveTransport Create()
    {
        var connection = new FakeConnection(this);
        lock (all)
        {
            all.Add(connection);
        }

        return connection;
    }

    internal void Opened(FakeConnection connection) => opened.Writer.TryWrite(connection);

    public async Task<FakeConnection> NextConnectionAsync(int timeoutMs = 5000)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        return await opened.Reader.ReadAsync(timeout.Token);
    }

    /// <summary>Waits for a connection, reads its setup and accepts it.</summary>
    public async Task<(FakeConnection Connection, JsonDocument Setup)> AcceptAsync()
    {
        var connection = await NextConnectionAsync();
        var setup = await connection.NextFromClientAsync();
        Assert.True(setup.RootElement.TryGetProperty("setup", out _), "The first message must be the setup.");
        connection.Send("""{ "setupComplete": {} }""");
        return (connection, setup);
    }
}

internal sealed class FakeConnection(FakeLiveServer server) : ILiveTransport
{
    private readonly Channel<byte[]> fromClient = Channel.CreateUnbounded<byte[]>();
    private readonly Channel<TransportMessage> toClient = Channel.CreateUnbounded<TransportMessage>();

    public Uri? Uri { get; private set; }

    public IReadOnlyDictionary<string, string> Headers { get; private set; } = new Dictionary<string, string>();

    public int? ClosedByClient { get; private set; }

    public bool Disposed { get; private set; }

    /// <summary>While set, sends wait on it (a slow network).</summary>
    public TaskCompletionSource? SendGate { get; set; }

    public Task ConnectAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken)
    {
        Uri = uri;
        Headers = headers;
        if (server.Refuse() is { } refusal)
        {
            throw refusal;
        }

        server.Opened(this);
        return Task.CompletedTask;
    }

    public async Task SendAsync(ReadOnlyMemory<byte> utf8Json, CancellationToken cancellationToken)
    {
        if (SendGate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }

        fromClient.Writer.TryWrite(utf8Json.ToArray());
    }

    public async Task<TransportMessage> ReceiveAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await toClient.Reader.ReadAsync(cancellationToken);
        }
        catch (ChannelClosedException)
        {
            return TransportMessage.Closed(1006, "gone");
        }
    }

    public Task CloseAsync(int code, string reason, CancellationToken cancellationToken)
    {
        ClosedByClient ??= code;
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }

    public void Send(string json) => toClient.Writer.TryWrite(new TransportMessage(Encoding.UTF8.GetBytes(json)));

    public void SendGolden(string name) => toClient.Writer.TryWrite(new TransportMessage(Golden.Bytes(name)));

    public void Close(int code, string reason) => toClient.Writer.TryWrite(TransportMessage.Closed(code, reason));

    public async Task<JsonDocument> NextFromClientAsync(int timeoutMs = 5000)
    {
        using var timeout = new CancellationTokenSource(timeoutMs);
        return JsonDocument.Parse(await fromClient.Reader.ReadAsync(timeout.Token));
    }

    /// <summary>The next message that isn't microphone audio.</summary>
    public async Task<JsonDocument> NextNonAudioAsync(int timeoutMs = 5000)
    {
        while (true)
        {
            var message = await NextFromClientAsync(timeoutMs);
            if (!(message.RootElement.TryGetProperty("realtimeInput", out var input) && input.TryGetProperty("audio", out _)))
            {
                return message;
            }

            message.Dispose();
        }
    }

    public bool HasPendingFromClient => fromClient.Reader.Count > 0;
}

internal sealed class FixedEndpoint : ILiveEndpointSource
{
    public static readonly Uri Address = new("wss://live.test/ws");

    public int Calls { get; private set; }

    public Task<LiveEndpoint> GetAsync(CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(new LiveEndpoint(Address, new Dictionary<string, string> { ["Authorization"] = "Token test-token" }, "test token"));
    }
}

/// <summary>Answers HTTP requests from a function and records them.</summary>
internal sealed class FakeHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
        Requests.Add((request, body));
        return respond(request, body);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
}

internal static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 > deadline)
            {
                Assert.Fail("Timed out waiting for a condition.");
            }

            await Task.Delay(10);
        }
    }
}
