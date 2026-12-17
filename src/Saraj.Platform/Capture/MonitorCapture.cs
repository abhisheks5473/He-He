using System.Runtime.InteropServices.WindowsRuntime;
using Saraj.Core.Logging;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;

namespace Saraj.Platform.Capture;

/// <summary>Raw pixels of one captured frame, top row first, 4 bytes per pixel (BGRA), rows packed.</summary>
public sealed record CapturedPixels(byte[] Bgra, int Width, int Height, DateTimeOffset CapturedAt)
{
    public int Stride => Width * 4;
}

/// <summary>
/// Captures one monitor with Windows.Graphics.Capture. Windows only delivers a frame when something on the
/// screen changed, and this keeps just the newest one, so taking a frame once a second always gets
/// current pixels. Windows that opted out of capture (Saraj's own included) are left out by the OS.
/// </summary>
public sealed class MonitorCapture : IDisposable
{
    private const DirectXPixelFormat Format = DirectXPixelFormat.B8G8R8A8UIntNormalized;

    private readonly IDirect3DDevice device;
    private readonly GraphicsCaptureItem item;
    private readonly Direct3D11CaptureFramePool pool;
    private readonly GraphicsCaptureSession session;
    private readonly Lock gate = new();
    private readonly SemaphoreSlim frameSignal = new(0);
    private Windows.Graphics.SizeInt32 poolSize;
    private Direct3D11CaptureFrame? latest;
    private bool disposed;
    private long arrivals;

    public MonitorCapture(IntPtr monitor, IDirect3DDevice device, bool showCursor = true)
    {
        this.device = device;
        item = CaptureInterop.CreateItemForMonitor(monitor);
        poolSize = item.Size;
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, Format, 2, poolSize);
        pool.FrameArrived += OnFrameArrived;
        item.Closed += (_, _) => IsClosed = true;

        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = showCursor;
        TryHideCaptureBorder(session);
        session.StartCapture();
    }

    /// <summary>How many frames have arrived. Windows sends a frame only when something on screen changed.</summary>
    public long Arrivals => Interlocked.Read(ref arrivals);

    /// <summary>The monitor was disconnected or capture was stopped by the system.</summary>
    public bool IsClosed { get; private set; }

    /// <summary>True when a frame arrived that hasn't been taken yet.</summary>
    public bool HasNewFrame
    {
        get
        {
            lock (gate)
            {
                return latest is not null;
            }
        }
    }

    public static bool IsSupported() => GraphicsCaptureSession.IsSupported();

    /// <summary>Waits up to <paramref name="timeout"/> for a frame, for a capture that has just started.</summary>
    public async Task<bool> WaitForFrameAsync(TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (HasNewFrame)
        {
            return true;
        }

        await frameSignal.WaitAsync(timeout, cancellationToken).ConfigureAwait(false);
        return HasNewFrame;
    }

    /// <summary>
    /// Waits until the newest frame was drawn at or after <paramref name="timestamp"/> (a
    /// <see cref="System.Diagnostics.Stopwatch"/> timestamp). Gives up with false when no new frame at all arrives
    /// within <paramref name="quiet"/>: the screen is still, so the frame already on hand shows it. While frames keep
    /// arriving it waits up to <paramref name="limit"/>, and false then means the frame on hand may be older.
    /// </summary>
    public async Task<bool> WaitForFrameDrawnAfterAsync(
        long timestamp, TimeSpan quiet, TimeSpan limit, Action? onWake = null, CancellationToken cancellationToken = default)
    {
        var target = ToSystemRelativeTime(timestamp);
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var arrivalsAtStart = Interlocked.Read(ref arrivals);
        while (true)
        {
            // Runs about once per new frame, so a caller can sample window positions as often as the screen changes.
            onWake?.Invoke();
            lock (gate)
            {
                if (latest is not null && latest.SystemRelativeTime >= target)
                {
                    return true;
                }
            }

            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started);
            var stillScreen = Interlocked.Read(ref arrivals) == arrivalsAtStart;
            var remaining = (stillScreen ? quiet : limit) - elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            await frameSignal.WaitAsync(remaining, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Frames are stamped with the same performance counter as <see cref="System.Diagnostics.Stopwatch"/>,
    /// in 100 ns units.
    /// </summary>
    internal static TimeSpan ToSystemRelativeTime(long timestamp) =>
        TimeSpan.FromTicks((long)((Int128)timestamp * TimeSpan.TicksPerSecond / System.Diagnostics.Stopwatch.Frequency));

    /// <summary>
    /// Copies the newest frame's pixels to memory and releases the frame. Null when nothing changed on
    /// screen since the last call.
    /// </summary>
    public async Task<CapturedPixels?> TakeLatestAsync()
    {
        Direct3D11CaptureFrame? frame;
        lock (gate)
        {
            frame = latest;
            latest = null;
        }

        if (frame is null)
        {
            return null;
        }

        using (frame)
        {
            var capturedAt = DateTimeOffset.Now;
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Premultiplied);
            var bytes = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyToBuffer(bytes.AsBuffer());
            return new CapturedPixels(bytes, bitmap.PixelWidth, bitmap.PixelHeight, capturedAt);
        }
    }

    public void Dispose()
    {
        Direct3D11CaptureFrame? pending;
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            pending = latest;
            latest = null;
        }

        pool.FrameArrived -= OnFrameArrived;
        pending?.Dispose();
        session.Dispose();
        pool.Dispose();
        frameSignal.Dispose();
    }

    private static void TryHideCaptureBorder(GraphicsCaptureSession session)
    {
        try
        {
            // Saraj shows its own indicator; the yellow capture border is only drawn if this isn't allowed.
            session.IsBorderRequired = false;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or NotSupportedException or InvalidCastException or System.Runtime.InteropServices.COMException)
        {
            Log.Debug($"Capture border stays on: {ex.Message}");
        }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        var frame = sender.TryGetNextFrame();
        if (frame is null)
        {
            return;
        }

        if (frame.ContentSize.Width != poolSize.Width || frame.ContentSize.Height != poolSize.Height)
        {
            // The display changed resolution: rebuild the buffers at the new size and wait for the next frame.
            poolSize = frame.ContentSize;
            frame.Dispose();
            pool.Recreate(device, Format, 2, poolSize);
            return;
        }

        Direct3D11CaptureFrame? replaced;
        lock (gate)
        {
            if (disposed)
            {
                frame.Dispose();
                return;
            }

            replaced = latest;
            latest = frame;
        }

        Interlocked.Increment(ref arrivals);
        replaced?.Dispose();
        if (frameSignal.CurrentCount == 0)
        {
            frameSignal.Release();
        }
    }
}
