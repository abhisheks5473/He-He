using System.Diagnostics;
using Saraj.Core.Audio;
using Saraj.Core.Logging;

namespace Saraj.Platform.Audio;

/// <summary>Where the voice connection stands.</summary>
public enum VoiceState
{
    Off,
    Starting,
    Listening,
    Muted,
    Unavailable,
}

/// <summary>Saraj stopped talking because you spoke.</summary>
/// <param name="Dropped">Reply audio that was waiting and is now thrown away.</param>
/// <param name="DetectMs">From the start of your voice to the stop, as measured here. Excludes microphone and speaker hardware delay.</param>
public readonly record struct TalkOver(TimeSpan Dropped, int DetectMs);

/// <summary>
/// The voice side of a session: microphone → 16 kHz → voice and snap detectors (and, from milestone 4, the
/// provider), and the speaker for Saraj's replies. Talking over a reply stops it at once. Muting closes the
/// microphone, so the Windows microphone indicator goes off too. No audio is ever written to disk.
/// </summary>
public sealed class VoiceEngine : IAsyncDisposable
{
    private readonly VoiceDetector detector = new();
    private readonly SnapDetector snaps = new();
    private readonly Lock gate = new();
    private MicrophoneInput? microphone;
    private SpeakerOutput? speaker;
    private VoiceSettings settings;
    private int generation;

