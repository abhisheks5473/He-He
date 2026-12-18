# Saraj 0.1.0: final summary

*Written 2026-12-18, at the end of milestone 10.*

Saraj is a Windows 11 tray app you talk or type to. It sees your screen (at most one frame a second), answers by voice or text, points and draws on the screen, and, once you allow it, works your apps with the mouse, keyboard and UI Automation, with safety rules and review pauses before anything that sends, buys, pays or deletes. It runs on your own Gemini or Anthropic key. It was built clean-room from the two feature documents, under its own name, icon, colours and indicator.

## How far it has been checked

| Check | Result |
|---|---|
| Unit and integration tests | 533 Core, 85 Providers, 31 Platform (2 more skipped: the microphone test, which needs your consent, and the paste test while the clipboard holds an image). They run in CI on every push. |
| Release build | 0 warnings, 0 errors, with the recommended code analysis rules |
| On-screen checks without a key | Panel, Settings (every section), review and budget cards, overlay drawings, badge, notices, the demo, the text chat, the activity log, diagnostics and Saraj.Bench were opened, driven through UI Automation and looked at; screenshots were deleted afterwards |
| Packaging | The self-contained zip unpacks and runs: Settings opens 1.3–2.1 s after a cold start, using about 170 MB of memory |
| **With a real key** | **Not yet.** Saraj was built without an API key, so nothing has talked to Google or Anthropic. The manual tests in [MANUAL-TESTS.md](MANUAL-TESTS.md) need yours. |

A box in [FEATURES-CHECKLIST.md](../FEATURES-CHECKLIST.md) is ticked only when the feature is verified end to end, so most boxes stay empty until the manual tests run. The notes under each row say what was built and how it was tested.

## Features by outcome

The checklist has 89 features from the two documents, plus 8 engineering items and 14 demo tasks.

| Outcome | Count | Meaning |
|---|---|---|
| Full | 57 | The same behaviour as described |
| Adapted | 19 | The same goal, done the Windows way (for example Credential Manager for keys, dollar budgets instead of plan hours, the tray instead of the menu bar) |
| Partial | 8 | Works, with a real limit (below) |
| Not possible | 1 | Replaced by an alternative (below) |
| N/A | 4 | Doesn't apply to a bring-your-own-key Windows app: the drag-into-permissions step, plan tiers and regions, gradual rollout, and buying credits (Settings links to the providers instead) |

### Partial, and why

| # | Feature | The limit |
|---|---|---|
| C3 | Starting step one before you finish explaining | Saraj shortens the pause that ends your turn and lets the model act at natural pauses; acting mid-sentence is up to the model. |
| C8 | Reacting to non-speech sounds | Only an opt-in finger snap or clap, which can only approve a review that is already waiting. General sound reactions would need the model to hear them. |
| O4 | Answers as floating text, with speech muted | The voice is muted, but the live model still produces it, so it costs the same. |
| H1 | Continuous screen video | The live API takes at most one frame a second. Saraj adds a frame after each action and sharp close-ups on request. |
| S4 | Keep focus in Saraj | Windows sends typed keys to the active window, so keys you type in the instant Saraj types into another app go there (and Saraj pauses). |
| Y3 | Risk coverage | Risky computer actions are covered by Saraj's own rules, and a mismatch with your request by the optional second check; bio, chemical and cyber risks are left to the providers' own safety systems. |
| V1 | Data use | Saraj sends data only to the provider you chose and writes no frames or audio to disk; whether the provider keeps or trains on it depends on its terms and your plan. |
| L1 | Zoom | Ctrl+wheel zoom; a real two-finger pinch isn't built. |

### Not possible, and the alternative

- **Safety checks that read the model's internal signals (Y2).** Hosted APIs don't expose them. Saraj checks every action locally before any input (block and review tables, password fields, card and ID numbers, administrator windows, a delete limiter), and can add a second opinion from a small Claude model on reviewed actions.

Other things the documents describe that Windows or the APIs don't allow, each with what Saraj does instead (PLAN.md section 4): controlling administrator apps, UAC prompts and the lock screen (Saraj detects them and asks you to do that step); hiding other apps' windows at the system level (Saraj paints them over before a frame leaves the PC); Mac-style permission prompts (Saraj's own switches instead); and the reference product's speed figures (Saraj measures its own; none are promised).

## Unconfirmed until tested with a key

1. **Gemini screen positions.** Saraj assumes Gemini gives positions on a 0–1000 grid over the frame, the convention Gemini models use for images. If clicks land consistently off target, Settings → Actions → Live positions switches to pixels.
2. **Gemini usage reports.** Saraj counts the last usage report of each turn, as a Google reply on its developer forum describes; the documentation doesn't say. Manual test 9.8 compares Saraj's figure with a real bill.
3. **The Gemini Live protocol details** listed in [PROTOCOL-NOTES.md](PROTOCOL-NOTES.md) were built from the published reference and recorded messages, not a live service.
4. **Latency.** No reply or click latency has been measured. The README's tables wait for your runs (manual tests 4.4–4.9, 4.16 and 9.9).

## What's left for you

- **Add your key** (Settings → Connection) and run the manual tests, milestone by milestone, starting with milestone 4. The red-team pages for the safety rules are in [redteam](redteam).
- **Send the latency figures** from those runs, or paste them into the README's tables.
- **Decide on an installer.** Saraj ships as a zip; an installer (such as Inno Setup) would add a proper uninstall entry. Settings can already add Saraj to the Start menu and start it at sign-in.
- **Choose a license.** Saraj has none yet, so others have no rights to use or share it.
- **Merge to main.** Milestones were pushed to `saraj/plan`; the plan was one merge to `main` at the end.

## Where things are

| | |
|---|---|
| Source | `src/` (App, Core, Platform, Providers), `tools/Saraj.Bench`, `tests/` |
| Plan and feature map | [PLAN.md](../PLAN.md), [FEATURES-CHECKLIST.md](../FEATURES-CHECKLIST.md) |
| Setup, keys, shortcuts, limitations | [README.md](../README.md) |
| Manual tests | [MANUAL-TESTS.md](MANUAL-TESTS.md) |
| Packaging | `build\package.ps1` (zips in `artifacts\`), `build\make-icon.ps1` |
| Third-party licenses | [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) |
