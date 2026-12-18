using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Saraj.App.Agent;
using Saraj.App.Diagnostics;
using Saraj.App.Overlay;
using Saraj.App.Panel;
using Saraj.App.SettingsUi;
using Saraj.App.Tray;
using Saraj.App.Windows;
using Saraj.Core;
using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Audio;
using Saraj.Core.Capture;
using Saraj.Core.Hotkeys;
using Saraj.Core.Logging;
using Saraj.Core.Memory;
using Saraj.Core.Overlay;
using Saraj.Core.Settings;
using Saraj.Core.Usage;
using Saraj.Platform.Audio;
using Saraj.Platform.Hotkeys;
using Saraj.Platform.Input;
using Saraj.Platform.Security;
using Saraj.Platform.Session;

namespace Saraj.App;

/// <summary>Wires the tray icon, panel, voice, settings and global shortcut together.</summary>
internal sealed class AppController : IDisposable
{
    public const string FeedbackUrl = "https://github.com/abhisheks5473/He-He/issues/new";

    private readonly SettingsStore store;
    private readonly SarajSettings settings;
    private readonly SettingsLoadResult loadResult;
    private readonly PanelWindow panel;
    private readonly TrayIcon tray;
    private readonly GlobalHotkey hotkey;
    private readonly SessionWatcher session = new();
    private readonly VoiceEngine voice;
    private readonly ConversationController conversation;
    private readonly OverlayBoard overlayBoard = new();
    private readonly OverlayHost overlay;
    private SettingsWindow? settingsWindow;
    private CapturePreviewWindow? previewWindow;
    private readonly MemoryBook memory;
    private TextChatWindow? textChat;
    private readonly UsageCoordinator usage;
    private readonly Saraj.Platform.Power.BatterySaver batterySaver = new();
    private bool batteryNoticeShown;

    public AppController(SettingsStore store, SettingsLoadResult loadResult)
    {
        this.store = store;
        this.loadResult = loadResult;
        settings = loadResult.Settings;

        ForegroundTracker.Start(); // remembers the app you were in when you click into Saraj's panel
        voice = new VoiceEngine(settings.Voice);
        memory = MemoryFile.Load(AppPaths.MemoryFile);
        memory.Changed += (_, _) => SaveMemory();
        overlay = new OverlayHost(overlayBoard, Application.Current.Dispatcher);
        usage = new UsageCoordinator(() => settings, AppPaths.UsageFile);
        usage.Notice += (_, notice) => Application.Current.Dispatcher.BeginInvoke(() => NoticeWindow.Show(notice.Title, notice.Text));
        batterySaver.Changed += (_, on) => OnBatterySaverChanged(on);
        usage.MeterChanged += (_, view) =>
        {
            // Battery saver may already be on when a session starts: say so once.
            if (view is not null && !batteryNoticeShown && batterySaver.IsOn && settings.Usage.SaveBattery)
            {
                OnBatterySaverChanged(true);
            }
        };
        conversation = new ConversationController(() => settings, voice, session, () => panel?.WantsVoice ?? false, overlayBoard, memory, usage,
            () => batterySaver.IsOn && settings.Usage.SaveBattery);
        conversation.BadgeChanged += (_, state) => overlay.SetActivity(state);
        conversation.TextChatRequested += (_, topic) => Application.Current.Dispatcher.BeginInvoke(() => ShowTextChat(topic));
        if (DevFlags.PreviewOverlay)
        {
            DrawSampleOverlay();
        }
        panel = new PanelWindow(settings, SaveSettings, voice, conversation, ShowSettings, usage)
        {
            Icon = IconFactory.CreateImageSource(32),
        };

        // Locking Windows closes the microphone; it reopens on unlock if the panel is still in voice mode.
        session.LockChanged += (_, isLocked) => panel.Dispatcher.BeginInvoke(() => panel.SetLocked(isLocked));

        tray = new TrayIcon();
        tray.OpenRequested += (_, _) => ShowPanel();
        tray.SettingsRequested += (_, _) => ShowSettings();
        tray.FeedbackRequested += (_, _) => OpenFeedback();
        tray.QuitRequested += (_, _) => Application.Current.Shutdown();
        tray.SetActionsAllowed(settings.Actions.Enabled);
        tray.ScreenAllowedChanged += (_, allowed) => conversation.SetScreenAllowed(allowed);
        tray.ActionsAllowedChanged += async (_, allowed) =>
        {
            var actions = settings.Actions.Copy();
            actions.Enabled = allowed;
            await UpdateActionSettingsAsync(actions);
        };
        tray.DemoRequested += (_, _) => ShowDemo();
        tray.ChatRequested += (_, _) => ShowTextChat(null);

        hotkey = new GlobalHotkey();
        hotkey.Pressed += (_, _) => panel.Toggle();
    }

