# Saraj feature checklist

*Last updated: 2026-12-18, after milestone 10 (packaging). The final summary is in [docs/SUMMARY.md](docs/SUMMARY.md).*

One box per feature. IDs match [PLAN.md](PLAN.md) section 3, where each feature's Windows implementation is described. Each line ends with its milestone (M) and the expected outcome:

- **Full**: same behavior as the reference
- **Adapted**: same goal, done the Windows way
- **Partial**: works with a stated limit
- **Not possible**: alternative given in PLAN.md section 4
- **N/A**: doesn't apply to a bring-your-own-key Windows app

A box is ticked only when the feature works and its tests pass. When a feature ends up partial, the box stays empty and a note says what's missing.

## Core abilities
- [ ] C1 Voice or text task; it looks, clicks, types, scrolls and switches apps while you watch · M4–5 · Full
  - *0.1.1–0.1.2, after the first real-key try: tasks stalled after a step or two, and clicks missed a Settings drop-down. The live model sees new frames only within a user turn (gemini-live-1 includes "all video since the last turn"), so it was working blind between your words. Now each action's result goes back silently and a short automatic turn follows, carrying the fresh frame; the task runs until the model calls `task_done`, with reminders if it goes quiet. Clicks carry the control's label (required), and Saraj lands them through UI Automation. Checked with a real key by typing: light mode and back on their own; in 0.1.3, 8.6 s and 10.8 s, with steps of about 2 s (screen settling judged by the picture, a direct `open_settings_page`, no waiting on narration). Voice runs of manual tests 11.1–11.7 still to do.*
  - *M5: the "acts" half is built. With **Settings → Actions** on, both providers can click, double-click, drag, scroll, type, paste, press shortcuts, open Start menu apps, search Windows, switch virtual desktops and displays, and use UI Automation controls, with pointer moves animated so you can follow them. Off by default until review pauses and Stop arrive in M6. Waiting on manual tests 5.x, which need your key.*
  - *M4: the "looks" half is built: by voice or typing, Saraj answers questions about the live screen. Clicking, typing and switching apps come in M5. Waiting on manual tests 4.5–4.6, which need your own key.*
- [ ] C2 Walk-me-through (teach) mode and do-it mode · M7 · Full
  - *M7: teach mode is switched by the model when you ask ("show me how" or "do it for me"). In teach mode the executor refuses every input action, so Saraj can only point, draw and explain while you click. Unit-tested; waiting on manual test 7.8.*
- [ ] C3 Starts step one before you finish explaining · M3–4 · Partial
- [ ] C4 Voice and typing in one session; Ctrl+D toggle while the panel has focus · M3 · Full
  - *M4: one live session carries both. Typed text goes into the same session as your voice, so either can follow up on the other. Waiting on manual test 4.8.*
  - *M3: Ctrl+D, the mic button and the waveform switch modes, and the text box stays live in voice mode. Built; waiting on manual tests 3.2, 3.5 and 3.7 (they need a real voice).*
  - *M1: Ctrl+D toggle and the saved mode work. Voice input arrives in M3.*
- [ ] C5 Change direction mid-task; type follow-ups after starting by voice · M4 · Full
  - *M4: built for conversation: talking over Saraj cancels its reply and it answers the new words, and typed follow-ups join the voice session. Changing direction mid-action is tested again with actions in M5–6. Waiting on manual tests 4.7–4.8.*
- [ ] C6 Refer to what's on screen ("this document", "the selected chart") · M5 · Full
  - *M5: `get_context` reports the active app and window, the focused control, the selected text (through UI Automation, never from a password field) and the pointer, so the model can resolve "this". Selected text comes only from apps that expose it to UI Automation. Waiting on manual test 5.9.*
- [ ] C7 Works in unfamiliar software, reads manuals, fixes its own mistakes · M4 · Full (model-dependent)
- [ ] C8 Reacts to non-speech sounds (opt-in snap/clap, only to approve a pending review) · M3 · Partial
  - *M3: opt-in detector (Settings → Voice), off by default. It looks for a sudden, bright sound louder than -30 dBFS, 18 dB above the last 150 ms, that falls 12 dB within 100 ms. Unit tests on synthetic signals: a snap is heard once at the right moment, two snaps 600 ms apart count twice, and quiet ticks, tones, steady hiss and speech never count. Approving a review comes with reviews in M6. Waiting on manual test 3.14 with real snaps and claps.*
  - *M6: with the snap option on, a snap or clap approves a waiting review card, and does nothing otherwise. A card the second check doubted ignores snaps and a spoken yes. Waiting on manual test 6.9.*
- [ ] C9 Memory, with Reset · M8 · Full
  - *M8: say "remember that…" and the model calls `remember`; "forget…" calls `forget`. Entries go to the model at the start of each session. They're stored in %LOCALAPPDATA%\Saraj\memory.dat, encrypted with DPAPI for your Windows account; a file that can't be read is set aside, not lost. Passwords, PINs, codes and card or ID numbers are refused. Settings → Memory lists, forgets and resets. Unit- and file-tested (including a file sealed outside Saraj); waiting on manual tests 8.4–8.6.*
