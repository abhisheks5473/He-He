using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Saraj.Core.Audio;
using Saraj.Core.Logging;
using Saraj.Platform.Audio;

namespace Saraj.App.SettingsUi;

/// <summary>The Voice section: microphone, pause length, echo cancellation, snap, and live tests.</summary>
internal sealed partial class SettingsWindow
{
    private static readonly (int Ms, string Label)[] PauseChoices =
    [
        (400, "Short: 0.4 s (quick replies)"),
        (700, "Normal: 0.7 s (default)"),
        (1000, "Relaxed: 1 s"),
        (1500, "Long: 1.5 s (for slow, thoughtful speech)"),
    ];

    private bool micTestRunning;
    private bool talkOverTestRunning;
    private DateTime lastLevelText;

    private VoiceEngine Voice => controller.Voice;

    private async void OnLoadedVoice(object sender, RoutedEventArgs e)
    {
        var voice = controller.VoiceSettings;

        foreach (var (ms, label) in PauseChoices)
        {
            PausePicker.Items.Add(new ComboBoxItem { Content = label, Tag = ms });
        }

        if (!PauseChoices.Any(c => c.Ms == voice.EndOfSpeechMs))
        {
            PausePicker.Items.Add(new ComboBoxItem { Content = $"Custom: {voice.EndOfSpeechMs / 1000.0:0.0#} s", Tag = voice.EndOfSpeechMs });
        }

        PausePicker.SelectedItem = PausePicker.Items.OfType<ComboBoxItem>().First(i => (int)i.Tag == voice.EndOfSpeechMs);
        EchoBox.IsChecked = voice.EchoCancellation;
        SnapBox.IsChecked = voice.SnapToApprove;
        foreach (var (style, label) in new[] { (ReplyStyle.Spoken, "Spoken (default)"), (ReplyStyle.SpokenAndText, "Spoken, and shown as floating text"), (ReplyStyle.TextOnly, "Floating text only (no voice)") })
        {
            RepliesPicker.Items.Add(new ComboBoxItem { Content = label, Tag = style });
        }

        RepliesPicker.SelectedItem = RepliesPicker.Items.OfType<ComboBoxItem>().First(i => (ReplyStyle)i.Tag == voice.Replies);

        Voice.Level += OnTestLevel;
        Voice.StateChanged += OnVoiceStateChanged;
        Voice.TalkedOver += OnTalkedOver;
        Voice.PlayingChanged += OnPlayingChanged;
        Voice.Snap += OnSnap;
        ShowPrivacy();

        MicPicker.Items.Add(new ComboBoxItem { Content = "Windows default microphone", Tag = null });
        try
        {
            foreach (var mic in await Microphones.ListAsync())
            {
                MicPicker.Items.Add(new ComboBoxItem { Content = mic.IsDefault ? $"{mic.Name} (current default)" : mic.Name, Tag = mic.Id });
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Log.Warn($"Couldn't list microphones: {ex.Message}");
        }

        var chosen = MicPicker.Items.OfType<ComboBoxItem>().FirstOrDefault(i => string.Equals(i.Tag as string, voice.MicrophoneId, StringComparison.OrdinalIgnoreCase));
        if (chosen is null && voice.MicrophoneId is not null)
        {
            chosen = new ComboBoxItem { Content = "Saved microphone (not connected)", Tag = voice.MicrophoneId };
            MicPicker.Items.Add(chosen);
        }

        MicPicker.SelectedItem = chosen ?? MicPicker.Items[0];
        if (MicPicker.Items.Count == 1)
        {
            VoiceNote.Text = "No microphone found. Typing works without one.";
        }
    }

    private void OnClosedVoice(object? sender, EventArgs e)
    {
        Voice.Level -= OnTestLevel;
        Voice.StateChanged -= OnVoiceStateChanged;
        Voice.TalkedOver -= OnTalkedOver;
        Voice.PlayingChanged -= OnPlayingChanged;
        Voice.Snap -= OnSnap;
        if (talkOverTestRunning)
        {
            Voice.InterruptPlayback();
        }

        if (micTestRunning || talkOverTestRunning)
        {
            controller.ReleaseVoiceTest();
        }
    }

    private void OnMicChanged(object sender, SelectionChangedEventArgs e)
    {
        var id = (MicPicker.SelectedItem as ComboBoxItem)?.Tag as string;
        EchoNote.Text = Microphones.HasEchoCancellation(id) switch
        {
            true => "This microphone reports Windows echo cancellation.",
            false => "This microphone doesn't report echo cancellation. Use headphones if Saraj hears itself; it already raises the talk-over bar while it speaks.",
            null => "Windows didn't say whether this microphone has echo cancellation.",
        };
    }

    private async void OnSaveVoice(object sender, RoutedEventArgs e)
    {
        var updated = new VoiceSettings
        {
            MicrophoneId = (MicPicker.SelectedItem as ComboBoxItem)?.Tag as string,
            EndOfSpeechMs = (int)((ComboBoxItem)PausePicker.SelectedItem).Tag,
            EchoCancellation = EchoBox.IsChecked == true,
            SnapToApprove = SnapBox.IsChecked == true,
            Replies = RepliesPicker.SelectedItem is ComboBoxItem { Tag: ReplyStyle replies } ? replies : ReplyStyle.Spoken,
        };

        try
        {
            await controller.UpdateVoiceSettingsAsync(updated);
            VoiceNote.Text = "Saved.";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            Log.Error("Voice settings saved, but the microphone didn't restart.", ex);
            VoiceNote.Text = "Saved, but the microphone didn't restart. The log has details.";
        }
    }

    private async void OnMicTest(object sender, RoutedEventArgs e)
    {
        if (micTestRunning)
        {
            micTestRunning = false;
            MicTestButton.Content = "Test microphone";
            if (!talkOverTestRunning)
            {
                controller.ReleaseVoiceTest();
            }

            return;
        }

        micTestRunning = true;
        MicTestButton.Content = "Stop test";
        VoiceNote.Text = SnapBox.IsChecked == true && controller.VoiceSettings.SnapToApprove
            ? "Speak to see the level. Snap your fingers to check the snap detector."
            : "Speak to see the level. Bars turn mint when Saraj hears speech.";
        await StartVoiceForTestAsync();
    }

    private async void OnTalkOverTest(object sender, RoutedEventArgs e)
    {
        if (talkOverTestRunning)
        {
            return;
        }

        await StartVoiceForTestAsync();
        if (Voice.State != VoiceState.Listening)
        {
            return;
        }

        if (!Voice.HasSpeaker)
        {
            VoiceNote.Text = "No speaker is available, so there is nothing to talk over.";
            return;
        }

        talkOverTestRunning = true;
        TalkOverButton.IsEnabled = false;
        VoiceNote.Text = "Playing a quiet chime. Start talking and it should stop at once.";
        Voice.Play(Tones.Chime(24000, 8), 24000);
    }

    private async Task StartVoiceForTestAsync()
    {
        try
        {
            await Voice.StartAsync();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Error("Voice test didn't start.", ex);
        }

        ShowVoiceProblem();
    }

    private void OnTestLevel(object? sender, VoiceFrame frame)
    {
        TestWave.Push(frame);
        var now = DateTime.UtcNow;
        if (now - lastLevelText > TimeSpan.FromMilliseconds(150))
        {
            lastLevelText = now;
            Dispatcher.BeginInvoke(() => LevelText.Text = frame.Speaking ? $"{frame.LevelDb:F0} dB · speech" : $"{frame.LevelDb:F0} dB");
        }
    }

    private void OnVoiceStateChanged(object? sender, VoiceState state) => Dispatcher.BeginInvoke(() =>
    {
        TestWave.Muted = state != VoiceState.Listening;
        if (state != VoiceState.Listening)
        {
            LevelText.Text = state == VoiceState.Muted ? "Muted" : "Microphone off";
        }

        if (state is VoiceState.Off or VoiceState.Unavailable)
        {
            micTestRunning = false;
            MicTestButton.Content = "Test microphone";
        }

        ShowVoiceProblem();
    });

    private void OnTalkedOver(object? sender, TalkOver talkOver) => Dispatcher.BeginInvoke(() =>
    {
        if (talkOverTestRunning)
        {
            VoiceNote.Text = $"Stopped {talkOver.DetectMs} ms after you started speaking, as measured inside Saraj. Your microphone and speakers add their own delay on top.";
        }
    });

    private void OnPlayingChanged(object? sender, bool playing)
    {
        if (playing)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (!talkOverTestRunning)
            {
                return;
            }

            talkOverTestRunning = false;
            TalkOverButton.IsEnabled = true;
            if (VoiceNote.Text.StartsWith("Playing", StringComparison.Ordinal))
            {
                VoiceNote.Text = "The chime finished without hearing you. Try again and speak over it.";
            }

            if (!micTestRunning)
            {
                controller.ReleaseVoiceTest();
            }
        });
    }

    private void OnSnap(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => VoiceNote.Text = $"Snap heard at {DateTime.Now:HH:mm:ss}.");

    private void ShowVoiceProblem()
    {
        if (Voice.State == VoiceState.Unavailable)
        {
            VoiceNote.Text = Voice.Problem;
        }

        ShowPrivacy();
    }

    private void ShowPrivacy()
    {
        var access = Microphones.CheckAccess();
        MicPrivacyNote.Inlines.Clear();
        if (access == MicrophoneAccess.Allowed)
        {
            MicPrivacyNote.Visibility = Visibility.Collapsed;
            return;
        }

        MicPrivacyNote.Inlines.Add(new Run(access == MicrophoneAccess.BlockedForDesktopApps
            ? "Windows is blocking desktop apps from the microphone. "
            : "Microphone access is off in Windows. "));
        var link = new Hyperlink(new Run("Open microphone settings")) { Foreground = (System.Windows.Media.Brush)FindResource("Saraj.SaffronBrush") };
        link.Click += (_, _) =>
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Microphones.PrivacySettingsUri) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Log.Error("Couldn't open microphone settings.", ex);
            }
        };
        MicPrivacyNote.Inlines.Add(link);
        MicPrivacyNote.Visibility = Visibility.Visible;
    }
}
