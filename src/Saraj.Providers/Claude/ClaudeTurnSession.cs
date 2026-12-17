using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Logging;

namespace Saraj.Providers.Claude;

/// <summary>What a turn-based conversation is set up with.</summary>
public sealed class ClaudeTurnOptions
{
    /// <summary>Server-side refusal fallback (beta): a declined request may be answered by a fallback model.</summary>
    public const string FallbackBeta = "server-side-fallback-2026-07-01";

    /// <summary>The exact text for tool calls skipped after an earlier one in the same turn failed.</summary>
    public const string NotExecuted = "Not executed: an earlier computer action in this turn failed.";

    public string Model { get; init; } = ProviderSettings.DefaultClaudeModel;

    public string SystemInstruction { get; init; } = "";

    public long MaxTokens { get; init; } = 4096;

    /// <summary>The conversation starts afresh after this many turns, keeping cost bounded.</summary>
    public int MaxTurns { get; init; } = 60;

    /// <summary>Less deliberation, for the Fastest model speed.</summary>
    public bool LowEffort { get; init; }

    /// <summary>Offer Claude's computer-use toolset (pointer, keys, screenshots, zoom).</summary>
    public bool ComputerUse { get; init; }

    /// <summary>Saraj's own tools offered alongside (launch apps, UI Automation, context).</summary>
    public IReadOnlyList<SarajTool> Tools { get; init; } = [];
}

/// <summary>
/// Turn-based conversations through the official Anthropic SDK (Messages API). Each question carries the current
/// screenshot. With actions on, Claude's computer-use toolset and Saraj's own tools are offered, and the caller runs
/// the tool calls and sends the results back with <see cref="ContinueAsync"/>. History is append-only, with each
/// reply passed back exactly as it came, so prompt caching and the model's own thinking carry from turn to turn.
/// </summary>
public sealed class ClaudeTurnSession : ITurnSession, IDisposable
{
    private readonly AnthropicClient client;
    private readonly ClaudeTurnOptions options;
    private readonly List<BetaToolUnion> tools;
    private readonly List<BetaMessageParam> history = [];
    private readonly SemaphoreSlim oneAtATime = new(1, 1);

    /// <summary>Tool calls from the last reply that haven't been answered (an abandoned task).</summary>
    private IReadOnlyList<ToolCall> unanswered = [];

    public ClaudeTurnSession(AnthropicClient client, ClaudeTurnOptions options)
    {
        this.client = client;
        this.options = options;
        tools = BuildTools(options);
    }

    public int Turns { get; private set; }

    public void Dispose() => oneAtATime.Dispose();

    public void Reset()
    {
        history.Clear();
        unanswered = [];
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

            // A task stopped part-way left tool calls unanswered; the API needs an answer to each before anything else.
            content.AddRange(unanswered.Select(call => ToolResultBlock(new TurnToolResult(call.Id, call.Toolset, false, "Not executed: the user stopped Saraj before this ran."))));
            if (screenshotJpeg is { Length: > 0 })
            {
                content.Add(ImageBlock(screenshotJpeg));
            }

            content.Add(new BetaTextBlockParam { Text = text.Trim() });
            return await SendAsync(content, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            oneAtATime.Release();
        }
    }

