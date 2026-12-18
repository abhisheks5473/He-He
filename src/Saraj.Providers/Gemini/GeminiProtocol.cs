using System.Buffers;
using System.Globalization;
using System.Text.Json;
using Saraj.Core.Agent;

namespace Saraj.Providers.Gemini;

/// <summary>What a live session is set up with.</summary>
public sealed class GeminiLiveOptions
{
    public string Model { get; init; } = ProviderSettings.DefaultLiveModel;

    public string SystemInstruction { get; init; } = "";

    /// <summary>Prebuilt voice name; null keeps the model's default (and sends no speech settings).</summary>
    public string? Voice { get; init; }

    public FrameDetail FrameDetail { get; init; } = FrameDetail.High;

    public IReadOnlyList<ToolDeclaration> Tools { get; init; } = [];

    /// <summary>How long a pause ends your turn on the provider's own speech detection.</summary>
    public int SilenceDurationMs { get; init; } = 700;

    /// <summary>Context-window compression; without it audio+video sessions end after about 2 minutes.</summary>
    public bool SlidingWindow { get; init; } = true;
}

/// <summary>One server message, flattened. Several fields may be set at once.</summary>
internal sealed class ServerMessage
{
    public bool SetupComplete { get; set; }

    public List<AudioChunk> Audio { get; } = [];

    public string? InputTranscript { get; set; }

    public string? OutputTranscript { get; set; }

    public bool Interrupted { get; set; }

    public bool TurnComplete { get; set; }

    public List<ToolCall> ToolCalls { get; } = [];

    public List<string> CancelledToolCalls { get; } = [];

    /// <summary>Set when the server plans to close this connection; the value is how long is left.</summary>
    public TimeSpan? GoAway { get; set; }

    public string? ResumptionHandle { get; set; }

    public UsageReport? Usage { get; set; }

    /// <summary>An error object sent in place of a normal message.</summary>
    public string? Error { get; set; }

    /// <summary>Top-level keys nobody handled, for the log.</summary>
    public List<string> Unknown { get; } = [];
}

/// <summary>
/// The live provider's wire format: JSON over WebSocket, camelCase keys, binary data in base64. Written from the
/// published protocol reference; see docs/PROTOCOL-NOTES.md for what was checked where.
/// </summary>
internal static class GeminiProtocol
{
    public const int InputSampleRate = 16000;
    public const int DefaultOutputSampleRate = 24000;
    public const string AudioMimeType = "audio/pcm;rate=16000";

    private static readonly JsonElement EmptyObject = MakeEmptyObject();

    public static string ModelName(string model) => model.StartsWith("models/", StringComparison.Ordinal) ? model : "models/" + model;

