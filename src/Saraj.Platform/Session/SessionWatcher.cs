using Microsoft.Win32;

namespace Saraj.Platform.Session;

/// <summary>
/// Tells Saraj when Windows locks or the session goes away (remote disconnect, sign-out), so it stops
/// seeing and hearing. Events are raised on a background thread.
/// </summary>
public sealed class SessionWatcher : IDisposable
{
    public SessionWatcher()
    {
        SystemEvents.SessionSwitch += OnSessionSwitch;
    }

    /// <summary>Raised with true when the screen locks or the session disconnects, and false when it's back.</summary>
    public event EventHandler<bool>? LockChanged;

    public bool IsLocked { get; private set; }

    public void Dispose() => SystemEvents.SessionSwitch -= OnSessionSwitch;

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        bool? locked = e.Reason switch
        {
            SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect or SessionSwitchReason.SessionLogoff => true,
            SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect
                or SessionSwitchReason.RemoteConnect or SessionSwitchReason.SessionLogon => false,
            _ => null,
        };

        if (locked is { } value && value != IsLocked)
        {
            IsLocked = value;
            LockChanged?.Invoke(this, value);
        }
    }
}
