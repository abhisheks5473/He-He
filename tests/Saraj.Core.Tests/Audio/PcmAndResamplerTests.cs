using Saraj.Core.Audio;

namespace Saraj.Core.Tests.Audio;

public class PcmTests
{
    [Fact]
    public void Pcm16_round_trips_and_clips()
    {
        float[] samples = [0f, 0.5f, -0.5f, 1f, -1f, 1.7f, -3f];

        var bytes = Pcm.ToPcm16(samples);
        var back = Pcm.FromPcm16(bytes);

        Assert.Equal(14, bytes.Length);
        Assert.Equal([0x00, 0x00], bytes[..2]);
        Assert.Equal([0xFF, 0x7F], bytes[6..8]); // 32767, little-endian
        Assert.Equal([0x00, 0x80], bytes[8..10]); // -32768
        Assert.All(back.Zip(new[] { 0f, 0.5f, -0.5f, 1f, -1f, 1f, -1f }), p => Assert.Equal(p.Second, p.First, 3));
    }

    [Fact]
    public void Stereo_is_averaged_to_mono()
    {
        float[] stereo = [1f, 0f, 0.5f, 0.5f, -1f, 1f];

        Assert.Equal([0.5f, 0.5f, 0f], Pcm.ToMono(stereo, 2));
    }

    [Fact]
    public void A_full_scale_sine_is_about_minus_3_dbfs()
    {
        var sine = Signals.Tone(16000, 1000, 100, -3.0103);

        Assert.Equal(-3.01, Pcm.LevelDb(sine), 1);
        Assert.Equal(Pcm.MinLevelDb, Pcm.LevelDb([]));
    }
}

public class ResamplerTests
{
    [Theory]
    [InlineData(48000, 16000)]
    [InlineData(44100, 16000)]
    [InlineData(24000, 48000)]
    [InlineData(24000, 44100)]
    public void Keeps_speech_band_tones_at_their_level(int from, int to)
    {
        var input = Signals.Tone(from, 1000, 1000, -20);

        var output = new Resampler(from, to).Process(input);

        // Skip the filter's start-up, then measure the 1 kHz tone.
        var steady = output[(to / 20)..];
        Assert.Equal(-20, Signals.ToneLevelDb(steady, to, 1000), 0.5);
    }

    [Fact]
    public void Removes_what_16_kHz_cannot_hold_instead_of_folding_it_back()
    {
        // A 12 kHz tone would alias to 4 kHz at 16 kHz if it weren't filtered out first.
        var input = Signals.Tone(48000, 12000, 1000, -10);

        var output = new Resampler(48000, 16000).Process(input);

        Assert.True(Signals.ToneLevelDb(output[800..], 16000, 4000) < -70, "The 12 kHz tone leaked through as a 4 kHz alias.");
    }

    [Fact]
    public void Output_length_follows_the_rate_ratio()
    {
        var output = new Resampler(48000, 16000).Process(new float[48000]);

        // About one second out, less the filter's look-ahead.
        Assert.InRange(output.Length, 15950, 16000);
    }

    [Fact]
    public void Chunked_input_gives_the_same_output_as_one_block()
    {
        var input = Signals.Concat(Signals.Voice(48000, 300, -20), Signals.Noise(48000, 200, -40));
        var whole = new Resampler(48000, 16000).Process(input);

        var chunked = new Resampler(48000, 16000);
        var pieces = new List<float>();
        var random = new Random(3);
        for (var offset = 0; offset < input.Length;)
        {
            var size = Math.Min(random.Next(1, 997), input.Length - offset);
            pieces.AddRange(chunked.Process(input.AsSpan(offset, size)));
            offset += size;
        }

        Assert.Equal(whole.Length, pieces.Count);
        Assert.All(whole.Zip(pieces), p => Assert.Equal(p.First, p.Second, 5));
    }

    [Fact]
    public void Equal_rates_pass_audio_through_unchanged()
    {
        float[] input = [0.1f, -0.2f, 0.3f];

        Assert.Equal(input, new Resampler(16000, 16000).Process(input));
    }
}
