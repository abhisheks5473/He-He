using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using Saraj.App.Windows;
using Saraj.Core.Hotkeys;
using Saraj.Core.Memory;
using Saraj.Core.Settings;
using Saraj.Platform.Hotkeys;

namespace Saraj.App.SettingsUi;

/// <summary>Your instructions, memory, the free shortcut editor, privacy and logs, and diagnostics.</summary>
internal sealed partial class SettingsWindow
{
    private HotkeyGesture? typedShortcut;
    private bool loadingPrivacy;

    private void LoadMoreSettings()
    {
        InstructionsBox.Text = controller.ProviderSettings.CustomInstructions ?? "";
        ShowMemory();
        controller.Memory.Changed += OnMemoryChanged;
        Closed += (_, _) => controller.Memory.Changed -= OnMemoryChanged;

        loadingPrivacy = true;
        foreach (var days in PrivacySettings.RetentionChoices)
        {
            RetentionPicker.Items.Add(new ComboBoxItem { Content = days == 30 ? "30 days (default)" : $"{days} days", Tag = days });
        }

        RetentionPicker.SelectedItem = RetentionPicker.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == controller.PrivacySettings.LogRetentionDays);
        loadingPrivacy = false;

        StartMenuBox.IsChecked = Saraj.Platform.Shell.StartMenu.Exists();
        SignInBox.IsChecked = Saraj.Platform.Shell.SignInStart.Target() is not null;
    }

    private void OnStartMenuClick(object sender, RoutedEventArgs e)
    {
        var on = StartMenuBox.IsChecked == true;
        try
        {
            if (on)
            {
                Saraj.Platform.Shell.StartMenu.Create(Environment.ProcessPath!);
            }
            else
            {
                Saraj.Platform.Shell.StartMenu.Remove();
            }

            WindowsNote.Text = on ? "Saraj is in the Start menu." : "Saraj is no longer in the Start menu.";
            Saraj.Core.Logging.Log.Info($"Start menu shortcut {(on ? "added" : "removed")}.");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            StartMenuBox.IsChecked = !on;
            WindowsNote.Text = $"Windows didn't allow that: {ex.Message}";
        }
    }

    private void OnSignInClick(object sender, RoutedEventArgs e)
    {
        var on = SignInBox.IsChecked == true;
        try
        {
            Saraj.Platform.Shell.SignInStart.Set(on, Environment.ProcessPath!);
            WindowsNote.Text = on ? "Saraj will start when you sign in." : "Saraj won't start by itself.";
            Saraj.Core.Logging.Log.Info($"Start at sign-in turned {(on ? "on" : "off")}.");
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            SignInBox.IsChecked = !on;
            WindowsNote.Text = $"Windows didn't allow that: {ex.Message}";
        }
    }

    private void OnJump(object sender, RoutedEventArgs e)
    {
        if (sender is Hyperlink { Tag: string name } && FindName(name) is FrameworkElement heading)
        {
            heading.BringIntoView(new Rect(0, 0, 1, Scroller.ViewportHeight * 0.8));
        }
    }

    private async void OnSaveInstructions(object sender, RoutedEventArgs e)
    {
        await controller.UpdateCustomInstructionsAsync(InstructionsBox.Text);
        InstructionsNote.Text = string.IsNullOrWhiteSpace(InstructionsBox.Text)
            ? "Saved: no instructions of your own."
            : "Saved. They apply from the next question.";
    }

    private void OnMemoryChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(ShowMemory);

    private void ShowMemory()
    {
        var entries = controller.Memory.Entries;
        MemoryList.ItemsSource = entries.Select(m => new ListBoxItem
        {
            Content = string.Create(CultureInfo.CurrentCulture, $"{m.Id}  ·  {m.Text}  ({m.Added:d MMM})"),
            Tag = m.Id,
        }).ToList();
        MemoryNote.Text = entries.Count == 0 ? "Saraj doesn't remember anything yet." : $"{entries.Count} of {MemoryBook.MaxEntries} entries.";
    }

    private void OnForgetSelected(object sender, RoutedEventArgs e)
    {
        var ids = MemoryList.SelectedItems.OfType<ListBoxItem>().Select(i => (string)i.Tag).ToList();
        foreach (var id in ids)
        {
            controller.Memory.Forget(id);
        }

        MemoryNote.Text = ids.Count == 0 ? "Select something to forget first." : $"Forgot {ids.Count}.";
    }

    private void OnForgetAll(object sender, RoutedEventArgs e)
    {
        if (controller.Memory.Entries.Count == 0)
        {
            return;
        }

        var answer = MessageBox.Show(this, "Forget everything Saraj remembers about you? This can't be undone.", "Reset memory",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            var count = controller.Memory.Clear();
            MemoryNote.Text = $"Forgot all {count} entries.";
        }
    }

    /// <summary>Builds a shortcut from the keys you press in the box, and says whether it's free.</summary>
    private void OnCaptureShortcut(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return; // wait for the main key
        }

        var modifiers = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            modifiers |= HotkeyModifiers.Ctrl;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
        {
            modifiers |= HotkeyModifiers.Win;
        }

        var gesture = new HotkeyGesture(modifiers, KeyInterop.VirtualKeyFromKey(key));
        if (!HotkeyGesture.TryParse(gesture.ToString(), out var parsed, out var error))
        {
            typedShortcut = null;
            ShortcutCapture.Text = "Try another combination";
            HotkeyNote.Text = error;
            return;
        }

        typedShortcut = parsed;
        ShortcutCapture.Text = parsed.ToString();
        var conflict = HotkeyConflicts.Check(parsed);
        var free = parsed == controller.CurrentHotkey || HotkeyProbe.IsFree(parsed);
        HotkeyNote.Text = conflict.Severity == ConflictSeverity.Reserved ? $"{parsed}: {conflict.Description} It can't be used."
            : !free ? $"{parsed} is already used by Windows or another app on this PC."
            : conflict.Severity == ConflictSeverity.None ? $"{parsed}: free, with no known clash. Choose Use it."
            : $"{parsed}: {conflict.Description} You can still use it.";
    }

    private void OnUseTypedShortcut(object sender, RoutedEventArgs e)
    {
        if (typedShortcut is not { } gesture)
        {
            HotkeyNote.Text = "Click the box and press the shortcut first.";
            return;
        }

        if (HotkeyConflicts.Check(gesture).Severity == ConflictSeverity.Reserved || (gesture != controller.CurrentHotkey && !HotkeyProbe.IsFree(gesture)))
        {
            HotkeyNote.Text = $"{gesture} can't be used here. Try another.";
            return;
        }

        var result = controller.ChangeHotkey(gesture);
        BuildHotkeyOptions();
        HotkeyNote.Text = result.Succeeded
            ? $"Saved. Press {gesture} to open Saraj."
            : $"{gesture} couldn't be registered, so the previous shortcut stays. (Windows error {result.Win32Error}.)";
    }

    private void OnRetentionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loadingPrivacy || RetentionPicker.SelectedItem is not ComboBoxItem { Tag: int days })
        {
            return;
        }

        controller.UpdatePrivacySettings(new PrivacySettings { LogRetentionDays = days });
        PrivacyNote.Text = $"Saved. Logs older than {days} days are removed now and from now on.";
    }

    private void OnViewActivity(object sender, RoutedEventArgs e)
    {
        var window = new ActivityLogWindow(AppController.ClearLogs, controller.PrivacySettings.LogRetentionDays) { Owner = this };
        window.Show();
    }

    private void OnClearLogs(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(this, "Delete all of Saraj's log files, including the activity log? This can't be undone.", "Clear logs",
            MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel);
        if (answer == MessageBoxResult.OK)
        {
            var deleted = AppController.ClearLogs();
            PrivacyNote.Text = $"Deleted {deleted} log file{(deleted == 1 ? "" : "s")}.";
        }
    }

    private async void OnRunChecks(object sender, RoutedEventArgs e)
    {
        DiagnosticsReport.Visibility = Visibility.Visible;
        DiagnosticsReport.Text = "Checking…";
        DiagnosticsReport.Text = await Diagnostics.Build(controller);
    }

    private async void OnCopyReport(object sender, RoutedEventArgs e)
    {
        if (DiagnosticsReport.Visibility != Visibility.Visible || DiagnosticsReport.Text.Length < 20)
        {
            DiagnosticsReport.Visibility = Visibility.Visible;
            DiagnosticsReport.Text = await Diagnostics.Build(controller);
        }

        try
        {
            Clipboard.SetText(DiagnosticsReport.Text);
            PrivacyNote.Text = "";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            DiagnosticsReport.Text += "\n(The clipboard was busy; select the text and copy it yourself.)";
        }
    }

    private void OnShowDemo(object sender, RoutedEventArgs e) => AppController.ShowDemo();
}
