using Saraj.Core;
using Saraj.Core.Logging;
using Saraj.Platform.Windowing;

namespace Saraj.App;

/// <summary>
/// Keeps Saraj's own windows out of screenshots and screen recordings, so the model never sees them.
/// </summary>
internal static class CaptureGuard
{
    public static void Apply(IntPtr hwnd, string windowName)
    {
        if (DevFlags.ShowSarajInCapture)
        {
            Log.Warn($"{DevFlags.ShowInCaptureVariable}=1: the {windowName} is visible to screen capture.");
        }
        else if (!WindowTools.ExcludeFromCapture(hwnd))
        {
            Log.Warn($"Could not exclude the {windowName} from screen capture.");
        }
    }
}
