namespace Saraj.Core.Capture;

/// <summary>
/// The apps and windows the user hid from Saraj. Apps match on their program file name, with or without
/// ".exe"; titles match when the window title contains the text. Matching ignores case.
/// </summary>
public sealed class BlockList
{
    private readonly HashSet<string> apps;
    private readonly string[] titles;

    public BlockList(IEnumerable<string>? apps, IEnumerable<string>? titles)
    {
        this.apps = new HashSet<string>(
            (apps ?? []).Select(NormalizeApp).Where(a => a.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        this.titles = (titles ?? []).Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();
    }

    public static BlockList Empty { get; } = new([], []);

    public bool IsEmpty => apps.Count == 0 && titles.Length == 0;

    public static BlockList From(CaptureSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new BlockList(settings.BlockedApps, settings.BlockedTitles);
    }

    /// <param name="processPath">The window's program, as a full path or a file name. Null if unknown.</param>
    /// <param name="title">The window title. Null if unknown.</param>
    public bool IsBlocked(string? processPath, string? title)
    {
        if (processPath is not null && apps.Count > 0 && apps.Contains(NormalizeApp(processPath)))
        {
            return true;
        }

        return title is not null && titles.Any(t => title.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>"C:\Apps\KeePassXC.exe", "KeePassXC.EXE" and "keepassxc" all become "keepassxc".</summary>
    internal static string NormalizeApp(string app)
    {
        var name = app.Trim();
        var slash = name.LastIndexOfAny(['\\', '/']);
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name.ToLowerInvariant();
    }
}
