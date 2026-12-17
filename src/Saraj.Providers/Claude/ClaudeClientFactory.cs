using Anthropic;

namespace Saraj.Providers.Claude;

/// <summary>
/// Makes an SDK client that uses only the key you stored in Saraj and only Anthropic's own address, whatever
/// ANTHROPIC_* environment variables or sign-in profiles exist on the PC.
/// </summary>
public static class ClaudeClientFactory
{
    public const string OfficialBaseUrl = "https://api.anthropic.com";

    public static AnthropicClient Create(string apiKey, HttpClient? http = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        return http is null
            ? new AnthropicClient { ApiKey = apiKey, BaseUrl = OfficialBaseUrl, MaxRetries = 2 }
            : new AnthropicClient { ApiKey = apiKey, BaseUrl = OfficialBaseUrl, MaxRetries = 2, HttpClient = http };
    }
}
