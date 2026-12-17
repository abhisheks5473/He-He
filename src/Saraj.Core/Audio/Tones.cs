namespace Saraj.Core.Audio;

/// <summary>Saraj's own test sounds, made on the fly (no sound files are shipped).</summary>
public static class Tones
{
    /// <summary>Peak level of the chime, well below full scale so the talk-over test stays quiet.</summary>
    public const float ChimePeak = 0.12f;

    /// <summary>
    /// A soft two-note chime (a rising fifth) repeated for <paramref name="seconds"/>: each note rings for
    /// 220 ms and fades out, then a short rest.
    /// </summary>
    public static float[] Chime(int sampleRate, double seconds)
    {
        var samples = new float[(int)(sampleRate * seconds)];
        var period = (int)(sampleRate * 0.9);
        var note = (int)(sampleRate * 0.22);
        double[] pitches = [659.25, 987.77];

        for (var i = 0; i < samples.Length; i++)
        {
            var inPeriod = i % period;
            var which = inPeriod / note;
            if (which >= pitches.Length)
            {
                continue;
            }

            var t = (double)(inPeriod % note) / sampleRate;
            var attack = Math.Min(1.0, t / 0.005);          // 5 ms fade-in avoids a click
            var decay = Math.Exp(-t / 0.07);
            var tail = Math.Min(1.0, ((double)note / sampleRate - t) / 0.01); // 10 ms fade-out
            samples[i] = (float)(ChimePeak * attack * decay * tail * Math.Sin(2 * Math.PI * pitches[which] * t));
        }

        return samples;
    }
}
