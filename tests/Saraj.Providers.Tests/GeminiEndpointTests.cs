using System.Net;
using System.Text.Json;
using Saraj.Core.Agent;
using Saraj.Providers.Gemini;

namespace Saraj.Providers.Tests;

public class GeminiEndpointTests
{
    private const string Key = "test-key-not-real";

    private static (GeminiKeyEndpoint Endpoint, FakeHttpHandler Http) Make(Func<HttpRequestMessage, string, HttpResponseMessage> respond, string? key = Key)
    {
        var handler = new FakeHttpHandler(respond);
#pragma warning disable CA2000 // The endpoint owns the client for the test's lifetime.
        var endpoint = new GeminiKeyEndpoint(() => key, new HttpClient(handler));
#pragma warning restore CA2000
        return (endpoint, handler);
    }

    [Fact]
    public async Task A_short_lived_token_is_used_when_the_provider_issues_one()
    {
        var (endpoint, http) = Make((_, _) => FakeHttpHandler.Json(HttpStatusCode.OK, """{ "name": "auth_tokens/abc123" }"""));

        var result = await endpoint.GetAsync(CancellationToken.None);

        Assert.Equal("wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContentConstrained", result.Uri.ToString());
        Assert.Equal("Token auth_tokens/abc123", result.Headers["Authorization"]);
        Assert.False(result.Headers.ContainsKey("x-goog-api-key"));

        var (request, body) = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/auth_tokens", request.RequestUri!.ToString());
        Assert.Equal(Key, Assert.Single(request.Headers.GetValues("x-goog-api-key")));
        Assert.DoesNotContain(Key, request.RequestUri.ToString(), StringComparison.Ordinal);

        using var json = JsonDocument.Parse(body);
        Assert.Equal(1, json.RootElement.GetProperty("uses").GetInt32());
        Assert.True(json.RootElement.TryGetProperty("expireTime", out _));
        Assert.True(json.RootElement.TryGetProperty("newSessionExpireTime", out _));
    }

    [Fact]
    public async Task Without_tokens_it_falls_back_to_the_key_header_and_stops_asking()
    {
        var (endpoint, http) = Make((_, _) => FakeHttpHandler.Json(HttpStatusCode.NotFound, """{ "error": { "code": 404, "message": "Method not found." } }"""));

        var first = await endpoint.GetAsync(CancellationToken.None);
        var second = await endpoint.GetAsync(CancellationToken.None);

        Assert.Equal("wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent", first.Uri.ToString());
        Assert.Equal(Key, first.Headers["x-goog-api-key"]);
        Assert.DoesNotContain(Key, first.Uri.ToString(), StringComparison.Ordinal);
        Assert.Equal(first.Uri, second.Uri);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task An_invalid_key_is_reported_as_refused()
    {
        var (endpoint, _) = Make((_, _) => FakeHttpHandler.Json(HttpStatusCode.BadRequest,
            """{ "error": { "code": 400, "message": "API key not valid. Please pass a valid API key.", "details": [ { "reason": "API_KEY_INVALID" } ] } }"""));

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => endpoint.GetAsync(CancellationToken.None));

        Assert.Equal(SessionEndReason.NotAuthorized, ex.Ended.Reason);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, SessionEndReason.ProviderBusy)]
    [InlineData(HttpStatusCode.ServiceUnavailable, SessionEndReason.ProviderBusy)]
    [InlineData(HttpStatusCode.Forbidden, SessionEndReason.NotAuthorized)]
    public async Task Provider_errors_become_reasons_for_the_user(HttpStatusCode status, SessionEndReason expected)
    {
        var (endpoint, _) = Make((_, _) => FakeHttpHandler.Json(status, """{ "error": { "message": "nope" } }"""));

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => endpoint.GetAsync(CancellationToken.None));

        Assert.Equal(expected, ex.Ended.Reason);
    }

    [Fact]
    public async Task No_stored_key_asks_you_to_add_one()
    {
        var (endpoint, http) = Make((_, _) => throw new InvalidOperationException("No request expected."), key: null);

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => endpoint.GetAsync(CancellationToken.None));

        Assert.Equal(SessionEndReason.NotAuthorized, ex.Ended.Reason);
        Assert.Contains("Settings", ex.Ended.Message, StringComparison.Ordinal);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task No_network_is_reported_as_unreachable()
    {
        var (endpoint, _) = Make((_, _) => throw new HttpRequestException("No such host is known."));

        var ex = await Assert.ThrowsAsync<LiveSessionException>(() => endpoint.GetAsync(CancellationToken.None));

        Assert.Equal(SessionEndReason.ConnectionLost, ex.Ended.Reason);
    }
}
