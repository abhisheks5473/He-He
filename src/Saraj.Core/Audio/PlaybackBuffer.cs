namespace Saraj.Core.Audio;

/// <summary>
/// Holds Saraj's voice until the speaker needs it. Playback starts once a short cushion has built up, so
/// network jitter doesn't cause stutter, and <see cref="Clear"/> drops everything at once when you talk over it.
/// Safe to write from one thread and read from the audio thread.
/// </summary>
public sealed class PlaybackBuffer
{
    private readonly Lock gate = new();
    private readonly Queue<float[]> chunks = new();
    private readonly int startThreshold;
    private float[]? current;
    private int currentOffset;
    private int buffered;
    private bool playing;

    /// <param name="sampleRate">Rate of the samples written and read.</param>
    /// <param name="cushionMs">Audio to collect before starting, in milliseconds.</param>
    public PlaybackBuffer(int sampleRate, int cushionMs = 60)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        SampleRate = sampleRate;
        startThreshold = Math.Max(1, sampleRate * cushionMs / 1000);
    }

    public int SampleRate { get; }

    /// <summary>True from when playback starts until the buffer runs dry or is cleared.</summary>
    public bool IsPlaying
    {
        get
        {
            lock (gate)
            {
                return playing;
            }
        }
    }

    public TimeSpan Buffered
    {
        get
        {
            lock (gate)
            {
                return TimeSpan.FromSeconds((double)buffered / SampleRate);
            }
        }
    }

    /// <summary>Raised on the reading thread when playback starts (true) or stops (false).</summary>
    public event EventHandler<bool>? PlayingChanged;

    public void Write(ReadOnlySpan<float> samples)
    {
        if (samples.IsEmpty)
        {
            return;
        }

        lock (gate)
        {
            chunks.Enqueue(samples.ToArray());
            buffered += samples.Length;
        }
    }

    /// <summary>Fills <paramref name="destination"/>, with silence where nothing is ready. Returns the samples of real audio.</summary>
    public int Read(Span<float> destination)
    {
        int copied = 0;
        var started = false;
        var stopped = false;
        lock (gate)
        {
            if (!playing && buffered >= startThreshold)
            {
                playing = true;
                started = true;
            }

            while (playing && copied < destination.Length)
            {
                if (current is null || currentOffset == current.Length)
                {
                    if (!chunks.TryDequeue(out current))
                    {
                        current = null;
                        playing = false;
                        stopped = true;
                        break;
                    }

                    currentOffset = 0;
                }

                var take = Math.Min(destination.Length - copied, current.Length - currentOffset);
                current.AsSpan(currentOffset, take).CopyTo(destination[copied..]);
                currentOffset += take;
                copied += take;
                buffered -= take;
            }
        }

        destination[copied..].Clear();
        if (started)
        {
            PlayingChanged?.Invoke(this, true);
        }

        if (stopped)
        {
            PlayingChanged?.Invoke(this, false);
        }

        return copied;
    }

    /// <summary>Drops everything waiting to play. Returns how much audio was dropped.</summary>
    public TimeSpan Clear()
    {
        bool wasPlaying;
        int dropped;
        lock (gate)
        {
            dropped = buffered;
            chunks.Clear();
            current = null;
            currentOffset = 0;
            buffered = 0;
            wasPlaying = playing;
            playing = false;
        }

        if (wasPlaying)
        {
            PlayingChanged?.Invoke(this, false);
        }

        return TimeSpan.FromSeconds((double)dropped / SampleRate);
    }
}
