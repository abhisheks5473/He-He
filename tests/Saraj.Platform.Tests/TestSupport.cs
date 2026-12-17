using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows.Forms;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Saraj.Platform.Tests;

internal static partial class TestSupport
{
    public const string DesktopTestsVariable = "SARAJ_DESKTOP_TESTS";

    /// <summary>
    /// Tests that capture the real screen or open windows run only when SARAJ_DESKTOP_TESTS=1, so CI and
    /// a plain "dotnet test" never take screenshots of your desktop.
    /// </summary>
    public static void RequireDesktop() =>
        Assert.SkipUnless(
            Environment.GetEnvironmentVariable(DesktopTestsVariable) == "1",
            $"Desktop test: set {DesktopTestsVariable}=1 to run it (it captures the screen and briefly shows a window).");

    /// <summary>Runs before any test: physical pixels everywhere, as in the app (which sets this in its manifest).</summary>
    [ModuleInitializer]
    internal static void UsePhysicalPixels() => SetProcessDpiAwarenessContext(new IntPtr(-4));

    public static async Task<(byte[] Bgra, int Width, int Height)> DecodeAsync(byte[] jpeg)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(jpeg.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        return (pixels, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    public static (int R, int G, int B) PixelAt(byte[] bgra, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        return (bgra[i + 2], bgra[i + 1], bgra[i]);
    }

    public static bool Near((int R, int G, int B) actual, (int R, int G, int B) expected, int tolerance = 16) =>
        Math.Abs(actual.R - expected.R) <= tolerance
        && Math.Abs(actual.G - expected.G) <= tolerance
        && Math.Abs(actual.B - expected.B) <= tolerance;

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetProcessDpiAwarenessContext(IntPtr value);
}

/// <summary>A borderless, solid-colour, topmost window on its own UI thread, for capture tests.</summary>
internal sealed class SolidWindow : IDisposable
{
    private readonly Thread thread;
    private Form? form;

    public SolidWindow(string title, System.Drawing.Rectangle bounds, System.Drawing.Color color, bool excludeFromCapture = false)
    {
        using var shown = new ManualResetEventSlim();
        thread = new Thread(() =>
        {
            form = new Form
            {
                Text = title,
                BackColor = color,
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Bounds = bounds,
                TopMost = true,
                ShowInTaskbar = false,
            };
            form.Shown += (_, _) =>
            {
                if (excludeFromCapture)
                {
                    Saraj.Platform.Windowing.WindowTools.ExcludeFromCapture(form.Handle);
                }

                // Only a process's first window gets activated and lands on top; later ones are shown behind the
                // active app unless they are raised explicitly to the top of the always-on-top band.
                RaiseToTop(form.Handle);

                Handle = form.Handle;
                shown.Set();
            };
            Application.Run(form);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!shown.Wait(TimeSpan.FromSeconds(10)))
        {
            throw new TimeoutException("The test window didn't appear.");
        }

        // Let the compositor put it on screen.
        Thread.Sleep(500);
    }

    private const uint SwpNoSize = 0x0001, SwpNoMove = 0x0002, SwpNoActivate = 0x0010, SwpShowWindow = 0x0040;

    public IntPtr Handle { get; private set; }

    /// <summary>For diagnostics: whether the form says it is shown, read on its own thread.</summary>
    public bool IsVisibleNow => form is { IsDisposed: false } f && (bool)f.Invoke(() => f.Visible && f.WindowState != FormWindowState.Minimized);

    /// <summary>Moves the window without waiting, as a mouse drag would.</summary>
    public void MoveTo(int x, int y)
    {
        if (form is { IsDisposed: false, IsHandleCreated: true })
        {
            form.BeginInvoke(() => form.Location = new System.Drawing.Point(x, y));
        }
    }

    public void Dispose()
    {
        if (form is { IsDisposed: false })
        {
            form.Invoke(form.Close);
        }

        thread.Join(TimeSpan.FromSeconds(5));
    }

    private static void RaiseToTop(IntPtr hwnd) =>
        SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}
