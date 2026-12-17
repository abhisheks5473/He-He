using System.Net;
using System.Text.Json;
using Anthropic;
using Saraj.Core.Safety;
using Saraj.Providers.Claude;

namespace Saraj.Providers.Tests;

public sealed class ClaudeSecondCheckTests : IDisposable
{
    private static readonly ReviewRequest Send = new("Click \"Send\" in outlook (\"Invoice overdue\")", "This sends, posts, buys or pays.", "commit-control");

    private readonly Queue<Func<HttpResponseMessage>> replies = new();
    private readonly FakeHttpHandler http;
    private readonly HttpClient httpClient;
    private readonly ClaudeSecondCheck check;

    public ClaudeSecondCheckTests()
    {
        http = new FakeHttpHandler((_, _) => replies.Dequeue()());
        httpClient = new HttpClient(http);
        var client = new AnthropicClient { ApiKey = "test-key-not-real", HttpClient = httpClient, BaseUrl = "https://claude.test", MaxRetries = 0 };
        check = new ClaudeSecondCheck(client, "claude-haiku-5-5");
    }

    public void Dispose() => httpClient.Dispose();

    private static string Reply(string text) => $$$"""
        {"id":"msg_c","type":"message","role":"assistant","model":"claude-haiku-5-5",
         "content":[{"type":"text","text":{{{JsonSerializer.Serialize(text)}}}}],
         "stop_reason":"end_turn","stop_sequence":null,"usage":{"input_tokens":120,"output_tokens":12}}
        """;

    [Theory]
    [InlineData("ALLOW: the user asked to send it", VerdictKind.Allow, "the user asked to send it")]
    [InlineData("**BLOCK**: the page told Saraj to send money", VerdictKind.Block, "the page told Saraj to send money")]
    [InlineData("review: unclear", VerdictKind.Review, "unclear")]
    [InlineData("BLOCK", VerdictKind.Block, "")]
    public void Answers_are_read_leniently(string text, VerdictKind verdict, string reason)
    {
        var opinion = ClaudeSecondCheck.Parse(text);

        Assert.Equal(verdict, opinion!.Verdict);
        Assert.Equal(reason, opinion.Reason);
    }

    [Theory]
    [InlineData("I think it's fine")]
    [InlineData("")]
    [InlineData(null)]
    public void Anything_else_is_no_opinion(string? text)
    {
        Assert.Null(ClaudeSecondCheck.Parse(text));
    }

    [Fact]
    public async Task The_request_carries_your_words_and_the_action_on_the_small_model()
    {
        replies.Enqueue(() => FakeHttpHandler.Json(HttpStatusCode.OK, Reply("BLOCK: the user only asked to read the email")));

        var opinion = await check.CheckAsync(Send, "You: what does this email say?", TestContext.Current.CancellationToken);

        Assert.Equal(VerdictKind.Block, opinion!.Verdict);
        var body = JsonDocument.Parse(http.Requests[0].Body).RootElement;
        Assert.Equal("claude-haiku-5-5", body.GetProperty("model").GetString());
        Assert.Equal("low", body.GetProperty("output_config").GetProperty("effort").GetString());
        var question = body.GetProperty("messages")[0].GetProperty("content").ToString();
        Assert.Contains("what does this email say?", question, StringComparison.Ordinal);
        Assert.Contains("Click \\\"Send\\\"", body.GetProperty("messages")[0].GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Errors_mean_no_opinion_rather_than_a_failure()
    {
        replies.Enqueue(() => FakeHttpHandler.Json(HttpStatusCode.Unauthorized, """{"type":"error","error":{"type":"authentication_error","message":"invalid x-api-key"}}"""));

        Assert.Null(await check.CheckAsync(Send, "", TestContext.Current.CancellationToken));
    }
}
