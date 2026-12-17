using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using Saraj.Core;
using Saraj.Core.Hotkeys;
using Saraj.Core.Logging;
using Saraj.Platform.Hotkeys;
using Saraj.Platform.Windowing;

namespace Saraj.App.SettingsUi;

/// <summary>
/// Milestone 1 settings: pick a free launch shortcut and find Saraj's files.
/// The full settings window arrives in milestone 8.
/// </summary>
internal sealed partial class SettingsWindow : Window
{
    private readonly AppController controller;

    public SettingsWindow(AppController controller)
    {
        this.controller = controller;
        InitializeComponent();

        FolderText.Text = $"Settings: {AppPaths.SettingsFile}\nLogs: {AppPaths.LogDirectory}";
        VersionText.Text = $"Saraj {SarajApp.VersionText}";
        BuildHotkeyOptions();
    }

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
