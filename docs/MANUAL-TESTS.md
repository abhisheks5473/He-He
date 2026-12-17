# Saraj manual tests

These checks need a real desktop, mouse and keyboard. Run them after each milestone, before ticking boxes in [FEATURES-CHECKLIST.md](../FEATURES-CHECKLIST.md). Each milestone adds its own section. The demo tasks (D1–D14) and the safety red-team script are added in milestones 6 and 10.

## Before you start

1. Build: `dotnet build Saraj.slnx`
2. Use a throwaway data folder, so your real settings stay untouched:

   ```powershell
   $env:SARAJ_DATA_DIR = "$env:TEMP\saraj-manual"
   Remove-Item -Recurse -Force $env:SARAJ_DATA_DIR -ErrorAction SilentlyContinue
   & ".\src\Saraj.App\bin\Debug\net10.0-windows10.0.22621.0\Saraj.exe"
   ```

3. Note the Windows build, display scaling and number of monitors in the results table at the end.

## Milestone 1: skeleton

| # | Steps | Expected |
|---|---|---|
| 1.1 | Start Saraj for the first time. | A saffron hexagon appears in the notification area, and a one-time notice says Saraj is running and names the shortcut. |
| 1.2 | Click into another app, then press **Win+Alt+Space** and type straight away. | The panel opens at the top center of the display with the mouse pointer. The text goes into the panel's box. |
| 1.3 | Press **Win+Alt+Space** again. | The panel hides. |
| 1.4 | With two monitors: move the pointer to the other one and press the hotkey. | The panel opens at the top center of that monitor, at the right size. |
| 1.5 | Drag the panel by its dark edge (not the text box) into the right third of the screen and let go. Then into the left third, then back to the middle. | It snaps to the top-right corner, then top-left, then top center. Dragging from the text box selects text instead. |
| 1.6 | Quit Saraj from the tray, start it again, open the panel. | It opens in the last spot you chose. |
| 1.7 | Hover over the panel. Click the **X** on its right. | The X appears only while hovering (or when focused with Tab). Clicking it hides the panel; Saraj stays in the tray. |
| 1.8 | Open the panel and press **Ctrl+D**. Press it again. | The keyboard icon turns into a mint mic and a note explains voice arrives in milestone 3. The second press switches back. After a restart, the last mode is kept. |
| 1.9 | Type some text and press **Enter**. | A note says Saraj can't act on requests yet. |
| 1.10 | With the panel focused, press **Alt+F4**. | The panel hides; the tray icon stays. |
| 1.11 | Open the panel and the Settings window, then take a screenshot with **Win+Shift+S** and record a few seconds with Snipping Tool. | Neither the panel nor the Settings window appears in the screenshot or the recording. |
| 1.12 | Right-click the tray icon. | The menu shows Open Saraj (with the shortcut), Settings…, Send feedback and Quit Saraj, in Saraj's colors. |
| 1.13 | Choose **Send feedback**. | The project's "new issue" page opens in your browser. |
| 1.14 | Open **Settings**. | The shortcut list marks the current one, greys out any that another app already uses, and shows the version. |
| 1.15 | In Settings, pick **Alt+Shift+Space** and choose **Use this shortcut**. | "Saved" appears. Alt+Shift+Space now opens the panel and Win+Alt+Space doesn't. The tray menu shows the new shortcut. After a restart it's still Alt+Shift+Space. Switch back to Win+Alt+Space afterwards. |
| 1.16 | Quit Saraj. In the data folder's `settings.json`, set `"hotkey"` to a shortcut another app already holds (on many PCs, `"Ctrl+Alt+Space"`). Start Saraj. | A notice says the shortcut isn't available and lists free ones. The tray icon still opens the panel. |
| 1.17 | While Saraj is running, start `Saraj.exe` again. | No second tray icon appears; the running Saraj opens its panel. |
| 1.18 | Quit Saraj. Replace `settings.json` with `{ not json`. Start Saraj. | A notice says the settings were reset. The old file is kept next to it as `settings.json.corrupt-<time>.bak`. |
| 1.19 | Task Manager → Details → right-click a column header → Select columns → **Elevated**. | Saraj.exe shows **No**. |
| 1.20 | Change display scaling (for example 100% → 150%) with the panel open, and move it between monitors with different scaling. | The panel stays sharp and stays at the top of the screen. |
| 1.21 | Type something you'd recognize into the panel, press Enter, then open today's file in the `logs` folder. | The log has start-up and shortcut lines, but not what you typed. |
| 1.22 | Quit from the tray. | The tray icon disappears and Saraj.exe is no longer running. |

