using Saraj.Core.Audio;
using Saraj.Core.Logging;
using Windows.Devices.Enumeration;
using Windows.Media.Audio;
using Windows.Media.Capture;
using Windows.Media.Render;

namespace Saraj.Platform.Audio;

/// <summary>Why the microphone didn't start.</summary>
public enum MicrophoneProblem
{
    None,
    NoMicrophone,
    AccessDenied,
    Failed,
}

/// <summary>
/// Microphone audio as 16 kHz mono floats, from Windows AudioGraph. With echo cancellation on, the device is
/// opened in the communications category, so Windows applies its echo cancellation and noise suppression where
/// the driver supports them. Nothing is written to disk; samples go to <see cref="Samples"/> and are dropped.
/// </summary>
public sealed class MicrophoneInput : IDisposable
{
    private readonly AudioGraph graph;
    private readonly AudioDeviceInputNode input;
    private readonly AudioFrameOutputNode output;
    private readonly Resampler resampler;
    private readonly int channels;
    private volatile bool disposed;

    private MicrophoneInput(AudioGraph graph, AudioDeviceInputNode input, AudioFrameOutputNode output)
    {
        this.graph = graph;
        this.input = input;
        this.output = output;
        channels = (int)graph.EncodingProperties.ChannelCount;
        resampler = new Resampler((int)graph.EncodingProperties.SampleRate, VoiceDetector.SampleRate);
        DeviceName = input.Device?.Name ?? "Default microphone";
        graph.QuantumStarted += OnQuantum;
        graph.UnrecoverableErrorOccurred += (_, e) =>
        {
            Log.Warn($"Microphone stopped: {e.Error}.");
            Stopped?.Invoke(this, e.Error.ToString());
        };
    }

    public string DeviceName { get; }

    /// <summary>16 kHz mono samples, about every 10 ms, on an audio thread. Keep handlers quick.</summary>
    public event EventHandler<float[]>? Samples;

    /// <summary>The device went away or Windows stopped the stream.</summary>
    public event EventHandler<string>? Stopped;

    public static async Task<(MicrophoneInput? Stream, MicrophoneProblem Problem, string Detail)> StartAsync(
        string? deviceId, bool echoCancellation)
    {
        var created = await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.Communications));
        if (created.Status != AudioGraphCreationStatus.Success)
        {
            return (null, MicrophoneProblem.Failed, $"Windows couldn't start audio ({created.Status}).");
        }

        var graph = created.Graph;
        try
        {
            var category = echoCancellation ? MediaCategory.Communications : MediaCategory.Other;
            DeviceInformation? device = null;
            if (deviceId is not null)
            {
                try
                {
                    device = await DeviceInformation.CreateFromIdAsync(deviceId);
                }
                catch (Exception ex) when (ex is ArgumentException or System.Runtime.InteropServices.COMException)
                {
                    Log.Warn("The chosen microphone isn't available; using the default one.");
                }
            }

            var result = device is null
                ? await graph.CreateDeviceInputNodeAsync(category)
                : await graph.CreateDeviceInputNodeAsync(category, graph.EncodingProperties, device);
            switch (result.Status)
            {
                case AudioDeviceNodeCreationStatus.Success:
                    break;
                case AudioDeviceNodeCreationStatus.AccessDenied:
                    graph.Dispose();
                    return (null, MicrophoneProblem.AccessDenied, "Windows blocked microphone access.");
                case AudioDeviceNodeCreationStatus.DeviceNotAvailable:
                    graph.Dispose();
                    return (null, MicrophoneProblem.NoMicrophone, "No microphone is available.");
                default:
                    graph.Dispose();
                    return (null, MicrophoneProblem.Failed, $"The microphone didn't start ({result.Status}).");
            }

            var output = graph.CreateFrameOutputNode();
            result.DeviceInputNode.AddOutgoingConnection(output);
            var stream = new MicrophoneInput(graph, result.DeviceInputNode, output);
            graph.Start();
            Log.Info($"Microphone on: {stream.DeviceName}, {graph.EncodingProperties.SampleRate} Hz, echo cancellation {(echoCancellation ? "requested" : "off")}.");
            return (stream, MicrophoneProblem.None, string.Empty);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
        {
            graph.Dispose();
            return (null, MicrophoneProblem.Failed, ex.Message);
        }
    }

    /// <summary>
    /// Stops delivering audio at once and closes the device on a thread-pool thread, because this may be called
    /// from one of the graph's own callbacks (through a Samples or Stopped handler), and closing an AudioGraph on
    /// its own audio thread crashes the process later.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        ThreadPool.UnsafeQueueUserWorkItem(static s => s.TearDown(), this, preferLocal: false);
    }

    private void TearDown()
    {
        try
        {
            graph.QuantumStarted -= OnQuantum;
            graph.Stop();
            output.Dispose();
            input.Dispose();
            graph.Dispose();
            Log.Info("Microphone off.");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            Log.Warn($"Microphone didn't close cleanly: {ex.Message}");
        }
    }

    private void OnQuantum(AudioGraph sender, object args)
    {
        if (disposed)
        {
            return;
        }

        using var frame = output.GetFrame();
        var interleaved = AudioFrames.Read(frame);
        if (interleaved.Length == 0)
        {
            return;
        }

        var mono16k = resampler.Process(Pcm.ToMono(interleaved, channels));
        if (mono16k.Length > 0)
        {
            Samples?.Invoke(this, mono16k);
        }
    }
}
