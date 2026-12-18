using System.Diagnostics;
using Saraj.Core.Capture;
using Saraj.Core.Layout;
using Saraj.Core.Logging;
using Saraj.Platform.Display;
using Saraj.Platform.Windowing;
using Windows.Graphics.DirectX.Direct3D11;

namespace Saraj.Platform.Capture;

/// <summary>How long each stage of preparing a frame took.</summary>
public sealed record FrameTimings(TimeSpan Wait, TimeSpan Copy, TimeSpan Mask, TimeSpan Encode)
{
    public TimeSpan Total => Wait + Copy + Mask + Encode;
}

/// <summary>A frame ready to send: JPEG bytes in memory and how they map back to the screen.</summary>
public sealed record SentFrame(
    byte[] Jpeg,
    FrameGeometry Geometry,
    DisplayInfo Display,
    FocusReason Reason,
    int MaskedAreas,
    DateTimeOffset CapturedAt,
    FrameTimings Timings);

public sealed record StreamerStats(int Sent, int SkippedUnchanged, int NoNewFrame, long BytesSent);

[Flags]
public enum PauseReasons
{
    None = 0,

    /// <summary>The user or the app paused capture.</summary>
    User = 1,

    /// <summary>Windows is locked or the session is disconnected.</summary>
    Locked = 2,
}

/// <summary>
/// Streams one display at up to one frame a second: chooses the display, takes the newest frame, paints over
/// blocked windows, skips frames that haven't changed, then scales and encodes the rest as JPEG.
/// Frames live in memory only. Events are raised on a background thread.
/// </summary>
public sealed class ScreenStreamer : IAsyncDisposable
{
    /// <summary>How far a captured picture can trail window positions: about two refreshes at 60 Hz, plus room.</summary>
    private static readonly TimeSpan FrameLag = TimeSpan.FromMilliseconds(50);

    /// <summary>No new frame at all by then means the screen is still, so the frame on hand is current.</summary>
    private static readonly TimeSpan StillScreenWait = TimeSpan.FromMilliseconds(80);

    /// <summary>The longest wait for a fresh frame while the screen keeps changing.</summary>
    private static readonly TimeSpan FreshFrameLimit = TimeSpan.FromMilliseconds(250);

    /// <summary>How often the picture is checked while waiting for the screen to settle after an action.</summary>
    private static readonly TimeSpan SettlePoll = TimeSpan.FromMilliseconds(60);

    /// <summary>Extra screen pixels masked around a moving hidden window.</summary>
    private const int SweepMargin = 8;

    private readonly Func<CaptureSettings> settings;
    private readonly SemaphoreSlim captureGate = new(1, 1);
    private readonly ChangeDetector changes = new();
    private IDirect3DDevice? device;
    private MonitorCapture? capture;
    private DisplayInfo? captureDisplay;
    private CancellationTokenSource? loopCancel;
    private Task? loop;
    private PauseReasons paused;
    private long lastSentAt;
    private int holds;
    private int sent;
    private int skippedUnchanged;
    private int noNewFrame;
    private long bytesSent;

    /// <param name="settings">Read before every frame, so changes apply at once.</param>
    public ScreenStreamer(Func<CaptureSettings> settings)
    {
        this.settings = settings;
    }

    public event EventHandler<SentFrame>? FrameSent;

    public event EventHandler<string>? StatusChanged;

    public bool IsRunning => loop is { IsCompleted: false };

    public PauseReasons Paused => paused;

    public string Status { get; private set; } = "Stopped";

    /// <summary>A display to stream instead of following the active window, for this streamer only.</summary>
    public string? DisplayOverride { get; set; }

    public StreamerStats Stats => new(sent, skippedUnchanged, noNewFrame, Interlocked.Read(ref bytesSent));

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        if (!MonitorCapture.IsSupported())
        {
            SetStatus("Screen capture isn't supported on this PC.");
            return;
        }

