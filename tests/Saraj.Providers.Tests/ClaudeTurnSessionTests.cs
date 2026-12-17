using System.Net;
using System.Text.Json;
using Anthropic;
using Saraj.Core.Agent;
using Saraj.Providers.Claude;

namespace Saraj.Providers.Tests;

/// <summary>The turn-based client through the real SDK, against a fake HTTP endpoint.</summary>
public sealed class ClaudeTurnSessionTests : IDisposable
{
    private const string Reply = """
        {
          "id": "msg_1", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [
            { "type": "thinking", "thinking": "", "signature": "sig-abc" },
            { "type": "text", "text": "That's a spreadsheet of March sales." }
          ],
          "stop_reason": "end_turn", "stop_sequence": null,
          "usage": { "input_tokens": 3100, "output_tokens": 24, "cache_read_input_tokens": 0, "cache_creation_input_tokens": 2900 }
        }
        """;

    private readonly Queue<HttpResponseMessage> responses = new();
    private readonly FakeHttpHandler http;
    private readonly HttpClient httpClient;
    private readonly ClaudeTurnSession session;

    public ClaudeTurnSessionTests()
    {
        http = new FakeHttpHandler((_, _) => responses.Count > 0 ? responses.Dequeue() : FakeHttpHandler.Json(HttpStatusCode.OK, Reply));
        httpClient = new HttpClient(http);
        var client = new AnthropicClient { ApiKey = "test-key-not-real", HttpClient = httpClient, BaseUrl = "https://claude.test", MaxRetries = 0 };
        session = new ClaudeTurnSession(client, new ClaudeTurnOptions { SystemInstruction = "You are a test.", MaxTurns = 3 });
    }

    public void Dispose()
    {
        session.Dispose();
        httpClient.Dispose();
    }

    /// <summary>The SDK sends the key as x-api-key, or as a bearer token when the base address isn't its default.</summary>
    private static bool SendsKey(HttpRequestMessage request, string key) =>
        (request.Headers.TryGetValues("x-api-key", out var values) && values.Single() == key)
        || (request.Headers.Authorization is { Scheme: "Bearer" } auth && auth.Parameter == key);

    private static IEnumerable<string> Header(HttpRequestMessage request, string name)
    {
        if (request.Headers.TryGetValues(name, out var values) || (request.Content?.Headers.TryGetValues(name, out values) ?? false))
        {
            return values;
        }

        Assert.Fail($"No {name} header; sent: {string.Join(", ", request.Headers.Select(h => h.Key))}; auth scheme {request.Headers.Authorization?.Scheme}, is the test key: {request.Headers.Authorization?.Parameter == "test-key-not-real"}");
        return [];
    }

    private JsonElement Body(int index) => JsonDocument.Parse(http.Requests[index].Body).RootElement;