    public HotkeyGesture? CurrentHotkey => hotkey.Current;

    /// <summary>The current screen settings. Replaced as a whole on save, so capture threads never see a half-edited list.</summary>
    public CaptureSettings CaptureSettings => settings.Capture;

    /// <summary>The one voice engine, shared by the panel and the Settings voice test.</summary>
    public VoiceEngine Voice => voice;

    public VoiceSettings VoiceSettings => settings.Voice;

    /// <summary>The conversation with the AI provider, shared by the panel and the Settings connection test.</summary>
    public ConversationController Conversation => conversation;

    public ProviderSettings ProviderSettings => settings.Provider;

    public async Task UpdateProviderSettingsAsync(ProviderSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        var before = settings.Provider;
        settings.Provider = updated.Normalize();
        SaveSettings();
        Log.Info($"Connection settings saved: {updated.Provider}, live model {updated.LiveModel}, detail {updated.FrameDetail}, Claude model {updated.ClaudeModel}.");
        if (before.Provider != updated.Provider || before.LiveModel != updated.LiveModel || before.LiveVoice != updated.LiveVoice
            || before.FrameDetail != updated.FrameDetail || before.ClaudeModel != updated.ClaudeModel || before.Speed != updated.Speed
            || before.CustomInstructions != updated.CustomInstructions)
        {
            await conversation.RestartAsync();
        }
    }

    /// <summary>Your own standing instructions, added after Saraj's. Used from the next session.</summary>
    public async Task UpdateCustomInstructionsAsync(string? text)
    {
        var updated = settings.Provider.Copy();
        updated.CustomInstructions = text;
        await UpdateProviderSettingsAsync(updated);
        Log.Info($"Custom instructions saved ({(updated.CustomInstructions?.Length ?? 0)} characters).");
    }

    /// <summary>What Saraj remembers about you.</summary>
    public MemoryBook Memory => memory;

    public PrivacySettings PrivacySettings => settings.Privacy;

    public void UpdatePrivacySettings(PrivacySettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        settings.Privacy = updated.Normalize();
        SaveSettings();
        Log.ApplyRetention(settings.Privacy.LogRetentionDays);
        Log.Info($"Logs are now kept for {settings.Privacy.LogRetentionDays} days.");
    }

    /// <summary>Deletes Saraj's log files (the activity log is part of them). Returns how many were deleted.</summary>
    public static int ClearLogs()
    {
        var deleted = Log.ClearFiles();
        Log.Info("Logs cleared by you.");
        return deleted;
    }

    public static void ShowDemo()
    {
        var demo = new HowItWorksWindow();
        demo.Show();
        demo.Activate();
    }

    /// <summary>Opens Saraj's text chat window (or brings it forward), optionally with a topic to start from.</summary>
    public void ShowTextChat(string? topic)
    {
        if (textChat is null || !textChat.IsLoaded)
        {
            textChat = new TextChatWindow(() => settings, memory, usage);
            textChat.Closed += (_, _) => textChat = null;
            textChat.Show();
        }

        textChat.Start(topic);
        textChat.Activate();
    }

    private void SaveMemory()
    {
        try
        {
            MemoryFile.Save(memory, AppPaths.MemoryFile);
            Log.Info($"Memory saved ({memory.Entries.Count} entries).");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            Log.Error("Saraj's memory couldn't be saved.", ex);
        }
    }

    /// <summary>The usage meter, spending history and budget rules.</summary>
    public UsageCoordinator Usage => usage;

    public UsageSettings UsageSettings => settings.Usage;

    /// <summary>True while Windows battery saver is on.</summary>
    public bool BatterySaverOn => batterySaver.IsOn;

    public void UpdateUsageSettings(UsageSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        settings.Usage = updated.Normalize();
        SaveSettings();
        Log.Info($"Usage settings saved: daily budget {Budget(settings.Usage.DailyBudget)}, weekly {Budget(settings.Usage.WeeklyBudget)}, hard cap {(settings.Usage.HardCap ? "on" : "off")}, " +
            $"reminders {(settings.Usage.ReminderMinutes == 0 ? "off" : $"every {settings.Usage.ReminderMinutes} min")}, save battery {(settings.Usage.SaveBattery ? "on" : "off")}.");

        static string Budget(decimal? dollars) => dollars is { } d ? Money.Format(d) : "none";
    }

    private void OnBatterySaverChanged(bool on)
    {
        batteryNoticeShown = on;
        if (!settings.Usage.SaveBattery)
        {
            return;
        }

        var text = on
            ? $"Battery saver is on, so Saraj sends at most one screen frame every {1 / ConversationController.BatteryFramesPerSecond:0} seconds. It goes back to normal when battery saver is off."
            : "Battery saver is off: Saraj sends screen frames at your usual rate again.";
        Application.Current.Dispatcher.BeginInvoke(() => NoticeWindow.Show("Battery", text));
    }

