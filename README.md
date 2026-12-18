# Saraj

Saraj is a Windows 11 desktop agent you talk or type to. It watches your screen live and works your apps for you while you watch: clicking, typing, scrolling and switching windows. You can stop it at any moment.

**Status: version 0.1.0, all ten milestones built.** Everything is unit-tested and checked on screen without an API key; the end-to-end checks that need your key are still to run ([docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md)), and no latency has been measured yet (see [Measured latency](#measured-latency)). Saraj runs in the tray and opens its panel with a hotkey. With your own API key it talks with you about what's on your screen, by voice or typing over a live Gemini session or by typing to Claude turn by turn, and, once you switch it on, acts in your apps: clicking, typing, opening apps and using their controls. Your mouse and keyboard always win, Stop or Esc twice ends a task, and Saraj asks before sending, posting, buying, paying or deleting. It points, draws notes, panels and diagrams on your screen, and has a teach mode where you do the clicking. It remembers what you ask it to, follows your own standing instructions, and can open a text chat or hand coding tasks to your coding agent. It shows what each session costs and keeps to the daily and weekly budgets you set. Apps you choose are painted over before any frame leaves your PC. See [PLAN.md](PLAN.md) for the plan and [FEATURES-CHECKLIST.md](FEATURES-CHECKLIST.md) for what works so far.

## Requirements

- Windows 11 22H2 or later, x64. Nothing else to install: the download includes .NET.
- An API key from Google (Gemini) or Anthropic (Claude). You pay the provider for what you use.
- For voice: a microphone, and speakers or headphones (headphones if your audio driver has no echo cancellation).
- About 190 MB of disk space and, while running, about 170 MB of memory.

Saraj runs as a standard user and doesn't need administrator rights.

## Install

1. Get `Saraj-0.1.0-win-x64.zip`: from the **build** workflow's artifacts on GitHub (kept 14 days, from `main` or a manual run), or build it yourself with `build\package.ps1` (see [Build from source](#build-from-source)). Its SHA-256 is in the `.sha256` file beside it; check it with `Get-FileHash Saraj-0.1.0-win-x64.zip`.
2. Unzip it to a folder you'll keep, such as `%LOCALAPPDATA%\Programs\Saraj`.
3. Run `Saraj.exe`. The build isn't signed, so Windows SmartScreen may say it "protected your PC": choose **More info**, then **Run anyway**. Saraj appears in the notification area as a saffron hexagon, and the first time it shows a short demo of how it works.
4. Add your API key (next section).

**Settings → Launch shortcut → Windows** can add Saraj to your Start menu and start it when you sign in (both just for your account, no administrator rights). If you later move Saraj's folder, they follow it the next time you start it.

**Permissions:** Windows desktop apps don't ask for permission to see the screen or use the mouse and keyboard, so Saraj gives you its own switches instead (tray menu: **Saraj can see the screen**, **Saraj can act**; actions are off until you turn them on). The microphone needs Windows' setting **Settings → Privacy & security → Microphone → Let desktop apps access your microphone**; Saraj tells you if it's off. Windows may draw a yellow border around the screen while Saraj captures it, where it doesn't let apps turn the border off.

**Saraj.Bench**, the click-latency test, comes as a separate zip (`Saraj.Bench-0.1.0-win-x64.zip`); you only need it to measure latency.

### Uninstall

1. In Settings → Connection, **Remove** each saved key (or delete `Saraj:gemini-api-key` and `Saraj:anthropic-api-key` in Control Panel → Credential Manager → Windows Credentials). In Settings → Launch shortcut, untick **Show Saraj in the Start menu** and **Start Saraj when I sign in**.
2. Quit Saraj from the tray menu and delete its folder.
3. Delete `%APPDATA%\Saraj` (settings) and `%LOCALAPPDATA%\Saraj` (logs, memory, usage and bench results).

## Connecting Saraj to an AI provider

Saraj uses your own API key, and you pay the provider directly. Pick a provider in **Settings → Connection**:

| Provider | What you get | Key |
|---|---|---|
| **Gemini Live** (recommended) | Live voice and screen: Saraj hears you and sees one frame a second while you talk or type, and answers aloud with the words shown in the panel. You can talk over it. | A Gemini API key from [Google AI Studio](https://aistudio.google.com) |
| **Claude** | Typing only, turn by turn: each question goes with one screenshot and the answer comes back as text. | An Anthropic API key from the [Anthropic Console](https://platform.claude.com) |

To add a key:

1. Open **Settings** (tray icon → right-click → Settings).
2. Paste the key into the box under **Gemini API key** or **Anthropic API key**, and choose **Save key**. The box empties at once.
3. Choose **Test connection**. Gemini opens a session and closes it again, sending nothing from your screen or microphone. Claude looks up the model, which uses no tokens.

Keys are kept in **Windows Credential Manager** for your Windows account (as `Saraj:gemini-api-key` and `Saraj:anthropic-api-key`). They never go into Saraj's files, logs or any URL, and each goes only to its own provider. **Remove** deletes it from the PC. For Gemini, Saraj trades your key for a short-lived, single-use token for each connection where Google offers one, and otherwise sends the key in a request header. The model names are settings, so a newer model can be used without a new build.

**What it costs:** see each provider's pricing page. As a rough guide from Google's December 2026 prices for `gemini-live-1`, streaming your microphone and one frame a second costs around $1.20 an hour before Saraj's replies. Saraj closes a session after 3 quiet minutes and whenever you close the panel or lock Windows, and shows what each session costs (see [Usage and budgets](#usage-and-budgets)). Google's terms say data sent with a free-tier key may be used to improve its products, so use a paid key for anything private.

**What Saraj can do:** answer questions about what's on your screen, and act in your apps once you allow it (see Letting Saraj act).

### Measured latency

Saraj logs how long each reply takes to start, from the end of your words (or from Enter) to its first sound or text, and writes the median and 90th percentile when a session ends. **No figures have been measured yet**, because Saraj was built without an API key: the first real-key runs (manual tests 4.4–4.9, 4.16 and 9.9) fill in these tables, with the PC, network and date. Figures from any other product are not used, and none are promised.

What has been measured, on the development PC (Windows 11, 2560×1600 at 150%): the packaged Saraj opens its Settings window 1.3–2.1 s after a cold start and uses about 170 MB of memory; hiding apps from Saraj adds 55–80 ms to each frame.

| Provider | Measured on | Reply start, median | 90th percentile | Connect |
|---|---|---|---|---|
| Gemini Live, voice | not yet measured | | | |
| Gemini Live, typed | not yet measured | | | |
| Claude, typed | not yet measured | | | |

Click latency comes from **Saraj.Bench** (`tools/Saraj.Bench`): a 60-second grid test (one target at a time; time from appearing to the click) and a moving-target test (hits a minute). Each run adds a line to `%LOCALAPPDATA%\Saraj\bench-results.txt`, labelled with who clicked. Run it yourself as a baseline, then with Saraj on each provider (manual test 9.9).

| Who clicked | Measured on | Grid: median | 90th percentile | Moving: hits a minute |
|---|---|---|---|---|
| You | not yet measured | | | |
| Saraj, Gemini Live, Default | not yet measured | | | |
| Saraj, Gemini Live, Fastest | not yet measured | | | |
| Saraj, Claude | not yet measured | | | |

## Letting Saraj act

Turn on **Settings → Actions → Let Saraj act on this PC** and save. Saraj can then do what you ask in your apps while you watch: click, double-click, drag, scroll, type, paste, press shortcuts, open apps from the Start menu, search Windows, switch virtual desktops and displays, and zoom with Ctrl+wheel. Where an app supports Windows UI Automation, Saraj can also list its buttons and fields and press or fill them directly, which is more reliable than clicking by position.

**You stay in control:**

- **Your input wins.** Move the mouse, click or type while Saraj is acting and it pauses at once, letting go of anything it held. Press **Continue** in the panel (or Enter in its empty text box, or say "continue") to let it carry on. Settings → Actions can make it carry on by itself 3 seconds after you stop.
- **Talking** pauses it too, and it carries on shortly after you finish, unless you said "stop".
- **Stop** in the panel, **Esc twice** within a second, saying "stop", or the **launch shortcut** ends the task. Closing the panel or locking Windows ends the session.
- **Review pauses:** before Saraj sends, posts, replies, buys, pays, deletes, empties, uninstalls, presses Enter in a chat box or a terminal, or opens a terminal, PowerShell or the registry editor, a card in the panel says what it wants to do and why. Nothing happens until you **Approve** (the button, Enter or "yes") or **Cancel** (the button, Esc or "no"). It waits as long as you need. With the snap option on (Settings → Voice), a snap approves.
- **Deleting in bulk** is slowed and then stopped: after 3 deletes in a minute each one needs your approval, and after 10 in a session Saraj stops deleting.
- **Kill switches** in the tray menu: **Saraj can see the screen** and **Saraj can act**.
- **Second check** (optional, off by default, needs an Anthropic key): before a review card shows, a small Claude model compares the action with what you recently said or typed and adds a note to the card. If it doubts the action, the card needs a click or Enter. It never approves anything by itself.

What Saraj won't do, whatever it's asked:

- type, paste or fill a value into a **password field**
- type text containing a **payment card, Aadhaar, US Social Security or PAN number** (checked with their check digits, so ordinary numbers aren't caught)
- act in an app or window you **hid from Saraj** (Settings → Screen)

Windows itself doesn't let normal apps control **apps running as administrator**, the UAC prompt or the lock screen. Saraj checks first and tells you when a step needs your hands.

- **Action speed** (Deliberate, Balanced, Fast) changes only how fast the pointer moves and keys are typed.
- If you type to Saraj in its panel, it brings back the app you were using before it types there.
- Paste uses the clipboard briefly: Saraj's text is kept out of clipboard history (Win+V) and cloud sync, and your own clipboard is put back afterwards. Images, rich text and copied files are restored too; rare formats held another way (such as metafiles) can't be saved and are lost.
- **Live positions** tells Saraj how the live model gives screen positions: on a 0–1000 grid over the frame (the default, the convention Gemini models use for images) or in frame pixels. Change it only if Saraj's clicks land consistently off target.

## Drawing on your screen

Saraj can point and explain on your screen, with or without actions on. Ask "where is…" and it points at the control with a ring and an arrow. It can also circle, highlight, draw arrows and freehand lines, stick notes, show floating text and titled panels anywhere, and sketch simple diagrams and flowcharts. You can ask it to change their colours or size.

- Every drawing has an **X** at its top-left corner; click it to remove that drawing, or ask Saraj to clear them. Drawings let clicks through to whatever is underneath.
- **Teach mode:** say "show me how" and Saraj only points and explains while you do the clicking; say "do it for me" to let it act again.
- **Replies** (Settings → Voice): spoken (the default), spoken and shown as floating text, or floating text only. With text only, the voice is muted, but the live model still produces it, so it costs the same.
- The **activity badge**, a small hexagon on the top edge of the display you're working on, is mint while Saraj listens, pulses saffron while it thinks, and turns solid saffron while it acts, with a saffron glow around the screen. It's grey when paused.
- Saraj's drawings, like all its windows, are hidden from screen capture: the model doesn't see them, and neither do your own screenshots.

## Usage and budgets

Saraj is free; you pay your AI provider for what you use, with your own key. **Settings → Usage** keeps an eye on it:

- While a session runs, the panel shows its **time, cost so far and cost a minute**. The cost is worked out from the token counts the provider reports and a price table you can edit, so it's an estimate: your provider's bill is what counts. Prices were checked on 18 December 2026.
- Set a **daily and a weekly budget** in dollars. Settings shows what you've spent today and this week, and about how many hours are left at your recent cost a minute.
- Short **notices** at 10, 20, 30 and 40% of a budget close by themselves after 20 seconds. The first time you reach 50% in a day or week, Saraj **pauses** (it stops any task and closes the microphone) and asks whether to keep going. After that, notices come at 60–90%. At 100% it asks before spending more, or, with the **hard cap** on, ends the session and starts no more until the period ends. Saraj never restarts by itself after a pause.
- **Reminders** every 30 minutes of one session (or 15, 60, or off) say how long it has been running and what it has cost.
- While Windows **battery saver** is on, Saraj sends at most one screen frame every 2 seconds, and says so.
- Credits are bought on the provider's site; Settings links to Google AI Studio and the Claude Console.

One thing to confirm with real use: Gemini sends running token counts during each reply, and Saraj counts the last one of each reply. A reply from Google on its developer forum describes it this way, but its documentation doesn't say so. Compare Saraj's figure with your provider's usage page after a day (manual test 9.8).

## Making Saraj yours

Everything here is in **Settings**, with jump links at the top.

- **Your instructions:** standing instructions Saraj follows in every session, such as "answer in Hindi" or "I use a German keyboard". They come after Saraj's own, so its safety rules stay first.
- **Memory:** say "remember that I prefer metric units" and Saraj keeps it for later sessions; "forget…" removes it. **Settings → Memory** lists what it remembers, and can forget chosen entries or everything. Saraj won't remember passwords, codes, or card or ID numbers.
- **Model speed** (Settings → Connection): **Fastest** keeps the same model and makes it answer sooner, with one step less screen detail, a shorter end-of-speech pause and less deliberation on Claude. It applies from the next session.
- **Keep focus in Saraj** (Settings → Actions): while you type in Saraj's panel, it gives the keyboard back to the panel after each action, and your typing there doesn't pause it.
- **Launch shortcut:** pick from the list, or click **Or press your own** and press any combination. Saraj checks it against Windows' shortcuts and those other apps have taken.
- **Text chat** (tray menu, or ask Saraj to "open a text chat"): a window for written answers you can copy, using Claude. It sees your screen only if you tick **Include a screenshot**, and it can't act.
- **Coding agent** (Settings → Actions, optional): a command with `{task}` where the task goes, for example `wt.exe -d C:\code your-agent "{task}"`. Saraj can hand a coding task to it, always after asking you.
- **How Saraj works** (tray menu; it also opens the first time Saraj starts): a short animated demo on a pretend desktop. It never uses your screen or microphone.
- **Diagnostics** (Settings): a copyable report of what Saraj needs and whether it works on this PC. It holds no keys and no personal content.

## Using it

- Saraj lives in the notification area as a saffron hexagon. Left-click it to open the panel. Right-click it for Text chat, How Saraj works, Settings, Send feedback and Quit.
- **Win+Alt+Space** opens and hides the panel from any app. The panel opens at the top center of the display that has your mouse pointer.
- Drag the panel by its edge to the left, middle or right third of the screen, and it snaps to that top corner or the center. Saraj remembers the spot.
- **Ctrl+D**, while the panel has focus, switches between typing and voice. So do the mic button (typing mode) and the waveform (voice mode).
- If Win+Alt+Space is already taken on your PC, Saraj tells you and lists free shortcuts. Pick one in **Settings**. Shortcuts that Windows itself uses can't be picked.

### Keyboard shortcuts

| Keys | Where | What it does |
|---|---|---|
| **Win+Alt+Space** (changeable) | Anywhere | Opens or hides the panel; while Saraj acts, it ends the task |
| **Ctrl+D** | Panel | Switches between typing and voice |
| **Enter** | Panel | Sends what you typed; in an empty box after you took over, lets Saraj carry on |
| **Esc**, twice within a second | Anywhere, while Saraj acts | Stops the task |
| **Enter** / **Esc** | Review card | Approve / Cancel |
| **←** **→**, **Space**, **R**, **Esc** | How Saraj works | Step, pause or play, start again, close |
| **Esc** | Saraj.Bench | Stops a run early |

### What Saraj sees

While it's working, Saraj streams one display, at most one frame a second: the display with the active window, unless you pin one. Frames are JPEGs, 1280 px on the long side by default, and stay in memory.

- **Settings → Screen** sets the frame rate (1 a second, 1 every 2 or every 5 seconds), the frame size and the display, and whether to skip frames when nothing changed.
- **Hidden from Saraj** lists apps (by program name, such as `KeePassXC.exe`) and window-title words. Their windows are painted over in dark indigo before a frame leaves your PC; windows on top of them stay visible, and a hidden window that is being dragged is covered along its whole path. Pick from the running apps or type names, then choose **Save screen settings**. Hiding adds a short wait to each frame (55–80 ms on our test PC), because Saraj waits for a picture newer than the window positions it checked.
- **Preview what Saraj sees** opens a live view of exactly those frames, with sizes and timings. Capture runs only while the preview is open or a live session is running, plus one screenshot per question with Claude. It pauses when you lock Windows.
- **Save this frame…** in the preview is the only way a frame reaches your disk, and only where you choose.

### Voice

- In voice mode Saraj listens only while the panel is open. Minimizing it, muting, ending voice or locking Windows turns the microphone off, and the Windows microphone indicator shows exactly when it's on.
- The **mute** button (left of the waveform) closes the microphone without leaving voice mode. **Click the waveform** to end voice. Typing works in both modes, and with no microphone at all.
- Saraj detects speech on your PC: it listens for sound well above the room's background with most of its energy in the speech band, so fans, hum and key clicks don't count. A pause of 0.7 s ends what you're saying; **Settings → Voice** makes that shorter or longer.
- When Saraj talks, starting to speak stops its voice at once. With **echo cancellation** on (the default), Windows removes Saraj's own voice from the microphone where the audio driver supports it, and Settings says whether yours does. Without it, use headphones; Saraj also raises the bar for "you're talking" while it speaks.
- **Settings → Voice → Test talk-over** plays a quiet chime until you speak over it and shows how quickly it stopped, as measured inside Saraj (your microphone and speakers add their own delay on top).
- Optional: a finger snap or a clap can approve a review Saraj is waiting on. It's off by default and never starts anything by itself.
- If Windows blocks the microphone (Settings → Privacy & security → Microphone), Saraj says so and links to that page.

## Known limitations

- **Not tested with a real key yet.** The provider clients follow the published protocols and pass recorded-message tests, but the live end-to-end checks are still to run (docs/MANUAL-TESTS.md).
- **Unconfirmed until real use:** where Gemini places screen positions (Saraj assumes a 0–1000 grid over the frame; Settings → Actions → Live positions switches to pixels), and how Gemini's usage reports add up (see [Usage and budgets](#usage-and-budgets)).
- **About one frame a second.** The live API takes at most one frame a second, so Saraj reacts to the screen more slowly than continuous video would. It sends an extra frame after each action, and sharp close-ups on request.
- **Administrator apps, UAC prompts, the lock screen and Ctrl+Alt+Del** can't be controlled by a normal app. Saraj checks first and tells you when a step needs your hands.
- **Typing to Saraj while it types elsewhere:** Windows sends typed keys to the active window, so your keys in the instant Saraj types into another app go there, and Saraj pauses. **Keep focus in Saraj** limits this.
- **Pinch zoom** isn't available; Saraj zooms with Ctrl+wheel.
- **Other apps' windows can't be hidden from capture by Windows itself.** Saraj paints over the apps you hide before a frame leaves your PC.
- **Replies as floating text only** still cost the same, because the live model still produces its voice.
- **Your data and the provider:** what is kept and used for training depends on the provider and your plan. Use a paid key for anything private.
- **Unsigned build:** SmartScreen warns on first run, and there's no installer or automatic update yet.
- **Windows only** (Windows 11, x64), and it can't be controlled from another device.

## Your data

Screen frames, microphone audio and what you type go only to the provider you chose, over an encrypted connection, and only while a session is running. With Gemini Live that's from when you start voice or send a question until you close the panel, lock Windows or stay quiet for 3 minutes; with Claude, it's one screenshot and your text per question. They are never written to disk. API keys live in Windows Credential Manager, never in files. The logs record timings, token counts and errors, but no transcripts, typed text or keys. While a session can act, Saraj watches the mouse and keyboard with Windows hooks so your input can pause it: it notes only that you pressed something and whether it was Esc, and keeps nothing. With the optional second check on, your last few lines and the action's one-line summary go to Anthropic for each review. What Saraj remembers and your standing instructions go to the provider at the start of each session. The text chat sends your messages, and a screenshot only when you tick the box, to Anthropic.

**Settings → Privacy and logs** shows the activity log (actions, safety rules, reviews and your answers, pauses and stops), sets how long logs are kept, and clears them.

| What | Where |
|---|---|
| Settings | `%APPDATA%\Saraj\settings.json` |
| Logs, including the activity log (kept 30 days by default; 7 or 90 in Settings; no typed text or transcripts) | `%LOCALAPPDATA%\Saraj\logs` |
| Memory (encrypted for your Windows account with DPAPI) | `%LOCALAPPDATA%\Saraj\memory.dat` |
| Spending per day and budget answers (sums only, kept 120 days) | `%LOCALAPPDATA%\Saraj\usage.json` |
| Saraj.Bench results | `%LOCALAPPDATA%\Saraj\bench-results.txt` |

Saraj's own windows are hidden from screenshots and screen recordings, so the model will never see them.

### Developer switches

| Environment variable | Effect |
|---|---|
| `SARAJ_DATA_DIR` | Keeps settings and logs in this folder instead (handy for tests) |
| `SARAJ_SHOW_IN_CAPTURE=1` | Lets screenshots see Saraj's windows, for documentation and UI checks. The model would see them too. |
| `SARAJ_DEBUG_SAVE_FRAMES=<folder>` | The capture preview saves every frame it shows into this existing folder, for troubleshooting. The preview's title and the log warn while it's on. |
| `SARAJ_DESKTOP_TESTS=1` | Runs the tests that need a real, unlocked desktop. They open test windows briefly, and the action tests move the pointer and type into their own test window (only while it's in front). The paste test runs only when your clipboard holds text or nothing, and puts it back. |
| `SARAJ_AUDIO_TESTS=1` | Runs the speaker tests (they open the default speaker at zero volume, so nothing is heard) |
| `SARAJ_PREVIEW_REVIEW_CARD=1` | Shows a sample review card, budget question, Stop bar and session meter when the panel opens, for UI checks. Its buttons do nothing useful. |
| `SARAJ_PREVIEW_OVERLAY=1` | Draws one of each kind of drawing on the main display at start-up, for UI checks. |
| `SARAJ_MIC_TESTS=1` | Runs the microphone test (it listens for one second; nothing is kept) |

`Saraj.exe --settings` opens the Settings window at launch, `--capture-preview` the capture preview, `--how-it-works` the demo, and `--text-chat` the text chat.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
dotnet build Saraj.slnx
```

```powershell
dotnet test --solution Saraj.slnx
```

```powershell
dotnet run --project src/Saraj.App
```

To make the self-contained zips (Saraj and Saraj.Bench, each with a SHA-256 file) in `artifacts\`:

```powershell
powershell -ExecutionPolicy Bypass -File build\package.ps1
```

CI builds, tests and packages every push, and keeps the zips from `main` and from manual runs.

## Tests

- Unit tests: `dotnet test --solution Saraj.slnx`. Tests that need a real desktop, speaker or microphone are skipped unless the matching switch above is set.
- Manual checks on a real desktop: [docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md)

If the repository sits in a very deep folder, Windows may refuse to start a test program whose full path passes 260 characters ("The filename or extension is too long"). Clone to a shorter path such as `C:\src\saraj`.

## About this project

Saraj is an independent, clean-room project written from a written feature description. It contains no code, artwork or text from any other product. The libraries it ships with, and their licenses, are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Saraj itself doesn't have a license yet.
