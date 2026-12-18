namespace Saraj.Core;

/// <summary>
/// Where Saraj keeps its files. Set the SARAJ_DATA_DIR environment variable to keep everything
/// in one folder instead (for portable use and tests).
/// </summary>
public static class AppPaths
{
    public const string DataDirVariable = "SARAJ_DATA_DIR";

    /// <summary>Settings that can follow the user between PCs (%APPDATA%\Saraj).</summary>
    public static string RoamingDirectory =>
        Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Saraj");

    /// <summary>Data that stays on this PC (%LOCALAPPDATA%\Saraj): logs, and later memory.</summary>
    public static string LocalDirectory =>
        Override ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Saraj");

    public static string SettingsFile => Path.Combine(RoamingDirectory, "settings.json");

    public static string LogDirectory => Path.Combine(LocalDirectory, "logs");

    /// <summary>What Saraj remembers, encrypted for your Windows account.</summary>
    public static string MemoryFile => Path.Combine(LocalDirectory, "memory.dat");

    /// <summary>Daily spending sums and budget answers (no content).</summary>
    public static string UsageFile => Path.Combine(LocalDirectory, "usage.json");

    /// <summary>Saraj.Bench results, one line per run.</summary>
    public static string BenchResultsFile => Path.Combine(LocalDirectory, "bench-results.txt");

    private static string? Override
    {
        get
        {
            var value = Environment.GetEnvironmentVariable(DataDirVariable);
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }
    }
}
