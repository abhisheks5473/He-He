namespace Saraj.Core.Tests.Audio;

/// <summary>Synthetic test signals. Levels are RMS in dBFS; seeded noise keeps tests repeatable.</summary>
internal static class Signals
{
    public static float Amplitude(double rmsDb) => (float)Math.Pow(10, rmsDb / 20);

    public static float[] Silence(int rate, int ms) => new float[rate * ms / 1000];

    public static float[] Tone(int rate, double hz, int ms, double rmsDb)
    {
        var peak = Amplitude(rmsDb) * Math.Sqrt(2);
        var samples = new float[rate * ms / 1000];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(peak * Math.Sin(2 * Math.PI * hz * i / rate));
        }

        return samples;
    }

    public static float[] Noise(int rate, int ms, double rmsDb, int seed = 1)
    {
        // Uniform noise in [-a, a] has RMS a / sqrt(3).
        var a = Amplitude(rmsDb) * Math.Sqrt(3);
        var random = new Random(seed);
        var samples = new float[rate * ms / 1000];
        for (var i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)(((random.NextDouble() * 2) - 1) * a);
        }

        return samples;
    }

    /// <summary>
    /// A voice-like buzz: a 140 Hz fundamental with harmonics up to 3 kHz falling off at 1/k, its loudness swinging
    /// at 4 Hz like syllables.
    /// </summary>
    public static float[] Voice(int rate, int ms, double rmsDb)
    {
        var samples = new float[rate * ms / 1000];
        for (var i = 0; i < samples.Length; i++)
        {
            var t = (double)i / rate;
            double v = 0;
            for (var k = 1; k * 140 < 3000; k++)
            {
                v += Math.Sin(2 * Math.PI * 140 * k * t) / k;
            }

            samples[i] = (float)(v * (0.7 + (0.3 * Math.Sin(2 * Math.PI * 4 * t))));
        }

        return Scale(samples, rmsDb);
    }

    /// <summary>A snap: a burst of bright noise that dies away over a few milliseconds.</summary>
    public static float[] Snap(int rate, double peakRmsDb, int seed = 7)
    {
        var noise = Noise(rate, 60, peakRmsDb, seed);
        for (var i = 0; i < noise.Length; i++)
        {
            noise[i] *= (float)Math.Exp(-(double)i / rate / 0.006);
        }

        return noise;
    }

    public static float[] Concat(params float[][] parts) => [.. parts.SelectMany(p => p)];

    /// <summary>Adds two signals sample by sample; the result is as long as the longer one.</summary>
    public static float[] Mix(float[] a, float[] b)
    {
        var mixed = new float[Math.Max(a.Length, b.Length)];
        for (var i = 0; i < mixed.Length; i++)
        {
            mixed[i] = (i < a.Length ? a[i] : 0) + (i < b.Length ? b[i] : 0);
        }

        return mixed;
    }

    public static float[] Scale(float[] samples, double rmsDb)
    {
        var current = Saraj.Core.Audio.Pcm.LevelDb(samples);
        var gain = (float)Math.Pow(10, (rmsDb - current) / 20);
        return [.. samples.Select(s => s * gain)];
    }

    /// <summary>Peak level of a sine at <paramref name="hz"/> in a signal, by correlation (ignores other frequencies).</summary>
    public static double ToneLevelDb(float[] samples, int rate, double hz)
    {
        double re = 0;
        double im = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var phase = 2 * Math.PI * hz * i / rate;
            re += samples[i] * Math.Cos(phase);
            im += samples[i] * Math.Sin(phase);
        }

        var amplitude = 2 * Math.Sqrt((re * re) + (im * im)) / samples.Length;
        return 20 * Math.Log10((amplitude / Math.Sqrt(2)) + 1e-12);
    }
}