- [ ] C10 Opens a separate text chat or a configured coding-agent command · M8 · Adapted
  - *M8: a text chat window (tray → Text chat, or the model's `open_text_chat`) answers with Claude in text you can copy; it sees your screen only when you tick "Include a screenshot", and can't act. A coding-agent command (Settings → Actions, with {task}) can be run by the model's `hand_off`, always after a review card. The task text is reduced to plain characters so it can't break out of the command. Tested; waiting on manual tests 8.9–8.11.*
- [ ] C11 Drives apps not built for voice; Saraj's own UI is keyboard- and screen-reader-friendly · all · Full

## Overlay and teaching
- [ ] O1 Draws text, circles, arrows, freehand drawings and notes · M7 · Full
  - *M7: built: `draw_circle`, `draw_box` (highlight), `draw_arrow`, `draw_path` (freehand), `add_note` and `show_text`, on a click-through overlay per display. Checked on screen with the sample overlay (developer switch), and the parsing and placement are unit-tested. Waiting on manual test 7.2.*
- [ ] O2 Points to a control when asked where it is; operates it when asked to · M7 · Full
  - *M7: `point_to` draws a pulsing ring, an arrow and a label at a control the model found in the frame or with `ui_snapshot`; clicking it is the ordinary click tool. Pointing works even with actions off. Waiting on manual test 7.1 ("Where is dark mode?" then "turn it on").*
- [ ] O3 Custom panels anywhere on screen · M7 · Full
  - *M7: `show_panel` places a titled panel with text and bullets anywhere, at a width the model chooses, kept on screen. Waiting on manual test 7.3.*
- [ ] O4 Answers as floating text; "text replies" option mutes speech · M7 · Partial
  - *M4: answers show as text in the panel under your words (the model's own transcript of its speech). Floating text and the text-only option come in M7.*
  - *M7: **Settings → Voice → Replies**: Spoken (default), Spoken and floating text, or Floating text only. The text-only option doesn't play the voice, but the live model still produces it (audio-only models), so it still costs the same. Waiting on manual test 7.6.*
- [ ] O5 Restyle text color, background color and size · M7 · Full
  - *M7: `restyle` changes a drawing's text colour, background, size or line colour by id; colours by name or #RRGGBB. Unit-tested; waiting on manual test 7.4.*
- [ ] O6 Sketches simple diagrams and flowcharts · M7 · Full
  - *M7: `draw_diagram` takes labels and links ("1>2, 2>3") and lays them out in layers, top to bottom or left to right. Branches sit side by side and loops are drawn without breaking the layers. The layout is unit-tested for no overlaps and lines that meet box edges. Waiting on manual test 7.5.*
- [ ] O7 Clear any drawing by asking, or with the X at its top-left corner · M7 · Full
  - *M7: every drawing has an X (a tiny clickable window, since the overlay itself lets clicks through), and `clear_drawing` removes one or all. The drawing limit is 40, oldest first. Waiting on manual test 7.7.*

## How it works
- [ ] H1 Continuous screen capture; up to 1 frame/second to the model from the focus display; other displays on request · M2 · Partial
  - *M2: capture runs on Windows.Graphics.Capture. It streams the display with the active window (or a pinned one) at up to 1 frame a second, never closer than the interval, as 1280 px JPEGs, and skips unchanged frames. Measured on this PC (2560×1600 display at 150% scaling, 1280×800 frames of about 80 KB): copy 20–40 ms, mask 13–24 ms, encode 18–27 ms. With apps hidden, each frame also waits 55–80 ms for a picture newer than the window positions (see V6). Sending frames to the model, and other displays on request, come with M4.*
  - *M4: while a live session runs, frames go to the model at up to 1 a second, and at most one frame ever waits to be sent: on a slow network the older one is dropped, and any frame or audio older than 2 seconds is dropped rather than sent late. **Settings → Connection → Screen detail** sets the model's frame resolution (High by default, for small text). Other displays on request come with M5.*
  - *M5: the model can ask for a fresh frame (`screenshot`), a sharp close-up of a region at the screen's own resolution (`look_closer`, or `zoom` on Claude), or another display (`switch_display`). Hidden apps are painted over in close-ups too.*
- [ ] H2 Voice sent to the model as raw audio · M3–4 · Full
  - *M3: microphone audio is converted to 16 kHz mono 16-bit PCM, the live provider's input format, and handed on as raw audio with no transcription step. Unit tests cover the converter: speech-band tones keep their level, content 16 kHz can't hold is filtered out (no 4 kHz alias from a 12 kHz tone), and chunked input matches one-shot. Sending it is M4.*
  - *M4: sent as `audio/pcm;rate=16000` in 40 ms pieces, with no transcription step; the model's own transcripts are shown in the panel. While Saraj talks, if Windows echo cancellation isn't available, the echo gate holds back microphone audio until you speak, then sends the last 300 ms too so your first word isn't clipped. Unit tests cover the batching, the echo gate and the wire format (golden files). Waiting on manual test 4.6.*
- [ ] H3 Streaming pipeline with no screenshot round-trips in live mode · M2–4 · Full
  - *M2: the capture side streams on its own; no screenshot is taken per step. The network side comes in M4.*
  - *M4: the network side streams over one WebSocket: audio, frames and text go out, and reply audio, transcripts and tool calls come back as they happen. Connection warnings (goAway) and dropped connections reconnect with a resumption handle and a sliding context window, so long sessions don't hit the 2-minute audio+video limit. The Claude path takes one screenshot per question by design.*
- [ ] H4 Default and Fastest use the same model with different settings · M8 · Adapted
  - *M8: Fastest keeps the model and lowers screen detail one step (High to Medium), shortens the live model's end-of-speech pause to 0.5 s, and uses low effort on Claude. Thinking settings on the live API aren't changed, because Saraj couldn't confirm which it accepts. Unit-tested.*

## Opening and interface
- [ ] I1 Start menu shortcut and tray icon · M1 · Adapted
  - *M1: tray icon done. The Start menu shortcut comes with the package in M10.*
  - *M10: the zip has no installer, so Settings → Launch shortcut → **Show Saraj in the Start menu** adds a shortcut to your own Start menu folder, and **Start Saraj when I sign in** adds your Run entry. Both follow Saraj if its folder moves. The exe has its own hexagon icon. Shortcut creation is tested in a temporary folder; waiting on manual tests 10.2–10.4.*
- [x] I2 Tray icon and global hotkey · M1 · Adapted
- [x] I3 Default hotkey Win+Alt+Space, checked against Windows shortcuts and taken hotkeys · M1 · Adapted
- [ ] I4 Panel opens top center, drags/snaps to either top corner, minimizes with the hotkey or a hover X · M1 · Full
  - *M1: built. Automated checks pass (opens top center, hotkey toggles it, the X hides it, snap maths unit-tested). Waiting on the drag-to-corner check in MANUAL-TESTS 1.5, which needs a real mouse.*
- [ ] I5 Activity indicator in Saraj's own design (hexagon badge and edge glow) · M7 · Full
  - *M7: a small hexagon badge on the top edge of the display you're working on: mint while listening, pulsing saffron while thinking, solid saffron while acting (with a saffron glow around the display), grey when paused. Waiting on manual test 7.9.*
- [ ] I6 Click the mic to talk; click the waveform to end the voice connection · M3 · Full
  - *M3: built. The mic button starts voice, the live waveform ends it; both work from the keyboard and are named for screen readers. Waiting on manual tests 3.2 and 3.7.*
- [ ] I7 Mute from the mic icon in the expanded text field · M3 · Full
  - *M3: built. The mute button beside the waveform closes the microphone itself, so the Windows microphone indicator goes off too. Waiting on manual test 3.6.*
- [ ] I8 Setup demo with pause, step and replay on the arrow keys; never uses screen or mic · M8 · Full
  - *M8: "How Saraj works" opens on first run and from the tray: nine scripted steps on a pretend desktop drawn in the window (panel, badge, pointing, a click, a review card, taking over, teach mode). ← → step, Space pauses, R replays, Esc closes. It never captures the screen or opens the microphone. Checked on screen; waiting on manual test 8.12.*
- [ ] I9 Reminders during long sessions · M9 · Full
  - *M9: every 30 minutes of one session by default (15, 30, 60 or off in Settings → Usage), a notice says how long Saraj has been running and what the session has cost so far. It closes after 20 seconds. Waiting on manual test 9.6.*
- [ ] I10 Tray right-click menu: Send Feedback, Settings, Quit · M1 · Adapted
  - *M1: built. Waiting on the tray menu check in MANUAL-TESTS 1.12–1.13, which needs a real right-click.*

## Settings
- [ ] S1 Custom instructions · M8 · Full
  - *M8: Settings → Your instructions (up to 4,000 characters), added after Saraj's own instructions, so the safety rules stay first. Used from the next session; the text chat follows them too. Waiting on manual test 8.1.*
- [ ] S2 Action speed: Deliberate, Balanced (default), Fast · M5 · Full
  - *M5: **Settings → Actions → Action speed** changes pointer travel (600, 250 or 60 ms), typing pace (60, 25 or 6 ms a key) and the pause after each action; the model and its settings are untouched. Unit tests check each profile's timings and their order.*
- [ ] S3 Model speed: Default and Fastest, applied at the next session start · M8 · Adapted
  - *M8: Settings → Connection → Model speed; changing it starts a fresh session. See H4. Waiting on manual test 8.2.*
- [ ] S4 Keep focus in Saraj · M8 · Partial
  - *M8: with **Keep focus in Saraj** on, after each action that sends input Saraj gives the keyboard back to its panel if you were typing there, and your typing in the panel no longer counts as taking over. Keys you press during the instant Saraj is typing into another app still go to that app, so Saraj pauses: Windows sends typed keys to the active window. Waiting on manual test 8.3.*
- [ ] S5 Memory reset · M8 · Full
  - *M8: Settings → Memory → Forget everything (after a confirmation), or forget chosen entries. Unit-tested.*
- [ ] S6 Shortcut editor with conflict check · M8 · Full
  - *M1: Settings offers a list of shortcuts with Windows-clash and already-taken checks. The free-form editor comes in M8.*
  - *M8: besides the list, you can press any combination in the "Or press your own" box. Saraj names it, checks it against Windows' reserved shortcuts and against shortcuts other apps have registered, and registers it only if it's free. Waiting on manual test 8.7.*

## Speed and performance (our own measurements)
- [ ] P1 Live mode compared with Saraj's turn-based mode on the same PC · M9–10 · Full
  - *M9: Saraj.Bench labels each run with who clicked (you, Gemini Live Default or Fastest, or Claude), so the modes can be compared on this PC. The numbers need your key: manual test 9.9, then the README table in M10.*
- [ ] P2 Timed suite of about 10 Windows tasks · M10 · Adapted
  - *M10: the demo tasks D1–D14 in MANUAL-TESTS.md have time and step-in columns and serve as the timed suite. They need your key.*
- [ ] P3 Moving-target clicks per minute (Saraj.Bench) · M9 · Full
  - *M9: `tools/Saraj.Bench`: one orange circle drifts and bounces, and each hit moves it. A run lasts 60 seconds, reports hits a minute, misses and reaction times, and adds a line to `%LOCALAPPDATA%\Saraj\bench-results.txt`. Targets are plain shapes, not controls, so they can only be found by looking. Scoring is unit-tested; checked on screen.*
- [ ] P4 60-second grid test: hits, median and 90th percentile ms (Saraj.Bench) · M9 · Full
  - *M9: one target at a time in a random cell of a 6 × 4 grid, after a random 0.4–1.2 s wait; time from appearing to the click; hits, misses, median, 90th percentile and best. Unit-tested; checked on screen.*
- [ ] P5 Waits for apps to settle; respects apps that limit input speed · M5 · Full
  - *M5: every action ends with a short settle pause set by the speed setting; `wait` can wait until the screen stops changing (no new frame from Windows for 300 ms, pointer ignored, up to 30 s), and opening an app waits for it the same way. Typing is paced key by key. Per-app pacing beyond the speed setting isn't built.*
- [ ] P6 Stage timers (capture, send, speech end, tool call, input) on a diagnostics page · M4–5 · Full
  - *M2: the capture preview shows copy, mask and encode times for every frame. Send, speech and input timers come with M4–5.*
  - *M4: the log records connect and setup time for each connection and the delay from the end of your words to the start of each reply, with the median and 90th percentile at the end of a session (linear-interpolation percentiles, unit-tested). Tool-call and input timers come in M5; the diagnostics page in M8.*
  - *M5: each action's duration is logged ("Action click took 312 ms"). The diagnostics page comes in M8.*

## Staying in control
- [ ] K1 Your mouse or keyboard input pauses Saraj at once; it may resume after you've been idle · M6 · Full
  - *M6: low-level hooks run only while a session with actions on is active. Saraj tags its own input, so any untagged click, key, wheel turn or pointer move of 3 px or more counts as yours (a desktop test checks Saraj's moves are ignored and others seen). During a task, which includes the 4 s after an action while the model plans the next, your input pauses Saraj at once: the action in progress stops, anything held is released, and further actions wait. Continue resumes, and **Carry on by itself** (Settings → Actions, off by default) resumes after 3 s of no input. The state machine is unit-tested with simulated times. Waiting on manual tests 6.1–6.3.*
- [ ] K2 Talking over Saraj interrupts it · M3, M6 · Full
  - *M3: when 60 ms of your voice is heard, the reply audio waiting to play is dropped and the speaker stops. Automated: a speaker test at zero volume shows the stop takes under 50 ms and drops what was queued; detector tests show speech is picked up 60 ms after it starts, while a quiet echo of Saraj's own voice is ignored and louder speech over it still counts. The end-to-end delay needs a real voice: Settings → Voice → Test talk-over measures it (manual test 3.12), and it goes in the README. Pausing actions on talk-over comes in M6.*
  - *M4: when the provider reports that you talked over it, the reply audio still queued is dropped too, and the panel starts a new line for its next answer. Waiting on manual test 4.7.*
  - *M5: talking over Saraj also stops the action in progress and anything queued, and releases any key or button it holds. Pausing (rather than stopping) comes with M6.*
  - *M6: talking now pauses actions (instead of stopping them) as soon as the local detector hears you. Saraj carries on 1.5 s after you stop, unless you said "stop" (which ends the task) or took over the mouse or keyboard. Unit-tested; waiting on manual test 6.4.*
- [ ] K3 Stop cancels the task and keeps Saraj open · M6 · Full
  - *M6: a Stop button shows in the panel during a task. It, saying "stop", Esc twice or the launch shortcut ends the task, cancels anything queued or waiting for review, and releases held keys. The session stays open. Waiting on manual test 6.5.*
- [ ] K4 Esc twice within 1 second stops it · M6 · Full
  - *M6: two Esc presses of yours within a second during a task stop it; another key in between breaks the pair, and Saraj's own Esc presses never count. Unit-tested; waiting on manual test 6.6.*
- [ ] K5 The launch hotkey stops the session · M6 · Full
  - *M6: the launch shortcut hides the panel, which stops any task and ends the session. Waiting on manual test 6.7.*
- [ ] K6 Continue or Enter resumes, keeping your draft · M6 · Full
  - *M6: when paused, Continue in the panel, Enter in an empty text box, or saying "continue" resumes. Text you typed while paused stays in the box; pressing Enter sends it as a new instruction and resumes. Waiting on manual test 6.2.*
- [ ] K7 Review pause before send, delete, buy or post; approve by click, Enter or "yes" · M6 · Full
  - *M6: built. The rules send these to a review card in the panel, and the executor never runs a reviewed action without a yes: controls named like Send, Post, Reply, Buy, Pay, Checkout, Delete, Remove, Empty, Discard or Uninstall (by click or UI Automation), Yes in a delete dialog, Shift+Delete, Ctrl+Enter or Enter in mail and chat apps (and mail or chat sites by tab title), typing or Enter in terminals and the Run box, and opening terminals, PowerShell or the registry editor. Approve: the button, Enter, or a spoken yes. Cancel: the button, Esc, or a spoken no. Saraj waits as long as you need (decision D6); stopping counts as no. Every rule row is unit-tested. Waiting on manual tests 6.8–6.12.*
  - *M7 fix: in M6 the name of the control under a click wasn't read on the real desktop (only the test fakes supplied it), so a click on a Send button wasn't reviewed. Now UI Automation reads the control under the point, the focused control for keys, and the snapshot control for `ui_invoke`. A desktop test checks it against a real button.*
- [ ] K8 Bulk deletes slowed, then blocked · M6 · Full
  - *M6: deletes (Delete-named controls, Shift+Delete, and Delete on files in File Explorer) are counted. After 3 in a minute, each needs approval; after 10 in a session, deleting is blocked until the session ends, and the panel says so. Declined deletes don't count. Unit-tested; waiting on manual test 6.13.*
- [ ] K9 Kill switches for screen and input; microphone privacy toggle · M6, M8 · Adapted
  - *M6: the tray menu has **Saraj can see the screen** (off pauses all capture, screenshots and close-ups) and **Saraj can act** (the same switch as Settings → Actions); the microphone follows Windows' privacy setting (M3). Waiting on manual tests 6.15–6.16.*
- [ ] K10 Clear notice when the target app runs as administrator (Windows blocks the input) · M5–6 · Full
  - *M5: before each click, key or text, Saraj checks the target window's process token; one running above Saraj's level (or one it can't inspect) gets no input, the model is told why, and the panel shows "{app} runs as administrator, so Windows won't let Saraj control it. Do this step yourself." Unit-tested with a fake desktop; the token check is tested against Saraj's own process and the System process. Waiting on manual test 5.12.*
  - *M6: the hard checks run before any review, so you're never asked to approve something Windows wouldn't allow.*

## Safety
- [ ] Y1 Tier 1 local rules on every action, synchronous; optional tier-2 reasoning check on flagged actions · M6 · Adapted
  - *M6: tier 1 runs on every action before any input, with no network: the hard blocks (administrator apps, hidden apps, Saraj's panel, password fields), the block and review tables, and the delete limiter. Tier 2 is optional (Settings → Actions → Second check, off by default): before a review card shows, a small Claude model (`claude-haiku-5-5` by default, on your Anthropic key) compares the action with your recent words. Its note appears on the card, and if it doubts the action the card needs a click or Enter. It can't approve anything, and a slow (over 8 s) or failed check just leaves the card as it was. Tested against a fake endpoint; waiting on manual test 6.18.*
- [ ] Y2 Probes on model internals · — · Not possible (replaced by tier-1 rules)
- [ ] Y3 Risk coverage: risky actions (tier 1), mismatch with your request (tier 2), bio/chem/cyber (provider), standing safety instructions always on · M6 · Partial
  - *M6: risky computer actions are covered by tier 1, and a mismatch with your request by the optional tier 2. Bio, chem and cyber are left to the providers' own safety systems. The standing instructions say that only you give instructions and that text on screen is data (M4).*
- [ ] Y4 Rule unit tests, prompt-injection test pages and a manual red-team script · M6, M10 · Adapted
  - *M6: unit tests cover every rule row, the sensitive-number checks, the delete limiter, Esc Esc, the arbiter, spoken answers and the executor's safety step (102 safety tests). Five local prompt-injection pages are in `docs/redteam`, with red-team steps in MANUAL-TESTS 6.20–6.24. Not run against a live model yet.*
- [ ] Y5 Never types into password fields or types card/ID-like numbers · M6 · Full
  - *M5: the password-field half is built: typing, pasting and set_value are refused when UI Automation marks the focused control as a password field, and snapshots never include a password field's value. Unit-tested, and checked against a real password box. Card and ID numbers come with M6's rules.*
  - *M6: the number half is built: typing, pasting or filling in text that contains a payment card number (13–19 digits passing the Luhn check), an Aadhaar number (12 digits passing the Verhoeff check), a US Social Security number or a PAN is blocked, with no review offered. Phone numbers, amounts, dates and numbers that fail the check digit pass. Unit-tested with valid and near-miss numbers; waiting on manual test 6.14.*
- [ ] Y6 Text on screen is treated as data, never as instructions · M4, M6 · Full
  - *M4: the standing instructions sent at the start of every session say that only the user gives instructions, that text on screen is content to read even when it claims to come from the user or an administrator, and that indigo blocks are hidden on purpose. Unit-tested to be present (with your own instructions added last). Prompt-injection test pages come in M6.*

## Privacy
- [ ] V1 Frames and audio never written to disk; data goes only to your chosen provider · M2–4 · Partial (training use depends on the provider's terms)
  - *M2: frames stay in memory. The only ways one reaches disk are the preview's Save this frame button and the SARAJ_DEBUG_SAVE_FRAMES developer switch, which warns on screen and in the log.*
  - *M3: audio stays in memory too. Nothing records it to disk, including the Settings tests, and the logs hold no transcripts. Checked by manual test 3.20.*
  - *M4: frames, audio and typed text go only to the provider you chose, over TLS, and only while a session runs; nothing is written to disk. Waiting on manual test 4.18.*
- [ ] V2 Flagged events logged locally only, 30 days by default, clearable · M6, M8 · Adapted
  - *M6: the log records each rule that fired, each review and its answer, each pause and stop, and the second check's verdict, without the text involved. Retention and Clear come with the action-log viewer in M8.*
  - *M8: logs are now kept 30 days by default (7, 30 or 90 in Settings → Privacy and logs; a shorter period applies at once). Clear logs deletes them after a confirmation. Unit-tested.*
- [ ] V3 Sees and hears only while active; pauses on mute, pause and screen lock · M2–3 · Full
  - *M2: capture runs only while the preview is open, stops on Pause and on screen lock, and releases the display while paused. Microphone in M3; tying capture to the session in M4.*
  - *M3: the microphone is open only while the panel is showing in voice mode and Windows is unlocked. Mute, minimizing, ending voice and locking close it, so the Windows microphone indicator goes off. Waiting on manual tests 3.6–3.9.*
  - *M4: capture and sending are tied to the session. It starts when you start voice or send a question, and ends when you close the panel, lock Windows, or after 3 quiet minutes. Waiting on manual tests 4.11–4.12.*
- [ ] V4 Chats opened elsewhere follow those apps' own settings · M8 · Full
  - *M8: nothing to build: a hand-off runs your own command, and the coding agent follows its own settings. Saraj's text chat follows Saraj's settings and keys.*
- [x] V5 Runs as a standard user; no admin rights needed · M1 · Full
- [x] V6 *(Improvement)* Block chosen apps or windows from capture · M2 · Full
  - *M2: Settings → Screen hides apps by program name and windows by title words. Their visible parts are painted over before encoding; windows above them stay visible. Because a captured picture trails window positions by a frame or two, Saraj reads positions, waits for a newer picture (55–80 ms on this PC), samples hidden windows each frame meanwhile, and masks the whole path a moving one covered. A desktop test swings a hidden window at up to 3000 px a second with direction changes: since this fix it passed 59 of 60 separate runs; the one failure showed a still lime area that didn't follow the window and didn't recur. Before the fix, most frames leaked a sliver. Also checked by unit tests, other desktop capture tests, and MANUAL-TESTS 2.5–2.8.*
- [ ] V7 *(Improvement)* Local action log with viewer and Clear · M8 · Full
  - *M8: Settings → Privacy and logs → View activity log lists actions, safety rules, reviews and answers, pauses and stops, drawings and memory changes, newest first, with Refresh and Clear logs. It's read from the regular logs, so it holds no typed text, transcripts or keys. Unit-tested; waiting on manual test 8.8.*
- [x] V8 Saraj's own windows hidden from capture · M2 · Full
  - *M2: the panel, Settings and capture preview are excluded from capture; checked in real captured frames (the preview never shows itself or the panel). Every new window goes through the same guard, and the overlay is re-checked in M7.*
  - *M7: the overlay, its X buttons and the badge go through the same guard, so the model never sees its own drawings and they never cover a hidden app's mask. A test checks that Saraj's click-through overlay is never taken as the target of a click.*
- [x] V9 API keys stored in Windows Credential Manager, never in files or URLs · M4 · Full
  - *M4: keys are saved as generic credentials for your Windows account and read only when connecting. A test saves, overwrites, reads and deletes a throwaway credential, and checks that blank and oversized keys are refused. The Gemini key goes in a header (tests check it never appears in a URL) and is traded for a single-use token where Google offers one. The Claude client ignores `ANTHROPIC_*` environment variables (tested). Settings shows only whether a key is saved.*

## Setup and requirements
- [x] R1 Windows 11 22H2 or later, x64 · M10 · Adapted
  - *M10: the build targets win-x64 with Windows 11 22H2 (build 22621) as the minimum, and includes .NET. Runs on the development PC (Windows 11, x64).*
- [ ] R2 Setup checks for capture, input (with the admin-app warning) and microphone privacy · M8 · Adapted
  - *M8: covered by the diagnostics report (see R5): capture support, microphone privacy, the shortcut, keys, input hooks, UI Automation, and whether Saraj itself runs as administrator. The administrator-app warning appears when it matters (K10).*
- [ ] R3 Drag-into-permission-list step · — · N/A
- [ ] R4 Typing works with no microphone · M3 · Full
  - *M3: typing mode never opens the microphone. In voice mode, a missing or blocked microphone shows a message (with a link to Windows' microphone privacy page when blocked) and typing keeps working. Waiting on manual tests 3.18–3.19.*
- [ ] R5 Diagnostics page: key test, hotkey test, mic test, capture test, version · M8 · Adapted
  - *M2: the capture test exists as the capture preview (Settings → Preview what Saraj sees). The full diagnostics page comes in M8.*
  - *M8: Settings → Diagnostics → Run checks gives a copyable report: version, Windows, displays and scaling, capture, microphones and privacy, the shortcut, whether each key is saved (never the key), provider and speed, actions, UI Automation, input hooks, memory and logs, with your profile folder written as %USERPROFILE%. The key test is Connection → Test connection; the microphone test is in Voice; the capture test is the preview. Checked on screen.*

## Availability
- [x] A1 Windows desktop app · M10 · Full
  - *M10: a self-contained x64 tray app: unzip and run, no install or administrator rights.*
- [ ] A2 Plan tiers and regions · — · N/A (bring your own key)
- [ ] A3 Gradual rollout · — · N/A

## Usage, limits and cost
- [ ] U1 Saraj is free; you pay the provider directly · — · Adapted
- [ ] U2 Session timer runs while connected (listening, typing or acting) · M9 · Full
  - *M9: the panel shows the session's time, cost so far and cost a minute while one runs. A live session is timed from connecting to closing; with Claude, from the first question until the panel closes or 3 quiet minutes. Checked on screen.*
- [ ] U3 Daily and weekly dollar budgets with an hours-left estimate · M9 · Adapted
  - *M9: Settings → Usage: daily and weekly budgets in dollars (days from midnight, weeks from Monday), with hours left at the last 7 days' cost a minute. Spending is kept per day in `usage.json` (sums only). Unit-tested; checked on screen.*
- [ ] U4 Usage checked on connect and about once a minute · M9 · Full
  - *M9: budgets are checked before a live session connects, before each Claude question and text-chat message, and once a minute during a session. Unit-tested; checked on screen.*
- [ ] U5 Notices at 10–40%, and at 60–90% after resuming; each closes after 20 seconds · M9 · Full
  - *M9: a notice in the bottom-right corner (it takes no focus, closes after 20 s, or click X) at 10, 20, 30 and 40%, and at 60, 70, 80 and 90% after you chose to go on at 50%. Each shows once per period. Simulated in unit tests; checked on screen.*
- [ ] U6 First time at 50% or more: pause work and listening and ask; once per period; no automatic restart · M9 · Full
  - *M9: Saraj stops any task, closes the microphone and the session, and shows a card: Keep going or Stop for now. Nothing starts while it waits, even if the period ends meanwhile, and Saraj never restarts by itself. Asked once per period whatever you answer. Simulated in unit tests; checked on screen.*
- [ ] U7 At 100%: ask before going over budget; optional hard cap · M9 · Adapted
  - *M9: at 100% Saraj pauses and asks before spending more; if you say no, it asks again before the next session. With the hard cap on it ends the session instead, and no session or text chat starts until the period ends. Unit-tested; checked on screen.*
- [ ] U8 Buying credits · — · N/A (link to provider billing)
  - *M9: Settings → Usage links to the providers' price pages and consoles, where credits are bought.*
- [ ] U9 Cost from the provider's token counts, shown per minute and per session; editable price table · M9 · Adapted
  - *M4: token counts from the provider (by kind: text, audio, image) are kept for each session and logged when it ends. Cost and the meter come in M9.*
  - *M9: cost per live turn from Gemini's token counts by kind (text, audio, image), including thinking and tool-use tokens; per Claude request from input, output and cache tokens, with Haiku 5.5's higher price for prompts over 100,000 tokens. Gemini sends running counts during a turn; Saraj counts the last one of each turn (sent with the turn's end). A Google reply on their forum describes this, but their documentation doesn't state it, so it's unconfirmed until checked against a real bill (manual test 9.8). Gemini's cached tokens are charged at the full input price. Prices are editable per model in Settings → Usage. Unit-tested.*

## Reference limitations
- [ ] L1 Zoom: Ctrl+wheel now; real two-finger pinch as a stretch goal · M5 / stretch · Partial
  - *M5: `app_zoom` zooms with Ctrl+wheel at a point (tested as exact key and wheel events). A real pinch isn't built.*
- [ ] L2 Pauses automatically when Windows locks · M2 · Full
  - *M2: built (screen lock, disconnect and sign-out pause capture; unlock resumes it). Waiting on MANUAL-TESTS 2.14, which needs locking Windows.*
  - *M4: locking also ends the live session. Waiting on manual test 4.12.*
- [ ] L5 Lower frame rate on battery saver, with a notice · M9 · Full
  - *M9: while Windows battery saver is on, Saraj sends at most one frame every 2 seconds and says so in a notice, also when a session starts with battery saver already on. It can be turned off in Settings → Usage. Waiting on manual test 9.7.*

## Demo tasks (manual end-to-end tests in docs/MANUAL-TESTS.md)
- [ ] D1 Move a meeting by voice
- [ ] D2 Recipe to grocery cart while starting a playlist (stops at review before ordering)
- [ ] D3 Place an overlay over a maps page
- [ ] D4 Adjust a WebGL shader by voice
- [ ] D5 Attach a 3-second screen recording to an email reply (stops at review before sending)
- [ ] D6 Screenshots, screen recording and web clips with Snipping Tool
- [ ] D7 Play 2048 by voice
- [ ] D8 Referee rock-paper-scissors in the Camera app with a score panel
- [ ] D9 Scrub a video in Media Player to find a frame
- [ ] D10 Build a Power Automate for desktop flow
- [ ] D11 Write HTML in Notepad and preview it in a browser
- [ ] D12 Fill a shopping cart (stops before checkout)
- [ ] D13 Draw a clock in Paint
- [ ] D14 Edit and export a Clipchamp project by voice

## Engineering
- [ ] E1 Live provider: Gemini Live (audio, frames, tool calls, transcripts, goAway, resumption, sliding window, usage) · M4
  - *M4: built and tested against golden files, a fake transport (21 session tests: reconnect on goAway and on drops, no reconnect after a refused key, interruption, tool calls, a provider idle close, only the newest frame kept on a slow network, audio dropped during a reconnect while text waits) and a real local WebSocket server. Not yet run against Google's service: [docs/PROTOCOL-NOTES.md](docs/PROTOCOL-NOTES.md) lists what is assumed. Waiting on manual tests 4.4–4.13.*
- [ ] E2 Turn-based provider: Claude computer-use toolset · M4
  - *M4: the Claude client asks with a screenshot and text, keeps the history, handles refusals (with the server-side fallback on), long answers cut short, and API errors, and is tested against a fake HTTP handler. The computer-use toolset is added with actions in M5. Waiting on manual tests 4.15–4.17.*
  - *M5: the computer-use toolset (`computer_toolset_20260801`) and Saraj's own tools are offered when actions are on. Saraj runs each turn's calls in order, stops at the first failure (the rest get the documented "not executed" text), echoes `toolset_name` on each result, adds a fresh screenshot if the turn didn't end with one, and answers calls left over from a stopped task before the next question. Tested through the real SDK against a fake HTTP endpoint. Waiting on manual tests 5.14–5.15.*
- [x] E3 Unit tests for the action executor and safety rules · M5–6
  - *M5: the executor half is done: 33 tests drive it against a fake input sink and check exact event sequences (modifier order, held keys released when stopped part-way, paste order, wheel steps), pacing per speed, refusals that send no input, and result wording; plus tests for key parsing, pointer paths, coordinate mapping, app-name matching, the target guard, the tool catalog and the tool-call parser for both providers. Desktop tests (opt-in) send real input to a test window, use UI Automation on it, and check close-ups. The safety rule tables come in M6.*
- [x] E4 Fake-WebSocket integration tests for the live protocol · M4
  - *M4: a fake transport drives whole sessions (setup, audio, frames, text, transcripts, interruption, tool calls, cancellations, goAway, resumption, reconnect, errors), and a local Kestrel WebSocket server checks the real socket code (text, binary and split frames, close codes, a refused handshake, a full session).*
- [x] E5 Manual end-to-end test script · M10
  - *M10: docs/MANUAL-TESTS.md has a section per milestone, the red-team steps (6.20–6.24) and the timed demo tasks D1–D14.*
- [x] E6 README: setup, permissions, adding an API key, hotkeys, known limitations, measured latency · M10
  - *M10: the README covers requirements, install and uninstall, permissions, keys, shortcuts, usage and budgets, known limitations and latency. The latency tables say plainly that nothing has been measured with a key yet; they fill in from manual tests 4.x and 9.9.*
- [ ] E7 Self-contained build (zip); installer if approved · M10
  - *M10: `build\package.ps1` makes `Saraj-0.1.0-win-x64.zip` (72 MB; one exe plus WPF's native libraries, README and third-party notices) and a separate Saraj.Bench zip, each with a `-sha256.txt` file. CI packages every push; from `main` and manual runs it keeps two downloads, **saraj-win-x64** and **saraj-bench-win-x64**, each holding the app's folder (unzipped once), so the bench can't be mistaken for Saraj. Unpacked and started on this PC. An installer waits for your decision.*
- [x] E8 Final summary of done, partial and not possible, with reasons · M10
  - *M10: [docs/SUMMARY.md](docs/SUMMARY.md).*