    public ActionSettings ActionSettings => settings.Actions;

    public async Task UpdateActionSettingsAsync(ActionSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        settings.Actions = updated.Normalize();
        SaveSettings();
        tray.SetActionsAllowed(updated.Enabled);
        Log.Info($"Action settings saved: {(updated.Enabled ? "on" : "off")}, speed {updated.Speed}, live positions {updated.LiveCoordinates}, carry on by itself {(updated.AutoResume ? "on" : "off")}.");

        // Tools are set when a session starts, so start afresh.
        await conversation.RestartAsync();
    }

    /// <summary>One of each drawing on the main display (developer switch SARAJ_PREVIEW_OVERLAY=1).</summary>
    private void DrawSampleOverlay()
    {
        Log.Warn($"{DevFlags.PreviewOverlayVariable}=1: drawing sample overlay items.");
        var main = Saraj.Platform.Display.Displays.All().First(d => d.IsPrimary);
        var map = new CoordinateMapper(new Saraj.Core.Capture.FrameGeometry(main.Bounds, 1000, 1000), CoordinateSpace.Grid1000);
        (string Tool, string Args)[] samples =
        [
            ("point_to", """{"x": 120, "y": 150, "label": "Dark mode"}"""),
            ("draw_circle", """{"x": 300, "y": 150, "radius": 30}"""),
            ("draw_box", """{"x0": 380, "y0": 100, "x1": 560, "y1": 200, "color": "mint"}"""),
            ("draw_arrow", """{"from_x": 40, "from_y": 420, "to_x": 160, "to_y": 330}"""),
            ("draw_path", """{"points": "60,250 90,230 120,262 150,238 180,255", "color": "pink"}"""),
            ("add_note", """{"x": 220, "y": 300, "text": "Click Save when you're done"}"""),
            ("show_panel", """{"x": 380, "y": 260, "width": 190, "title": "Three steps", "text": "- Open Settings\n- Choose Personalisation\n- Pick Dark"}"""),
            ("draw_diagram", """{"x": 40, "y": 470, "steps": "Start; Check the form; Done", "direction": "right"}"""),
        ];
        foreach (var (tool, args) in samples)
        {
            var action = ToolCallParser.Parse(new Saraj.Core.Agent.ToolCall("sample", tool, System.Text.Json.JsonDocument.Parse(args).RootElement.Clone()), map);
            if (action is DrawAction draw)
            {
                overlayBoard.Add(draw.Item);
            }
        }
    }

    /// <summary>A Settings voice test ended: keep the microphone on only if the panel is listening.</summary>
    public void ReleaseVoiceTest()
    {
        if (!panel.WantsVoice)
        {
            voice.Stop();
        }
    }

    public async Task UpdateVoiceSettingsAsync(VoiceSettings updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        settings.Voice = updated.Normalize();
        SaveSettings();
        Log.Info($"Voice settings saved: {(updated.MicrophoneId is null ? "default microphone" : "chosen microphone")}, echo cancellation {(updated.EchoCancellation ? "on" : "off")}, pause {updated.EndOfSpeechMs} ms, snap {(updated.SnapToApprove ? "on" : "off")}.");
        await voice.UpdateSettingsAsync(settings.Voice);
    }

    public void UpdateCaptureSettings(CaptureSettings capture)
    {
        ArgumentNullException.ThrowIfNull(capture);
        settings.Capture = capture.Normalize();
        SaveSettings();
        Log.Info($"Screen settings saved: {capture.FramesPerSecond} fps, {capture.LongEdge} px, {capture.BlockedApps.Count + capture.BlockedTitles.Count} hide rules.");
    }

    public void ShowCapturePreview()
    {
        if (previewWindow is { IsLoaded: true })
        {
            previewWindow.Activate();
            return;
        }

        previewWindow = new CapturePreviewWindow(this, session) { Icon = panel.Icon };
        previewWindow.Closed += (_, _) => previewWindow = null;
        previewWindow.Show();
        previewWindow.Activate();
    }

    public void Start()
    {
        if (loadResult.Status == SettingsLoadStatus.RecoveredFromCorruptFile)
        {
            tray.ShowNotice(
                "Settings were reset",
                "Saraj couldn't read its settings file, so it started with defaults. The old file was kept next to the new one.");
        }

        KeepWindowsLinksCurrent();
        var result = RegisterHotkey(ConfiguredHotkey());
        if (result.Succeeded && !settings.FirstRunNoticeShown)
        {
            tray.ShowNotice("Saraj is running", $"Press {result.Gesture} to open the panel. Saraj lives in the tray.");
            ShowDemo(); // the first time only; later from the tray (How Saraj works)
            settings.FirstRunNoticeShown = true;
            SaveSettings();
        }
    }

