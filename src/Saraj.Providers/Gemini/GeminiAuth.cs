using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Saraj.Core.Agent;
using Saraj.Core.Logging;

namespace Saraj.Providers.Gemini;

/// <summary>Where to connect and with which headers. Keys and tokens go in headers, never in the URL.</summary>
public sealed record LiveEndpoint(Uri Uri, IReadOnlyDictionary<string, string> Headers, string AuthKind);

public interface ILiveEndpointSource
{
    /// <summary>Called for every connection, including reconnects. Throws <see cref="LiveSessionException"/> when it can't.</summary>
    Task<LiveEndpoint> GetAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Turns your stored key into a connection. It first asks the provider for a short-lived token (one HTTPS call,
/// the key in a header), so the long-lived key never travels on the long-running socket. If the provider doesn't
/// offer tokens for this key or API version, it connects with the key in a request header instead and says so in
/// the log.
/// </summary>
public sealed class GeminiKeyEndpoint : ILiveEndpointSource
{
    public const string ApiVersion = "v1beta";
    public static readonly Uri DefaultRestBase = new("https://generativelanguage.googleapis.com/");
    public static readonly Uri DefaultSocketBase = new("wss://generativelanguage.googleapis.com/");

    private readonly Func<string?> readKey;
    private readonly HttpClient http;
    private readonly Uri restBase;
    private readonly Uri socketBase;
    private readonly TimeProvider time;
    private bool tokensUnavailable;

    public GeminiKeyEndpoint(Func<string?> readKey, HttpClient http, Uri? restBase = null, Uri? socketBase = null, TimeProvider? time = null)
    {
        this.readKey = readKey;
        this.http = http;
        this.restBase = restBase ?? DefaultRestBase;
        this.socketBase = socketBase ?? DefaultSocketBase;
        this.time = time ?? TimeProvider.System;
    }

    public static Uri SocketUri(Uri socketBase, bool constrained) =>
        new(socketBase, $"ws/google.ai.generativelanguage.{ApiVersion}.GenerativeService.BidiGenerateContent{(constrained ? "Constrained" : "")}");

    public async Task<LiveEndpoint> GetAsync(CancellationToken cancellationToken)
    {
        var key = readKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new LiveSessionException(new SessionEnded(SessionEndReason.NotAuthorized, "Add your Gemini API key in Settings → Connection to start."));
        }

        if (!tokensUnavailable)
        {
            var token = await TryCreateTokenAsync(key, cancellationToken).ConfigureAwait(false);
            if (token is not null)
            {
                return new LiveEndpoint(SocketUri(socketBase, constrained: true), new Dictionary<string, string> { ["Authorization"] = "Token " + token }, "short-lived token");
            }
        }

        return new LiveEndpoint(SocketUri(socketBase, constrained: false), new Dictionary<string, string> { ["x-goog-api-key"] = key }, "key header");
    }

    private async Task<string?> TryCreateTokenAsync(string key, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var body = new
        {
            uses = 1,
            expireTime = now.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            newSessionExpireTime = now.AddMinutes(1).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(restBase, $"{ApiVersion}/auth_tokens"))
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("x-goog-api-key", key);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex)
        {
            throw new LiveSessionException(new SessionEnded(SessionEndReason.ConnectionLost, "Couldn't reach Google. Check your internet connection.", ex.Message));
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                var name = ReadString(text, "name");
                if (name is not null)
                {
                    return name;
                }

                Log.Warn("Live: the token reply had no token; connecting with the key header instead.");
                tokensUnavailable = true;
                return null;
            }

            var (message, reason) = ReadError(text);
            var refused = response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                || reason is "API_KEY_INVALID" or "API_KEY_SERVICE_BLOCKED"
                || (message?.Contains("API key", StringComparison.OrdinalIgnoreCase) ?? false);
            if (refused)
            {
                throw new LiveSessionException(new SessionEnded(SessionEndReason.NotAuthorized, "Google refused this API key. Check it in Settings → Connection.", message));
            }

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                throw new LiveSessionException(new SessionEnded(SessionEndReason.ProviderBusy, "Google says this key is over its rate limit or quota. Try again shortly.", message));
            }

            if ((int)response.StatusCode >= 500)
            {
                throw new LiveSessionException(new SessionEnded(SessionEndReason.ProviderBusy, "Google's service is having trouble. Try again shortly.", message));
            }

            Log.Info($"Live: short-lived tokens unavailable ({(int)response.StatusCode}: {message}); connecting with the key header.");
            tokensUnavailable = true;
            return null;
        }
    }

    private static string? ReadString(string json, string name)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty(name, out var value)
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Google's error body: {"error": {"message": ..., "details": [{"reason": ...}]}}.</summary>
    private static (string? Message, string? Reason) ReadError(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("error", out var error) || error.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var message = error.TryGetProperty("message", out var m) ? m.GetString() : null;
            string? reason = null;
            if (error.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Array)
            {
                reason = details.EnumerateArray()
                    .Select(d => d.ValueKind == JsonValueKind.Object && d.TryGetProperty("reason", out var r) ? r.GetString() : null)
                    .FirstOrDefault(r => r is not null);
            }

            return (message, reason);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
