using System.Runtime.InteropServices;
using Windows.Media;
using WinRT;

namespace Saraj.Platform.Audio;

/// <summary>Reads and writes the float samples inside an AudioGraph <see cref="AudioFrame"/>.</summary>
internal static unsafe class AudioFrames
{
    private static readonly Guid IID_IMemoryBufferByteAccess = new("5B0D3235-4DBA-4D44-865E-8F1D0E4FD04D");

    /// <summary>Copies the frame's interleaved float samples out.</summary>
    public static float[] Read(AudioFrame frame)
    {
        using var buffer = frame.LockBuffer(AudioBufferAccessMode.Read);
        using var reference = buffer.CreateReference();
        var capacity = Access(reference, out var data);
        var samples = new float[Math.Min(buffer.Length, capacity) / sizeof(float)];
        new ReadOnlySpan<float>(data, samples.Length).CopyTo(samples);
        GC.KeepAlive(reference);
        return samples;
    }

    /// <summary>Makes a frame holding <paramref name="interleaved"/> float samples.</summary>
    public static AudioFrame Create(ReadOnlySpan<float> interleaved)
    {
        var frame = new AudioFrame((uint)(interleaved.Length * sizeof(float)));
        using (var buffer = frame.LockBuffer(AudioBufferAccessMode.Write))
        using (var reference = buffer.CreateReference())
        {
            var capacity = Access(reference, out var data);
            var count = (int)Math.Min((uint)interleaved.Length, capacity / sizeof(float));
            interleaved[..count].CopyTo(new Span<float>(data, count));
            GC.KeepAlive(reference);
        }

        return frame;
    }

    private static uint Access(Windows.Foundation.IMemoryBufferReference reference, out byte* data)
    {
        var unknown = ((IWinRTObject)reference).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in IID_IMemoryBufferByteAccess, out var access));
        try
        {
            byte* buffer;
            uint capacity;
            var getBuffer = (delegate* unmanaged[Stdcall]<IntPtr, byte**, uint*, int>)(*(*(void***)access + 3));
            Marshal.ThrowExceptionForHR(getBuffer(access, &buffer, &capacity));
            data = buffer;
            return capacity;
        }
        finally
        {
            Marshal.Release(access);
        }
    }
}
