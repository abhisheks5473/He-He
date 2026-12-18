using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Saraj.Core;
using Saraj.Core.Capture;
using Saraj.Core.Hotkeys;
using Saraj.Core.Logging;
using Saraj.Platform.Display;
using Saraj.Platform.Hotkeys;
using Saraj.Platform.Windowing;

namespace Saraj.App.SettingsUi;

/// <summary>
/// Saraj's settings: connection, actions, your instructions, memory, the launch shortcut, screen, voice, privacy and
/// logs, and diagnostics. One scrolling page with jump links at the top.
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly AppController controller;

    public SettingsWindow(AppController controller)
    {
        this.controller = controller;
        InitializeComponent();

        FolderText.Text = $"Settings: {AppPaths.SettingsFile}\nLogs: {AppPaths.LogDirectory}\nMemory (encrypted): {AppPaths.MemoryFile}";
        VersionText.Text = $"Saraj {SarajApp.VersionText}";
        BuildHotkeyOptions();
        LoadScreenSettings();
        LoadConnectionSettings();
        LoadActionSettings();
        LoadMoreSettings();
        LoadUsageSettings();
        Loaded += OnLoadedVoice;
        Closed += OnClosedVoice;

        // Long content scrolls instead of running off small screens.
        MaxHeight = SystemParameters.WorkArea.Height * 0.92;
    }

    private static readonly (double Fps, string Label)[] FpsChoices =
    [
        (1.0, "1 per second (default)"),
        (0.5, "1 every 2 seconds"),
        (0.2, "1 every 5 seconds"),
    ];

    private static readonly (int LongEdge, string Label)[] SizeChoices =
    [
        (960, "Small: 960 px on the long side"),
        (1280, "Medium: 1280 px (default)"),
        (1920, "Large: 1920 px (sharper, costs more)"),
    ];

    private void LoadScreenSettings()
    {
        var capture = controller.CaptureSettings;

        foreach (var (fps, label) in FpsChoices)
        {
            FpsPicker.Items.Add(new ComboBoxItem { Content = label, Tag = fps });
        }

        FpsPicker.SelectedIndex = Array.FindIndex(FpsChoices, c => Math.Abs(c.Fps - capture.FramesPerSecond) < 0.01) is var f and >= 0 ? f : 0;

        foreach (var (edge, label) in SizeChoices)
        {
            SizePicker.Items.Add(new ComboBoxItem { Content = label, Tag = edge });
        }

        if (!SizeChoices.Any(c => c.LongEdge == capture.LongEdge))
        {
            SizePicker.Items.Add(new ComboBoxItem { Content = $"Custom: {capture.LongEdge} px", Tag = capture.LongEdge });
        }

        SizePicker.SelectedItem = SizePicker.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == capture.LongEdge);

        DisplayPicker.Items.Add(new ComboBoxItem { Content = "Follow the active window (default)", Tag = null });
        foreach (var display in Displays.All())
        {
            DisplayPicker.Items.Add(new ComboBoxItem
            {
                Content = $"Always {display.FriendlyName} · {display.Bounds.Width}×{display.Bounds.Height}{(display.IsPrimary ? " · primary" : string.Empty)}",
                Tag = display.DeviceName,
            });
        }

        DisplayPicker.SelectedItem = DisplayPicker.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, capture.PinnedDisplay, StringComparison.OrdinalIgnoreCase))
            ?? DisplayPicker.Items[0];

        SkipUnchangedBox.IsChecked = capture.SkipUnchangedFrames;
        BlockedAppsBox.Text = string.Join(Environment.NewLine, capture.BlockedApps);
        BlockedTitlesBox.Text = string.Join(Environment.NewLine, capture.BlockedTitles);

        foreach (var app in WindowList.RunningAppNames())
        {
            RunningApps.Items.Add(app);
        }

        if (RunningApps.Items.Count > 0)
        {
            RunningApps.SelectedIndex = 0;
        }
    }

    private static List<string> Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private void OnAddRunningApp(object sender, RoutedEventArgs e)
    {
        if (RunningApps.SelectedItem is not string app)
        {
            return;
        }

        var apps = Lines(BlockedAppsBox.Text);
        if (!apps.Contains(app, StringComparer.OrdinalIgnoreCase))
        {
            apps.Add(app);
            BlockedAppsBox.Text = string.Join(Environment.NewLine, apps);
        }

        ScreenNote.Text = $"{app} added. Choose Save screen settings to apply it.";
    }

    private void OnSaveScreen(object sender, RoutedEventArgs e)
    {
        var capture = new CaptureSettings
        {
            FramesPerSecond = (double)((ComboBoxItem)FpsPicker.SelectedItem).Tag,
            LongEdge = (int)((ComboBoxItem)SizePicker.SelectedItem).Tag,
            JpegQuality = controller.CaptureSettings.JpegQuality,
            PinnedDisplay = (DisplayPicker.SelectedItem as ComboBoxItem)?.Tag as string,
            SkipUnchangedFrames = SkipUnchangedBox.IsChecked == true,
            BlockedApps = Lines(BlockedAppsBox.Text),
            BlockedTitles = Lines(BlockedTitlesBox.Text),
        };

        controller.UpdateCaptureSettings(capture);
        var hidden = capture.BlockedApps.Count + capture.BlockedTitles.Count;
        ScreenNote.Text = hidden == 0
            ? "Saved. Nothing is hidden from Saraj."
            : $"Saved. {hidden} {(hidden == 1 ? "rule hides" : "rules hide")} apps or windows from Saraj. Open the preview to check.";
    }

    private void OnPreview(object sender, RoutedEventArgs e) => controller.ShowCapturePreview();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        WindowTools.UseDarkTitleBar(hwnd);
        CaptureGuard.Apply(hwnd, "Settings window");
    }

    private void BuildHotkeyOptions()
    {
        HotkeyOptions.Children.Clear();
        var current = controller.CurrentHotkey;
        var candidates = HotkeyGesture.Alternatives.ToList();
        if (current is not null && !candidates.Contains(current))
        {
            candidates.Insert(0, current);
        }

        foreach (var gesture in candidates)
        {
            var isCurrent = gesture == current;
            var conflict = HotkeyConflicts.Check(gesture);
            var free = isCurrent || HotkeyProbe.IsFree(gesture);

            var label = gesture.ToString();
            if (isCurrent)
            {
                label += "  (current)";
            }
            else if (!free)
            {
                label += "  (used by Windows or another app)";
            }

            var option = new RadioButton
            {
                Content = label,
                Tag = gesture,
                GroupName = "Hotkey",
                IsChecked = isCurrent,
                IsEnabled = free && conflict.Severity != ConflictSeverity.Reserved,
                Style = (Style)FindResource("Saraj.Radio"),
            };
            option.Checked += (_, _) => DescribeConflict(gesture);
            HotkeyOptions.Children.Add(option);
        }

        if (current is not null)
        {
            DescribeConflict(current);
        }
        else
        {
            HotkeyNote.Text = "No launch shortcut is active. Pick one above.";
        }
    }

    private void DescribeConflict(HotkeyGesture gesture)
    {
        var conflict = HotkeyConflicts.Check(gesture);
        HotkeyNote.Text = conflict.Severity == ConflictSeverity.None
            ? $"{gesture}: no known clash with Windows shortcuts."
            : $"{gesture}: {conflict.Description}";
    }

    private void OnApplyHotkey(object sender, RoutedEventArgs e)
    {
        var selected = HotkeyOptions.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true);
        if (selected?.Tag is not HotkeyGesture gesture || gesture == controller.CurrentHotkey)
        {
            return;
        }

        var result = controller.ChangeHotkey(gesture);
        BuildHotkeyOptions();
        HotkeyNote.Text = result.Succeeded
            ? $"Saved. Press {gesture} to open Saraj."
            : $"{gesture} couldn't be registered, so the previous shortcut stays. (Windows error {result.Win32Error}.)";
    }

    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDirectory);
            Process.Start(new ProcessStartInfo(AppPaths.LogDirectory) { UseShellExecute = true });
        }
        catch (Win32Exception ex)
        {
            Log.Error("Could not open the log folder.", ex);
        }
    }
}
