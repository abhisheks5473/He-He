using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Saraj.Core.Layout;
using Saraj.Core.Logging;
using Saraj.Core.Settings;
using Saraj.Platform.Display;
using Saraj.Platform.Windowing;
using InputMode = Saraj.Core.Settings.InputMode;

namespace Saraj.App.Panel;

/// <summary>
/// The floating panel: opens at the top of the display under the pointer, in the slot the user chose
/// (top-left, top-center or top-right), and snaps to the nearest slot after a drag.
/// </summary>
public partial class PanelWindow : Window
{
    private const string KeyboardGlyph = "";
    private const string MicrophoneGlyph = "";

    private readonly SarajSettings settings;
    private readonly Action saveSettings;
    private IntPtr hwnd;
    private bool allowClose;

    public PanelWindow(SarajSettings settings, Action saveSettings)
    {
        this.settings = settings;
        this.saveSettings = saveSettings;
        InitializeComponent();

        PreviewKeyDown += OnPreviewKeyDown;
        Shell.MouseEnter += (_, _) => UpdateHideButton();
        Shell.MouseLeave += (_, _) => UpdateHideButton();
        HideButton.GotKeyboardFocus += (_, _) => UpdateHideButton();
        HideButton.LostKeyboardFocus += (_, _) => UpdateHideButton();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(PlaceOnCurrentDisplay, DispatcherPriority.Loaded);

        ApplyInputMode();
    }

    public void SetHotkeyText(string? hotkey) =>
        HideButton.ToolTip = hotkey is null ? "Minimize" : $"Minimize ({hotkey})";

    public void Toggle()
    {
        if (IsVisible)
        {
            Hide();
        }
        else
        {
            ShowPanel();
        }
    }

    public void ShowPanel()
    {
        var display = Displays.UnderCursor();
        if (!IsVisible)
        {
            Show();
        }

        PlaceOn(display);

        // Moving to a display with a different scale resizes the window; place it again once that settles.
        Dispatcher.BeginInvoke(() => PlaceOn(display), DispatcherPriority.Loaded);

        Activate();
        WindowTools.BringToFront(hwnd);
        Input.Focus();
        Keyboard.Focus(Input);
    }

    public void CloseForShutdown()
    {
        allowClose = true;
        Close();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        hwnd = new WindowInteropHelper(this).Handle;
        CaptureGuard.Apply(hwnd, "panel");
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 or the taskbar's Close just hide the panel; Saraj keeps running in the tray.
        if (!allowClose)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    private void PlaceOnCurrentDisplay()
    {
        if (IsVisible && hwnd != IntPtr.Zero)
        {
            PlaceOn(Displays.FromWindow(hwnd));
        }
    }

    private void PlaceOn(DisplayInfo display)
    {
        var bounds = WindowTools.GetBounds(hwnd);
        var (x, y) = PanelSnap.PositionFor(settings.PanelSlot, display.WorkArea, bounds.Width, bounds.Height, margin: 0);
        WindowTools.MoveTo(hwnd, x, y);
    }

    private void OnShellMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && (IsInside<TextBoxBase>(source) || IsInside<ButtonBase>(source)))
        {
            return;
        }

        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            return;
        }

        var bounds = WindowTools.GetBounds(hwnd);
        var display = Displays.FromWindow(hwnd);
        settings.PanelSlot = PanelSnap.NearestSlot(display.WorkArea, bounds.CenterX);
        saveSettings();
        PlaceOn(display);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
        {
            ToggleInputMode();
            e.Handled = true;
        }
    }

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(Input.Text))
        {
            ShowStatus("Saraj can't act on requests yet. The model connection arrives in milestone 4.");
            e.Handled = true;
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e) =>
        Placeholder.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnModeClick(object sender, RoutedEventArgs e) => ToggleInputMode();

    private void OnHideClick(object sender, RoutedEventArgs e) => Hide();

    private void ToggleInputMode()
    {
        settings.InputMode = settings.InputMode == InputMode.Typing ? InputMode.Voice : InputMode.Typing;
        saveSettings();
        ApplyInputMode();
    }

    private void ApplyInputMode()
    {
        if (settings.InputMode == InputMode.Voice)
        {
            ModeGlyph.Text = MicrophoneGlyph;
            ModeGlyph.Foreground = (Brush)FindResource("Saraj.MintBrush");
            ShowStatus("Voice mode. Listening arrives in milestone 3; typing works now. Ctrl+D switches back.");
        }
        else
        {
            ModeGlyph.Text = KeyboardGlyph;
            ModeGlyph.Foreground = (Brush)FindResource("Saraj.TextBrush");
            HideStatus();
        }
    }

    private void ShowStatus(string text)
    {
        Status.Text = text;
        Status.Visibility = Visibility.Visible;
    }

    private void HideStatus() => Status.Visibility = Visibility.Collapsed;

    private void UpdateHideButton() =>
        HideButton.Opacity = Shell.IsMouseOver || HideButton.IsKeyboardFocused ? 1 : 0;

    private static bool IsInside<T>(DependencyObject element)
        where T : DependencyObject
    {
        for (var current = element; current is not null; current = ParentOf(current))
        {
            if (current is T)
            {
                return true;
            }
        }

        return false;

        static DependencyObject? ParentOf(DependencyObject child) =>
            child is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(child)
                : LogicalTreeHelper.GetParent(child);
    }
}
