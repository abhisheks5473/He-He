using System.Drawing;
using Saraj.Core.Capture;
using Saraj.Platform.Capture;
using Saraj.Platform.Display;
using Saraj.Platform.Windowing;

namespace Saraj.Platform.Tests;

/// <summary>End-to-end capture on the real desktop. Opt-in: set SARAJ_DESKTOP_TESTS=1.</summary>
[Collection(OneAtATime.Name)]
public class DesktopCaptureTests
{
    private static readonly (int R, int G, int B) Lime = (0x00, 0xFF, 0x00);

    private static Color ScreenPixel(int x, int y)
    {
        using var bitmap = new Bitmap(1, 1);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.CopyFromScreen(x, y, 0, 0, new Size(1, 1));
        }

        return bitmap.GetPixel(0, 0);
    }

    /// <summary>
    /// Fails early when another window covers the test window: a masking check would then pass without
    /// proving anything.
    /// </summary>
    private static void AssertOnTop(SolidWindow window, Rectangle bounds)
    {
        var (x, y) = (bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2));
        var top = WindowList.Snapshot().FirstOrDefault(w => w.Bounds.Contains(x, y));
        Assert.True(top?.Handle == window.Handle, $"The test window is covered by {top?.ProcessName ?? "nothing"}, so this test can't check anything.");
    }

    private static DisplayInfo Primary() => Displays.All().First(d => d.IsPrimary);

    /// <summary>A test window near the primary display's top-left, so it's on the display being captured.</summary>
    private static Rectangle TestBounds(DisplayInfo display) =>
        new(display.Bounds.Left + 200, display.Bounds.Top + 200, 480, 320);

    private static async Task<(int R, int G, int B)> CentreOf(Rectangle window, SentFrame frame)
    {
        var (pixels, width, _) = await TestSupport.DecodeAsync(frame.Jpeg);
        var (x, y) = frame.Geometry.ScreenToFrame(window.Left + (window.Width / 2), window.Top + (window.Height / 2))
            ?? throw new InvalidOperationException("The test window isn't on the captured display.");
        return TestSupport.PixelAt(pixels, width, x, y);
    }

    private static async Task<SentFrame> CaptureAsync(CaptureSettings settings, DisplayInfo display)
    {
        await using var streamer = new ScreenStreamer(() => settings);
        return await streamer.CaptureNowAsync(display.DeviceName) ?? throw new InvalidOperationException("No frame.");
    }

    [Fact]
    public async Task A_frame_sent_now_goes_out_at_once_and_the_next_keeps_a_seconds_gap()
    {
        TestSupport.RequireDesktop();
        await using var streamer = new ScreenStreamer(() => new CaptureSettings());
        var sent = new List<TimeSpan>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        streamer.FrameSent += (_, _) => sent.Add(clock.Elapsed);

        var first = await streamer.SendNowAsync(TestContext.Current.CancellationToken);
        var second = await streamer.SendNowAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(2, sent.Count);
        Assert.True(sent[1] - sent[0] >= TimeSpan.FromMilliseconds(950), $"Frames went out {(sent[1] - sent[0]).TotalMilliseconds:0} ms apart.");
        Assert.True(first.Geometry.FrameWidth <= new CaptureSettings().LongEdge);
        Assert.Equal(2, streamer.Stats.Sent); // counted as streamed, so the stream won't send the same picture again
    }

    [Fact]
    public async Task A_held_stream_sends_nothing_and_the_settled_frame_comes_from_the_running_capture()
    {
        TestSupport.RequireDesktop();
        var settings = new CaptureSettings { SkipUnchangedFrames = false };
        await using var streamer = new ScreenStreamer(() => settings);
        var sent = 0;
        streamer.FrameSent += (_, _) => Interlocked.Increment(ref sent);
        streamer.Start();
        try
        {
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (Volatile.Read(ref sent) == 0 && waited.Elapsed < TimeSpan.FromSeconds(5))
            {
                await Task.Delay(100, TestContext.Current.CancellationToken);
            }

            Assert.True(Volatile.Read(ref sent) > 0, "The stream never sent a frame.");
            using (streamer.Hold())
            {
                var before = Volatile.Read(ref sent);
                await Task.Delay(2500, TestContext.Current.CancellationToken);
                Assert.Equal(before, Volatile.Read(ref sent)); // nothing while held

                var clock = System.Diagnostics.Stopwatch.StartNew();
                var (frame, settled) = await streamer.SendSettledAsync(TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1.2), TestContext.Current.CancellationToken);
                Assert.NotNull(frame);
                Assert.Equal(before + 1, Volatile.Read(ref sent));
                Assert.True(settled <= TimeSpan.FromSeconds(1.3), $"Settling took {settled.TotalMilliseconds:0} ms.");
                Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2.5), $"The settled frame took {clock.Elapsed.TotalMilliseconds:0} ms.");
            }
        }
        finally
        {
            await streamer.StopAsync();
        }
    }

    [Fact]
    public async Task Captures_the_primary_display_at_the_configured_size()
    {
        TestSupport.RequireDesktop();
        var display = Primary();

        var frame = await CaptureAsync(new CaptureSettings { LongEdge = 1280 }, display);

        Assert.Equal(display.Bounds, frame.Geometry.Display);
        Assert.Equal(FrameSizing.Fit(display.Bounds.Width, display.Bounds.Height, 1280), (frame.Geometry.FrameWidth, frame.Geometry.FrameHeight));
        var (_, width, height) = await TestSupport.DecodeAsync(frame.Jpeg);
        Assert.Equal((frame.Geometry.FrameWidth, frame.Geometry.FrameHeight), (width, height));
    }

    [Fact]
    public async Task A_visible_window_shows_up_in_the_frame()
    {
        TestSupport.RequireDesktop();
        var display = Primary();
        var bounds = TestBounds(display);
        using var window = new SolidWindow("Saraj capture test " + Guid.NewGuid(), bounds, Color.Lime);
        AssertOnTop(window, bounds);

        var frame = await CaptureAsync(new CaptureSettings(), display);

        var centre = await CentreOf(bounds, frame);
        Assert.True(TestSupport.Near(centre, Lime), $"The lime test window should be visible; the centre is {centre}, and the screen itself shows {ScreenPixel(bounds.Left + (bounds.Width / 2), bounds.Top + (bounds.Height / 2))}.");
    }

    [Fact]
    public async Task A_blocked_window_is_painted_over()
    {
        TestSupport.RequireDesktop();
        var display = Primary();
        var bounds = TestBounds(display);
        var title = "Saraj blocked window test " + Guid.NewGuid();
        using var window = new SolidWindow(title, bounds, Color.Lime);
        AssertOnTop(window, bounds);

        var frame = await CaptureAsync(new CaptureSettings { BlockedTitles = [title] }, display);

        var centre = await CentreOf(bounds, frame);
        Assert.True(TestSupport.Near(centre, PixelBuffer.MaskColor), $"Expected Saraj indigo, got {centre}.");
        Assert.True(frame.MaskedAreas > 0);
    }

    [Fact]
    public async Task A_blocked_window_being_dragged_never_shows()
    {
        TestSupport.RequireDesktop();
        var display = Primary();
        var start = TestBounds(display);
        var title = "Saraj dragged window test " + Guid.NewGuid();
        using var window = new SolidWindow(title, start, Color.Lime);
        AssertOnTop(window, start);
        var settings = new CaptureSettings { BlockedTitles = [title], SkipUnchangedFrames = false };

        // Swing the window left and right at up to about 3000 px a second, like a fast drag.
        using var stop = new CancellationTokenSource();
        var mover = Task.Run(async () =>
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!stop.IsCancellationRequested)
            {
                window.MoveTo(start.Left + (int)(500 * (1 + Math.Sin(clock.Elapsed.TotalSeconds * 6))), start.Top);
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
        }, TestContext.Current.CancellationToken);

        var leaks = new List<string>();
        await using (var streamer = new ScreenStreamer(() => settings))
        {
            for (var i = 0; i < 10; i++)
            {
                var frame = await streamer.CaptureNowAsync(display.DeviceName, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException("No frame.");
                var (pixels, width, height) = await TestSupport.DecodeAsync(frame.Jpeg);
                var (_, top) = frame.Geometry.ScreenToFrame(start.Left, start.Top) ?? (0, 0);
                var (_, bottom) = frame.Geometry.ScreenToFrame(start.Left, start.Bottom - 1) ?? (0, height - 1);
                var lime = 0;
                var (minX, maxX) = (int.MaxValue, -1);
                for (var y = top; y <= bottom; y++)
                {
                    for (var x = 0; x < width; x++)
                    {
                        if (TestSupport.Near(TestSupport.PixelAt(pixels, width, x, y), Lime))
                        {
                            lime++;
                            (minX, maxX) = (Math.Min(minX, x), Math.Max(maxX, x));
                        }
                    }
                }

                // A visible sliver of the window would be at least a full column of lime: about 160 pixels.
                if (lime >= 20)
                {
                    leaks.Add($"frame {i}: {lime} lime pixels at x {minX}–{maxX} of {width}, {frame.MaskedAreas} masks, waited {frame.Timings.Wait.TotalMilliseconds:0} ms");
                }
            }
        }

        await stop.CancelAsync();
        await mover;
        Assert.True(leaks.Count == 0, "The dragged window showed: " + string.Join(", ", leaks));
    }

    [Fact]
    public async Task A_blocked_app_is_painted_over()
    {
        TestSupport.RequireDesktop();
        var display = Primary();
        var bounds = TestBounds(display);
        using var window = new SolidWindow("Saraj blocked app test " + Guid.NewGuid(), bounds, Color.Lime);
        AssertOnTop(window, bounds);

        // The test window belongs to the test runner, so blocking the runner's program blocks it.
        var thisApp = Path.GetFileName(Environment.ProcessPath!);
        Assert.Equal(thisApp, WindowList.Snapshot().First(w => w.Handle == window.Handle).ProcessName, ignoreCase: true);

        var frame = await CaptureAsync(new CaptureSettings { BlockedApps = [thisApp] }, display);

        var centre = await CentreOf(bounds, frame);
        Assert.True(TestSupport.Near(centre, PixelBuffer.MaskColor), $"Expected Saraj indigo, got {centre}.");
    }

    [Fact]
    public async Task Windows_that_opt_out_of_capture_are_invisible_in_the_frame()
    {
        TestSupport.RequireDesktop();
        var display = Primary();
        var bounds = TestBounds(display);
        using var window = new SolidWindow("Saraj excluded window test " + Guid.NewGuid(), bounds, Color.Lime, excludeFromCapture: true);
        AssertOnTop(window, bounds);

        var frame = await CaptureAsync(new CaptureSettings(), display);

        var centre = await CentreOf(bounds, frame);
        Assert.False(TestSupport.Near(centre, Lime, tolerance: 40), $"The excluded window showed in the frame: {centre}.");
        Assert.True(WindowList.Snapshot().First(w => w.Handle == window.Handle).ExcludedFromCapture);
    }

    [Fact]
    public async Task Streams_at_most_one_frame_a_second()
    {
        TestSupport.RequireDesktop();
        var settings = new CaptureSettings { FramesPerSecond = 1, SkipUnchangedFrames = false, PinnedDisplay = Primary().DeviceName };
        await using var streamer = new ScreenStreamer(() => settings);
        var times = new List<DateTimeOffset>();
        streamer.FrameSent += (_, frame) =>
        {
            lock (times)
            {
                times.Add(frame.CapturedAt);
            }
        };

        streamer.Start();
        await Task.Delay(TimeSpan.FromSeconds(4.5), TestContext.Current.CancellationToken);
        await streamer.StopAsync();

        lock (times)
        {
            Assert.InRange(times.Count, 1, 5);
            for (var i = 1; i < times.Count; i++)
            {
                // Small allowance for timer and clock granularity.
                Assert.True(times[i] - times[i - 1] >= TimeSpan.FromMilliseconds(950), $"Frames {i - 1} and {i} were {(times[i] - times[i - 1]).TotalMilliseconds:0} ms apart.");
            }
        }

        // With nothing forcing a send, unchanged frames aren't encoded at all.
        Assert.Equal(0, streamer.Stats.SkippedUnchanged);
    }
}
