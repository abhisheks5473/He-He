using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Saraj.App.Agent;
using Saraj.Core.Layout;
using Saraj.Core.Logging;
using Saraj.Core.Settings;
using Saraj.Platform.Audio;
using Saraj.Platform.Display;
using Saraj.Platform.Windowing;
using InputMode = Saraj.Core.Settings.InputMode;

namespace Saraj.App.Panel;

/// <summary>
/// The floating panel: opens at the top of the display under the pointer, in the slot the user chose
/// (top-left, top-center or top-right), and snaps to the nearest slot after a drag. In voice mode it listens
/// while it is open: the mic starts voice, the waveform ends it, and mute closes the microphone. Typing works
/// in both modes, and with no microphone at all.
/// </summary>
public partial class PanelWindow : Window
{
    private readonly SarajSettings settings;
    private readonly Action saveSettings;
    private readonly VoiceEngine voice;
    private readonly ConversationController conversation;
    private readonly Action openSettings;
    private IntPtr hwnd;
    private bool allowClose;
    private bool locked;

    internal PanelWindow(SarajSettings settings, Action saveSettings, VoiceEngine voice, ConversationController conversation, Action openSettings, UsageCoordinator usage)
    {
        this.settings = settings;
        this.saveSettings = saveSettings;
        this.voice = voice;
        this.conversation = conversation;
        this.openSettings = openSettings;
        InitializeComponent();

        conversation.Updated += (_, view) => Dispatcher.BeginInvoke(() => ShowConversation(view));
        usage.MeterChanged += (_, meter) => Dispatcher.BeginInvoke(() => ShowMeter(meter));
        if (Saraj.Core.DevFlags.PreviewReviewCard)
        {
            Log.Warn($"{Saraj.Core.DevFlags.PreviewReviewVariable}=1: showing a sample review card, budget question and meter.");
            Loaded += (_, _) =>
            {
                ShowConversation(new ConversationView(
                    "Waiting for your approval.", "Reply to Sam that I'll be there at six", null,
                    Review: new Saraj.Core.Safety.ReviewRequest("Click \"Send\" in outlook (\"Re: Plans for Friday\")", "This sends, posts, buys or pays.", "commit-control"),
                    Acting: true,
                    Budget: new Saraj.Core.Usage.BudgetCheck(Saraj.Core.Usage.BudgetStep.AskHalf, "You've used 52% of today's budget ($2.60 of $5.00), about 2 hours left at your recent rate. Saraj has paused. Keep going?")));
                ShowMeter(new MeterView(TimeSpan.FromSeconds(245), 0.21m, 0.05m, null));
            };
        }

        voice.Level += (_, frame) => Wave.Push(frame);
        voice.StateChanged += (_, _) => Dispatcher.BeginInvoke(ShowVoiceState);
        voice.SpeechStarted += (_, _) => Dispatcher.BeginInvoke(() => ShowStatus("Hearing you…"));
        voice.TalkedOver += (_, t) => Dispatcher.BeginInvoke(() => ShowStatus($"Stopped talking {t.DetectMs} ms after you started."));
        IsVisibleChanged += (_, _) => OnVisibilityChanged();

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
        // A waiting review takes Enter and Esc first.
        if (conversation.ReviewPending && Keyboard.Modifiers == ModifierKeys.None && e.Key is Key.Enter or Key.Escape)
        {
            if (e.Key == Key.Enter)
            {
                conversation.ApproveReview("with Enter");
            }
            else
            {
                conversation.DeclineReview("with Esc");
            }

            e.Handled = true;
            return;
        }

        // Paused after you took over: Enter in an empty box carries on (a typed message is sent and carries on too).
        if (conversation.IsPaused && e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && string.IsNullOrWhiteSpace(Input.Text))
        {
            conversation.ContinueActions();
            e.Handled = true;
            return;
        }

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
            var text = Input.Text;
            Input.Clear();
            Send(text);
            if (conversation.IsPaused)
            {
                conversation.ContinueActions();
            }

            e.Handled = true;
        }
    }

    private void OnStopClick(object sender, RoutedEventArgs e) => conversation.StopActions("you pressed Stop");

    private void OnContinueClick(object sender, RoutedEventArgs e) => conversation.ContinueActions();

    private void OnApproveClick(object sender, RoutedEventArgs e) => conversation.ApproveReview("with the Approve button");

    private void OnDeclineClick(object sender, RoutedEventArgs e) => conversation.DeclineReview("with the Cancel button");

    private async void OnKeepGoingClick(object sender, RoutedEventArgs e) => await conversation.AnswerBudgetAsync(keepGoing: true);

    private async void OnStopForNowClick(object sender, RoutedEventArgs e) => await conversation.AnswerBudgetAsync(keepGoing: false);

    private void ShowMeter(MeterView? meter)
    {
        MeterText.Text = meter?.Text ?? "";
        MeterText.Visibility = meter is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The budget question, while one waits for your answer.</summary>
    private void ShowBudget(ConversationView view)
    {
        if (view.Budget is { } question)
        {
            var wasHidden = BudgetCard.Visibility != Visibility.Visible;
            BudgetText.Text = question.Message;
            BudgetCard.Visibility = Visibility.Visible;
            if (wasHidden && IsVisible)
            {
                Activate();
                KeepGoingButton.Focus();
            }
        }
        else
        {
            BudgetCard.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>Stop while Saraj acts, Continue after you took over, and the review card while one waits.</summary>
    private void ShowActing(ConversationView view)
    {
        var paused = view.Paused != Saraj.Core.Safety.PauseReason.None;
        ActionBar.Visibility = view.Acting || paused || view.Review is not null ? Visibility.Visible : Visibility.Collapsed;
        ContinueButton.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        if (view.Review is { } review)
        {
            var wasHidden = ReviewCard.Visibility != Visibility.Visible || ReviewSummary.Text != review.Summary;
            ReviewSummary.Text = review.Summary;
            ReviewReason.Text = review.Reason;
            ReviewCheck.Text = review.Check ?? "";
            ReviewCheck.Visibility = review.Check is null ? Visibility.Collapsed : Visibility.Visible;
            ReviewHint.Text = review.NeedsClick ? "Approve needs a click or Enter here. You can say no." : "You can also say yes or no.";
            ReviewCard.Visibility = Visibility.Visible;
            if (wasHidden)
            {
                // Bring the card forward so Enter and Esc reach it. Windows may keep focus where it is; the buttons
                // and "yes" or "no" work either way.
                Activate();
                ApproveButton.Focus();
            }
        }
        else
        {
            ReviewCard.Visibility = Visibility.Collapsed;
        }
    }

    private void OnInputTextChanged(object sender, TextChangedEventArgs e) =>
        Placeholder.Visibility = Input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

    private void OnTalkClick(object sender, RoutedEventArgs e)
    {
        if (settings.InputMode == InputMode.Typing)
        {
            ToggleInputMode();
        }
    }

    private void OnWaveClick(object sender, RoutedEventArgs e)
    {
        if (settings.InputMode == InputMode.Voice)
        {
            ToggleInputMode();
        }
    }

    private void OnMuteClick(object sender, RoutedEventArgs e)
    {
        switch (voice.State)
        {
            case VoiceState.Listening:
                voice.Mute();
                break;
            case VoiceState.Muted:
            case VoiceState.Unavailable:
                StartListening();
                break;
        }
    }

    private void OnHideClick(object sender, RoutedEventArgs e) => Hide();

    /// <summary>Screen lock closes the microphone; unlocking opens it again if the panel is still in voice mode.</summary>
    public void SetLocked(bool isLocked)
    {
        locked = isLocked;
        UpdateListening();
    }

    private void ToggleInputMode()
    {
        settings.InputMode = settings.InputMode == InputMode.Typing ? InputMode.Voice : InputMode.Typing;
        saveSettings();
        ApplyInputMode();
    }

    private void ApplyInputMode()
    {
        var voiceMode = settings.InputMode == InputMode.Voice;
        TalkButton.Visibility = voiceMode ? Visibility.Collapsed : Visibility.Visible;
        WaveButton.Visibility = voiceMode ? Visibility.Visible : Visibility.Collapsed;
        MuteButton.Visibility = voiceMode ? Visibility.Visible : Visibility.Collapsed;
        if (!voiceMode)
        {
            HideStatus();
        }

        // Keep keyboard focus somewhere visible after the button that had it disappears.
        if (TalkButton.IsKeyboardFocused || WaveButton.IsKeyboardFocused)
        {
            (voiceMode ? WaveButton : TalkButton).Focus();
        }

        UpdateListening();
    }

    /// <summary>True while the panel is open, in voice mode, and the screen is unlocked: the only time it listens.</summary>
    public bool WantsVoice => IsVisible && settings.InputMode == InputMode.Voice && !locked;

    private void UpdateListening()
    {
        var shouldListen = WantsVoice;
        if (shouldListen && voice.State == VoiceState.Off)
        {
            StartListening();
        }
        else if (!shouldListen && voice.State != VoiceState.Off)
        {
            voice.Stop();
        }
    }

    private async void StartListening()
    {
        try
        {
            await voice.StartAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error("Voice didn't start.", ex);
            ShowStatus("Voice didn't start. You can keep typing; the log has details.");
        }
    }

    private void ShowVoiceState()
    {
        var state = voice.State;
        Wave.Muted = state != VoiceState.Listening;
        MuteSlash.Visibility = state is VoiceState.Muted or VoiceState.Unavailable ? Visibility.Visible : Visibility.Collapsed;
        var muteLabel = state == VoiceState.Listening ? "Mute the microphone" : "Turn the microphone on";
        MuteButton.ToolTip = muteLabel;
        AutomationProperties.SetName(MuteButton, muteLabel);

        if (settings.InputMode != InputMode.Voice)
        {
            return;
        }

        switch (state)
        {
            case VoiceState.Starting:
                ShowStatus("Starting the microphone…");
                break;
            case VoiceState.Listening:
                ShowStatus($"Listening ({voice.MicrophoneName}). Speak or type. Click the waveform or press Ctrl+D to end voice.");
                break;
            case VoiceState.Muted:
                ShowStatus("Muted: the microphone is off. Click the mic to turn it on. Typing still works.");
                break;
            case VoiceState.Unavailable when voice.ProblemKind == MicrophoneProblem.AccessDenied:
                ShowStatus(voice.Problem, "Open microphone settings", Microphones.PrivacySettingsUri);
                break;
            case VoiceState.Unavailable:
                ShowStatus(voice.Problem);
                break;
            case VoiceState.Off:
                Wave.Clear();
                break;
        }
    }

    private void OnVisibilityChanged()
    {
        UpdateListening();
        if (!IsVisible)
        {
            _ = conversation.PanelHiddenAsync();
        }
    }

    private async void Send(string text)
    {
        try
        {
            await conversation.SendTextAsync(text);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException or System.Net.Http.HttpRequestException or System.IO.IOException)
        {
            Log.Error("Sending the question failed.", ex);
            ShowStatus("That didn't go through. The log has details.");
        }
    }

    /// <summary>The connection status, then the last thing you said and Saraj's reply.</summary>
    private void ShowConversation(ConversationView view)
    {
        ShowActing(view);
        ShowBudget(view);
        if (view.NeedsSettings)
        {
            ShowStatus(view.Status, "Open Settings", onLink: openSettings);
        }
        else if (!string.IsNullOrEmpty(view.Status))
        {
            ShowStatus(view.Status);
        }

        Reply.Inlines.Clear();
        if (view.You is { Length: > 0 } you)
        {
            Reply.Inlines.Add(new Run("You  ") { Foreground = (Brush)FindResource("Saraj.TextDimBrush") });
            Reply.Inlines.Add(new Run(you));
        }

        if (view.Saraj is { Length: > 0 } saraj)
        {
            if (Reply.Inlines.Count > 0)
            {
                Reply.Inlines.Add(new LineBreak());
            }

            Reply.Inlines.Add(new Run("Saraj  ") { Foreground = (Brush)FindResource("Saraj.SaffronBrush") });
            Reply.Inlines.Add(new Run(saraj));
        }

        Reply.Visibility = Reply.Inlines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowStatus(string text, string? linkText = null, string? link = null, Action? onLink = null)
    {
        Status.Inlines.Clear();
        Status.Inlines.Add(new Run(text));
        if (linkText is not null && (link is not null || onLink is not null))
        {
            var hyperlink = new Hyperlink(new Run(linkText)) { Foreground = (Brush)FindResource("Saraj.SaffronBrush") };
            hyperlink.Click += (_, _) =>
            {
                if (onLink is not null)
                {
                    onLink();
                }
                else
                {
                    OpenLink(link!);
                }
            };
            Status.Inlines.Add(new Run(" "));
            Status.Inlines.Add(hyperlink);
        }

        Status.Visibility = Visibility.Visible;
    }

    private static void OpenLink(string link)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(link) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Error($"Couldn't open {link}.", ex);
        }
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
