using Saraj.Core.Audio;
using Saraj.Core.Logging;
using Windows.Media.Audio;
using Windows.Media.Render;

namespace Saraj.Platform.Audio;

/// <summary>
/// Plays Saraj's voice through the default speaker with Windows AudioGraph, in the communications category so
/// Windows' echo cancellation knows what is playing. <see cref="Interrupt"/> stops it within one audio quantum
/// (about 10 ms) and drops everything waiting.
/// </summary>
public sealed class SpeakerOutput : IDisposable
{
    private readonly AudioGraph graph;
    private readonly AudioDeviceOutputNode device;
    private readonly AudioFrameInputNode input;
    private readonly PlaybackBuffer buffer;
    private readonly int channels;
    private readonly Lock resamplerGate = new();
    private readonly Lock eventGate = new();
    private Resampler? resampler;
    private Task events = Task.CompletedTask;
    private volatile bool disposed;

    private SpeakerOutput(AudioGraph graph, AudioDeviceOutputNode device, AudioFrameInputNode input)
    {
        this.graph = graph;
        this.device = device;
        this.input = input;
        channels = (int)graph.EncodingProperties.ChannelCount;
        SampleRate = (int)graph.EncodingProperties.SampleRate;
        buffer = new PlaybackBuffer(SampleRate);
        buffer.PlayingChanged += (_, playing) => RaisePlayingChanged(playing);
        input.QuantumStarted += OnQuantum;
    }

    /// <summary>The speaker's own rate; incoming audio is converted to it.</summary>
    public int SampleRate { get; }

    public bool IsPlaying => buffer.IsPlaying;

    public TimeSpan Buffered => buffer.Buffered;

    /// <summary>
    /// True when playback starts, false when it runs out or is interrupted. Raised in order on a thread-pool thread,
    /// never on the audio thread, so handlers may do anything, including disposing this speaker.
    /// </summary>
    public event EventHandler<bool>? PlayingChanged;

    /// <param name="gain">1 is normal; 0 runs the whole pipeline silently, for tests.</param>
    public static async Task<(SpeakerOutput? Stream, string Detail)> StartAsync(double gain = 1.0)
    {
        var created = await AudioGraph.CreateAsync(new AudioGraphSettings(AudioRenderCategory.Communications));
        if (created.Status != AudioGraphCreationStatus.Success)
        {
            return (null, $"Windows couldn't start audio ({created.Status}).");
        }

        var graph = created.Graph;
        var output = await graph.CreateDeviceOutputNodeAsync();
        if (output.Status != AudioDeviceNodeCreationStatus.Success)
        {
            graph.Dispose();
            return (null, $"No speaker is available ({output.Status}).");
        }

        var input = graph.CreateFrameInputNode(graph.EncodingProperties);
        input.OutgoingGain = gain;
        input.AddOutgoingConnection(output.DeviceOutputNode);
        var stream = new SpeakerOutput(graph, output.DeviceOutputNode, input);
        input.Start();
        graph.Start();
        return (stream, string.Empty);
    }

    /// <summary>Queues 16-bit mono PCM at <paramref name="sampleRate"/> (the live provider sends 24 kHz).</summary>
    public void Enqueue(ReadOnlySpan<byte> pcm16, int sampleRate) => Enqueue(Pcm.FromPcm16(pcm16), sampleRate);

    public void Enqueue(ReadOnlySpan<float> mono, int sampleRate)
    {
        float[] converted;
        lock (resamplerGate)
        {
            if (resampler is null || resampler.InputRate != sampleRate)
            {
                resampler = new Resampler(sampleRate, SampleRate);
            }

            converted = resampler.Process(mono);
        }

        buffer.Write(converted);
    }

    /// <summary>Stops at once and drops what was waiting. Returns how much audio was dropped.</summary>
    public TimeSpan Interrupt()
    {
        lock (resamplerGate)
        {
            // Its tail belongs to the reply being dropped.
            resampler = null;
        }

        return buffer.Clear();
    }

    /// <summary>
    /// Stops playback at once. The graph itself is closed on a thread-pool thread: closing an AudioGraph from
    /// one of its own callbacks (directly or through an event handler) crashes the process later.
    /// </summary>
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        buffer.Clear();
        ThreadPool.UnsafeQueueUserWorkItem(static s => s.TearDown(), this, preferLocal: false);
    }

    private void TearDown()
    {
        try
        {
            input.QuantumStarted -= OnQuantum;
            graph.Stop();
            input.Dispose();
            device.Dispose();
            graph.Dispose();
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or ObjectDisposedException)
        {
            Log.Warn($"Speaker didn't close cleanly: {ex.Message}");
        }
    }

    private void RaisePlayingChanged(bool playing)
    {
        lock (eventGate)
        {
            events = events.ContinueWith(
                _ => PlayingChanged?.Invoke(this, playing),
                CancellationToken.None,
                TaskContinuationOptions.None,
                TaskScheduler.Default);
        }
    }

    private void OnQuantum(AudioFrameInputNode sender, FrameInputNodeQuantumStartedEventArgs args)
    {
        var needed = args.RequiredSamples;
        if (disposed || needed <= 0)
        {
            return;
        }

        var mono = new float[needed];
        if (buffer.Read(mono) == 0)
        {
            return;
        }

        var interleaved = new float[needed * channels];
        for (var i = 0; i < needed; i++)
        {
            for (var c = 0; c < channels; c++)
            {
                interleaved[(i * channels) + c] = mono[i];
            }
        }

        try
        {
            sender.AddFrame(AudioFrames.Create(interleaved));
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Log.Warn($"Couldn't play audio: {ex.Message}");
        }
    }
}
