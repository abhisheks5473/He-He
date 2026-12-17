namespace Saraj.Core.Audio;

/// <summary>What the voice detector decided about one 20 ms frame.</summary>
public readonly record struct VoiceFrame(double LevelDb, bool Voiced, bool Speaking);

/// <summary>
/// Local speech detector for 16 kHz mono audio, in 20 ms frames. A frame counts as voice when it is well above
/// the background noise and most of its energy sits in the speech band (300–3400 Hz), which rules out hum,
/// fans and most clicks. Speech starts after three voiced frames in a row and ends after a pause of
/// <see cref="EndOfSpeechMs"/>. While Saraj is talking the bar is raised, so its own voice leaking into the
/// microphone is less likely to count as you talking over it.
/// </summary>
public sealed class VoiceDetector
{
    public const int SampleRate = 16000;

    /// <summary>20 ms at 16 kHz.</summary>
    public const int FrameSamples = 320;

    public const int FrameMs = 20;

    /// <summary>Voiced frames in a row needed to start speech: 60 ms.</summary>
    public const int OnsetFrames = 3;

    private const double MarginDb = 12;
    private const double TalkOverBoostDb = 10;
    private const double AbsoluteMinDb = -55;
    private const double SpeechBandRatio = 0.55;
    private const double FloorRiseDbPerFrame = 0.05;

    // 4th-order Butterworth filters (two biquads each): about 38 dB less mains hum at 50 Hz.
    private readonly Biquad highPass = Biquad.HighPass(SampleRate, 150, 0.5412);
    private readonly Biquad highPass2 = Biquad.HighPass(SampleRate, 150, 1.3066);
    private readonly Biquad bandLow = Biquad.LowPass(SampleRate, 3400, 0.5412);
    private readonly Biquad bandLow2 = Biquad.LowPass(SampleRate, 3400, 1.3066);
    private readonly float[] frame = new float[FrameSamples];
    private int filled;
    private int voicedRun;
    private int quietMs;
    private double? noiseFloorDb;

    /// <summary>How long a pause ends speech.</summary>
    public int EndOfSpeechMs { get; set; } = 700;

    /// <summary>Set while Saraj's own voice is playing: raises the bar for talking over it.</summary>
    public bool PlaybackActive { get; set; }

    public bool Speaking { get; private set; }

    public double NoiseFloorDb => noiseFloorDb ?? Pcm.MinLevelDb;

    /// <summary>Raised when speech starts. The argument is how many milliseconds ago the first voiced frame began.</summary>
    public event EventHandler<int>? SpeechStarted;

    public event EventHandler? SpeechEnded;

    /// <summary>Raised for every 20 ms frame, for level meters and waveforms.</summary>
    public event EventHandler<VoiceFrame>? Frame;

    public void Process(ReadOnlySpan<float> samples)
    {
        foreach (var s in samples)
        {
            frame[filled++] = s;
            if (filled == FrameSamples)
            {
                filled = 0;
                Analyze();
            }
        }
    }

    public void Reset()
    {
        filled = 0;
        voicedRun = 0;
        quietMs = 0;
        noiseFloorDb = null;
        Speaking = false;
    }

    private void Analyze()
    {
        double full = 0;
        double band = 0;
        foreach (var s in frame)
        {
            var hp = highPass2.Next(highPass.Next(s));
            var bp = bandLow2.Next(bandLow.Next(hp));
            full += (double)hp * hp;
            band += (double)bp * bp;
        }

        var levelDb = Math.Max(Pcm.MinLevelDb, 10 * Math.Log10((full / FrameSamples) + 1e-12));
        var ratio = full > 1e-12 ? band / full : 0;

        var floor = noiseFloorDb ?? levelDb;
        var bar = Math.Max(floor + MarginDb + (PlaybackActive ? TalkOverBoostDb : 0), AbsoluteMinDb);
        var voiced = levelDb >= bar && ratio >= SpeechBandRatio;

        // The floor follows quiet frames down at once and creeps up slowly, so speech barely moves it.
        noiseFloorDb = levelDb < floor ? levelDb : Math.Min(levelDb, floor + FloorRiseDbPerFrame);

        if (voiced)
        {
            voicedRun++;
            quietMs = 0;
            if (!Speaking && voicedRun >= OnsetFrames)
            {
                Speaking = true;
                SpeechStarted?.Invoke(this, voicedRun * FrameMs);
            }
        }
        else
        {
            voicedRun = 0;
            if (Speaking)
            {
                quietMs += FrameMs;
                if (quietMs >= EndOfSpeechMs)
                {
                    Speaking = false;
                    quietMs = 0;
                    SpeechEnded?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        Frame?.Invoke(this, new VoiceFrame(levelDb, voiced, Speaking));
    }
}
