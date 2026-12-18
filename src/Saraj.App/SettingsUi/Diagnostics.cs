using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Saraj.Core;
using Saraj.Platform.Audio;
using Saraj.Platform.Automation;
using Saraj.Platform.Capture;
using Saraj.Platform.Display;
using Saraj.Platform.Input;
using Saraj.Platform.Security;

namespace Saraj.App.SettingsUi;

/// <summary>
/// The diagnostics report: what Saraj needs and whether it works on this PC. It holds no keys (only whether one is
/// saved), no screen content and no personal text, so it can go into a bug report as it is.
/// </summary>
internal static class Diagnostics
{
    public static async Task<string> Build(AppController controller)
    {
        var report = new StringBuilder();
        void Line(string label, string value) => report.Append(CultureInfo.InvariantCulture, $"{label,-22} {value}\n");

        var settings = controller.ProviderSettings;
        var actions = controller.ActionSettings;
        Line("Saraj", SarajApp.VersionText);
        Line("Windows", $"{Environment.OSVersion.Version} ({RuntimeInformation.OSArchitecture})");
        Line(".NET", RuntimeInformation.FrameworkDescription);
        Line("Runs as administrator", ProcessElevation.SarajLevel >= 0x3000 ? "yes (not recommended)" : "no");

        var displays = Displays.All();
        Line("Displays", displays.Count.ToString(CultureInfo.InvariantCulture));
        foreach (var d in displays)
        {
            Line("", $"{d.FriendlyName}: {d.Bounds.Width}×{d.Bounds.Height} at {d.Scale * 100:0}%{(d.IsPrimary ? ", main" : "")}");
        }

        Line("Screen capture", MonitorCapture.IsSupported() ? "supported" : "NOT supported on this PC");

        var microphones = await SafeAsync(async () => (await Microphones.ListAsync()).Count.ToString(CultureInfo.InvariantCulture), "couldn't list");
        Line("Microphones", microphones);
        Line("Microphone privacy", Microphones.CheckAccess() switch
        {
            MicrophoneAccess.Allowed => "allowed",
            var blocked => $"blocked ({blocked}): Settings → Privacy & security → Microphone",
        });

        Line("Launch shortcut", controller.CurrentHotkey?.ToString() ?? "none registered");
        Line("Gemini key", Saved(SecretKind.GeminiApiKey));
        Line("Anthropic key", Saved(SecretKind.AnthropicApiKey));
        Line("Provider", $"{settings.Provider}, live model {settings.LiveModel}, Claude model {settings.ClaudeModel}, speed {settings.Speed}");
        Line("Actions", actions.Enabled ? $"on, {actions.Speed}, second check {(actions.SecondCheck ? "on" : "off")}, coding agent {(actions.HandOffCommand is null ? "none" : "set")}" : "off");
        Line("Replies", controller.VoiceSettings.Replies.ToString());

        var automation = await Task.Run(() =>
        {
            using var ui = new UiAutomation();
            return ui.Focused().Role is { } role ? $"answering (focus: {role})" : "no answer from the focused app";
        });
        Line("UI Automation", automation);
        Line("Input hooks", HooksCheck());
        Line("Budgets", controller.UsageSettings.DailyBudget is null && controller.UsageSettings.WeeklyBudget is null ? "none" : $"daily {Opt(controller.UsageSettings.DailyBudget)}, weekly {Opt(controller.UsageSettings.WeeklyBudget)}, hard cap {(controller.UsageSettings.HardCap ? "on" : "off")}");
        Line("Battery saver", controller.BatterySaverOn ? "on" : "off");
        Line("Memory", $"{controller.Memory.Entries.Count} entries, encrypted");
        Line("Logs", $"kept {controller.PrivacySettings.LogRetentionDays} days in {Anonymous(AppPaths.LogDirectory)}");
        return report.ToString().TrimEnd();
    }

    /// <summary>A path with your profile folder (which holds your account name) written as %USERPROFILE%.</summary>
    private static string Anonymous(string path)
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return profile.Length > 0 ? path.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase) : path;
    }

    private static string Opt(decimal? dollars) => dollars is { } d ? Saraj.Core.Usage.Money.Format(d) : "none";

    private static string Saved(SecretKind kind)
    {
        try
        {
            return CredentialStore.Exists(kind) ? "saved" : "not saved";
        }
        catch (Win32Exception ex)
        {
            return $"couldn't check ({ex.NativeErrorCode})";
        }
    }

    /// <summary>Installs and removes the hooks once, to show they can run (they're normally on only during a session).</summary>
    private static string HooksCheck()
    {
        try
        {
            using var hooks = InputHooks.Start(System.Diagnostics.Stopwatch.StartNew());
            return "can be installed";
        }
        catch (InvalidOperationException)
        {
            return "running (a session is active)";
        }
    }

    private static async Task<string> SafeAsync(Func<Task<string>> read, string fallback)
    {
        try
        {
            return await read();
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or UnauthorizedAccessException)
        {
            return fallback;
        }
    }
}
