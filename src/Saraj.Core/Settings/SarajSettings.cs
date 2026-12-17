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
}
