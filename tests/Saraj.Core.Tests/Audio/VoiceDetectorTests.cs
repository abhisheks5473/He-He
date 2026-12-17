using Saraj.Core.Audio;

namespace Saraj.Core.Tests.Audio;

public class VoiceDetectorTests
{
    private const int Rate = VoiceDetector.SampleRate;

    private sealed class Recorder
    {
        public Recorder(VoiceDetector detector)
        {
            detector.Frame += (_, _) => Ms += VoiceDetector.FrameMs;
            detector.SpeechStarted += (_, ago) => Starts.Add(Ms - ago);
            detector.SpeechEnded += (_, _) => Ends.Add(Ms);
        }

        public int Ms { get; private set; }

        /// <summary>When the first voiced frame of each detected speech began, in ms from the start.</summary>
        public List<int> Starts { get; } = [];

        public List<int> Ends { get; } = [];
    }

    private static (VoiceDetector Detector, Recorder Recorder) Run(float[] audio, int endOfSpeechMs = 700, bool playback = false)
    {
        var detector = new VoiceDetector { EndOfSpeechMs = endOfSpeechMs, PlaybackActive = playback };
        var recorder = new Recorder(detector);
        detector.Process(audio);
        return (detector, recorder);
    }

    /// <summary>Quiet room noise with the given audio laid over it starting at <paramref name="atMs"/>.</summary>
    private static float[] Room(int totalMs, int atMs, float[] sound) =>
        Signals.Mix(Signals.Noise(Rate, totalMs, -60), Signals.Concat(Signals.Silence(Rate, atMs), sound));

    [Fact]
    public void Room_noise_alone_is_not_speech()
    {
        var (_, rec) = Run(Signals.Noise(Rate, 3000, -60));

        Assert.Empty(rec.Starts);
    }

    [Fact]
    public void Speech_is_detected_within_100_ms_and_ends_after_the_pause()
    {
        var audio = Room(3000, 1000, Signals.Voice(Rate, 1000, -25));

        var (detector, rec) = Run(audio, endOfSpeechMs: 700);

        var start = Assert.Single(rec.Starts);
        Assert.InRange(start, 980, 1040);
        var end = Assert.Single(rec.Ends);
        Assert.InRange(end, 2000 + 700 - 40, 2000 + 700 + 40);
        Assert.False(detector.Speaking);
    }

    [Fact]
    public void Quiet_speech_far_above_the_noise_floor_still_counts()
    {
        var (_, rec) = Run(Room(2000, 500, Signals.Voice(Rate, 800, -45)));

        Assert.Single(rec.Starts);
    }

    [Fact]
    public void Broadband_noise_bursts_are_not_speech()
    {
        // A loud hiss (a fan, wind, a rustle) has most of its energy outside the speech band.
        var (_, rec) = Run(Room(2000, 500, Signals.Noise(Rate, 400, -20, seed: 5)));

        Assert.Empty(rec.Starts);
    }

    [Fact]
    public void Mains_hum_is_not_speech()
    {
        var (_, rec) = Run(Room(2000, 300, Signals.Tone(Rate, 50, 1500, -20)));

        Assert.Empty(rec.Starts);
    }

    [Fact]
    public void Clicks_and_blips_are_not_speech()
    {
        // A key click: a loud, bright 15 ms tick. A blip: 30 ms of voice-like sound, under the 60 ms onset.
        var click = Signals.Snap(Rate, -15);
        Assert.Empty(Run(Room(1500, 500, click[..(Rate * 15 / 1000)])).Recorder.Starts);
        Assert.Empty(Run(Room(1500, 500, Signals.Voice(Rate, 30, -20))).Recorder.Starts);
    }

    [Fact]
    public void Fast_typing_is_not_speech()
    {
        // Ten key clicks a second for two seconds.
        var typing = Signals.Concat([.. Enumerable.Range(0, 20).Select(i =>
            Signals.Concat(Signals.Snap(Rate, -20, seed: i)[..(Rate * 15 / 1000)], Signals.Silence(Rate, 85)))]);

        Assert.Empty(Run(Room(3000, 500, typing)).Recorder.Starts);
    }

    [Fact]
    public void While_Saraj_talks_a_quiet_echo_is_ignored_but_you_talking_over_it_counts()
    {
        // Room noise at -60: the bar is -48 normally and -38 while Saraj is talking.
        var echo = Room(2000, 500, Signals.Voice(Rate, 800, -44));
        var you = Room(2000, 500, Signals.Voice(Rate, 800, -25));

        Assert.Single(Run(echo, playback: false).Recorder.Starts);
        Assert.Empty(Run(echo, playback: true).Recorder.Starts);
        Assert.Single(Run(you, playback: true).Recorder.Starts);
    }

    [Fact]
    public void A_pause_shorter_than_the_end_of_speech_setting_keeps_one_utterance()
    {
        var audio = Room(4000, 500, Signals.Concat(
            Signals.Voice(Rate, 700, -25), Signals.Silence(Rate, 400), Signals.Voice(Rate, 700, -25)));

        var (_, rec) = Run(audio, endOfSpeechMs: 600);

        Assert.Single(rec.Starts);
        Assert.Single(rec.Ends);
    }

    [Fact]
    public void Noise_floor_follows_a_steady_background()
    {
        var (detector, _) = Run(Signals.Noise(Rate, 2000, -50));

        Assert.InRange(detector.NoiseFloorDb, -56, -48);
    }

    [Fact]
    public void Odd_chunk_sizes_give_the_same_frames()
    {
        var audio = Room(1500, 300, Signals.Voice(Rate, 600, -25));
        var whole = new List<VoiceFrame>();
        var a = new VoiceDetector();
        a.Frame += (_, f) => whole.Add(f);
        a.Process(audio);

        var chunked = new List<VoiceFrame>();
        var b = new VoiceDetector();
        b.Frame += (_, f) => chunked.Add(f);
        for (var i = 0; i < audio.Length; i += 77)
        {
            b.Process(audio.AsSpan(i, Math.Min(77, audio.Length - i)));
        }

        Assert.Equal(whole, chunked);
    }
}
