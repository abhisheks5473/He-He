namespace Saraj.Core.Audio;

/// <summary>
/// Streaming sample-rate converter for one channel, using a windowed-sinc filter. When lowering the rate
/// it filters out what the new rate can't hold, so 48 kHz microphone audio becomes clean 16 kHz audio.
/// Feed it any chunk sizes: the output is the same as converting everything at once.
/// </summary>
public sealed class Resampler
{
    private const int Phases = 256;

    private readonly double step;
    private readonly int halfTaps;
    private readonly float[] table;
    private readonly List<float> buffer = [];
    private double position;

    /// <param name="inputRate">Samples per second coming in.</param>
    /// <param name="outputRate">Samples per second going out.</param>
    /// <param name="quality">Filter half-width in output samples; 16 is plenty for speech.</param>
    public Resampler(int inputRate, int outputRate, int quality = 16)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(inputRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(outputRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(quality, 2);

        InputRate = inputRate;
        OutputRate = outputRate;
        step = (double)inputRate / outputRate;

        // Cut off a little below the lower of the two Nyquist frequencies, relative to the input rate.
        var cutoff = Math.Min(1.0, (double)outputRate / inputRate) * 0.92;
        halfTaps = (int)Math.Ceiling(quality / Math.Min(1.0, (double)outputRate / inputRate));
        table = BuildTable(halfTaps, cutoff);

        // Start as if silence came before the first sample, so output lines up with input from sample 0.
        buffer.AddRange(new float[halfTaps]);
        position = halfTaps;
    }

    public int InputRate { get; }

    public int OutputRate { get; }

    /// <summary>Converts the next chunk. Output trails input by about the filter's half-width.</summary>
    public float[] Process(ReadOnlySpan<float> input)
    {
        if (InputRate == OutputRate)
        {
            return input.ToArray();
        }

        foreach (var s in input)
        {
            buffer.Add(s);
        }

        var output = new List<float>((int)(input.Length / step) + 2);
        while (Math.Floor(position) + halfTaps < buffer.Count)
        {
            output.Add(Sample(position));
            position += step;
        }

        // Drop samples no future output needs.
        var keepFrom = Math.Max(0, (int)Math.Floor(position) - halfTaps + 1);
        if (keepFrom > 0)
        {
            buffer.RemoveRange(0, Math.Min(keepFrom, buffer.Count));
            position -= keepFrom;
        }

        return [.. output];
    }

    private float Sample(double t)
    {
        var centre = (int)Math.Floor(t);
        var frac = t - centre;

        // Kernel taps for offsets centre - halfTaps + 1 .. centre + halfTaps, interpolated between table phases.
        var phase = frac * Phases;
        var p0 = (int)phase;
        var mix = (float)(phase - p0);
        var row0 = p0 * 2 * halfTaps;
        var row1 = (p0 + 1) * 2 * halfTaps;

        var sum = 0f;
        var first = centre - halfTaps + 1;
        for (var j = 0; j < 2 * halfTaps; j++)
        {
            var weight = table[row0 + j] + ((table[row1 + j] - table[row0 + j]) * mix);
            sum += buffer[first + j] * weight;
        }

        return sum;
    }

    /// <summary>Rows of kernel weights for fractional offsets 0, 1/Phases, ... 1 (one extra row for interpolation).</summary>
    private static float[] BuildTable(int halfTaps, double cutoff)
    {
        var taps = 2 * halfTaps;
        var table = new float[(Phases + 1) * taps];
        for (var p = 0; p <= Phases; p++)
        {
            var frac = (double)p / Phases;
            for (var j = 0; j < taps; j++)
            {
                // Distance from the output point to input sample (centre - halfTaps + 1 + j).
                var x = frac + halfTaps - 1 - j;
                table[(p * taps) + j] = (float)(cutoff * Sinc(cutoff * x) * Blackman(x, halfTaps));
            }
        }

        return table;
    }

    private static double Sinc(double x) => Math.Abs(x) < 1e-9 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);

    private static double Blackman(double x, int halfWidth)
    {
        var n = (x / halfWidth) + 1; // 0..2 across the window
        if (n is <= 0 or >= 2)
        {
            return 0;
        }

        return 0.42 - (0.5 * Math.Cos(Math.PI * n)) + (0.08 * Math.Cos(2 * Math.PI * n));
    }
}
