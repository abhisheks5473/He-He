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

## Results

| Date | Milestone | Windows build | Scaling / monitors | Passed | Failed (numbers and notes) | Tester |
|---|---|---|---|---|---|---|
| | | | | | | |