    public static byte[] Setup(GeminiLiveOptions options, string? resumptionHandle) => Write(w =>
    {
        w.WriteStartObject("setup");
        w.WriteString("model", ModelName(options.Model));

        w.WriteStartObject("generationConfig");
        w.WriteStartArray("responseModalities");
        w.WriteStringValue("AUDIO");
        w.WriteEndArray();
        w.WriteString("mediaResolution", options.FrameDetail switch
        {
            FrameDetail.Low => "MEDIA_RESOLUTION_LOW",
            FrameDetail.Medium => "MEDIA_RESOLUTION_MEDIUM",
            _ => "MEDIA_RESOLUTION_HIGH",
        });
        if (!string.IsNullOrWhiteSpace(options.Voice))
        {
            w.WriteStartObject("speechConfig");
            w.WriteStartObject("voiceConfig");
            w.WriteStartObject("prebuiltVoiceConfig");
            w.WriteString("voiceName", options.Voice);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        w.WriteEndObject();

        if (!string.IsNullOrWhiteSpace(options.SystemInstruction))
        {
            w.WriteStartObject("systemInstruction");
            w.WriteStartArray("parts");
            w.WriteStartObject();
            w.WriteString("text", options.SystemInstruction);
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }

        if (options.Tools.Count > 0)
        {
            w.WriteStartArray("tools");
            w.WriteStartObject();
            w.WriteStartArray("functionDeclarations");
            foreach (var tool in options.Tools)
            {
                w.WriteStartObject();
                w.WriteString("name", tool.Name);
                w.WriteString("description", tool.Description);
                if (tool.Parameters is { } parameters)
                {
                    w.WritePropertyName("parameters");
                    parameters.WriteTo(w);
                }

                if (tool.NonBlocking)
                {
                    w.WriteString("behavior", "NON_BLOCKING");
                }

                w.WriteEndObject();
            }

            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndArray();
        }

        w.WriteStartObject("realtimeInputConfig");
        w.WriteStartObject("automaticActivityDetection");
        w.WriteNumber("silenceDurationMs", options.SilenceDurationMs);
        w.WriteEndObject();
        w.WriteEndObject();

        w.WriteStartObject("inputAudioTranscription");
        w.WriteEndObject();
        w.WriteStartObject("outputAudioTranscription");
        w.WriteEndObject();

        w.WriteStartObject("sessionResumption");
        if (resumptionHandle is not null)
        {
            w.WriteString("handle", resumptionHandle);
        }

        w.WriteEndObject();

        if (options.SlidingWindow)
        {
            w.WriteStartObject("contextWindowCompression");
            w.WriteStartObject("slidingWindow");
            w.WriteEndObject();
            w.WriteEndObject();
        }

        w.WriteEndObject();
    });

    public static byte[] Audio(ReadOnlySpan<byte> pcm16) => Blob("audio", pcm16, AudioMimeType);

    public static byte[] Video(ReadOnlySpan<byte> jpeg) => Blob("video", jpeg, "image/jpeg");

    public static byte[] Text(string text) => Write(w =>
    {
        w.WriteStartObject("realtimeInput");
        w.WriteString("text", text);
        w.WriteEndObject();
    });

    public static byte[] AudioStreamEnd() => Write(w =>
    {
        w.WriteStartObject("realtimeInput");
        w.WriteBoolean("audioStreamEnd", true);
        w.WriteEndObject();
    });

    public static byte[] ToolResponse(ToolResult result) => Write(w =>
    {
        w.WriteStartObject("toolResponse");
        w.WriteStartArray("functionResponses");
        w.WriteStartObject();
        w.WriteString("id", result.Id);
        w.WriteString("name", result.Name);
        w.WritePropertyName("response");
        JsonSerializer.Serialize(w, result.Result, ProviderJson.Options);
        var scheduling = result.Timing switch
        {
            ToolResultTiming.Interrupt => "INTERRUPT",
            ToolResultTiming.WhenIdle => "WHEN_IDLE",
            ToolResultTiming.Silent => "SILENT",
            _ => null,
        };
        if (scheduling is not null)
        {
            w.WriteString("scheduling", scheduling);
        }

        w.WriteEndObject();
        w.WriteEndArray();
        w.WriteEndObject();
    });

    public static ServerMessage Parse(ReadOnlySpan<byte> utf8Json)
    {
        var message = new ServerMessage();
        if (utf8Json.IsEmpty)
        {
            return message;
        }

        var reader = new Utf8JsonReader(utf8Json);
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
        {
            message.Error = "The provider sent something that isn't a message.";
            return message;
        }

        foreach (var property in root.EnumerateObject())
        {
            switch (property.Name)
            {
                case "setupComplete":
                    message.SetupComplete = true;
                    break;
                case "serverContent":
                    ReadServerContent(property.Value, message);
                    break;
                case "toolCall":
                    ReadToolCalls(property.Value, message);
                    break;
                case "toolCallCancellation":
                    ReadCancellation(property.Value, message);
                    break;
                case "goAway":
                    message.GoAway = ReadDuration(property.Value.TryGetProperty("timeLeft", out var left) ? left : default) ?? TimeSpan.Zero;
                    break;
                case "sessionResumptionUpdate":
                    ReadResumption(property.Value, message);
                    break;
                case "usageMetadata":
                    message.Usage = ReadUsage(property.Value);
                    break;
                case "error":
                    message.Error = property.Value.ValueKind == JsonValueKind.Object && property.Value.TryGetProperty("message", out var text)
                        ? text.GetString()
                        : property.Value.ToString();
                    break;
                case "voiceActivity":
                case "voiceActivityDetectionSignal":
                case "sessionId":
                    break;
                default:
                    message.Unknown.Add(property.Name);
                    break;
            }
        }

        return message;
    }

    /// <summary>Reads a protobuf JSON duration ("57s", "1.5s") or a {seconds, nanos} object.</summary>
    public static TimeSpan? ReadDuration(JsonElement value)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                var text = value.GetString()!.Trim();
                if (text.EndsWith('s'))
                {
                    text = text[..^1];
                }

                return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0
                    ? TimeSpan.FromSeconds(seconds)
                    : null;
            case JsonValueKind.Number:
                return TimeSpan.FromSeconds(value.GetDouble());
            case JsonValueKind.Object:
                var whole = value.TryGetProperty("seconds", out var s) ? ReadLong(s) : 0;
                var nanos = value.TryGetProperty("nanos", out var n) ? ReadLong(n) : 0;
                return TimeSpan.FromSeconds(whole) + TimeSpan.FromTicks(nanos / 100);
            default:
                return null;
        }
    }

    private static void ReadServerContent(JsonElement content, ServerMessage message)
    {
        if (content.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (content.TryGetProperty("modelTurn", out var turn) && turn.TryGetProperty("parts", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var part in parts.EnumerateArray())
            {
                if (part.TryGetProperty("inlineData", out var data)
                    && data.TryGetProperty("data", out var bytes)
                    && bytes.ValueKind == JsonValueKind.String)
                {
                    var mime = data.TryGetProperty("mimeType", out var m) ? m.GetString() : null;
                    if (mime is null || mime.StartsWith("audio/pcm", StringComparison.OrdinalIgnoreCase))
                    {
                        message.Audio.Add(new AudioChunk(bytes.GetBytesFromBase64(), SampleRateOf(mime)));
                    }
                }
            }
        }

        if (content.TryGetProperty("inputTranscription", out var input) && input.TryGetProperty("text", out var inputText))
        {
            message.InputTranscript = inputText.GetString();
        }

        if (content.TryGetProperty("outputTranscription", out var output) && output.TryGetProperty("text", out var outputText))
        {
            message.OutputTranscript = outputText.GetString();
        }

        message.Interrupted |= IsTrue(content, "interrupted");
        message.TurnComplete |= IsTrue(content, "turnComplete");
        if (content.TryGetProperty("toolCallCancellation", out var cancellation))
        {
            ReadCancellation(cancellation, message);
        }
    }

    private static void ReadToolCalls(JsonElement toolCall, ServerMessage message)
    {
        if (!toolCall.TryGetProperty("functionCalls", out var calls) || calls.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var call in calls.EnumerateArray())
        {
            var id = call.TryGetProperty("id", out var i) ? i.GetString() : null;
            var name = call.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            var arguments = call.TryGetProperty("args", out var a) && a.ValueKind == JsonValueKind.Object
                ? a.Clone()
                : EmptyObject;
            message.ToolCalls.Add(new ToolCall(id ?? name, name, arguments));
        }
    }

    private static void ReadCancellation(JsonElement cancellation, ServerMessage message)
    {
        if (cancellation.TryGetProperty("ids", out var ids) && ids.ValueKind == JsonValueKind.Array)
        {
            message.CancelledToolCalls.AddRange(ids.EnumerateArray().Select(id => id.GetString()).OfType<string>());
        }
    }

    private static void ReadResumption(JsonElement update, ServerMessage message)
    {
        var resumable = IsTrue(update, "resumable");
        if (resumable && update.TryGetProperty("newHandle", out var handle) && handle.GetString() is { Length: > 0 } value)
        {
            message.ResumptionHandle = value;
        }
    }

    private static UsageReport ReadUsage(JsonElement usage) => new(
        Number(usage, "promptTokenCount"),
        Number(usage, "responseTokenCount"),
        Number(usage, "totalTokenCount"),
        ByModality(usage, "promptTokensDetails"),
        ByModality(usage, "responseTokensDetails"),
        Number(usage, "thoughtsTokenCount"),
        Number(usage, "toolUsePromptTokenCount"),
        Number(usage, "cachedContentTokenCount"));

    private static Dictionary<string, long> ByModality(JsonElement usage, string name)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        if (usage.TryGetProperty(name, out var details) && details.ValueKind == JsonValueKind.Array)
        {
            foreach (var detail in details.EnumerateArray())
            {
                var modality = detail.TryGetProperty("modality", out var m) ? m.GetString() ?? "UNKNOWN" : "UNKNOWN";
                counts[modality] = counts.GetValueOrDefault(modality) + Number(detail, "tokenCount");
            }
        }

        return counts;
    }

    private static long Number(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) ? ReadLong(value) : 0;

    private static long ReadLong(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.TryGetInt64(out var n) ? n : (long)value.GetDouble(),
        JsonValueKind.String => long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0,
        _ => 0,
    };

    private static bool IsTrue(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    private static int SampleRateOf(string? mime)
    {
        if (mime is not null)
        {
            var at = mime.IndexOf("rate=", StringComparison.OrdinalIgnoreCase);
            if (at >= 0)
            {
                var digits = new string(mime[(at + 5)..].TakeWhile(char.IsAsciiDigit).ToArray());
                if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var rate) && rate is >= 8000 and <= 96000)
                {
                    return rate;
                }
            }
        }

        return DefaultOutputSampleRate;
    }

    private static byte[] Blob(string kind, ReadOnlySpan<byte> data, string mimeType)
    {
        var buffer = new ArrayBufferWriter<byte>(data.Length * 4 / 3 + 128);
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            w.WriteStartObject("realtimeInput");
            w.WriteStartObject(kind);
            w.WriteBase64String("data", data);
            w.WriteString("mimeType", mimeType);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static JsonElement MakeEmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static byte[] Write(Action<Utf8JsonWriter> body)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject();
            body(w);
            w.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }
}
