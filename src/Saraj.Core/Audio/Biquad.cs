namespace Saraj.Core.Audio;

/// <summary>A second-order IIR filter (RBJ cookbook), for splitting audio into bands cheaply.</summary>
public sealed class Biquad
{
    private readonly double b0;
    private readonly double b1;
    private readonly double b2;
    private readonly double a1;
    private readonly double a2;
    private double x1;
    private double x2;
    private double y1;
    private double y2;

    private Biquad(double b0, double b1, double b2, double a0, double a1, double a2)
    {
        this.b0 = b0 / a0;
        this.b1 = b1 / a0;
        this.b2 = b2 / a0;
        this.a1 = a1 / a0;
        this.a2 = a2 / a0;
    }

    public static Biquad HighPass(double sampleRate, double frequency, double q = 0.7071)
    {
        var (cos, alpha) = Prepare(sampleRate, frequency, q);
        return new Biquad((1 + cos) / 2, -(1 + cos), (1 + cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public static Biquad LowPass(double sampleRate, double frequency, double q = 0.7071)
    {
        var (cos, alpha) = Prepare(sampleRate, frequency, q);
        return new Biquad((1 - cos) / 2, 1 - cos, (1 - cos) / 2, 1 + alpha, -2 * cos, 1 - alpha);
    }

    public float Next(float x)
    {
        var y = (b0 * x) + (b1 * x1) + (b2 * x2) - (a1 * y1) - (a2 * y2);
        x2 = x1;
        x1 = x;
        y2 = y1;
        y1 = y;
        return (float)y;
    }

    private static (double Cos, double Alpha) Prepare(double sampleRate, double frequency, double q)
    {
        var w0 = 2 * Math.PI * frequency / sampleRate;
        return (Math.Cos(w0), Math.Sin(w0) / (2 * q));
    }
}
