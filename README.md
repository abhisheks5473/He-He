# Saraj

Saraj is a Windows 11 desktop agent you talk or type to. It watches your screen live and works your apps for you while you watch: clicking, typing, scrolling and switching windows. You can stop it at any moment.

**Status: milestone 1 of 10 (skeleton).** Saraj runs in the tray, opens its panel with a hotkey and remembers its settings. It can't see the screen, hear you or act yet. Those arrive in milestones 2 to 5. See [PLAN.md](PLAN.md) for the plan and [FEATURES-CHECKLIST.md](FEATURES-CHECKLIST.md) for what works so far.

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
- **Ctrl+D**, while the panel has focus, switches between typing and voice. Voice input arrives in milestone 3.
- If Win+Alt+Space is already taken on your PC, Saraj tells you and lists free shortcuts. Pick one in **Settings**. Shortcuts that Windows itself uses can't be picked.

## Your data

Nothing leaves your PC in this milestone, and no API key is needed yet. When keys arrive (milestone 4), they are stored in Windows Credential Manager, never in files.

| What | Where |
|---|---|
| Settings | `%APPDATA%\Saraj\settings.json` |
| Logs (kept 7 days, no typed text or transcripts) | `%LOCALAPPDATA%\Saraj\logs` |

Saraj's own windows are hidden from screenshots and screen recordings, so the model will never see them.

### Developer switches

| Environment variable | Effect |
|---|---|
| `SARAJ_DATA_DIR` | Keeps settings and logs in this folder instead (handy for tests) |
| `SARAJ_SHOW_IN_CAPTURE=1` | Lets screenshots see Saraj's windows, for documentation and UI checks |

`Saraj.exe --settings` opens the Settings window at launch.

## Tests

- Unit tests: `dotnet test --solution Saraj.slnx`
- Manual checks on a real desktop: [docs/MANUAL-TESTS.md](docs/MANUAL-TESTS.md)

## About this project

Saraj is an independent, clean-room project written from a written feature description. It contains no code, artwork or text from any other product.
