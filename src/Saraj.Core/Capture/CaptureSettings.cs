namespace Saraj.Core.Capture;

/// <summary>Screen settings saved in settings.json under "capture".</summary>
public sealed class CaptureSettings
{
    /// <summary>The live provider accepts at most one frame per second.</summary>
    public const double MaxFramesPerSecond = 1.0;

    public const double MinFramesPerSecond = 0.2;

    public const int MinLongEdge = 640;

    public const int MaxLongEdge = 2560;

    /// <summary>How many frames per second may be sent. Between 0.2 and 1.</summary>
    public double FramesPerSecond { get; set; } = MaxFramesPerSecond;

    /// <summary>The longest side of a sent frame, in pixels. Bigger is sharper but costs more.</summary>
    public int LongEdge { get; set; } = 1280;

    /// <summary>JPEG quality from 40 to 95.</summary>
    public int JpegQuality { get; set; } = 70;

    /// <summary>Skip frames that look the same as the last one sent.</summary>
    public bool SkipUnchangedFrames { get; set; } = true;

    /// <summary>
    /// Pin one display (its device name, such as "\\.\DISPLAY2"). Null follows the active window, then the pointer.
    /// </summary>
    public string? PinnedDisplay { get; set; }

    /// <summary>Apps whose windows are painted over before a frame leaves the PC, such as "KeePassXC.exe".</summary>
    public List<string> BlockedApps { get; set; } = [];

    /// <summary>Windows whose title contains any of these are painted over too.</summary>
    public List<string> BlockedTitles { get; set; } = [];

    /// <summary>Brings every value into its allowed range, for settings edited by hand.</summary>
    /// <summary>These settings with at most <paramref name="framesPerSecond"/> frames a second (for battery saver). The lists are shared, not copied.</summary>
    public CaptureSettings WithAtMost(double framesPerSecond)
    {
        if (FramesPerSecond <= framesPerSecond)
        {
            return this;
        }

        var copy = (CaptureSettings)MemberwiseClone();
        copy.FramesPerSecond = framesPerSecond;
        return copy;
    }

    public CaptureSettings Normalize()
    {
        FramesPerSecond = double.IsFinite(FramesPerSecond)
            ? Math.Clamp(FramesPerSecond, MinFramesPerSecond, MaxFramesPerSecond)
            : MaxFramesPerSecond;
        LongEdge = Math.Clamp(LongEdge, MinLongEdge, MaxLongEdge);
        JpegQuality = Math.Clamp(JpegQuality, 40, 95);
        BlockedApps = Clean(BlockedApps);
        BlockedTitles = Clean(BlockedTitles);
        PinnedDisplay = string.IsNullOrWhiteSpace(PinnedDisplay) ? null : PinnedDisplay.Trim();
        return this;
    }

    private static List<string> Clean(List<string>? items) =>
        (items ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
}