    public void ShowPanel() => panel.ShowPanel();

    /// <summary>If Saraj's folder was moved, its Start menu shortcut and sign-in entry point at a missing file: point them here.</summary>
    private static void KeepWindowsLinksCurrent()
    {
        if (Environment.ProcessPath is not { } exe)
        {
            return;
        }

        try
        {
            if (Saraj.Platform.Shell.StartMenu.Target() is { Length: > 0 } link && !File.Exists(link))
            {
                Saraj.Platform.Shell.StartMenu.Create(exe);
                Log.Info("The Start menu shortcut pointed at a missing copy of Saraj; it now opens this one.");
            }

            if (Saraj.Platform.Shell.SignInStart.Target() is { Length: > 0 } run && !File.Exists(run))
            {
                Saraj.Platform.Shell.SignInStart.Set(true, exe);
                Log.Info("Start at sign-in pointed at a missing copy of Saraj; it now starts this one.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn($"Couldn't check the Start menu shortcut or sign-in entry: {ex.Message}");
        }
    }

    /// <summary>Switches to a new launch shortcut. On failure the old one stays active.</summary>
    public HotkeyRegistrationResult ChangeHotkey(HotkeyGesture gesture)
    {
        var previous = hotkey.Current;
        var result = hotkey.Register(gesture);
        if (result.Succeeded)
        {
            settings.Hotkey = gesture.ToString();
            SaveSettings();
            ShowHotkey(gesture);
            Log.Info($"Launch shortcut changed to {gesture}.");
        }
        else if (previous is not null)
        {
            hotkey.Register(previous);
        }

        return result;
    }

    public void Dispose()
    {
        ForegroundTracker.Stop();
        overlay.Dispose();
        hotkey.Dispose();
        tray.Dispose();
        settingsWindow?.Close();
        previewWindow?.Close();
        // Close the session off the UI thread so its awaits can't wait on this one.
        Task.Run(async () => await conversation.DisposeAsync()).Wait(TimeSpan.FromSeconds(3));
        usage.Dispose();
        batterySaver.Dispose();
        voice.Stop();
        session.Dispose();
        panel.CloseForShutdown();
    }

    private HotkeyGesture ConfiguredHotkey()
    {
        if (HotkeyGesture.TryParse(settings.Hotkey, out var gesture, out var error))
        {
            return gesture;
        }

        Log.Warn($"Saved shortcut \"{settings.Hotkey}\" is invalid ({error}); using {HotkeyGesture.Default}.");
        return HotkeyGesture.Default;
    }

    private HotkeyRegistrationResult RegisterHotkey(HotkeyGesture gesture)
    {
        var result = hotkey.Register(gesture);
        if (result.Succeeded)
        {
            Log.Info($"Launch shortcut {gesture} registered.");
            ShowHotkey(gesture);
            return result;
        }

        Log.Warn($"Launch shortcut {gesture} not available: {result.Status} (error {result.Win32Error}).");
        ShowHotkey(null);

        var free = HotkeyGesture.Alternatives
            .Where(g => g != gesture && HotkeyProbe.IsFree(g))
            .Select(g => g.ToString())
            .ToList();
        var suggestion = free.Count > 0
            ? $" Free on this PC: {string.Join(", ", free)}."
            : string.Empty;
        tray.ShowNotice(
            "Shortcut not available",
            $"{gesture} is already used by Windows or another app.{suggestion} Open Saraj from the tray icon, and pick a shortcut in Settings.");
        return result;
    }

    private void ShowHotkey(HotkeyGesture? gesture)
    {
        tray.SetHotkeyText(gesture?.ToString());
        panel.SetHotkeyText(gesture?.ToString());
    }

    public void ShowSettings()
    {
        if (settingsWindow is { IsLoaded: true })
        {
            settingsWindow.Activate();
            return;
        }

        settingsWindow = new SettingsWindow(this)
        {
            Icon = panel.Icon,
        };
        settingsWindow.Closed += (_, _) => settingsWindow = null;
        settingsWindow.Show();
        settingsWindow.Activate();
    }

    private void SaveSettings()
    {
        try
        {
            store.Save(settings);
        }
        catch (IOException ex)
        {
            Log.Error("Could not save settings.", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Error("Could not save settings.", ex);
        }
    }

    private static void OpenFeedback()
    {
        try
        {
            Process.Start(new ProcessStartInfo(FeedbackUrl) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            Log.Error("Could not open the feedback page.", ex);
        }
    }
}