    public VoiceEngine(VoiceSettings settings)
    {
        this.settings = settings;
        detector.EndOfSpeechMs = settings.EndOfSpeechMs;
        detector.Frame += (_, f) => Level?.Invoke(this, f);
        detector.SpeechStarted += OnSpeechStarted;
        detector.SpeechEnded += (_, _) => SpeechEnded?.Invoke(this, EventArgs.Empty);
        snaps.Snap += (_, _) =>
        {
            if (this.settings.SnapToApprove)
            {
                Snap?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public VoiceState State { get; private set; } = VoiceState.Off;

    /// <summary>Why the microphone isn't available, in words for the user. Empty when it is.</summary>
    public string Problem { get; private set; } = string.Empty;

    public MicrophoneProblem ProblemKind { get; private set; }

    public string MicrophoneName => microphone?.DeviceName ?? string.Empty;

    public bool IsSpeaking => detector.Speaking;

    public bool IsPlaying => speaker?.IsPlaying ?? false;

    /// <summary>False when no speaker could be opened; replies are then text only.</summary>
    public bool HasSpeaker => speaker is not null;

    /// <summary>True when Windows echo cancellation is on for the open microphone, so Saraj can't hear its own replies.</summary>
    public bool EchoCancelled { get; private set; }

    public event EventHandler<VoiceState>? StateChanged;

    /// <summary>Every 20 ms while listening, on an audio thread.</summary>
    public event EventHandler<VoiceFrame>? Level;

    public event EventHandler? SpeechStarted;

    public event EventHandler? SpeechEnded;

    /// <summary>A reply was cut off because you spoke.</summary>
    public event EventHandler<TalkOver>? TalkedOver;

    /// <summary>A snap or clap, only when the opt-in setting is on. The caller decides whether a review is waiting.</summary>
    public event EventHandler? Snap;

    /// <summary>16 kHz mono 16-bit PCM for the provider, about every 10 ms. Nothing is raised while muted.</summary>
    public event EventHandler<byte[]>? AudioCaptured;

    /// <summary>Saraj started (true) or stopped (false) talking.</summary>
    public event EventHandler<bool>? PlayingChanged;

    /// <summary>Opens the microphone and the speaker. Safe to call again; a second call while listening does nothing.</summary>
    public async Task StartAsync()
    {
        if (State is VoiceState.Listening or VoiceState.Starting)
        {
            return;
        }

        var mine = Interlocked.Increment(ref generation);
        SetState(VoiceState.Starting);

        var access = Microphones.CheckAccess();
        if (access != MicrophoneAccess.Allowed)
        {
            ProblemKind = MicrophoneProblem.AccessDenied;
            Problem = access == MicrophoneAccess.BlockedForDesktopApps
                ? "Windows is blocking desktop apps from the microphone. Turn on \"Let desktop apps access your microphone\" in Settings, or keep typing."
                : "Microphone access is off in Windows privacy settings. Turn it on in Settings, or keep typing.";
            Log.Warn($"Microphone not started: privacy settings ({access}).");
            SetState(VoiceState.Unavailable);
            return;
        }

        var (mic, kind, detail) = await MicrophoneInput.StartAsync(settings.MicrophoneId, settings.EchoCancellation);
        if (mine != Volatile.Read(ref generation))
        {
            mic?.Dispose();
            return;
        }

        if (mic is null)
        {
            ProblemKind = kind;
            Problem = kind switch
            {
                MicrophoneProblem.NoMicrophone => "No microphone found. Plug one in, or keep typing.",
                MicrophoneProblem.AccessDenied => "Windows blocked the microphone. Check Settings → Privacy & security → Microphone, or keep typing.",
                _ => $"The microphone didn't start: {detail} You can keep typing.",
            };
            Log.Warn($"Microphone not started: {kind} {detail}");
            SetState(VoiceState.Unavailable);
            return;
        }

        if (speaker is null)
        {
            var (spk, speakerDetail) = await SpeakerOutput.StartAsync();
            if (spk is null)
            {
                Log.Warn($"Speaker not started: {speakerDetail} Replies will be text only.");
            }
            else
            {
                spk.PlayingChanged += OnPlayingChanged;
                speaker = spk;
            }
        }

        if (mine != Volatile.Read(ref generation))
        {
            // Stopped while the speaker was opening.
            mic.Dispose();
            return;
        }

        EchoCancelled = settings.EchoCancellation && (Microphones.HasEchoCancellation(settings.MicrophoneId) ?? false);
        lock (gate)
        {
            microphone = mic;
            detector.Reset();
            microphone.Samples += OnSamples;
            microphone.Stopped += OnMicrophoneStopped;
        }

        ProblemKind = MicrophoneProblem.None;
        Problem = string.Empty;
        SetState(VoiceState.Listening);
    }

    /// <summary>Opens only the speaker, for spoken replies to typed questions. Returns whether one is open.</summary>
    public async Task<bool> EnsureSpeakerAsync()
    {
        if (speaker is not null)
        {
            return true;
        }

        var (spk, detail) = await SpeakerOutput.StartAsync();
        if (spk is null)
        {
            Log.Warn($"Speaker not started: {detail} Replies will be text only.");
            return false;
        }

        if (speaker is not null)
        {
            spk.Dispose();
            return true;
        }

        spk.PlayingChanged += OnPlayingChanged;
        speaker = spk;
        return true;
    }

    /// <summary>Closes the microphone (the Windows indicator goes off) but keeps the session; replies still play.</summary>
    public void Mute()
    {
        if (State != VoiceState.Listening)
        {
            return;
        }

        CloseMicrophone();
        Log.Info("Microphone muted.");
        SetState(VoiceState.Muted);
    }

    public Task UnmuteAsync() => State == VoiceState.Muted ? StartAsync() : Task.CompletedTask;

    /// <summary>Ends the voice connection: microphone and speaker off, anything waiting to play dropped.</summary>
    public void Stop()
    {
        Interlocked.Increment(ref generation);
        CloseMicrophone();
        speaker?.Interrupt();
        if (speaker is not null)
        {
            speaker.PlayingChanged -= OnPlayingChanged;
            speaker.Dispose();
            speaker = null;
        }

        SetState(VoiceState.Off);
    }

    /// <summary>Applies changed settings; a different microphone or echo setting reopens the microphone.</summary>
    public async Task UpdateSettingsAsync(VoiceSettings updated)
    {
        var reopen = updated.MicrophoneId != settings.MicrophoneId || updated.EchoCancellation != settings.EchoCancellation;
        settings = updated;
        detector.EndOfSpeechMs = updated.EndOfSpeechMs;
        if (reopen && State == VoiceState.Listening)
        {
            CloseMicrophone();
            SetState(VoiceState.Off);
            await StartAsync();
        }
    }

    /// <summary>Queues reply audio (16-bit mono PCM). Ignored when no speaker is open.</summary>
    public void Play(ReadOnlySpan<byte> pcm16, int sampleRate) => speaker?.Enqueue(pcm16, sampleRate);

    public void Play(ReadOnlySpan<float> mono, int sampleRate) => speaker?.Enqueue(mono, sampleRate);

    /// <summary>Stops the reply now, for Stop and Esc Esc as well as talk-over.</summary>
    public TimeSpan InterruptPlayback() => speaker?.Interrupt() ?? TimeSpan.Zero;

    public ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }

    private void OnSamples(object? sender, float[] samples)
    {
        detector.Process(samples);
        snaps.Process(samples);
        AudioCaptured?.Invoke(this, Pcm.ToPcm16(samples));
    }

    private void OnSpeechStarted(object? sender, int voicedMs)
    {
        var started = Stopwatch.GetTimestamp();
        if (speaker is { IsPlaying: true } playing)
        {
            var dropped = playing.Interrupt();
            var handled = (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var talkOver = new TalkOver(dropped, voicedMs + handled);
            Log.Info($"Talk-over: reply stopped {talkOver.DetectMs} ms after you started speaking; {dropped.TotalMilliseconds:F0} ms of audio dropped.");
            TalkedOver?.Invoke(this, talkOver);
        }

        SpeechStarted?.Invoke(this, EventArgs.Empty);
    }

    private void OnPlayingChanged(object? sender, bool playing)
    {
        detector.PlaybackActive = playing;
        PlayingChanged?.Invoke(this, playing);
    }

    private void OnMicrophoneStopped(object? sender, string reason)
    {
        CloseMicrophone();
        ProblemKind = MicrophoneProblem.Failed;
        Problem = "The microphone stopped (it may have been unplugged). Click the mic to try again, or keep typing.";
        SetState(VoiceState.Unavailable);
    }

    private void CloseMicrophone()
    {
        MicrophoneInput? closing;
        lock (gate)
        {
            closing = microphone;
            microphone = null;
        }

        if (closing is not null)
        {
            closing.Samples -= OnSamples;
            closing.Stopped -= OnMicrophoneStopped;
            closing.Dispose();
        }

        detector.Reset();
    }

    private void SetState(VoiceState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        StateChanged?.Invoke(this, state);
    }
}
