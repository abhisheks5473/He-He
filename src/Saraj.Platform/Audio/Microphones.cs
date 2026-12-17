using Microsoft.Win32;
using Windows.Devices.Enumeration;
using Windows.Media.Capture;
using Windows.Media.Devices;
using Windows.Media.Effects;

namespace Saraj.Platform.Audio;

public sealed record MicrophoneInfo(string Id, string Name, bool IsDefault);

/// <summary>What the Windows microphone privacy settings allow Saraj to do.</summary>
public enum MicrophoneAccess
{
    /// <summary>Not blocked by the privacy settings Saraj can read.</summary>
    Allowed,

    /// <summary>"Microphone access" is off for the whole PC or this user.</summary>
    BlockedForAllApps,

    /// <summary>"Let desktop apps access your microphone" is off.</summary>
    BlockedForDesktopApps,
}

/// <summary>Microphone list, echo-cancellation support and the Windows privacy switches.</summary>
public static class Microphones
{
    private const string ConsentStore = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\microphone";

    /// <summary>Opens Settings → Privacy &amp; security → Microphone.</summary>
    public const string PrivacySettingsUri = "ms-settings:privacy-microphone";

    public static async Task<IReadOnlyList<MicrophoneInfo>> ListAsync()
    {
        var defaultId = MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Communications);
        var devices = await DeviceInformation.FindAllAsync(MediaDevice.GetAudioCaptureSelector());
        return
        [
            .. devices
                .Where(d => d.IsEnabled)
                .Select(d => new MicrophoneInfo(d.Id, d.Name, string.Equals(d.Id, defaultId, StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(d => d.IsDefault)
                .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    /// <summary>
    /// Whether Windows' communications processing on this microphone includes echo cancellation. Null when
    /// it can't be told (no microphone, or the driver doesn't report its effects).
    /// </summary>
    public static bool? HasEchoCancellation(string? deviceId)
    {
        var id = deviceId ?? MediaDevice.GetDefaultAudioCaptureId(AudioDeviceRole.Communications);
        if (string.IsNullOrEmpty(id))
        {
            return null;
        }

        try
        {
            var manager = AudioEffectsManager.CreateAudioCaptureEffectsManager(id, MediaCategory.Communications, Windows.Media.AudioProcessing.Default);
            return manager.GetAudioCaptureEffects().Any(e => e.AudioEffectType == AudioEffectType.AcousticEchoCancellation);
        }
        catch (Exception ex) when (ex is ArgumentException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>Reads the privacy switches. Group policy can also block access; that shows up as a failed start.</summary>
    public static MicrophoneAccess CheckAccess()
    {
        if (IsDenied(Registry.LocalMachine, ConsentStore) || IsDenied(Registry.CurrentUser, ConsentStore))
        {
            return MicrophoneAccess.BlockedForAllApps;
        }

        if (IsDenied(Registry.CurrentUser, ConsentStore + @"\NonPackaged"))
        {
            return MicrophoneAccess.BlockedForDesktopApps;
        }

        return MicrophoneAccess.Allowed;
    }

    private static bool IsDenied(RegistryKey hive, string path)
    {
        using var key = hive.OpenSubKey(path);
        return string.Equals(key?.GetValue("Value") as string, "Deny", StringComparison.OrdinalIgnoreCase);
    }
}
