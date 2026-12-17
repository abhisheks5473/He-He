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
}
