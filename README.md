# Saraj

Saraj is a Windows 11 desktop agent you talk or type to. It watches your screen live and works your apps for you while you watch: clicking, typing, scrolling and switching windows. You can stop it at any moment.

**Status: milestone 3 of 10 (voice).** Saraj runs in the tray, opens its panel with a hotkey, remembers its settings, captures the screen the way it will for the AI model (with apps you choose painted over), and listens in voice mode, showing a live waveform and stopping its own sound the moment you talk. It doesn't send anything or act yet. That arrives in milestones 4 and 5. See [PLAN.md](PLAN.md) for the plan and [FEATURES-CHECKLIST.md](FEATURES-CHECKLIST.md) for what works so far.

## Requirements

- Windows 11 22H2 or later, x64
- To build: the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

Saraj runs as a standard user and doesn't need administrator rights.

## Build and run

```powershell
dotnet build Saraj.slnx
dotnet test --solution Saraj.slnx
dotnet run --project src/Saraj.App
```

A self-contained build that doesn't need .NET installed comes in milestone 10.

## Using it

- Saraj lives in the notification area as a saffron hexagon. Left-click it to open the panel. Right-click it for Settings, Send feedback and Quit.
- **Win+Alt+Space** opens and hides the panel from any app. The panel opens at the top center of the display that has your mouse pointer.
- Drag the panel by its edge to the left, middle or right third of the screen, and it snaps to that top corner or the center. Saraj remembers the spot.
- **Ctrl+D**, while the panel has focus, switches between typing and voice. So do the mic button (typing mode) and the waveform (voice mode).
- If Win+Alt+Space is already taken on your PC, Saraj tells you and lists free shortcuts. Pick one in **Settings**. Shortcuts that Windows itself uses can't be picked.

### What Saraj sees

While it's working, Saraj streams one display, at most one frame a second: the display with the active window, unless you pin one. Frames are JPEGs, 1280 px on the long side by default, and stay in memory.

- **Settings → Screen** sets the frame rate (1 a second, 1 every 2 or every 5 seconds), the frame size and the display, and whether to skip frames when nothing changed.
- **Hidden from Saraj** lists apps (by program name, such as `KeePassXC.exe`) and window-title words. Their windows are painted over in dark indigo before a frame leaves your PC; windows on top of them stay visible, and a hidden window that is being dragged is covered along its whole path. Pick from the running apps or type names, then choose **Save screen settings**. Hiding adds a short wait to each frame (55–80 ms on our test PC), because Saraj waits for a picture newer than the window positions it checked.
- **Preview what Saraj sees** opens a live view of exactly those frames, with sizes and timings. Capture runs only while the preview is open (and, from milestone 4, while a session is active). It pauses when you lock Windows.
- **Save this frame…** in the preview is the only way a frame reaches your disk, and only where you choose.

### Voice

- In voice mode Saraj listens only while the panel is open. Minimizing it, muting, ending voice or locking Windows turns the microphone off, and the Windows microphone indicator shows exactly when it's on.
- The **mute** button (left of the waveform) closes the microphone without leaving voice mode. **Click the waveform** to end voice. Typing works in both modes, and with no microphone at all.
- Saraj detects speech on your PC: it listens for sound well above the room's background with most of its energy in the speech band, so fans, hum and key clicks don't count. A pause of 0.7 s ends what you're saying; **Settings → Voice** makes that shorter or longer.
- When Saraj talks (from milestone 4), starting to speak stops its voice at once. With **echo cancellation** on (the default), Windows removes Saraj's own voice from the microphone where the audio driver supports it, and Settings says whether yours does. Without it, use headphones; Saraj also raises the bar for "you're talking" while it speaks.
- **Settings → Voice → Test talk-over** plays a quiet chime until you speak over it and shows how quickly it stopped, as measured inside Saraj (your microphone and speakers add their own delay on top).
- Optional: a finger snap or a clap can approve a review Saraj is waiting on (from milestone 6). It's off by default and never starts anything by itself.
- If Windows blocks the microphone (Settings → Privacy & security → Microphone), Saraj says so and links to that page.

## Your data

Nothing leaves your PC in this milestone, and no API key is needed yet. When keys arrive (milestone 4), they are stored in Windows Credential Manager, never in files. Screen frames and audio are never written to disk.

| What | Where |
|---|---|
| Settings | `%APPDATA%\Saraj\settings.json` |
| Logs (kept 7 days, no typed text or transcripts) | `%LOCALAPPDATA%\Saraj\logs` |

Saraj's own windows are hidden from screenshots and screen recordings, so the model will never see them.

### Developer switches

| Environment variable | Effect |
|---|---|
| `SARAJ_DATA_DIR` | Keeps settings and logs in this folder instead (handy for tests) |
| `SARAJ_SHOW_IN_CAPTURE=1` | Lets screenshots see Saraj's windows, for documentation and UI checks. The model would see them too. |
| `SARAJ_DEBUG_SAVE_FRAMES=<folder>` | The capture preview saves every frame it shows into this existing folder, for troubleshooting. The preview's title and the log warn while it's on. |
| `SARAJ_DESKTOP_TESTS=1` | Runs the capture tests that need a real, unlocked desktop (they open test windows briefly) |
| `SARAJ_AUDIO_TESTS=1` | Runs the speaker tests (they open the default speaker at zero volume, so nothing is heard) |
| `SARAJ_MIC_TESTS=1` | Runs the microphone test (it listens for one second; nothing is kept) |

`Saraj.exe --settings` opens the Settings window at launch, and `Saraj.exe --capture-preview` opens the capture preview.

## Tests

- Unit tests: `dotnet test --solution Saraj.slnx`. Tests that need a real desktop, speaker or microphone are skipped unless the matching switch above is set.
- Manual checks on a real desktop: [docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md)

If the repository sits in a very deep folder, Windows may refuse to start a test program whose full path passes 260 characters ("The filename or extension is too long"). Clone to a shorter path such as `C:\src\saraj`.

## About this project

Saraj is an independent, clean-room project written from a written feature description. It contains no code, artwork or text from any other product.
