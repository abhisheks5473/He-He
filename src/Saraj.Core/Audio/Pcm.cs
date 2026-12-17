using System.Buffers.Binary;

namespace Saraj.Core.Audio;

/// <summary>Conversions between float samples (-1 to 1) and 16-bit little-endian PCM, the providers' format.</summary>
public static class Pcm
{
    /// <summary>Converts floats to 16-bit PCM bytes, clipping anything outside -1 to 1.</summary>
    public static byte[] ToPcm16(ReadOnlySpan<float> samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var value = Math.Clamp(samples[i], -1f, 1f);
            var scaled = (short)Math.Round(value < 0 ? value * 32768f : value * 32767f);
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), scaled);
        }

        return bytes;
    }

    /// <summary>Converts 16-bit PCM bytes to floats. A trailing odd byte is ignored.</summary>
    public static float[] FromPcm16(ReadOnlySpan<byte> bytes)
    {
        var samples = new float[bytes.Length / 2];
        for (var i = 0; i < samples.Length; i++)
        {
            var value = BinaryPrimitives.ReadInt16LittleEndian(bytes[(i * 2)..]);
            samples[i] = value < 0 ? value / 32768f : value / 32767f;
        }

        return samples;
    }

    /// <summary>Averages interleaved channels into one.</summary>
    public static float[] ToMono(ReadOnlySpan<float> interleaved, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(channels, 1);
        if (channels == 1)
        {
            return interleaved.ToArray();
        }

        var mono = new float[interleaved.Length / channels];
        for (var i = 0; i < mono.Length; i++)
        {
            var sum = 0f;
            for (var c = 0; c < channels; c++)
            {
                sum += interleaved[(i * channels) + c];
            }

            mono[i] = sum / channels;
        }

        return mono;
    }

    /// <summary>Level of a block in decibels relative to full scale; a full-scale sine is about -3 dBFS.</summary>
    public static double LevelDb(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return MinLevelDb;
        }

        double sum = 0;
        foreach (var s in samples)
        {
            sum += (double)s * s;
        }

        return Math.Max(MinLevelDb, 10 * Math.Log10((sum / samples.Length) + 1e-12));
    }

    /// <summary>The quietest level reported, used for silence.</summary>
    public const double MinLevelDb = -100;
}
