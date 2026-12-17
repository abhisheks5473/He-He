# Provider protocol notes

*Written in milestone 4 (2026-12-18).* This page lists where each detail of the provider clients came from and which details are still assumptions. Saraj's Gemini Live client is written directly on `ClientWebSocket`, against Google's published Live API reference. Its golden test files (`tests/Saraj.Providers.Tests/Golden`) were written from that reference. They were **not** recorded from real traffic, because no API key was used while building. Once a real session has run, compare its messages with this page. Anything marked *assumed* below should be confirmed then or corrected.

## Gemini Live

### Checked in the Live API reference and guides (ai.google.dev, read 2026-12-17)

| Detail | What Saraj does |
|---|---|
| Endpoint | `wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent` |
| First message | `{"setup": {...}}` with camelCase keys. `model` takes the `models/` prefix. |
| Where setup fields go | `responseModalities`, `speechConfig`, `mediaResolution`, `temperature` and `thinkingConfig` sit inside `generationConfig`. `systemInstruction`, `tools`, `realtimeInputConfig`, `inputAudioTranscription`, `outputAudioTranscription`, `sessionResumption` and `contextWindowCompression` sit at the top level of `setup`. |
| Reply format | `responseModalities: ["AUDIO"]`. Native-audio models reply with audio only; the on-screen text comes from `outputAudioTranscription`. |
| Audio in | `realtimeInput.audio` with `mimeType: "audio/pcm;rate=16000"`, base64 16-bit little-endian mono. Saraj sends 40 ms pieces (1280 bytes). |
| Audio out | `serverContent.modelTurn.parts[].inlineData`, 16-bit PCM. The rate is read from the mime type and defaults to 24 kHz. |
| Frames | `realtimeInput.video` with `mimeType: "image/jpeg"`, at most one a second |
| Typed text | `realtimeInput.text` |
| Ending audio | `realtimeInput.audioStreamEnd: true` when you mute or end voice, so the server doesn't wait for more speech |
| Talk-over | The server detects speech, cancels its reply and sends `serverContent.interrupted: true` |
| Tool calls | `toolCall.functionCalls[]` with `id`, `name`, `args`. Saraj replies with `toolResponse.functionResponses[]` carrying `id`, `name`, `response`, and `scheduling` (`INTERRUPT`, `WHEN_IDLE` or `SILENT`) only when one is chosen. `behavior: "NON_BLOCKING"` is set per declaration. |
| Cancelled tool calls | `toolCallCancellation.ids[]`. Saraj accepts it at the top level and inside `serverContent`, because the docs show both. |
| Long sessions | `contextWindowCompression.slidingWindow: {}` lifts the 2-minute audio+video limit. `sessionResumption` returns handles in `sessionResumptionUpdate` (`newHandle`, `resumable`). Only resumable, non-empty handles are kept. |
| Connection end warning | `goAway.timeLeft`. Saraj reconnects with the latest handle at the next pause, or 10 s before the time runs out. |
| Usage | `usageMetadata` with `promptTokenCount`, `responseTokenCount`, `totalTokenCount` and per-kind lists |
| Short-lived tokens | `POST /v1beta/auth_tokens` with the key in the `x-goog-api-key` header. The response `name` (`auth_tokens/...`) is then sent as `Authorization: Token <name>` to the `BidiGenerateContentConstrained` method. |

### Checked against Google's own SDK source (google-genai)

- The SDK sends the key in the `x-goog-api-key` header, not as `?key=` in the URL. Saraj does the same, so the key never appears in a URL or a log.
- The SDK parses text and binary WebSocket frames alike as JSON. Saraj does too (tested with both over a real local socket).
- The SDK documents short-lived tokens as available on `v1alpha` only, while the Live API guide shows `v1beta`. Saraj tries `v1beta`. If the token call fails for any reason other than a refused key, a busy service or no network, Saraj connects with the key header instead and stops asking for tokens for the rest of the run. Each token allows one use and expires after 30 minutes, with a 1-minute window to start a session, so a fresh token is made for every connection, reconnections included.

### Assumed (not confirmed yet)

| Detail | Assumption | Where it matters |
|---|---|---|
| `goAway.timeLeft` format | A protobuf Duration string such as `"57s"`. Numbers and `{seconds, nanos}` objects are accepted too. | When Saraj reconnects |
| Per-kind token counts | `promptTokensDetails` / `responseTokensDetails` entries of `{modality, tokenCount}`, with counts as numbers or strings | Cost by kind (milestone 9) |
| Server error messages | Classified by their wording ("inactivity", "API key", "permission", "quota", "RESOURCE_EXHAUSTED", "not found" with "model") and by close codes 1007, 1008 and 1009 | The message the panel shows |
| `voiceActivity`, `voiceActivityDetectionSignal`, `sessionId` | Ignored without a warning | None today |

Unknown top-level keys go to the debug log by name only, so a new message type can be spotted without its content being logged.

## Claude (turn-based)

Built on the official Anthropic C# SDK (package `Anthropic` 13.22.0, Apache-2.0), so its wire format is the SDK's job. What Saraj relies on:

- `client.Beta.Messages.Create` with the standing instructions as the system prompt, one screenshot and your text per question, and the whole history sent back unchanged each turn (the SDK's own content blocks are passed back as they came).
- The server-side refusal fallback is on: `server-side-fallback-2026-07-01` with `fallbacks: "default"`. If Claude declines a request, Anthropic may answer it with a fallback model instead. Saraj still checks for `stop_reason: "refusal"` and shows a plain message.
- Effort is set to `medium` and the prompt is cached.
- The client always talks to `https://api.anthropic.com` with the key from Credential Manager. Saraj ignores any `ANTHROPIC_*` environment variables, so another tool's settings on the same PC can't redirect it. A test checks this.
- The SDK sends the key as `x-api-key`, or as `Authorization: Bearer` when a base URL is set. Either reaches the same API.

The computer-use toolset (`computer_toolset_20260801`) is added with actions in milestone 5.
