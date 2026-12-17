using System.Net;
using System.Net.WebSockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Saraj.Core.Agent;
using Saraj.Providers.Gemini;
using Saraj.Providers.Transport;

namespace Saraj.Providers.Tests;

/// <summary>The real WebSocket transport and session against a local server on 127.0.0.1.</summary>
public sealed class WebSocketTransportTests : IAsyncDisposable
{
    private WebApplication? app;

    public async ValueTask DisposeAsync()
    {
        if (app is not null)
        {
            await app.DisposeAsync();
        }
    }

    private async Task<Uri> StartServerAsync(Func<HttpContext, WebSocket, Task> handle)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseKestrel(options => options.Listen(IPAddress.Loopback, 0));
        builder.Logging.ClearProviders();
        app = builder.Build();
        app.UseWebSockets();
        app.Map("/ws", async context =>
        {
            if (context.Request.Headers.Authorization != "Token good")
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            await handle(context, socket);
        });
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return new Uri(address.Replace("http://", "ws://", StringComparison.Ordinal) + "/ws");
    }

    private static Dictionary<string, string> Auth(string token = "good") => new() { ["Authorization"] = "Token " + token };

    private static async Task<string> ReadTextAsync(WebSocket socket)
    {
        var buffer = new byte[64 * 1024];
        var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }

    [Fact]
    public async Task Text_and_binary_frames_and_split_messages_arrive_whole_and_the_close_reason_is_kept()
    {
        var uri = await StartServerAsync(async (_, socket) =>
        {
            var hello = await ReadTextAsync(socket);
            await socket.SendAsync(Encoding.UTF8.GetBytes($$"""{"echo":"{{hello.Length}}"}"""), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.SendAsync("""{"binary":true}"""u8.ToArray(), WebSocketMessageType.Binary, true, CancellationToken.None);
            await socket.SendAsync("""{"split":"""u8.ToArray(), WebSocketMessageType.Text, false, CancellationToken.None);
            await socket.SendAsync("""1}"""u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.CloseAsync(WebSocketCloseStatus.PolicyViolation, "Session closed due to client inactivity.", CancellationToken.None);
        });
        await using var transport = new WebSocketTransport();

        await transport.ConnectAsync(uri, Auth(), CancellationToken.None);
        await transport.SendAsync("""{"hi":1}"""u8.ToArray(), CancellationToken.None);

        Assert.Equal("""{"echo":"8"}""", Encoding.UTF8.GetString((await transport.ReceiveAsync(CancellationToken.None)).Payload!));
        Assert.Equal("""{"binary":true}""", Encoding.UTF8.GetString((await transport.ReceiveAsync(CancellationToken.None)).Payload!));
        Assert.Equal("""{"split":1}""", Encoding.UTF8.GetString((await transport.ReceiveAsync(CancellationToken.None)).Payload!));
        var close = await transport.ReceiveAsync(CancellationToken.None);
        Assert.True(close.IsClose);
        Assert.Equal(1008, close.CloseCode);
        Assert.Equal("Session closed due to client inactivity.", close.CloseReason);
    }

    [Fact]
    public async Task A_refused_handshake_reports_the_http_status()
    {
        var uri = await StartServerAsync((_, _) => Task.CompletedTask);
        await using var transport = new WebSocketTransport();

        var ex = await Assert.ThrowsAsync<TransportConnectException>(() => transport.ConnectAsync(uri, Auth("bad"), CancellationToken.None));

        Assert.Equal(HttpStatusCode.Forbidden, ex.StatusCode);
    }

    [Fact]
    public async Task A_whole_session_runs_over_a_real_socket()
    {
        var serverSaw = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var uri = await StartServerAsync(async (_, socket) =>
        {
            var setup = await ReadTextAsync(socket);
            await socket.SendAsync("""{"setupComplete":{}}"""u8.ToArray(), WebSocketMessageType.Text, true, CancellationToken.None);
            var text = await ReadTextAsync(socket);
            serverSaw.TrySetResult(setup + "\n" + text);
            await socket.SendAsync(Golden.Bytes("server/model-audio.json"), WebSocketMessageType.Binary, true, CancellationToken.None);
            await socket.SendAsync(Golden.Bytes("server/turn-complete.json"), WebSocketMessageType.Text, true, CancellationToken.None);
            var buffer = new byte[1024];
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
                }
            }
        });
        var endpoint = new StaticEndpoint(new LiveEndpoint(uri, Auth(), "test token"));
        await using var session = new GeminiLiveSession(new GeminiLiveOptions { SystemInstruction = "You are a test." }, endpoint, () => new WebSocketTransport());
        var audio = new List<AudioChunk>();
        var turnDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.AudioReceived += (_, chunk) => audio.Add(chunk);
        session.TurnComplete += (_, _) => turnDone.TrySetResult();

        await session.StartAsync();
        session.SendText("hello");
        await turnDone.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await session.CloseAsync();

        var seen = await serverSaw.Task;
        Assert.Contains("\"setup\"", seen, StringComparison.Ordinal);
        Assert.Contains("\"text\":\"hello\"", seen, StringComparison.Ordinal);
        Assert.Equal([4, 2], audio.Select(a => a.Pcm16.Length));
        Assert.Equal(LiveSessionState.Ended, session.State);
    }

    private sealed class StaticEndpoint(LiveEndpoint endpoint) : ILiveEndpointSource
    {
        public Task<LiveEndpoint> GetAsync(CancellationToken cancellationToken) => Task.FromResult(endpoint);
    }
}
