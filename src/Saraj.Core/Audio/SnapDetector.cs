namespace Saraj.Core.Audio;

/// <summary>
/// Opt-in detector for a finger snap or a clap in 16 kHz mono audio. A snap is a sudden, bright and short
/// sound: louder than -30 dBFS and at least 18 dB above the last 150 ms, with a good share of its energy above 2 kHz, and at least
/// 12 dB quieter again within 100 ms. Speech, music, tones and a fan starting up fail one of these. Saraj only
/// uses a snap to approve a review that is already waiting, never to start an action.
/// </summary>
public sealed class SnapDetector
{
    public const int SampleRate = 16000;

    /// <summary>5 ms blocks.</summary>
    private const int BlockSamples = 80;

    private const int BackgroundBlocks = 30;   // 150 ms
    private const int DecayBlocks = 20;        // 100 ms
    private const int RefractoryBlocks = 80;   // 400 ms
    private const double RiseDb = 18;
    private const double DecayDb = 12;
    private const double MinPeakDb = -30;
    private const double MinBrightRatio = 0.3;

    private readonly Biquad highPass = Biquad.HighPass(SampleRate, 150);
    private readonly Biquad bright = Biquad.HighPass(SampleRate, 2000);
    private readonly Biquad bright2 = Biquad.HighPass(SampleRate, 2000);
    private readonly float[] block = new float[BlockSamples];
    private readonly Queue<double> background = new();
    private int filled;
    private double? candidatePeakDb;
    private int candidateAge;
    private int refractory;
    private long blocksSeen;

    /// <summary>Raised when a snap is confirmed; the argument is the time of the snap in milliseconds of audio processed.</summary>
    public event EventHandler<long>? Snap;

    public void Process(ReadOnlySpan<float> samples)
    {
        foreach (var s in samples)
        {
            block[filled++] = s;
            if (filled == BlockSamples)
            {
                filled = 0;
                Analyze();
            }
        }
    }

    private void Analyze()
    {
        blocksSeen++;
        double full = 0;
        double hf = 0;
        foreach (var s in block)
        {
            var x = highPass.Next(s);
            var h = bright2.Next(bright.Next(x));
            full += (double)x * x;
            hf += (double)h * h;
        }

        var levelDb = 10 * Math.Log10((full / BlockSamples) + 1e-12);
        var brightRatio = full > 1e-12 ? hf / full : 0;
        var backgroundDb = background.Count == 0 ? Pcm.MinLevelDb : 10 * Math.Log10(background.Average() + 1e-12);

        if (refractory > 0)
        {
            refractory--;
        }

        if (candidatePeakDb is { } peak)
        {
            candidateAge++;
            if (levelDb > peak)
            {
                candidatePeakDb = peak = levelDb;
            }

            if (levelDb <= peak - DecayDb)
            {
                candidatePeakDb = null;
                refractory = RefractoryBlocks;
                Snap?.Invoke(this, (blocksSeen - candidateAge) * 5);
            }
            else if (candidateAge > DecayBlocks)
            {
                // Still loud after 100 ms: a sustained sound, not a snap. Treat it as the new background,
                // so the sound stopping later doesn't look like a snap either.
                candidatePeakDb = null;
                background.Clear();
            }
        }
        else if (refractory == 0
            && levelDb >= MinPeakDb
            && levelDb - backgroundDb >= RiseDb
            && brightRatio >= MinBrightRatio)
        {
            candidatePeakDb = levelDb;
            candidateAge = 0;
        }

        // The background excludes the candidate itself, so a snap doesn't raise its own bar.
        if (candidatePeakDb is null)
        {
            background.Enqueue(full / BlockSamples);
            if (background.Count > BackgroundBlocks)
            {
                background.Dequeue();
            }
        }
    }
}
