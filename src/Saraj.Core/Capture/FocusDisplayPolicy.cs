namespace Saraj.Core.Capture;

/// <summary>Why a display was chosen as the one to stream.</summary>
public enum FocusReason
{
    Pinned,
    ActiveWindow,
    MousePointer,
    Previous,
    Primary,
}

/// <summary>
/// The live provider takes one video stream, so Saraj streams one display at a time: the pinned one,
/// else the one with the active window, else the one with the pointer. When Saraj's own panel is the
/// active window, the stream stays where it was, so typing to Saraj doesn't swap the view.
/// </summary>
public static class FocusDisplayPolicy
{
    /// <param name="displays">Device names of the connected displays.</param>
    /// <param name="primary">Device name of the primary display.</param>
    /// <param name="pinned">The display the user pinned, if any.</param>
    /// <param name="activeWindowDisplay">Display of the foreground window, or null when there is none.</param>
    /// <param name="activeWindowIsSaraj">True when the foreground window is one of Saraj's own.</param>
    /// <param name="pointerDisplay">Display under the mouse pointer.</param>
    /// <param name="previous">The display streamed last time, if any.</param>
    public static (string Display, FocusReason Reason) Choose(
        IReadOnlyCollection<string> displays,
        string primary,
        string? pinned,
        string? activeWindowDisplay,
        bool activeWindowIsSaraj,
        string? pointerDisplay,
        string? previous)
    {
        ArgumentNullException.ThrowIfNull(displays);

        bool Connected(string? name) => name is not null && displays.Contains(name, StringComparer.OrdinalIgnoreCase);

        if (Connected(pinned))
        {
            return (pinned!, FocusReason.Pinned);
        }

        if (activeWindowIsSaraj && Connected(previous))
        {
            return (previous!, FocusReason.Previous);
        }

        if (!activeWindowIsSaraj && Connected(activeWindowDisplay))
        {
            return (activeWindowDisplay!, FocusReason.ActiveWindow);
        }

        if (Connected(pointerDisplay))
        {
            return (pointerDisplay!, FocusReason.MousePointer);
        }

        return (primary, FocusReason.Primary);
    }
}
