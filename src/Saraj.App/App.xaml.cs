using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Saraj.Core;
using Saraj.Core.Logging;
using Saraj.Core.Settings;
using Saraj.Platform;

namespace Saraj.App;

[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "WPF owns the application's lifetime; the fields are disposed in OnExit.")]
public partial class SarajApp : Application
{
    private SingleInstanceGuard? guard;
    private FileLogSink? logSink;
    private AppController? controller;

    /// <summary>"0.1.0 (94be32f)": the version plus the short commit it was built from.</summary>
    public static string VersionText
    {
        get
        {
            var full = Assembly.GetExecutingAssembly()
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
            var plus = full.IndexOf('+', StringComparison.Ordinal);
            if (plus < 0)
            {
                return full;
            }

            var commit = full[(plus + 1)..];
            return $"{full[..plus]} ({commit[..Math.Min(7, commit.Length)]})";
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        guard = SingleInstanceGuard.TryAcquire();
        if (guard is null)
        {
            // Another Saraj is running and has been asked to show its panel.
            Shutdown();
            return;
        }

        // Settings first, so the log keeps files for as long as you chose.
        var store = new SettingsStore(AppPaths.SettingsFile);
        var load = store.Load();
        logSink = new FileLogSink(AppPaths.LogDirectory, load.Settings.Privacy.LogRetentionDays);
        Log.Initialize(logSink);
        Log.Info($"Saraj {VersionText} starting on {Environment.OSVersion}.");

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Unhandled exception.", args.ExceptionObject as Exception);

        Log.Info($"Settings: {load.Status}.");

        controller = new AppController(store, load);
        guard.Activated += (_, _) => Dispatcher.BeginInvoke(() => controller.ShowPanel());
        controller.Start();

        // "Saraj.exe --settings" opens the Settings window at launch; "--capture-preview" opens the capture preview.
        if (e.Args.Any(a => string.Equals(a, "--settings", StringComparison.OrdinalIgnoreCase)))
        {
            controller.ShowSettings();
        }

        if (e.Args.Any(a => string.Equals(a, "--capture-preview", StringComparison.OrdinalIgnoreCase)))
        {
            controller.ShowCapturePreview();
        }

        // "--how-it-works" opens the demo; "--text-chat" opens the text chat window.
        if (e.Args.Any(a => string.Equals(a, "--how-it-works", StringComparison.OrdinalIgnoreCase)))
        {
            AppController.ShowDemo();
        }

        if (e.Args.Any(a => string.Equals(a, "--text-chat", StringComparison.OrdinalIgnoreCase)))
        {
            controller.ShowTextChat(null);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        controller?.Dispose();
        guard?.Dispose();
        Log.Info("Saraj stopped.");
        logSink?.Dispose();
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("Unhandled UI exception.", e.Exception);
        MessageBox.Show(
            "Saraj hit an unexpected error. Details are in the log folder.\n\n" + e.Exception.Message,
            "Saraj",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        e.Handled = true;
    }
}
