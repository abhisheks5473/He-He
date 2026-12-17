using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Saraj.Core.Settings;

public enum SettingsLoadStatus
{
    /// <summary>The file was read.</summary>
    Loaded,

    /// <summary>No file yet; defaults are used.</summary>
    Defaults,

    /// <summary>The file couldn't be read; it was moved aside and defaults are used.</summary>
    RecoveredFromCorruptFile,
}

public sealed record SettingsLoadResult(SarajSettings Settings, SettingsLoadStatus Status, string? BackupPath = null);

/// <summary>
/// Reads and writes settings.json. Writes go to a temporary file first and then replace the old file,
/// so a crash mid-write can't leave a half-written settings file.
/// </summary>
public sealed class SettingsStore(string filePath)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,

        // A local file people may read and edit: keep "Win+Alt+Space" readable instead of "Win+Alt...".
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly Lock gate = new();

    public string FilePath { get; } = filePath;

    public SettingsLoadResult Load()
    {
        lock (gate)
        {
            if (!File.Exists(FilePath))
            {
                return new SettingsLoadResult(new SarajSettings(), SettingsLoadStatus.Defaults);
            }

            try
            {
                var json = File.ReadAllText(FilePath);
                var settings = JsonSerializer.Deserialize<SarajSettings>(json, JsonOptions)
                    ?? throw new JsonException("settings.json is empty.");
                return new SettingsLoadResult(settings.Normalize(), SettingsLoadStatus.Loaded);
            }
            catch (JsonException)
            {
                var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                var backup = $"{FilePath}.corrupt-{stamp}.bak";
                File.Move(FilePath, backup, overwrite: true);
                return new SettingsLoadResult(new SarajSettings(), SettingsLoadStatus.RecoveredFromCorruptFile, backup);
            }
        }
    }

    public void Save(SarajSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (gate)
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, JsonOptions));
            File.Move(temp, FilePath, overwrite: true);
        }
    }
}
