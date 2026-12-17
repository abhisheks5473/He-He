using System.Diagnostics;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Saraj.Core.Agent;
using Saraj.Core.Logging;

namespace Saraj.Providers.Claude;

/// <summary>What a turn-based conversation is set up with.</summary>
public sealed class ClaudeTurnOptions
{
    /// <summary>Server-side refusal fallback (beta): a declined request may be answered by a fallback model.</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    public string Model { get; init; } = ProviderSettings.DefaultClaudeModel;

    public string SystemInstruction { get; init; } = "";

    public long MaxTokens { get; init; } = 4096;

    /// <summary>The conversation starts afresh after this many turns, keeping cost bounded.</summary>
    public int MaxTurns { get; init; } = 30;
}

/// <summary>
/// Turn-based conversations through the official Anthropic SDK (Messages API). Each question carries the current
/// screenshot. History is append-only, with each reply passed back exactly as it came, so prompt caching and the
/// model's own thinking carry from turn to turn. Milestone 5 adds the computer-use toolset for actions.
/// </summary>
public sealed class ClaudeTurnSession : ITurnSession, IDisposable
{
    private readonly AnthropicClient client;
    private readonly ClaudeTurnOptions options;
    private readonly List<BetaMessageParam> history = [];
    private readonly SemaphoreSlim oneAtATime = new(1, 1);

    public ClaudeTurnSession(AnthropicClient client, ClaudeTurnOptions options)
    {
        this.client = client;
        this.options = options;
    }

    public int Turns { get; private set; }

    public void Dispose() => oneAtATime.Dispose();

    public void Reset()
    {
        history.Clear();
        Turns = 0;
    }

    public async Task<TurnReply> AskAsync(string text, byte[]? screenshotJpeg, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        await oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Turns >= options.MaxTurns)
            {
                Log.Info($"Claude: starting a fresh conversation after {Turns} turns.");
                Reset();
            }

            var content = new List<BetaContentBlockParam>();
            if (screenshotJpeg is { Length: > 0 })
            {
                content.Add(new BetaImageBlockParam
                {
                    Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(screenshotJpeg), MediaType = MediaType.ImageJpeg },
                });
            }

            content.Add(new BetaTextBlockParam { Text = text.Trim() });
            var question = new BetaUserMessageParam { Content = content };

            var request = new MessageCreateParams
            {
                Model = options.Model,
                MaxTokens = options.MaxTokens,
                System = options.SystemInstruction,
                Messages = [.. history, question],
                Betas = [ClaudeTurnOptions.FallbackBeta],
                Fallbacks = new Default(),
                OutputConfig = new BetaOutputConfig { Effort = Effort.Medium },
                CacheControl = new BetaCacheControlEphemeral(),
            };

            var watch = Stopwatch.StartNew();
            BetaMessage response;
            try
            {
                response = await client.Beta.Messages.Create(request, cancellationToken).ConfigureAwait(false);
            }
            catch (AnthropicApiException ex)
            {
                throw new LiveSessionException(Describe(ex));
            }
            catch (HttpRequestException ex)
            {
                throw new LiveSessionException(new SessionEnded(SessionEndReason.ConnectionLost, "Couldn't reach Anthropic. Check your internet connection.", ex.Message));
            }

            var elapsed = watch.Elapsed;
            history.Add(question);
            history.Add(new BetaAssistantMessageParam { Content = response.Content.Select(block => new BetaContentBlockParam(block.Json)).ToList() });
            Turns++;

            var usage = new TurnUsage(
                response.Usage.InputTokens,
                response.Usage.OutputTokens,
                response.Usage.CacheReadInputTokens ?? 0,
                response.Usage.CacheCreationInputTokens ?? 0);
            Log.Info($"Claude: reply in {elapsed.TotalMilliseconds:0} ms ({usage.InputTokens} in, {usage.CacheReadTokens} cached, {usage.OutputTokens} out, stop {response.StopReason}).");

            if (response.StopReason == "refusal")
            {
                var why = response.StopDetails is { } details ? $" ({details.Category})" : "";
                return new TurnReply($"Claude declined this request{why}.", [], usage, elapsed, Declined: true);
            }

            var reply = string.Join("\n\n", response.Content
                .Select(block => block.TryPickText(out var t) ? t.Text : null)
                .Where(t => !string.IsNullOrWhiteSpace(t)));
            return new TurnReply(reply, [], usage, elapsed, CutShort: response.StopReason == "max_tokens");
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    public static SessionEnded Describe(AnthropicApiException ex) => ex switch
    {
        AnthropicUnauthorizedException => new(SessionEndReason.NotAuthorized, "Anthropic refused this API key. Check it in Settings → Connection.", ex.Message),
        AnthropicRateLimitException => new(SessionEndReason.ProviderBusy, "Anthropic says this key is over its rate limit. Try again shortly.", ex.Message),
        AnthropicOverloadedException or AnthropicServiceUnavailableException or Anthropic5xxException =>
            new(SessionEndReason.ProviderBusy, "Anthropic's service is busy. Try again shortly.", ex.Message),
        AnthropicNotFoundException => new(SessionEndReason.Rejected, "Anthropic doesn't offer that model to this key. Check the model name in Settings → Connection.", ex.Message),
        _ when ex.Message.Contains("credit balance", StringComparison.OrdinalIgnoreCase) =>
            new(SessionEndReason.NotAuthorized, "This Anthropic account has no credits left. Add some under Billing in the Anthropic Console.", ex.Message),
        _ => new(SessionEndReason.Rejected, "Anthropic rejected the request.", ex.Message),
    };
}
