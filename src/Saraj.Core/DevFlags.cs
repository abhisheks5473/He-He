namespace Saraj.Core;

/// <summary>
/// Developer switches read from environment variables. None of them is needed for normal use.
/// </summary>
public static class DevFlags
{
    public const string ShowInCaptureVariable = "SARAJ_SHOW_IN_CAPTURE";

    /// <summary>
    /// SARAJ_SHOW_IN_CAPTURE=1 lets screenshots and screen recordings see Saraj's own windows,
    /// for documentation screenshots and UI checks. It also means the model would see them.
    /// </summary>
    public static bool ShowSarajInCapture =>
        Environment.GetEnvironmentVariable(ShowInCaptureVariable) == "1";

    public const string SaveFramesVariable = "SARAJ_DEBUG_SAVE_FRAMES";

    /// <summary>
    /// SARAJ_DEBUG_SAVE_FRAMES=&lt;existing folder&gt; makes the capture preview save every frame it shows there,
    /// for troubleshooting. Off unless set; Saraj warns on screen and in the log while it's on.
    /// </summary>
    public static string? SaveFramesFolder =>
        Environment.GetEnvironmentVariable(SaveFramesVariable) is { Length: > 0 } folder && Directory.Exists(folder)
            ? folder
            : null;

    public const string PreviewReviewVariable = "SARAJ_PREVIEW_REVIEW_CARD";

    /// <summary>
    /// SARAJ_PREVIEW_REVIEW_CARD=1 shows a sample review card (and the Stop bar) when the panel opens, for UI checks
    /// and screenshots. Its buttons do nothing: no action is waiting.
    /// </summary>
    public static bool PreviewReviewCard =>
        Environment.GetEnvironmentVariable(PreviewReviewVariable) == "1";

    public const string PreviewOverlayVariable = "SARAJ_PREVIEW_OVERLAY";

    /// <summary>SARAJ_PREVIEW_OVERLAY=1 draws one of each kind of drawing on the main display at start-up, for UI checks.</summary>
    public static bool PreviewOverlay =>
        Environment.GetEnvironmentVariable(PreviewOverlayVariable) == "1";
}