    [Fact]
    public async Task A_question_carries_the_screenshot_the_system_text_and_the_documented_defaults()
    {
        var reply = await session.AskAsync("What's on my screen?", [0xFF, 0xD8, 0xFF, 0xD9]);

        Assert.Equal("That's a spreadsheet of March sales.", reply.Text);
        Assert.False(reply.Declined);
        Assert.Equal(3100, reply.Usage.InputTokens);
        Assert.Equal(2900, reply.Usage.CacheWriteTokens);

        var (request, _) = Assert.Single(http.Requests);
        Assert.StartsWith("https://claude.test/v1/messages", request.RequestUri!.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("test-key-not-real", request.RequestUri.ToString(), StringComparison.Ordinal);
        Assert.True(SendsKey(request, "test-key-not-real"));
        Assert.Contains(ClaudeTurnOptions.FallbackBeta, string.Join(",", Header(request, "anthropic-beta")), StringComparison.Ordinal);

        var body = Body(0);
        Assert.Equal("claude-opus-5-5", body.GetProperty("model").GetString());
        Assert.Equal("You are a test.", body.GetProperty("system").GetString());
        Assert.Equal("default", body.GetProperty("fallbacks").GetString());
        Assert.Equal("medium", body.GetProperty("output_config").GetProperty("effort").GetString());
        Assert.Equal("ephemeral", body.GetProperty("cache_control").GetProperty("type").GetString());
        Assert.False(body.TryGetProperty("thinking", out _)); // Always on for this model; sending it adds nothing.

        var message = Assert.Single(body.GetProperty("messages").EnumerateArray());
        Assert.Equal("user", message.GetProperty("role").GetString());
        var parts = message.GetProperty("content");
        Assert.Equal("image", parts[0].GetProperty("type").GetString());
        Assert.Equal("image/jpeg", parts[0].GetProperty("source").GetProperty("media_type").GetString());
        Assert.Equal("/9j/2Q==", parts[0].GetProperty("source").GetProperty("data").GetString());
        Assert.Equal("What's on my screen?", parts[1].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Follow_ups_resend_the_history_with_replies_exactly_as_received()
    {
        await session.AskAsync("What's on my screen?", [1, 2, 3]);
        await session.AskAsync("And the total?", null);

        var messages = Body(1).GetProperty("messages");
        Assert.Equal(3, messages.GetArrayLength());
        Assert.Equal("assistant", messages[1].GetProperty("role").GetString());
        Assert.Equal("thinking", messages[1].GetProperty("content")[0].GetProperty("type").GetString());
        Assert.Equal("sig-abc", messages[1].GetProperty("content")[0].GetProperty("signature").GetString());
        var last = messages[2].GetProperty("content");
        Assert.Equal(1, last.GetArrayLength()); // No screenshot this time.
        Assert.Equal("And the total?", last[0].GetProperty("text").GetString());
        Assert.Equal(2, session.Turns);
    }

    [Fact]
    public async Task The_conversation_starts_afresh_after_the_turn_limit()
    {
        for (var i = 0; i < 4; i++)
        {
            await session.AskAsync($"Question {i}", null);
        }

        Assert.Equal(1, Body(3).GetProperty("messages").GetArrayLength());
        Assert.Equal(1, session.Turns);
    }

    [Fact]
    public async Task A_refusal_is_reported_as_declined()
    {
        responses.Enqueue(FakeHttpHandler.Json(HttpStatusCode.OK, """
            {
              "id": "msg_2", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
              "content": [],
              "stop_reason": "refusal", "stop_sequence": null,
              "stop_details": { "type": "refusal", "category": "cyber", "explanation": "Declined." },
              "usage": { "input_tokens": 10, "output_tokens": 0 }
            }
            """));

        var reply = await session.AskAsync("Do something bad", null);

        Assert.True(reply.Declined);
        Assert.Contains("declined", reply.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reply_that_hits_the_length_limit_is_marked()
    {
        responses.Enqueue(FakeHttpHandler.Json(HttpStatusCode.OK, Reply.Replace("\"end_turn\"", "\"max_tokens\"", StringComparison.Ordinal)));

        Assert.True((await session.AskAsync("Tell me everything", null)).CutShort);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "authentication_error", SessionEndReason.NotAuthorized)]
    [InlineData(HttpStatusCode.TooManyRequests, "rate_limit_error", SessionEndReason.ProviderBusy)]
    [InlineData(HttpStatusCode.NotFound, "not_found_error", SessionEndReason.Rejected)]
    [InlineData((HttpStatusCode)529, "overloaded_error", SessionEndReason.ProviderBusy)]
    public async Task Api_errors_become_reasons_for_the_user_and_leave_the_history_alone(HttpStatusCode status, string type, SessionEndReason expected)
    {
        responses.Enqueue(FakeHttpHandler.Json(status, $$"""{ "type": "error", "error": { "type": "{{type}}", "message": "nope" } }"""));

        var ex = await Assert.ThrowsAsync<Saraj.Core.Agent.LiveSessionException>(() => session.AskAsync("Hello", null));

        Assert.Equal(expected, ex.Ended.Reason);
        Assert.Equal(0, session.Turns);
    }
}

public class ClaudeClientFactoryTests
{
    [Fact]
    public async Task The_app_client_sends_only_the_stored_key_to_the_official_address_whatever_the_environment_says()
    {
        // This machine's environment may set ANTHROPIC_BASE_URL; the factory must ignore it.
        var handler = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(System.Net.HttpStatusCode.OK, """
            { "id": "m", "type": "message", "role": "assistant", "model": "claude-opus-5-5", "content": [ { "type": "text", "text": "hi" } ],
              "stop_reason": "end_turn", "stop_sequence": null, "usage": { "input_tokens": 1, "output_tokens": 1 } }
            """));
        using var http = new HttpClient(handler);
        using var session = new ClaudeTurnSession(ClaudeClientFactory.Create("stored-key-not-real", http), new ClaudeTurnOptions());

        await session.AskAsync("hello", null);

        var request = Assert.Single(handler.Requests).Request;
        Assert.StartsWith("https://api.anthropic.com/v1/messages", request.RequestUri!.ToString(), StringComparison.Ordinal);
        var viaHeader = request.Headers.TryGetValues("x-api-key", out var keys) && keys.Single() == "stored-key-not-real";
        var viaBearer = request.Headers.Authorization is { Scheme: "Bearer", Parameter: "stored-key-not-real" };
        Assert.True(viaHeader || viaBearer);
        Assert.False(viaHeader && request.Headers.Authorization is not null, "Only one credential should be sent.");
    }
}
