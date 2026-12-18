using System.Runtime.InteropServices;
using Saraj.Core.Logging;
using Windows.System.Power;

namespace Saraj.Platform.Power;

/// <summary>Whether Windows battery saver (energy saver) is on, and when that changes.</summary>
public sealed class BatterySaver : IDisposable
{
    private bool disposed;

    public BatterySaver()
    {
        try
        {
            IsOn = PowerManager.EnergySaverStatus == EnergySaverStatus.On;
            PowerManager.EnergySaverStatusChanged += OnChanged;
            Available = true;
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or TypeLoadException)
        {
            Log.Warn($"Battery saver status isn't available: {ex.Message}");
        }
    }

    /// <summary>Raised on a background thread with the new state.</summary>
    public event EventHandler<bool>? Changed;

    public bool IsOn { get; private set; }

    /// <summary>False when Windows couldn't say (then <see cref="IsOn"/> stays false).</summary>
    public bool Available { get; }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        if (Available)
        {
            PowerManager.EnergySaverStatusChanged -= OnChanged;
        }
    }

    private void OnChanged(object? sender, object e)
    {
        var on = PowerManager.EnergySaverStatus == EnergySaverStatus.On;
        if (on != IsOn)
        {
            IsOn = on;
            Log.Info($"Battery saver turned {(on ? "on" : "off")}.");
            Changed?.Invoke(this, on);
        }
    }
}
