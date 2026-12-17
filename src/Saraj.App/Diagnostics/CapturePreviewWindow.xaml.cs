using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Saraj.Core;
using Saraj.Core.Logging;
using Saraj.Platform.Capture;
using Saraj.Platform.Display;
using Saraj.Platform.Session;
using Saraj.Platform.Windowing;

namespace Saraj.App.Diagnostics;

/// <summary>
/// Shows the frames Saraj would send, live, with timings. Capture runs only while this window is open.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage(
    "Design",
    "CA1001:Types that own disposable fields should be disposable",
    Justification = "A window's lifetime ends in OnClosing, which disposes the streamer.")]
internal sealed partial class CapturePreviewWindow : Window
{
    private const string FollowActiveWindow = "Follow the active window";

    private readonly ScreenStreamer streamer;
    private readonly SessionWatcher session;
    private readonly string? debugFolder = DevFlags.SaveFramesFolder;
    private SentFrame? lastFrame;
    private int savedFrames;

    public CapturePreviewWindow(AppController controller, SessionWatcher session)
    {
        ArgumentNullException.ThrowIfNull(controller);
        this.session = session;
        InitializeComponent();

        streamer = new ScreenStreamer(() => controller.CaptureSettings);
        streamer.FrameSent += (_, frame) => Dispatcher.BeginInvoke(() => ShowFrame(frame));
        streamer.StatusChanged += (_, status) => Dispatcher.BeginInvoke(() => StatusText.Text = status);
        session.LockChanged += OnLockChanged;

        DisplayPicker.Items.Add(FollowActiveWindow);
        foreach (var display in Displays.All())
        {
            DisplayPicker.Items.Add(new ComboBoxItem
            {
                Content = $"{display.FriendlyName} · {display.Bounds.Width}×{display.Bounds.Height}{(display.IsPrimary ? " · primary" : string.Empty)}",
                Tag = display.DeviceName,
            });
        }

        DisplayPicker.SelectedIndex = 0;
        streamer.SetPaused(PauseReasons.Locked, session.IsLocked);
        streamer.Start();
        StatusText.Text = streamer.Status;

        if (debugFolder is not null)
        {
            Log.Warn($"{DevFlags.SaveFramesVariable} is set: the capture preview saves every frame to disk.");
            Title = "What Saraj sees: DEBUG, saving frames to disk";
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        WindowTools.UseDarkTitleBar(hwnd);

        // Without this the preview would show itself inside itself.
        CaptureGuard.Apply(hwnd, "capture preview");
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        session.LockChanged -= OnLockChanged;
        try
        {
            await streamer.DisposeAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn($"Capture preview didn't close cleanly: {ex.Message}");
        }
    }

    private void OnLockChanged(object? sender, bool locked) => streamer.SetPaused(PauseReasons.Locked, locked);

    private void ShowFrame(SentFrame frame)
    {
        lastFrame = frame;
        var image = new BitmapImage();
        using (var stream = new MemoryStream(frame.Jpeg))
        {
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
        }

        image.Freeze();
        FrameImage.Source = image;
        SaveDebugCopy(frame);
        Placeholder.Visibility = Visibility.Collapsed;
        SaveButton.IsEnabled = true;

        var stats = streamer.Stats;
        var t = frame.Timings;
        var hidden = frame.MaskedAreas switch
        {
            0 => "nothing hidden",
            1 => "1 area hidden",
            _ => $"{frame.MaskedAreas} areas hidden",
        };
        StatsText.Text = string.Create(
            CultureInfo.CurrentCulture,
            $"{frame.Display.FriendlyName} · {frame.Geometry.FrameWidth}×{frame.Geometry.FrameHeight} · {frame.Jpeg.Length / 1024} KB · {hidden}\n"
            + $"Wait {t.Wait.TotalMilliseconds:0} ms · copy {t.Copy.TotalMilliseconds:0} ms · mask {t.Mask.TotalMilliseconds:0} ms · encode {t.Encode.TotalMilliseconds:0} ms · "
            + $"sent {stats.Sent} · skipped (unchanged) {stats.SkippedUnchanged + stats.NoNewFrame} · {stats.BytesSent / 1024} KB in total");
    }

    private void SaveDebugCopy(SentFrame frame)
    {
        if (debugFolder is null)
        {
            return;
        }

        try
        {
            savedFrames++;
            var name = string.Create(CultureInfo.InvariantCulture, $"frame-{savedFrames:D4}-{frame.CapturedAt:HHmmss-fff}.jpg");
            File.WriteAllBytes(Path.Combine(debugFolder, name), frame.Jpeg);
            StatusText.Text = $"DEBUG: {savedFrames} frames saved to {debugFolder}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't save a debug frame: {ex.Message}");
        }
    }

    private void OnDisplayChanged(object sender, SelectionChangedEventArgs e) =>
        streamer.DisplayOverride = (DisplayPicker.SelectedItem as ComboBoxItem)?.Tag as string;

    private void OnPause(object sender, RoutedEventArgs e)
    {
        var pause = !streamer.Paused.HasFlag(PauseReasons.User);
        streamer.SetPaused(PauseReasons.User, pause);
        PauseButton.Content = pause ? "Resume" : "Pause";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (lastFrame is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Save this frame",
            Filter = "JPEG image|*.jpg",
            FileName = $"saraj-frame-{lastFrame.CapturedAt:yyyyMMdd-HHmmss}.jpg",
        };
        if (dialog.ShowDialog(this) == true)
        {
            try
            {
                File.WriteAllBytes(dialog.FileName, lastFrame.Jpeg);
                Log.Info("Saved one preview frame at the user's request.");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(this, $"Couldn't save the frame: {ex.Message}", "Saraj", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
