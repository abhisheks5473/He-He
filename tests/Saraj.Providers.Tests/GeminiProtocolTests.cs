using System.Text.Json;
using Saraj.Core.Agent;
using Saraj.Providers.Gemini;

namespace Saraj.Providers.Tests;

public class GeminiProtocolTests
{
    private static JsonElement Schema(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    [Fact]
    public void Default_setup_matches_the_golden_message()
    {
        var setup = GeminiProtocol.Setup(new GeminiLiveOptions { SystemInstruction = "You are a test." }, resumptionHandle: null);

        Golden.AssertJsonEqual("client/setup-default.json", setup);
    }

    [Fact]
    public void Setup_with_voice_tools_detail_and_handle_matches_the_golden_message()
    {
        var options = new GeminiLiveOptions
        {
            Model = "gemini-4-live",
            SystemInstruction = "You are a test.",
            Voice = "Kore",
            FrameDetail = FrameDetail.Low,
            SilenceDurationMs = 1000,
            Tools =
            [
                new ToolDeclaration("click", "Click a point.", Schema("""{ "type": "OBJECT", "properties": { "x": { "type": "INTEGER" }, "y": { "type": "INTEGER" } }, "required": ["x", "y"] }"""), NonBlocking: true),
                new ToolDeclaration("stop", "Stop the task."),
            ],
        };

        Golden.AssertJsonEqual("client/setup-full.json", GeminiProtocol.Setup(options, "handle-42"));
    }

    [Fact]
    public void Model_names_get_the_models_prefix_once()
    {
        Assert.Equal("models/gemini-live-1", GeminiProtocol.ModelName("gemini-live-1"));
        Assert.Equal("models/gemini-live-1", GeminiProtocol.ModelName("models/gemini-live-1"));
    }

    [Fact]
    public void Realtime_input_messages_match_the_golden_messages()
    {
        Golden.AssertJsonEqual("client/audio.json", GeminiProtocol.Audio([0x00, 0x01, 0x02, 0xFF]));
        Golden.AssertJsonEqual("client/video.json", GeminiProtocol.Video([0xFF, 0xD8, 0xFF, 0xD9]));
        Golden.AssertJsonEqual("client/text.json", GeminiProtocol.Text("What's on my screen?"));
        Golden.AssertJsonEqual("client/audio-stream-end.json", GeminiProtocol.AudioStreamEnd());
    }

    [Fact]
    public void Tool_responses_match_the_golden_messages()
    {
        var result = new ToolResult("call-1", "click", new Dictionary<string, object?> { ["ok"] = true, ["detail"] = "Clicked Save.", ["count"] = 2 }, ToolResultTiming.WhenIdle);
        Golden.AssertJsonEqual("client/tool-response.json", GeminiProtocol.ToolResponse(result));

        var plain = new ToolResult("call-2", "stop", new Dictionary<string, object?> { ["ok"] = true });
        Golden.AssertJsonEqual("client/tool-response-default.json", GeminiProtocol.ToolResponse(plain));
    }

    [Fact]
    public void Setup_complete_is_recognised()
    {
        Assert.True(GeminiProtocol.Parse(Golden.Bytes("server/setup-complete.json")).SetupComplete);
    }

    [Fact]
    public void Reply_audio_is_decoded_with_its_rate_and_thought_text_is_ignored()
    {
        var message = GeminiProtocol.Parse(Golden.Bytes("server/model-audio.json"));

        Assert.Equal(2, message.Audio.Count);
        Assert.Equal([1, 2, 3, 4], message.Audio[0].Pcm16);
        Assert.Equal(24000, message.Audio[0].SampleRate);
        Assert.Equal([5, 6], message.Audio[1].Pcm16);
        Assert.Equal(24000, message.Audio[1].SampleRate); // No rate given: the documented 24 kHz.
        Assert.Null(message.OutputTranscript);
    }

    [Fact]
    public void Transcripts_interruptions_and_turn_ends_are_read()
    {
        var transcripts = GeminiProtocol.Parse(Golden.Bytes("server/transcripts.json"));
        Assert.Equal("what's this", transcripts.InputTranscript);
        Assert.Equal("That's your", transcripts.OutputTranscript);

        Assert.True(GeminiProtocol.Parse(Golden.Bytes("server/interrupted.json")).Interrupted);

        var end = GeminiProtocol.Parse(Golden.Bytes("server/turn-complete.json"));
        Assert.True(end.TurnComplete);
        Assert.Empty(end.Unknown);
    }

    [Fact]
    public void Tool_calls_keep_ids_names_and_arguments()
    {
        var message = GeminiProtocol.Parse(Golden.Bytes("server/tool-call.json"));

        Assert.Equal(2, message.ToolCalls.Count);
        Assert.Equal("call-1", message.ToolCalls[0].Id);
        Assert.Equal("click", message.ToolCalls[0].Name);
        Assert.Equal(640, message.ToolCalls[0].Arguments.GetProperty("x").GetInt32());
        Assert.Equal(JsonValueKind.Object, message.ToolCalls[1].Arguments.ValueKind);
        Assert.Empty(message.ToolCalls[1].Arguments.EnumerateObject());
    }

    [Fact]
    public void Cancellations_are_read_at_the_top_level_and_inside_server_content()
    {
        Assert.Equal(["call-1", "call-3"], GeminiProtocol.Parse(Golden.Bytes("server/tool-cancel.json")).CancelledToolCalls);
        Assert.Equal(["call-9"], GeminiProtocol.Parse(Golden.Bytes("server/tool-cancel-in-content.json")).CancelledToolCalls);
    }

    [Fact]
    public void Go_away_and_resumption_updates_are_read()
    {
        Assert.Equal(TimeSpan.FromSeconds(57), GeminiProtocol.Parse(Golden.Bytes("server/go-away.json")).GoAway);
        Assert.Equal("handle-7", GeminiProtocol.Parse(Golden.Bytes("server/resumption.json")).ResumptionHandle);
        Assert.Null(GeminiProtocol.Parse(Golden.Bytes("server/resumption-not-resumable.json")).ResumptionHandle);
    }

    [Theory]
    [InlineData("\"57s\"", 57_000)]
    [InlineData("\"1.5s\"", 1_500)]
    [InlineData("\"0s\"", 0)]
    [InlineData("12", 12_000)]
    [InlineData("""{ "seconds": "3", "nanos": 250000000 }""", 3_250)]
    public void Durations_are_read_in_every_protobuf_form(string json, int expectedMs)
    {
        using var document = JsonDocument.Parse(json);

        Assert.Equal(TimeSpan.FromMilliseconds(expectedMs), GeminiProtocol.ReadDuration(document.RootElement));
    }

    [Fact]
    public void Usage_is_read_with_per_modality_counts_in_numbers_or_strings()
    {
        var usage = GeminiProtocol.Parse(Golden.Bytes("server/usage.json")).Usage!;

        Assert.Equal(1200, usage.PromptTokens);
        Assert.Equal(300, usage.ResponseTokens);
        Assert.Equal(1500, usage.TotalTokens);
        Assert.Equal(800, usage.PromptByModality["AUDIO"]);
        Assert.Equal(280, usage.PromptByModality["IMAGE"]);
        Assert.Equal(300, usage.ResponseByModality["AUDIO"]);
        Assert.Equal((40, 25, 600), (usage.ThoughtsTokens, usage.ToolUsePromptTokens, usage.CachedTokens));
    }

    [Fact]
    public void Errors_and_unknown_parts_are_reported_not_thrown()
    {
        Assert.Contains("media_resolution", GeminiProtocol.Parse(Golden.Bytes("server/error.json")).Error, StringComparison.Ordinal);

        var unknown = GeminiProtocol.Parse(Golden.Bytes("server/unknown.json"));
        Assert.Equal(["somethingNew"], unknown.Unknown);
        Assert.Null(unknown.Error);
    }

    [Theory]
    [InlineData(1008, "Session closed due to client inactivity.", SessionEndReason.Idle)]
    [InlineData(1007, "API key not valid. Please pass a valid API key.", SessionEndReason.NotAuthorized)]
    [InlineData(1011, "You exceeded your current quota.", SessionEndReason.ProviderBusy)]
    [InlineData(1008, "models/gemini-live-9 is not found for API version v1beta", SessionEndReason.Rejected)]
    [InlineData(1007, "Invalid JSON payload received.", SessionEndReason.Rejected)]
    [InlineData(1011, "Internal error encountered.", SessionEndReason.ConnectionLost)]
    [InlineData(1006, null, SessionEndReason.ConnectionLost)]
    [InlineData(1000, "", SessionEndReason.ConnectionLost)]
    public void Close_codes_and_reasons_are_classified(int code, string? reason, SessionEndReason expected)
    {
        Assert.Equal(expected, GeminiLiveSession.Classify(code, reason, duringSetup: false).Reason);
    }
}
