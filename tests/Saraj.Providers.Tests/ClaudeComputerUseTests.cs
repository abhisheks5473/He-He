using System.Net;
using System.Text.Json;
using Anthropic;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Providers.Claude;

namespace Saraj.Providers.Tests;

/// <summary>Claude's computer-use loop through the real SDK, against a fake HTTP endpoint.</summary>
public sealed class ClaudeComputerUseTests : IDisposable
{
    private const string ToolReply = """
        {
          "id": "msg_t", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [
            { "type": "thinking", "thinking": "", "signature": "sig-1" },
            { "type": "text", "text": "Opening Notepad." },
            { "type": "tool_use", "id": "toolu_1", "name": "launch_app", "input": { "name": "Notepad" } },
            { "type": "tool_use", "id": "toolu_2", "name": "left_click", "input": { "coordinate": [640, 400] }, "toolset_name": "computer" },
            { "type": "tool_use", "id": "toolu_3", "name": "screenshot", "input": {}, "toolset_name": "computer" }
          ],
          "stop_reason": "tool_use", "stop_sequence": null,
          "usage": { "input_tokens": 5000, "output_tokens": 80, "cache_read_input_tokens": 4000, "cache_creation_input_tokens": 0 }
        }
        """;

    private const string DoneReply = """
        {
          "id": "msg_d", "type": "message", "role": "assistant", "model": "claude-opus-5-5",
          "content": [ { "type": "text", "text": "Notepad is open." } ],
          "stop_reason": "end_turn", "stop_sequence": null,
          "usage": { "input_tokens": 5200, "output_tokens": 10, "cache_read_input_tokens": 5000, "cache_creation_input_tokens": 0 }
        }
        """;

    private readonly Queue<string> replies = new();
    private readonly FakeHttpHandler http;
    private readonly HttpClient httpClient;
    private readonly ClaudeTurnSession session;

    public ClaudeComputerUseTests()
    {
        http = new FakeHttpHandler((_, _) => FakeHttpHandler.Json(HttpStatusCode.OK, replies.Count > 0 ? replies.Dequeue() : DoneReply));
        httpClient = new HttpClient(http);
        var client = new AnthropicClient { ApiKey = "test-key-not-real", HttpClient = httpClient, BaseUrl = "https://claude.test", MaxRetries = 0 };
        session = new ClaudeTurnSession(client, new ClaudeTurnOptions { ComputerUse = true, Tools = ToolCatalog.ForTurns() });
    }

    public void Dispose()
    {
        session.Dispose();
        httpClient.Dispose();
    }

    private JsonElement Body(int index) => JsonDocument.Parse(http.Requests[index].Body).RootElement;