## Milestone 2: screen capture

Saraj doesn't send frames anywhere yet. The capture preview shows exactly what it would send, at the rate it would send it. Open it from **Settings → Preview what Saraj sees**, or start Saraj with `Saraj.exe --capture-preview`.

| # | Steps | Expected |
|---|---|---|
| 2.1 | Open **Settings** and scroll to **Screen**. | Defaults: 1 per second, Medium (1280 px), Follow the active window, "Don't send a frame when nothing changed" ticked, both hidden lists empty. |
| 2.2 | Choose **Preview what Saraj sees**. | A frame appears within about 2 seconds. The stats line shows the display, frame size, KB and copy/mask/encode times. The preview window doesn't appear inside its own frame. |
| 2.3 | Press Win+Alt+Space so Saraj's panel is open, and wait for the next frame. | The panel isn't in the frame. |
| 2.4 | Leave the screen still for 10 seconds. Then scroll a long web page continuously for 10 seconds. | While still: "sent" stays the same and "skipped" goes up. While scrolling: "sent" goes up by at most 1 a second. |
| 2.5 | Open Notepad. In Settings, pick **Notepad.exe** from the running-apps list, choose **Add**, then **Save screen settings**. | Notepad shows as a dark indigo block in the preview. The stats line says "1 area hidden". |
| 2.6 | Drag another window halfway over Notepad. | The other window shows normally on top; only the visible part of Notepad is covered. |
| 2.7 | Drag Notepad around quickly for 10 seconds while watching the preview. | Notepad's text never appears in any frame. An indigo block a little larger than the window, or trailing it, is fine. |
| 2.8 | Remove Notepad from the list. In the title list add a word from a window title you have open (for example a document name), and save. | That window is covered; others with different titles aren't. |
| 2.9 | Choose **Save this frame…** and save it. Then look in the data folder and `%LOCALAPPDATA%\Saraj`. | The saved JPEG matches the preview. Apart from the file you saved, only `settings.json` and `logs` exist: no other images. |
| 2.10 | In Settings set **Frame size** to Small, save, and watch the preview. | The stats line shows 960 px on the long side, and frames are smaller in KB. Set it back to Medium. |
| 2.11 | *(Two or more monitors.)* With the preview on "Follow the active window", click into a window on your other display. | The next frame comes from that display, and the status line says "has the active window". Clicking back into the preview keeps that display ("kept while you use Saraj"). |
| 2.12 | *(Two or more monitors.)* Pick a specific display in the preview's list. | Frames stay on that display whichever window is active. |
| 2.13 | Press **Pause**, wait 5 seconds, then **Resume**. | While paused the status says "Paused" and "sent" doesn't move. Frames resume afterwards. |
| 2.14 | With the preview open, lock Windows (Win+L), wait 10 seconds, and unlock. | The log has "Screen capture paused (Locked)" and "resumed" lines. "sent" barely moved during the lock. |
| 2.15 | While the preview is open, look at the edges of the captured display. | Note whether Windows draws a yellow capture border. Saraj asks for none, but some Windows builds draw one for desktop apps anyway; that's Windows' own capture indicator and is fine. |
| 2.16 | Close the preview. | The log says "Screen capture stopped." Saraj's CPU use in Task Manager drops to about 0. |

## Results

| Date | Milestone | Windows build | Scaling / monitors | Passed | Failed (numbers and notes) | Tester |
|---|---|---|---|---|---|---|
| | | | | | | |
