using System.Diagnostics;
using Saraj.Platform.Audio;

namespace Saraj.Platform.Tests;

/// <summary>Audio plumbing. None of these open the microphone; the speaker test plays at zero volume.</summary>
public class AudioTests
{
    public const string AudioTestsVariable = "SARAJ_AUDIO_TESTS";
    public const string MicrophoneTestsVariable = "SARAJ_MIC_TESTS";

    [Fact]
    public void Audio_frames_carry_samples_unchanged()
    {
        float[] samples = [0f, 0.25f, -0.5f, 1f, -1f, 0.125f];

        using var frame = AudioFrames.Create(samples);

        Assert.Equal(samples, AudioFrames.Read(frame));
    }

    [Fact]
    public void Privacy_check_reads_without_throwing()
    {
        var access = Microphones.CheckAccess();

        Assert.True(Enum.IsDefined(access));
    }

    [Fact]
    public async Task Speaker_plays_silently_and_stops_at_once_when_interrupted()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(AudioTestsVariable) == "1",
            $"Audio test: set {AudioTestsVariable}=1 to run it (it opens the speaker at zero volume).");
        var ct = TestContext.Current.CancellationToken;

        var (speaker, detail) = await SpeakerOutput.StartAsync(gain: 0);
        Assert.True(speaker is not null, $"No speaker: {detail}");
        using (speaker)
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            speaker.PlayingChanged += (_, playing) => (playing ? started : stopped).TrySetResult();

            // Two seconds of a 24 kHz tone, as the live provider would send.
            var tone = new byte[24000 * 2 * 2];
            for (var i = 0; i < tone.Length / 2; i++)
            {
                var value = (short)(8000 * Math.Sin(2 * Math.PI * 440 * i / 24000));
                tone[i * 2] = (byte)value;
                tone[(i * 2) + 1] = (byte)(value >> 8);
            }

            speaker.Enqueue(tone, 24000);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(2), ct);
            await Task.Delay(300, ct);
            Assert.True(speaker.IsPlaying);

            var clock = Stopwatch.StartNew();
            var dropped = speaker.Interrupt();
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(1), ct);
            clock.Stop();

            Assert.False(speaker.IsPlaying);
            Assert.InRange(dropped.TotalMilliseconds, 1000, 1800);
            Assert.True(clock.ElapsedMilliseconds < 50, $"Interrupt took {clock.ElapsedMilliseconds} ms.");
            Assert.Equal(TimeSpan.Zero, speaker.Buffered);
        }
    }

    [Fact]
    public async Task Speaker_plays_in_real_time_and_runs_dry_by_itself()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(AudioTestsVariable) == "1",
            $"Audio test: set {AudioTestsVariable}=1 to run it (it opens the speaker at zero volume).");
        var ct = TestContext.Current.CancellationToken;

        var (speaker, detail) = await SpeakerOutput.StartAsync(gain: 0);
        Assert.True(speaker is not null, $"No speaker: {detail}");
        using (speaker)
        {
            var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            speaker.PlayingChanged += (_, playing) =>
            {
                if (!playing)
                {
                    stopped.TrySetResult();
                }
            };

            var clock = Stopwatch.StartNew();
            speaker.Enqueue(new float[24000], 24000); // one second
            await stopped.Task.WaitAsync(TimeSpan.FromSeconds(3), ct);

            // One second of audio takes about a second: neither faster (wrong channel count) nor stuck.
            Assert.InRange(clock.ElapsedMilliseconds, 900, 1400);
        }
    }

    [Fact]
    public async Task Speaker_events_arrive_off_the_audio_thread_and_may_dispose_it()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(AudioTestsVariable) == "1",
            $"Audio test: set {AudioTestsVariable}=1 to run it (it opens the speaker at zero volume).");
        var ct = TestContext.Current.CancellationToken;

        for (var round = 0; round < 3; round++)
        {
            var (speaker, detail) = await SpeakerOutput.StartAsync(gain: 0);
            Assert.True(speaker is not null, $"No speaker: {detail}");
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            speaker.PlayingChanged += (_, playing) =>
            {
                if (!playing)
                {
                    var onPool = Thread.CurrentThread.IsThreadPoolThread;
                    speaker.Dispose(); // Handlers may close the speaker they're called from.
                    done.TrySetResult(onPool);
                }
            };

            speaker.Enqueue(new float[2400], 24000); // 100 ms, runs dry by itself
            Assert.True(await done.Task.WaitAsync(TimeSpan.FromSeconds(3), ct), "PlayingChanged wasn't raised on a thread-pool thread.");
        }

        // Closing graphs must not leave anything that crashes later.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await Task.Delay(300, ct);
    }

    [Fact]
    public async Task Microphone_gives_16_kHz_audio_and_levels()
    {
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(MicrophoneTestsVariable) == "1",
            $"Microphone test: set {MicrophoneTestsVariable}=1 to run it (it listens for one second; nothing is kept).");
        var ct = TestContext.Current.CancellationToken;

        var (mic, problem, detail) = await MicrophoneInput.StartAsync(null, echoCancellation: true);
        Assert.True(mic is not null, $"Microphone didn't start: {problem} {detail}");
        var count = 0;
        using (mic)
        {
            mic.Samples += (_, s) => Interlocked.Add(ref count, s.Length);
            await Task.Delay(1000, ct);
        }

        // One second at 16 kHz, give or take start-up and the resampler's look-ahead.
        Assert.InRange(count, 12000, 17000);
    }
}
