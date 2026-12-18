# Provider protocol notes

*Written in milestone 4 and extended in milestone 5 (2026-12-18).* This page lists where each detail of the provider clients came from and which details are still assumptions. Saraj's Gemini Live client is written directly on `ClientWebSocket`, against Google's published Live API reference. Its golden test files (`tests/Saraj.Providers.Tests/Golden`) were written from that reference. They were **not** recorded from real traffic, because no API key was used while building. Once a real session has run, compare its messages with this page. Anything marked *assumed* below should be confirmed then or corrected.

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

### Tools (added in milestone 5)

| Detail | What Saraj does | Status |
|---|---|---|
| Declarations | `tools: [{functionDeclarations: [...]}]` in setup, one per tool, with `parameters` in the OpenAPI subset (upper-case types such as `OBJECT`, `NUMBER`, `STRING`, and `enum` for choices) | Field layout checked in the reference; the upper-case type names are *assumed* (the API's Type enum spelling) |
| Behaviour | Every tool is declared `NON_BLOCKING`, so Saraj can keep talking while it acts | Checked in the reference |
| Results | `{ok, result}` with `scheduling: WHEN_IDLE`, so the model hears the result once it finishes its sentence. A screenshot or close-up is sent as a video frame just before its result | *Assumed* to suit actions best; `INTERRUPT` is the alternative if results arrive too late |
| Positions | The descriptions tell the model positions are on a 0–1000 grid over the latest frame (or frame pixels, by setting) | *Assumed*; not measured without a key |
| Cancellations | `toolCallCancellation` stops the matching calls; an `interrupted` reply also stops everything Saraj is doing | As before |

### Keeping a task going (0.1.1, after the first real use)

The first real session showed that the live model replies only when something arrives: your audio, `realtimeInput.text`, or a `toolResponse`. A new video frame never starts a reply. Saraj 0.1.0 told the model to "check the next frame before the next step", so it ended its turn after each step and waited for a prompt that never came.

| Detail | What Saraj does | Status |
|---|---|---|
| Fresh frame per step | Actions and looks run one at a time. After each action that went through, Saraj waits up to 1.5 s for the screen to settle, then sends a full frame (keeping at least a second between frames), and only then the `toolResponse`. A close-up is followed by a full frame too. | The frame and the response travel in order on the socket. That the model takes in the frame before it replies to the response is *assumed* |
| Reminders | When the model's turn ends during a task and nothing is running, Saraj waits 1.5 s (4 s if the last result went back after the turn ended), sends a fresh frame, then a `realtimeInput.text` starting "(Saraj, automatic)" that asks for the next step. There are at most two reminders in a row without a tool call, and none while Saraj's reply is still playing, while you're talking or have the mouse, after you spoke mid-task (until the model acts again), or after a turn ending in a question. | Built and unit-tested; not yet run against the real model |
| `task_done` | A new tool with `status` `done`, `need_user` or `stuck`. Its result is sent `SILENT`, so it doesn't start another reply. It ends the reminders. | As above |
| Named clicks | `click` takes an optional `target`, the control's visible label. Saraj searches UI Automation in the window under the aim, that app's nearby popup windows and the active window. It looks for an exact name first (any case), then names containing a word of the label, and moves the click onto the best match within reach. Reach is a fifth of the display diagonal for an exact name, less for weaker matches, and plain text only counts close to the aim. Safety rules judge the control the click lands on. | Checked on screen against WinForms test controls, including a drop-down list; not yet with Windows Settings |
| Stale aims | A click, move or drag planned before the previous action changed the screen is refused. A named click is kept only if its label still matches near the aim. Scrolls and zooms are exempt. | Unit-tested |

## Claude (turn-based)

Built on the official Anthropic C# SDK (package `Anthropic` 13.22.0, Apache-2.0), so its wire format is the SDK's job. What Saraj relies on:

- `client.Beta.Messages.Create` with the standing instructions as the system prompt, one screenshot and your text per question, and the whole history sent back unchanged each turn (the SDK's own content blocks are passed back as they came).
- The server-side refusal fallback is on: `server-side-fallback-2026-07-01` with `fallbacks: "default"`. If Claude declines a request, Anthropic may answer it with a fallback model instead. Saraj still checks for `stop_reason: "refusal"` and shows a plain message.
- Effort is set to `medium` and the prompt is cached.
- The client always talks to `https://api.anthropic.com` with the key from Credential Manager. Saraj ignores any `ANTHROPIC_*` environment variables, so another tool's settings on the same PC can't redirect it. A test checks this.
- The SDK sends the key as `x-api-key`, or as `Authorization: Bearer` when a base URL is set. Either reaches the same API.

### Computer use (added in milestone 5)

From the computer-use tool page (platform.claude.com, read 2026-12-18) and the SDK's own types:

- One `tools` entry `{"type": "computer_toolset_20260801"}` with no name or display size and no beta header. All 17 members are on, zoom included. Saraj's own tools (`launch_app`, `ui_snapshot` and the rest) are ordinary tools beside it, with JSON Schema inputs.
- Calls are `tool_use` blocks whose `name` is the member (`left_click`, `type`, `key`, `scroll`, `zoom`, …) and which carry `"toolset_name": "computer"`, often several per turn. Saraj runs them in order and stops at the first failure. That call gets `is_error: true` with a reason, and each later one gets the documented text "Not executed: an earlier computer action in this turn failed."
- Every result echoes `toolset_name` and is matched by `tool_use_id`, all in the next user message. Screenshots and zoom return an image (Saraj sends JPEG). If a turn didn't end with a screenshot, Saraj attaches one to the last result.
- Coordinates are pixels in the full screenshots Saraj sends, also after a zoom. Saraj's screenshots are 1280 px on the long side, inside the model's 2576 px and 4784-token limits, so the API never has to reject or resize them.
- Member inputs Saraj reads: `coordinate`/`start_coordinate` `[x, y]`, `text` (modifiers held during a click or scroll, or the keys for `key`), `scroll_direction`, `scroll_amount`, `repeat`, `duration` and `region`. Waits and holds longer than 30 s are cut to 30 s.
- If a task is stopped part-way, the calls left unanswered get an error result at the start of the next question, because the API rejects a conversation with unanswered calls.