    [Fact]
    public async Task The_toolset_and_Sarajs_own_tools_are_offered()
    {
        await session.AskAsync("Open Notepad", [1, 2, 3], TestContext.Current.CancellationToken);

        var tools = Body(0).GetProperty("tools").EnumerateArray().ToList();
        Assert.Equal("computer_toolset_20260801", tools[0].GetProperty("type").GetString());
        Assert.False(tools[0].TryGetProperty("name", out _)); // the toolset entry carries no name or display size
        var launch = tools.Single(t => t.TryGetProperty("name", out var n) && n.GetString() == "launch_app");
        Assert.Equal("object", launch.GetProperty("input_schema").GetProperty("type").GetString());
        Assert.Equal("string", launch.GetProperty("input_schema").GetProperty("properties").GetProperty("name").GetProperty("type").GetString());
        Assert.DoesNotContain(tools, t => t.TryGetProperty("name", out var n) && n.GetString() == "click");
        Assert.False(http.Requests[0].Request.Headers.TryGetValues("anthropic-beta", out var betas) && betas.Any(b => b.Contains("computer-use", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Tool_calls_come_back_in_order_with_their_toolset()
    {
        replies.Enqueue(ToolReply);

        var reply = await session.AskAsync("Open Notepad", null, TestContext.Current.CancellationToken);

        Assert.Equal("Opening Notepad.", reply.Text);
        Assert.Equal(["launch_app", "left_click", "screenshot"], reply.ToolCalls.Select(c => c.Name));
        Assert.Null(reply.ToolCalls[0].Toolset);
        Assert.Equal("computer", reply.ToolCalls[1].Toolset);
        Assert.Equal(640, reply.ToolCalls[1].Arguments.GetProperty("coordinate")[0].GetInt32());
    }

    [Fact]
    public async Task Results_go_back_matched_by_id_echoing_the_toolset_with_errors_and_images()
    {
        replies.Enqueue(ToolReply);
        var first = await session.AskAsync("Open Notepad", null, TestContext.Current.CancellationToken);

        var done = await session.ContinueAsync(
            [
                new TurnToolResult("toolu_1", null, true, "Opened Notepad."),
                new TurnToolResult("toolu_2", "computer", false, "Saraj won't act in Notepad because you hid it."),
                new TurnToolResult("toolu_3", "computer", false, ClaudeTurnOptions.NotExecuted),
            ],
            TestContext.Current.CancellationToken);

        Assert.Equal("Notepad is open.", done.Text);
        Assert.Empty(done.ToolCalls);
        var messages = Body(1).GetProperty("messages");
        Assert.Equal(3, messages.GetArrayLength()); // question, tool calls (passed back as received), results
        Assert.Equal("sig-1", messages[1].GetProperty("content")[0].GetProperty("signature").GetString());
        var results = messages[2].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["toolu_1", "toolu_2", "toolu_3"], results.Select(r => r.GetProperty("tool_use_id").GetString()));
        Assert.All(results, r => Assert.Equal("tool_result", r.GetProperty("type").GetString()));
        Assert.False(results[0].TryGetProperty("toolset_name", out _));
        Assert.False(results[0].TryGetProperty("is_error", out _));
        Assert.Equal("computer", results[1].GetProperty("toolset_name").GetString());
        Assert.True(results[1].GetProperty("is_error").GetBoolean());
        Assert.Equal(ClaudeTurnOptions.NotExecuted, results[2].GetProperty("content")[0].GetProperty("text").GetString());
        Assert.NotNull(first);
    }

    [Fact]
    public async Task Screenshots_ride_inside_the_tool_result()
    {
        replies.Enqueue(ToolReply);
        await session.AskAsync("Open Notepad", null, TestContext.Current.CancellationToken);

        await session.ContinueAsync(
            [
                new TurnToolResult("toolu_1", null, true, "Opened."),
                new TurnToolResult("toolu_2", "computer", true, "Clicked."),
                new TurnToolResult("toolu_3", "computer", true, "Here is a fresh frame.", [0xFF, 0xD8, 0xFF, 0xD9]),
            ],
            TestContext.Current.CancellationToken);

        var shot = Body(1).GetProperty("messages")[2].GetProperty("content")[2].GetProperty("content");
        Assert.Equal("text", shot[0].GetProperty("type").GetString());
        Assert.Equal("image", shot[1].GetProperty("type").GetString());
        Assert.Equal("image/jpeg", shot[1].GetProperty("source").GetProperty("media_type").GetString());
    }

    [Fact]
    public async Task Calls_left_unanswered_get_an_answer_before_the_next_question()
    {
        replies.Enqueue(ToolReply);
        await session.AskAsync("Open Notepad", null, TestContext.Current.CancellationToken);

        // The user stopped the task before any tool ran, then asked something else.
        await session.AskAsync("Never mind. What time is it?", null, TestContext.Current.CancellationToken);

        var content = Body(1).GetProperty("messages")[2].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(["tool_result", "tool_result", "tool_result", "text"], content.Select(c => c.GetProperty("type").GetString()));
        Assert.All(content.Take(3), r => Assert.True(r.GetProperty("is_error").GetBoolean()));
        Assert.Equal("computer", content[1].GetProperty("toolset_name").GetString());
    }

    [Fact]
    public async Task Results_for_only_some_calls_complete_the_rest_as_not_executed()
    {
        replies.Enqueue(ToolReply);
        await session.AskAsync("Open Notepad", null, TestContext.Current.CancellationToken);

        await session.ContinueAsync([new TurnToolResult("toolu_1", null, false, "No app named that.")], TestContext.Current.CancellationToken);

        var results = Body(1).GetProperty("messages")[2].GetProperty("content").EnumerateArray().ToList();
        Assert.Equal(3, results.Count);
        Assert.Equal(ClaudeTurnOptions.NotExecuted, results[2].GetProperty("content")[0].GetProperty("text").GetString());
    }
}