    public async Task<TurnReply> ContinueAsync(IReadOnlyList<TurnToolResult> results, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(results);
        await oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var answered = results.Select(r => r.Id).ToHashSet();
            var content = results.Select(ToolResultBlock).ToList();
            content.AddRange(unanswered.Where(c => !answered.Contains(c.Id))
                .Select(c => ToolResultBlock(new TurnToolResult(c.Id, c.Toolset, false, ClaudeTurnOptions.NotExecuted))));
            return await SendAsync(content, cancellationToken).ConfigureAwait(false);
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

    private async Task<TurnReply> SendAsync(List<BetaContentBlockParam> content, CancellationToken cancellationToken)
    {
        var question = new BetaUserMessageParam { Content = content };
        var request = new MessageCreateParams
        {
            Model = options.Model,
            MaxTokens = options.MaxTokens,
            System = options.SystemInstruction,
            Messages = [.. history, question],
            Betas = [ClaudeTurnOptions.FallbackBeta],
            Fallbacks = new Default(),
            OutputConfig = new BetaOutputConfig { Effort = options.LowEffort ? Effort.Low : Effort.Medium },
            CacheControl = new BetaCacheControlEphemeral(),
            Tools = tools.Count > 0 ? tools : null,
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
        var calls = response.Content.Select(block => ReadToolCall(block.Json)).OfType<ToolCall>().ToList();
        unanswered = calls;
        Log.Info($"Claude: reply in {elapsed.TotalMilliseconds:0} ms ({usage.InputTokens} in, {usage.CacheReadTokens} cached, {usage.OutputTokens} out, {calls.Count} tool calls, stop {response.StopReason}).");

        if (response.StopReason == "refusal")
        {
            var why = response.StopDetails is { } details ? $" ({details.Category})" : "";
            unanswered = [];
            return new TurnReply($"Claude declined this request{why}.", [], usage, elapsed, Declined: true);
        }

        var reply = string.Join("\n\n", response.Content
            .Select(block => block.TryPickText(out var t) ? t.Text : null)
            .Where(t => !string.IsNullOrWhiteSpace(t)));
        return new TurnReply(reply, calls, usage, elapsed, CutShort: response.StopReason == "max_tokens");
    }

    private static ToolCall? ReadToolCall(JsonElement block)
    {
        if (block.ValueKind != JsonValueKind.Object
            || !block.TryGetProperty("type", out var type) || type.GetString() != "tool_use"
            || !block.TryGetProperty("id", out var id) || !block.TryGetProperty("name", out var name))
        {
            return null;
        }

        var input = block.TryGetProperty("input", out var i) ? i.Clone() : JsonSerializer.SerializeToElement(new JsonObject());
        var toolset = block.TryGetProperty("toolset_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        return new ToolCall(id.GetString() ?? "", name.GetString() ?? "", input, toolset);
    }

    private static BetaContentBlockParam ToolResultBlock(TurnToolResult result)
    {
        var content = new JsonArray { new JsonObject { ["type"] = "text", ["text"] = result.Text } };
        if (result.ImageJpeg is { Length: > 0 } jpeg)
        {
            content.Add(new JsonObject
            {
                ["type"] = "image",
                ["source"] = new JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = Convert.ToBase64String(jpeg) },
            });
        }

        var block = new JsonObject
        {
            ["type"] = "tool_result",
            ["tool_use_id"] = result.Id,
            ["content"] = content,
        };
        if (!result.Ok)
        {
            block["is_error"] = true;
        }

        if (result.Toolset is { } toolset)
        {
            block["toolset_name"] = toolset;
        }

        return new BetaContentBlockParam(JsonSerializer.SerializeToElement(block));
    }

    private static BetaImageBlockParam ImageBlock(byte[] jpeg) => new()
    {
        Source = new BetaBase64ImageSource { Data = Convert.ToBase64String(jpeg), MediaType = MediaType.ImageJpeg },
    };

    private static List<BetaToolUnion> BuildTools(ClaudeTurnOptions options)
    {
        var list = new List<BetaToolUnion>();
        if (options.ComputerUse)
        {
            list.Add(new BetaToolUnion(JsonSerializer.SerializeToElement(new JsonObject { ["type"] = "computer_toolset_20260801" })));
        }

        foreach (var tool in options.Tools)
        {
            list.Add(new BetaToolUnion(JsonSerializer.SerializeToElement(new JsonObject
            {
                ["name"] = tool.Name,
                ["description"] = tool.Description,
                ["input_schema"] = JsonNode.Parse(tool.Schema(SchemaStyle.JsonSchema).GetRawText()),
            })));
        }

        return list;
    }
}