        loopCancel = new CancellationTokenSource();
        loop = Task.Run(() => RunAsync(loopCancel.Token));
        Log.Info("Screen capture started.");
    }

    public async Task StopAsync()
    {
        if (loopCancel is null || loop is null)
        {
            return;
        }

        await loopCancel.CancelAsync().ConfigureAwait(false);
        try
        {
            await loop.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }

        loopCancel.Dispose();
        loopCancel = null;
        loop = null;
        await ReleaseCaptureAsync().ConfigureAwait(false);
        SetStatus("Stopped");
        Log.Info("Screen capture stopped.");
    }

    /// <summary>Pauses or resumes for one reason; capture runs only when no reason is left.</summary>
    public void SetPaused(PauseReasons reason, bool pause)
    {
        var before = paused;
        paused = pause ? paused | reason : paused & ~reason;
        if (before == paused)
        {
            return;
        }

        if (paused != PauseReasons.None)
        {
            SetStatus(paused.HasFlag(PauseReasons.Locked) ? "Paused: Windows is locked" : "Paused");
            Log.Info($"Screen capture paused ({paused}).");
            _ = ReleaseCaptureAsync();
        }
        else
        {
            changes.Reset();
            SetStatus("Resuming");
            Log.Info("Screen capture resumed.");
        }
    }

    /// <summary>
    /// Captures a display right now, whether or not it changed (for a screenshot the model asks for).
    /// Null while paused. <paramref name="deviceName"/> null means the display Saraj would stream now.
    /// </summary>
    public Task<SentFrame?> CaptureNowAsync(string? deviceName = null, CancellationToken cancellationToken = default) =>
        CaptureNowAsync(deviceName, null, cancellationToken);

    /// <summary>
    /// Like <see cref="CaptureNowAsync(string?, CancellationToken)"/>, cut to <paramref name="region"/> (screen pixels) when
    /// given: a sharp close-up at the screen's own resolution (up to the usual frame size), with hidden apps painted over
    /// as always. The region must lie on one display; it picks the display.
    /// </summary>
    public async Task<SentFrame?> CaptureNowAsync(string? deviceName, PixelRect? region, CancellationToken cancellationToken)
    {
        if (paused != PauseReasons.None)
        {
            return null;
        }

        var s = settings();
        if (region is { } r && deviceName is null)
        {
            deviceName = Displays.All().FirstOrDefault(d => d.Bounds.Contains(r.CenterX, r.CenterY))?.DeviceName;
        }

        var (display, reason) = deviceName is null
            ? ChooseDisplay(s)
            : (Displays.All().FirstOrDefault(d => string.Equals(d.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase))
                ?? throw new ArgumentException($"No display named {deviceName}.", nameof(deviceName)), FocusReason.Pinned);

        await captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            device ??= CaptureInterop.CreateDevice();
            using var once = new MonitorCapture(display.Handle, device);
            if (!await once.WaitForFrameAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return await ProcessAsync(once, display, reason, s, ChangePolicy.Always, region).ConfigureAwait(false);
        }
        finally
        {
            captureGate.Release();
        }
    }

    /// <summary>
    /// Captures the display Saraj streams and sends it now as the next frame (through <see cref="FrameSent"/>), so the
    /// model sees what an action did without waiting for the next tick. Keeps to the provider's limit of one frame a
    /// second: waits first if the last frame went out less than a second ago. Null while paused or if no frame came.
    /// </summary>
    public async Task<SentFrame?> SendNowAsync(CancellationToken cancellationToken)
    {
        if (paused != PauseReasons.None)
        {
            return null;
        }

        var s = settings();
        var (display, reason) = ChooseDisplay(s);
        SentFrame? frame;
        await captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var remaining = UntilNextFrameSlot();
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
            }

            device ??= CaptureInterop.CreateDevice();
            using var once = new MonitorCapture(display.Handle, device);
            if (!await once.WaitForFrameAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            frame = await ProcessAsync(once, display, reason, s, ChangePolicy.AlwaysAndCount).ConfigureAwait(false);
            if (frame is not null)
            {
                Interlocked.Exchange(ref lastSentAt, Stopwatch.GetTimestamp());
            }
        }
        finally
        {
            captureGate.Release();
        }

        if (frame is not null)
        {
            FrameSent?.Invoke(this, frame);
        }

        return frame;
    }

    /// <summary>
    /// Holds the regular stream back until disposed (it nests), so that while an action runs no frame takes the
    /// one-a-second slot the frame showing its result will need.
    /// </summary>
    public IDisposable Hold()
    {
        Interlocked.Increment(ref holds);
        return new HoldRelease(this);
    }

    /// <summary>
    /// Waits for the screen to stop changing (no new picture for <paramref name="still"/>, at most
    /// <paramref name="limit"/>), then sends a frame of it as the next one, like <see cref="SendNowAsync"/>. While the
    /// stream runs on that display it watches and reuses the stream's own capture, which is much quicker than starting
    /// a new one; otherwise it starts one. Returns the frame and how long settling took, or null while paused.
    /// </summary>
    public async Task<(SentFrame? Frame, TimeSpan Settled)> SendSettledAsync(TimeSpan still, TimeSpan limit, CancellationToken cancellationToken)
    {
        if (paused != PauseReasons.None)
        {
            return (null, TimeSpan.Zero);
        }

        var started = Stopwatch.GetTimestamp();
        var s = settings();
        var (display, reason) = ChooseDisplay(s);
        var stream = capture;
        if (stream is null || stream.IsClosed || captureDisplay?.DeviceName != display.DeviceName || captureDisplay.Handle != display.Handle)
        {
            await WaitForStillAsync(still, limit, cancellationToken).ConfigureAwait(false);
            return (await SendNowAsync(cancellationToken).ConfigureAwait(false), Stopwatch.GetElapsedTime(started));
        }

        // Settled means the picture itself stopped changing. New frames alone prove nothing: Windows also sends one
        // whenever a window hidden from capture repaints, and Saraj's own badge and waveform keep animating.
        var (settledPixels, settled) = await SettleAsync(stream, still, limit, started, cancellationToken).ConfigureAwait(false);
        SentFrame? frame = null;
        await captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var remaining = UntilNextFrameSlot();
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
            }

            if (ReferenceEquals(stream, capture) && !stream.IsClosed && (settledPixels is not null || stream.HasNewFrame))
            {
                // The settled picture is the one to send; a newer one replaces it only if the screen changed again.
                var newer = stream.HasNewFrame ? await stream.TakeLatestAsync().ConfigureAwait(false) : null;
                frame = await ProcessAsync(stream, display, reason, s, ChangePolicy.AlwaysAndCount, taken: newer ?? settledPixels).ConfigureAwait(false);
            }
            else
            {
                // Nothing new on the stream (or it moved on): take one picture the usual way.
                device ??= CaptureInterop.CreateDevice();
                using var once = new MonitorCapture(display.Handle, device);
                if (await once.WaitForFrameAsync(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false))
                {
                    frame = await ProcessAsync(once, display, reason, s, ChangePolicy.AlwaysAndCount).ConfigureAwait(false);
                }
            }

            if (frame is not null)
            {
                Interlocked.Exchange(ref lastSentAt, Stopwatch.GetTimestamp());
            }
        }
        finally
        {
            captureGate.Release();
        }

        if (frame is not null)
        {
            FrameSent?.Invoke(this, frame);
        }

        return (frame, settled);
    }

    /// <summary>
    /// Watches the stream's pictures until they stop changing for <paramref name="still"/> (or <paramref name="limit"/>
    /// passes since <paramref name="started"/>). A few slightly changed cells, such as a blinking text cursor, don't count.
    /// Returns the last picture taken (null if none came) and how long it took.
    /// </summary>
    private async Task<(CapturedPixels? Pixels, TimeSpan Settled)> SettleAsync(
        MonitorCapture stream, TimeSpan still, TimeSpan limit, long started, CancellationToken cancellationToken)
    {
        // Small, local changes (a blinking text cursor, a hover glow fading in) don't hold the step up.
        const int MinorCells = 4;
        const int MinorShade = 4;
        CapturedPixels? last = null;
        FrameSignature? previous = null;
        var lastChange = started;
        while (Stopwatch.GetElapsedTime(started) < limit)
        {
            await Task.Delay(SettlePoll, cancellationToken).ConfigureAwait(false);
            if (stream.HasNewFrame)
            {
                CapturedPixels? pixels = null;
                await captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (ReferenceEquals(stream, capture) && !stream.IsClosed)
                    {
                        pixels = await stream.TakeLatestAsync().ConfigureAwait(false);
                    }
                }
                finally
                {
                    captureGate.Release();
                }

                if (pixels is null)
                {
                    break; // the stream moved to another display meanwhile
                }

                var signature = FrameSignature.Compute(pixels.Bgra, pixels.Width, pixels.Height, pixels.Stride);
                if (previous is null || signature.ChangedCells(previous, MinorShade) > MinorCells)
                {
                    lastChange = Stopwatch.GetTimestamp();
                }

                previous = signature;
                last = pixels;
            }

            if (Stopwatch.GetElapsedTime(lastChange) >= still)
            {
                break;
            }
        }

        return (last, Stopwatch.GetElapsedTime(started));
    }

    /// <summary>A frame (such as a close-up) went to the model another way: the next one keeps a second's gap from it.</summary>
    public void NoteFrameSent() => Interlocked.Exchange(ref lastSentAt, Stopwatch.GetTimestamp());

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await ReleaseCaptureAsync().ConfigureAwait(false);
        device?.Dispose();
        device = null;
        captureGate.Dispose();
    }

    private sealed class HoldRelease(ScreenStreamer streamer) : IDisposable
    {
        private int released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref released, 1) == 0)
            {
                Interlocked.Decrement(ref streamer.holds);
            }
        }
    }

    private enum ChangePolicy
    {
        /// <summary>Always made, and not counted as streamed (screenshots and close-ups the model asked for).</summary>
        Always,

        /// <summary>Skipped when it looks like the last frame sent (the 1-a-second stream).</summary>
        OnlyIfChanged,

        /// <summary>Always made and counted as streamed, so the stream doesn't send the same picture again.</summary>
        AlwaysAndCount,
    }

    /// <summary>How long until the next frame may go out, keeping at least a second between frames.</summary>
    private TimeSpan UntilNextFrameSlot()
    {
        var last = Interlocked.Read(ref lastSentAt);
        return last == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(1 / CaptureSettings.MaxFramesPerSecond) - Stopwatch.GetElapsedTime(last);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            var s = settings();
            if (paused == PauseReasons.None)
            {
                try
                {
                    await TickAsync(s, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Log.Error("Screen capture failed; retrying.", ex);
                    SetStatus($"Capture error: {ex.Message}");
                    await ReleaseCaptureAsync().ConfigureAwait(false);
                }
            }

            var wait = Interval(s) - Stopwatch.GetElapsedTime(started);
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task TickAsync(CaptureSettings s, CancellationToken cancellationToken)
    {
        // While an action runs, the stream holds off: the frame taken once it's done shows the result, and it gets the
        // one-a-second slot without waiting.
        if (Volatile.Read(ref holds) > 0)
        {
            return;
        }

        var (display, reason) = ChooseDisplay(s);

        await captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var justStarted = false;
            if (capture is null || capture.IsClosed || captureDisplay?.DeviceName != display.DeviceName || captureDisplay.Handle != display.Handle)
            {
                capture?.Dispose();
                device ??= CaptureInterop.CreateDevice();
                capture = new MonitorCapture(display.Handle, device);
                captureDisplay = display;
                justStarted = true;
                SetStatus($"Streaming {display.FriendlyName} ({Describe(reason)})");
                Log.Info($"Streaming {display.FriendlyName} {display.Bounds} ({reason}).");
            }

            if (justStarted)
            {
                await capture.WaitForFrameAsync(TimeSpan.FromSeconds(1), cancellationToken).ConfigureAwait(false);
            }

            if (!capture.HasNewFrame)
            {
                Interlocked.Increment(ref noNewFrame);
                return;
            }

            // Never send two frames closer together than the frame interval, even when a tick ran late.
            if (lastSentAt != 0)
            {
                var remaining = Interval(s) - Stopwatch.GetElapsedTime(lastSentAt);
                if (remaining > TimeSpan.Zero)
                {
                    await Task.Delay(remaining, cancellationToken).ConfigureAwait(false);
                }
            }

            // An action may have started during that wait: its result's frame needs the slot.
            if (Volatile.Read(ref holds) > 0)
            {
                return;
            }

            var policy = s.SkipUnchangedFrames ? ChangePolicy.OnlyIfChanged : ChangePolicy.Always;
            var frame = await ProcessAsync(capture, display, reason, s, policy).ConfigureAwait(false);
            if (frame is not null)
            {
                lastSentAt = Stopwatch.GetTimestamp();
                FrameSent?.Invoke(this, frame);
            }
        }
        finally
        {
            captureGate.Release();
        }
    }

    /// <param name="taken">Pixels already copied from <paramref name="source"/>, used as they are when nothing needs hiding.</param>
    private async Task<SentFrame?> ProcessAsync(
        MonitorCapture source, DisplayInfo display, FocusReason reason, CaptureSettings s, ChangePolicy policy, PixelRect? crop = null, CapturedPixels? taken = null)
    {
        var blockList = BlockList.From(s);
        if (!blockList.IsEmpty)
        {
            // Hiding needs a picture taken between two window listings (below), not one taken earlier.
            taken = null;
        }

        // A captured frame shows windows where they were a frame or two earlier, so the window list read now
        // can be ahead of the picture. When something must be hidden, list the windows, then wait for a frame
        // drawn after that, copy it, and list them again: the picture then shows every window somewhere
        // between its two listed positions, and the masks cover both and the path between.
        // Hidden windows' positions are also sampled each time a frame arrives during the wait, so a window
        // that changes direction mid-capture is covered at the far end of its swing too.
        var waitStarted = Stopwatch.GetTimestamp();
        IReadOnlyList<TopLevelWindow>? before = null;
        var paths = new Dictionary<IntPtr, PixelRect>();
        if (!blockList.IsEmpty)
        {
            before = WindowList.Snapshot();
            var hidden = before.Where(w => blockList.IsBlocked(w.ProcessPath, w.Title)).Select(w => w.Handle).ToList();
            var listed = Stopwatch.GetTimestamp();
            await source.WaitForFrameDrawnAfterAsync(
                listed + (long)(FrameLag.TotalSeconds * Stopwatch.Frequency),
                StillScreenWait,
                FreshFrameLimit,
                hidden.Count == 0 ? null : () => TrackPaths(hidden, paths)).ConfigureAwait(false);
            TrackPaths(hidden, paths);
        }

        var started = Stopwatch.GetTimestamp();
        var pixels = taken ?? await source.TakeLatestAsync().ConfigureAwait(false);
        if (pixels is null)
        {
            Interlocked.Increment(ref noNewFrame);
            return null;
        }

        var copied = Stopwatch.GetTimestamp();
        var maskedAreas = 0;
        if (before is not null)
        {
            var after = WindowList.Snapshot();
            var screenMasks = MaskPlanner.Plan(display.Bounds, Layers(before, blockList))
                .Concat(MaskPlanner.Plan(display.Bounds, Layers(after, blockList)))
                .Concat(MaskPlanner.Plan(display.Bounds, SweptLayers(before, after, paths, blockList)));
            var masks = MaskPlanner.ToFrame(screenMasks, new FrameGeometry(display.Bounds, pixels.Width, pixels.Height));
            PixelBuffer.Mask(pixels.Bgra, pixels.Width, pixels.Height, pixels.Stride, masks);
            maskedAreas = masks.Count;
        }

        var signature = FrameSignature.Compute(pixels.Bgra, pixels.Width, pixels.Height, pixels.Stride);
        if (policy == ChangePolicy.OnlyIfChanged && !changes.HasChanged(signature, display.DeviceName))
        {
            Interlocked.Increment(ref skippedUnchanged);
            return null;
        }

        var masked = Stopwatch.GetTimestamp();
        var shown = display.Bounds;
        if (crop is { } wanted)
        {
            (pixels, shown) = Crop(pixels, display.Bounds, wanted);
        }

        var (width, height) = FrameSizing.Fit(pixels.Width, pixels.Height, s.LongEdge);
        var jpeg = await JpegEncoder.EncodeAsync(pixels.Bgra, pixels.Width, pixels.Height, width, height, s.JpegQuality)
            .ConfigureAwait(false);
        var encoded = Stopwatch.GetTimestamp();

        if (policy != ChangePolicy.Always)
        {
            changes.MarkSent(signature, display.DeviceName);
            Interlocked.Increment(ref sent);
            Interlocked.Add(ref bytesSent, jpeg.Length);
        }

        return new SentFrame(
            jpeg,
            new FrameGeometry(shown, width, height),
            display,
            reason,
            maskedAreas,
            pixels.CapturedAt,
            new FrameTimings(
                Stopwatch.GetElapsedTime(waitStarted, started),
                Stopwatch.GetElapsedTime(started, copied),
                Stopwatch.GetElapsedTime(copied, masked),
                Stopwatch.GetElapsedTime(masked, encoded)));
    }

    /// <summary>
    /// Waits until the screen has been still for <paramref name="still"/> (Windows delivered no new frame), up to
    /// <paramref name="limit"/>. The pointer isn't counted. True once still; false if it kept changing.
    /// </summary>
    public async Task<bool> WaitForStillAsync(TimeSpan still, TimeSpan limit, CancellationToken cancellationToken)
    {
        if (paused != PauseReasons.None)
        {
            await Task.Delay(still, cancellationToken).ConfigureAwait(false);
            return true;
        }

        var (display, _) = ChooseDisplay(settings());
        IDirect3DDevice shared;
        await captureGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            shared = device ??= CaptureInterop.CreateDevice();
        }
        finally
        {
            captureGate.Release();
        }

        // A second, cursor-free capture of the same display, so streaming carries on meanwhile.
        try
        {
            using var watch = new MonitorCapture(display.Handle, shared, showCursor: false);
            await watch.WaitForFrameAsync(TimeSpan.FromMilliseconds(500), cancellationToken).ConfigureAwait(false);
            var started = Stopwatch.GetTimestamp();
            while (true)
            {
                var before = watch.Arrivals;
                await Task.Delay(still, cancellationToken).ConfigureAwait(false);
                if (watch.Arrivals == before)
                {
                    return true;
                }

                if (Stopwatch.GetElapsedTime(started) >= limit)
                {
                    return false;
                }
            }
        }
        catch (Exception ex) when (ex is ObjectDisposedException or System.Runtime.InteropServices.COMException)
        {
            Log.Warn($"Couldn't watch the screen for changes ({ex.Message}); carrying on as if it had settled.");
            return true;
        }
    }

    /// <summary>Cuts a screen region out of a display's pixels. Returns the pixels and the screen area they show.</summary>
    private static (CapturedPixels Pixels, PixelRect Shown) Crop(CapturedPixels pixels, PixelRect display, PixelRect region)
    {
        var area = region.Intersect(display);
        if (area.IsEmpty)
        {
            return (pixels, display);
        }

        var scaleX = pixels.Width / (double)display.Width;
        var scaleY = pixels.Height / (double)display.Height;
        var left = Math.Clamp((int)((area.Left - display.Left) * scaleX), 0, pixels.Width - 1);
        var top = Math.Clamp((int)((area.Top - display.Top) * scaleY), 0, pixels.Height - 1);
        var width = Math.Clamp((int)Math.Ceiling(area.Width * scaleX), 1, pixels.Width - left);
        var height = Math.Clamp((int)Math.Ceiling(area.Height * scaleY), 1, pixels.Height - top);
        var cut = new byte[width * height * 4];
        for (var row = 0; row < height; row++)
        {
            Buffer.BlockCopy(pixels.Bgra, ((top + row) * pixels.Stride) + (left * 4), cut, row * width * 4, width * 4);
        }

        return (new CapturedPixels(cut, width, height, pixels.CapturedAt), area);
    }

    private static TimeSpan Interval(CaptureSettings s) =>
        TimeSpan.FromSeconds(1 / Math.Clamp(s.FramesPerSecond, CaptureSettings.MinFramesPerSecond, CaptureSettings.MaxFramesPerSecond));

    /// <summary>
    /// Windows as they were somewhere between two listings: a window that moved covers its whole path and
    /// counts as see-through, since what it hid during the move isn't known. Over-masking is the safe side.
    /// </summary>
    private static IEnumerable<WindowLayer> SweptLayers(
        IReadOnlyList<TopLevelWindow> before,
        IReadOnlyList<TopLevelWindow> after,
        Dictionary<IntPtr, PixelRect> paths,
        BlockList blockList)
    {
        var earlier = new Dictionary<IntPtr, PixelRect>();
        foreach (var w in before)
        {
            earlier.TryAdd(w.Handle, w.Bounds);
        }

        foreach (var w in after)
        {
            var hasEarlier = earlier.TryGetValue(w.Handle, out var was);
            var hasPath = paths.TryGetValue(w.Handle, out var path);

            // A hidden window can swing away and back between the two listings, so its sampled path counts too.
            var moved = (hasEarlier && was != w.Bounds) || (hasPath && path != w.Bounds);
            var from = (hasPath, hasEarlier) switch
            {
                (true, true) => MaskPlanner.Sweep(path, was, 0),
                (true, false) => path,
                (false, true) => was,
                _ => w.Bounds,
            };
            yield return new WindowLayer(
                moved ? MaskPlanner.Sweep(from, w.Bounds, SweepMargin) : w.Bounds,
                Blocked: blockList.IsBlocked(w.ProcessPath, w.Title),
                Opaque: !moved && !w.ExcludedFromCapture && !w.SeeThrough);
        }
    }

    /// <summary>Grows each hidden window's path box to include where the window is right now.</summary>
    private static void TrackPaths(List<IntPtr> hidden, Dictionary<IntPtr, PixelRect> paths)
    {
        foreach (var handle in hidden)
        {
            if (WindowList.Bounds(handle) is { } now)
            {
                paths[handle] = paths.TryGetValue(handle, out var box) ? MaskPlanner.Sweep(box, now, 0) : now;
            }
        }
    }

    private static IEnumerable<WindowLayer> Layers(IReadOnlyList<TopLevelWindow> windows, BlockList blockList) =>
        windows.Select(w => new WindowLayer(
            w.Bounds,
            Blocked: blockList.IsBlocked(w.ProcessPath, w.Title),
            Opaque: !w.ExcludedFromCapture && !w.SeeThrough));

    private (DisplayInfo Display, FocusReason Reason) ChooseDisplay(CaptureSettings s)
    {
        var displays = Displays.All();
        var (foreground, isSaraj) = WindowList.Foreground();
        var (name, reason) = FocusDisplayPolicy.Choose(
            displays.Select(d => d.DeviceName).ToList(),
            (displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0]).DeviceName,
            DisplayOverride ?? s.PinnedDisplay,
            foreground == IntPtr.Zero ? null : Displays.FromWindow(foreground).DeviceName,
            isSaraj,
            Displays.UnderCursor().DeviceName,
            captureDisplay?.DeviceName);

        return (displays.First(d => string.Equals(d.DeviceName, name, StringComparison.OrdinalIgnoreCase)), reason);
    }

    private async Task ReleaseCaptureAsync()
    {
        await captureGate.WaitAsync().ConfigureAwait(false);
        try
        {
            capture?.Dispose();
            capture = null;
            captureDisplay = null;
        }
        finally
        {
            captureGate.Release();
        }
    }

    private void SetStatus(string status)
    {
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    private static string Describe(FocusReason reason) => reason switch
    {
        FocusReason.Pinned => "pinned",
        FocusReason.ActiveWindow => "has the active window",
        FocusReason.MousePointer => "has the pointer",
        FocusReason.Previous => "kept while you use Saraj",
        _ => "primary",
    };
}
