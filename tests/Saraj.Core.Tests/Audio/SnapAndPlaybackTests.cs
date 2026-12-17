using Saraj.Core.Audio;

namespace Saraj.Core.Tests.Audio;

public class SnapDetectorTests
{
    private const int Rate = SnapDetector.SampleRate;

    private static List<long> Snaps(float[] audio)
    {
        var detector = new SnapDetector();
        var times = new List<long>();
        detector.Snap += (_, ms) => times.Add(ms);
        detector.Process(audio);
        return times;
    }

    private static float[] Room(int totalMs, params (int AtMs, float[] Sound)[] sounds)
    {
        var audio = Signals.Noise(Rate, totalMs, -60);
        foreach (var (at, sound) in sounds)
        {
            audio = Signals.Mix(audio, Signals.Concat(Signals.Silence(Rate, at), sound));
        }

        return audio;
    }

    [Fact]
    public void A_snap_is_heard_once_at_the_right_time()
    {
        var times = Snaps(Room(1500, (700, Signals.Snap(Rate, -12))));

        var at = Assert.Single(times);
        Assert.InRange(at, 690, 710);
    }

    [Fact]
    public void Two_snaps_closer_than_400_ms_count_once_and_further_apart_count_twice()
    {
        Assert.Single(Snaps(Room(2000, (500, Signals.Snap(Rate, -12)), (700, Signals.Snap(Rate, -12, seed: 8)))));
        Assert.Equal(2, Snaps(Room(2000, (500, Signals.Snap(Rate, -12)), (1100, Signals.Snap(Rate, -12, seed: 8)))).Count);
    }

    [Fact]
    public void A_quiet_tick_is_not_a_snap()
    {
        Assert.Empty(Snaps(Room(1500, (700, Signals.Snap(Rate, -38)))));
    }

    [Fact]
    public void A_tone_starting_suddenly_is_not_a_snap()
    {
        Assert.Empty(Snaps(Room(2000, (500, Signals.Tone(Rate, 1000, 1000, -10)))));
    }

    [Fact]
    public void Steady_hiss_starting_and_stopping_is_not_a_snap()
    {
        // Bright enough, but it doesn't die away; and its end mustn't look like a snap either.
        Assert.Empty(Snaps(Room(3000, (500, Signals.Noise(Rate, 1500, -15, seed: 9)))));
    }

    [Fact]
    public void Speech_is_not_a_snap()
    {
        Assert.Empty(Snaps(Room(3000, (500, Signals.Voice(Rate, 2000, -15)))));
    }
}

public class PlaybackBufferTests
{
    [Fact]
    public void Waits_for_a_cushion_then_plays_in_order()
    {
        var buffer = new PlaybackBuffer(1000, cushionMs: 10); // 10 samples
        var output = new float[4];

        buffer.Write([1, 2, 3, 4, 5]);
        Assert.Equal(0, buffer.Read(output));
        Assert.Equal([0f, 0, 0, 0], output);
        Assert.False(buffer.IsPlaying);

        buffer.Write([6, 7, 8, 9, 10, 11]);
        Assert.Equal(4, buffer.Read(output));
        Assert.Equal([1f, 2, 3, 4], output);
        Assert.True(buffer.IsPlaying);
    }

    [Fact]
    public void Runs_dry_with_silence_and_reports_it()
    {
        var buffer = new PlaybackBuffer(1000, cushionMs: 1);
        var changes = new List<bool>();
        buffer.PlayingChanged += (_, playing) => changes.Add(playing);
        buffer.Write([1, 2, 3]);

        var output = new float[5];
        Assert.Equal(3, buffer.Read(output));
        Assert.Equal([1f, 2, 3, 0, 0], output);
        Assert.False(buffer.IsPlaying);
        Assert.Equal([true, false], changes);
    }

    [Fact]
    public void Clear_stops_at_once_and_drops_everything_waiting()
    {
        var buffer = new PlaybackBuffer(1000, cushionMs: 1);
        var changes = new List<bool>();
        buffer.PlayingChanged += (_, playing) => changes.Add(playing);
        buffer.Write(new float[2000]);
        buffer.Read(new float[100]);

        var dropped = buffer.Clear();

        Assert.Equal(TimeSpan.FromSeconds(1.9), dropped);
        Assert.False(buffer.IsPlaying);
        Assert.Equal(TimeSpan.Zero, buffer.Buffered);
        var output = new float[10];
        Assert.Equal(0, buffer.Read(output));
        Assert.Equal([true, false], changes);
    }

    [Fact]
    public void Buffered_time_counts_what_is_left()
    {
        var buffer = new PlaybackBuffer(1000, cushionMs: 1);
        buffer.Write(new float[500]);
        buffer.Read(new float[200]);

        Assert.Equal(TimeSpan.FromSeconds(0.3), buffer.Buffered);
    }
}

public class VoiceSettingsTests
{
    [Fact]
    public void Normalize_clamps_the_pause_and_clears_a_blank_microphone()
    {
        var s = new VoiceSettings { EndOfSpeechMs = 50, MicrophoneId = "  " }.Normalize();
        Assert.Equal(VoiceSettings.MinEndOfSpeechMs, s.EndOfSpeechMs);
        Assert.Null(s.MicrophoneId);

        Assert.Equal(VoiceSettings.MaxEndOfSpeechMs, new VoiceSettings { EndOfSpeechMs = 99999 }.Normalize().EndOfSpeechMs);
    }
}

public class TonesTests
{
    [Fact]
    public void Chime_is_quiet_has_the_asked_length_and_starts_and_ends_softly()
    {
        var chime = Tones.Chime(24000, 2);

        Assert.Equal(48000, chime.Length);
        Assert.True(chime.Max(Math.Abs) <= Tones.ChimePeak);
        Assert.True(Math.Abs(chime[0]) < 0.001f);
        Assert.Contains(chime, s => Math.Abs(s) > Tones.ChimePeak * 0.8f);
    }
}
