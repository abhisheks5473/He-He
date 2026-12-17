namespace Saraj.Core.Audio;

/// <summary>
/// Keeps Saraj from hearing itself when the microphone has no echo cancellation. While a reply is playing,
/// microphone audio is replaced with silence unless the local voice detector says you're talking; the last
/// 300 ms are held back so the start of your words is still sent once you're detected. With echo cancellation
/// on, the gate is open and audio passes straight through.
/// </summary>
public sealed class EchoGate
{
    /// <summary>Audio kept while gated, so the first syllables before detection aren't lost.</summary>
    public const int HoldBackMs = 300;

    private readonly int holdBackBytes;
    private readonly Queue<byte[]> held = new();
    private int heldBytes;
    private bool wasGated;

    /// <param name="sampleRate">Rate of the 16-bit mono PCM passing through.</param>
    public EchoGate(int sampleRate = 16000)
    {
        holdBackBytes = sampleRate * 2 * HoldBackMs / 1000;
    }

    /// <summary>When false, everything passes through untouched (echo cancellation is doing the job).</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Returns what to send for this chunk: the chunk itself, silence of the same length, or (when you start
    /// talking over a reply) the held-back audio followed by the chunk.
    /// </summary>
    public IReadOnlyList<byte[]> Process(byte[] pcm16, bool playbackActive, bool userSpeaking)
    {
        if (!Enabled || !playbackActive || userSpeaking)
        {
            if (userSpeaking && wasGated && held.Count > 0)
            {
                // You started talking over the reply: send what you said just before detection, then carry on.
                var output = new List<byte[]>(held.Count + 1);
                output.AddRange(held);
                output.Add(pcm16);
                ClearHeld();
                wasGated = false;
                return output;
            }

            ClearHeld();
            wasGated = false;
            return [pcm16];
        }

        wasGated = true;
        held.Enqueue(pcm16);
        heldBytes += pcm16.Length;
        while (heldBytes > holdBackBytes && held.Count > 1)
        {
            heldBytes -= held.Dequeue().Length;
        }

        return [new byte[pcm16.Length]];
    }

    private void ClearHeld()
    {
        held.Clear();
        heldBytes = 0;
    }
}
