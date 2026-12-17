using System.Windows.Threading;
using Saraj.Core.Logging;
using Saraj.Core.Overlay;
using Saraj.Platform.Display;
using Saraj.Platform.Input;

namespace Saraj.App.Overlay;

/// <summary>
/// Keeps the overlay windows in step with the drawings: one click-through window per display that has drawings
/// (or the acting glow), an X for each drawing, and the activity badge. Runs its window work on the UI thread.
/// </summary>
internal sealed class OverlayHost : IDisposable
{
    private readonly OverlayBoard board;
    private readonly Dispatcher dispatcher;
    private readonly Dictionary<string, OverlayWindow> windows = [];
    private readonly Dictionary<string, CloseButtonWindow> closers = [];
    private BadgeWindow? badge;
    private BadgeState badgeState = BadgeState.Hidden;
    private bool refreshQueued;

    public OverlayHost(OverlayBoard board, Dispatcher dispatcher)
    {
        this.board = board;
        this.dispatcher = dispatcher;
        board.Changed += (_, _) => QueueRefresh();
    }

    /// <summary>Sets the badge (and the acting glow). Safe from any thread.</summary>
    public void SetActivity(BadgeState state)
    {
        if (state == badgeState)
        {
            return;
        }

        badgeState = state;
        QueueRefresh();
    }

    public void Dispose()
    {
        dispatcher.Invoke(() =>
        {
            foreach (var window in windows.Values.Cast<OverlayWindowBase>().Concat(closers.Values))
            {
                window.Close();
            }

            badge?.Close();
            windows.Clear();
            closers.Clear();
        });
    }

    private void QueueRefresh()
    {
        lock (windows)
        {
            if (refreshQueued)
            {
                return;
            }

            refreshQueued = true;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Render, Refresh);
    }

    private void Refresh()
    {
        lock (windows)
        {
            refreshQueued = false;
        }

        try
        {
            var displays = Displays.All();
            var working = WorkingDisplay(displays);
            var items = board.Items;
            var byDisplay = items
                .GroupBy(i => (displays.FirstOrDefault(d => d.Bounds.Contains(i.Bounds.CenterX, i.Bounds.CenterY)) ?? Displays.FromPoint(i.Bounds.CenterX, i.Bounds.CenterY)).DeviceName)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<OverlayItem>)g.ToList());
            var glowOn = badgeState == BadgeState.Acting ? working.DeviceName : null;

            var placed = new Dictionary<string, Saraj.Core.Layout.PixelRect>();
            foreach (var display in displays)
            {
                var mine = byDisplay.TryGetValue(display.DeviceName, out var list) ? list : [];
                var glow = glowOn == display.DeviceName;
                if (mine.Count == 0 && !glow)
                {
                    if (windows.Remove(display.DeviceName, out var unused))
                    {
                        unused.Close();
                    }

                    continue;
                }

                if (!windows.TryGetValue(display.DeviceName, out var window))
                {
                    window = new OverlayWindow(display);
                    windows[display.DeviceName] = window;
                }

                foreach (var (id, rect) in window.Draw(display, mine, glow))
                {
                    placed[id] = rect;
                }
            }

            // Windows for displays that went away.
            foreach (var gone in windows.Keys.Where(k => displays.All(d => d.DeviceName != k)).ToList())
            {
                windows[gone].Close();
                windows.Remove(gone);
            }

            UpdateClosers(placed, displays);
            badge ??= new BadgeWindow();
            badge.Show(badgeState, working);
        }
        catch (InvalidOperationException ex)
        {
            Log.Error("The overlay couldn't be drawn.", ex);
        }
    }

    private void UpdateClosers(Dictionary<string, Saraj.Core.Layout.PixelRect> placed, IReadOnlyList<DisplayInfo> displays)
    {
        foreach (var stale in closers.Keys.Where(id => !placed.ContainsKey(id)).ToList())
        {
            closers[stale].Close();
            closers.Remove(stale);
        }

        foreach (var (id, rect) in placed)
        {
            if (!closers.TryGetValue(id, out var closer))
            {
                closer = new CloseButtonWindow(id, removed =>
                {
                    Log.Info($"Drawing {removed} closed by you.");
                    board.Remove(removed);
                });
                closers[id] = closer;
            }

            var scale = (displays.FirstOrDefault(d => d.Bounds.Contains(rect.Left, rect.Top)) ?? Displays.FromPoint(rect.Left, rect.Top)).Scale;
            closer.PlaceAt(rect, scale);
        }
    }

    /// <summary>The display you're working on: where the last app you used (not Saraj) is.</summary>
    private static DisplayInfo WorkingDisplay(IReadOnlyList<DisplayInfo> displays)
    {
        var window = ForegroundTracker.LastOtherWindow;
        return window != IntPtr.Zero ? Displays.FromWindow(window) : displays.FirstOrDefault(d => d.IsPrimary) ?? displays[0];
    }
}
