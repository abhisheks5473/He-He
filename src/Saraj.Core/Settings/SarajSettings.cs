using Saraj.Core.Actions;
using Saraj.Core.Agent;
using Saraj.Core.Audio;
using Saraj.Core.Capture;
using Saraj.Core.Hotkeys;
using Saraj.Core.Layout;

namespace Saraj.Core.Settings;

/// <summary>How the user is talking to Saraj in the panel.</summary>
public enum InputMode
{
    Typing,
    Voice,
}

/// <summary>
/// User settings saved to settings.json. Never put secrets here: API keys go to Windows Credential Manager.
/// New settings are added here as the milestones that use them land.
/// </summary>
public sealed class SarajSettings
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    /// <summary>Launch shortcut, such as "Win+Alt+Space".</summary>
    public string Hotkey { get; set; } = HotkeyGesture.Default.ToString();

    public PanelSlot PanelSlot { get; set; } = PanelSlot.TopCenter;

    public InputMode InputMode { get; set; } = InputMode.Typing;

    /// <summary>True after the first-run notice has been shown.</summary>
    public bool FirstRunNoticeShown { get; set; }

    /// <summary>Screen capture: frame rate, frame size, display choice and the block list.</summary>
    public CaptureSettings Capture { get; set; } = new();

    /// <summary>Microphone, echo cancellation, end-of-speech pause and the opt-in snap.</summary>
    public VoiceSettings Voice { get; set; } = new();

    /// <summary>Which AI provider and model to use. Keys live in Windows Credential Manager, not here.</summary>
    public ProviderSettings Provider { get; set; } = new();

    /// <summary>Whether Saraj may act on the PC, and how fast it moves and types.</summary>
    public ActionSettings Actions { get; set; } = new();

    /// <summary>How long logs are kept.</summary>
    public PrivacySettings Privacy { get; set; } = new();

    /// <summary>Budgets, reminders, battery saving and the price table.</summary>
    public Saraj.Core.Usage.UsageSettings Usage { get; set; } = new();

    /// <summary>Fills in missing sections and brings hand-edited values into range.</summary>
    public SarajSettings Normalize()
    {
        Capture = (Capture ?? new CaptureSettings()).Normalize();
        Voice = (Voice ?? new VoiceSettings()).Normalize();
        Provider = (Provider ?? new ProviderSettings()).Normalize();
        Actions = (Actions ?? new ActionSettings()).Normalize();
        Privacy = (Privacy ?? new PrivacySettings()).Normalize();
        Usage = (Usage ?? new Saraj.Core.Usage.UsageSettings()).Normalize();
        return this;
    }
}
