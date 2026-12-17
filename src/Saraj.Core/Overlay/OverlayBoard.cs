using Saraj.Core.Actions;
using Saraj.Core.Layout;

namespace Saraj.Core.Overlay;

/// <summary>Draws something on the overlay. Needs no input, so it's allowed in teach mode.</summary>
public sealed record DrawAction(OverlayItem Item) : AgentAction
{
    public override string Describe() => $"draw a {Item.Kind}";
}

/// <summary>Changes the colours or size of a drawing; null leaves that part as it is.</summary>
public sealed record RestyleAction(string Id, string? TextColor, string? Background, TextSize? Size, string? Color) : AgentAction
{
    public override string Describe() => $"restyle {Id}";
}

/// <summary>Removes one drawing, or all of them when <see cref="Id"/> is null.</summary>
public sealed record ClearAction(string? Id) : AgentAction
{
    public override string Describe() => Id is null ? "clear all drawings" : $"clear {Id}";
}

/// <summary>Teach mode (point and explain; you do the clicking) or do mode (Saraj acts).</summary>
public sealed record SetModeAction(bool Teach) : AgentAction
{
    public override string Describe() => Teach ? "switch to teach mode" : "switch to do mode";
}

/// <summary>
/// The drawings on screen. Each gets a short id ("d3") the model can restyle or clear, and an X at its top-left
/// corner for you. Safe to use from any thread.
/// </summary>
public sealed class OverlayBoard
{
    public const int MaxItems = 40;

    /// <summary>The floating answer text, replaced on each reply.</summary>
    public const string AnswerId = "answer";

    private readonly Lock gate = new();
    private readonly List<OverlayItem> items = [];
    private int next = 1;

    /// <summary>Raised after any change, off the UI thread.</summary>
    public event EventHandler? Changed;

    public IReadOnlyList<OverlayItem> Items
    {
        get
        {
            lock (gate)
            {
                return items.ToList();
            }
        }
    }

    public string Add(OverlayItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        string id;
        lock (gate)
        {
            id = string.IsNullOrEmpty(item.Id) ? $"d{next++}" : item.Id;
            items.RemoveAll(i => i.Id == id);
            items.Add(item with { Id = id });
            while (items.Count > MaxItems)
            {
                items.RemoveAt(0); // the oldest goes first
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return id;
    }

    public bool Remove(string id)
    {
        bool removed;
        lock (gate)
        {
            removed = items.RemoveAll(i => i.Id == id) > 0;
        }

        if (removed)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return removed;
    }

    public int Clear()
    {
        int count;
        lock (gate)
        {
            count = items.Count;
            items.Clear();
        }

        if (count > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return count;
    }

    /// <summary>Applies a restyle. False when there's no such drawing.</summary>
    public bool Restyle(RestyleAction change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (gate)
        {
            var index = items.FindIndex(i => i.Id == change.Id);
            if (index < 0)
            {
                return false;
            }

            items[index] = items[index] switch
            {
                TextItem t => t with { Style = Apply(t.Style, change) },
                PanelItem p => p with { Style = Apply(p.Style, change) },
                DiagramItem d => d with { Style = Apply(d.Style, change) },
                CircleItem c when change.Color is { } color => c with { Color = color },
                BoxItem b when change.Color is { } color => b with { Color = color },
                ArrowItem a when change.Color is { } color => a with { Color = color },
                PathItem p when change.Color is { } color => p with { Color = color },
                var unchanged => unchanged,
            };
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private static OverlayStyle Apply(OverlayStyle style, RestyleAction change) => style with
    {
        TextColor = change.TextColor ?? change.Color ?? style.TextColor,
        Background = change.Background ?? style.Background,
        Size = change.Size ?? style.Size,
    };
}

/// <summary>Placing text boxes on a display.</summary>
public static class OverlayPlacement
{
    /// <summary>A box of the given size with its top-left at the point, moved inside the display if it would spill over.</summary>
    public static PixelRect Fit(int left, int top, int width, int height, PixelRect display, int margin = 8)
    {
        width = Math.Min(width, display.Width - (2 * margin));
        height = Math.Min(height, display.Height - (2 * margin));
        var x = Math.Clamp(left, display.Left + margin, display.Right - margin - width);
        var y = Math.Clamp(top, display.Top + margin, display.Bottom - margin - height);
        return new PixelRect(x, y, width, height);
    }

    /// <summary>Centred near the top of the display, below where the panel usually sits.</summary>
    public static PixelRect TopCentre(int width, int height, PixelRect display) =>
        Fit(display.CenterX - (width / 2), display.Top + (display.Height / 8), width, height, display);

    public static PixelRect Centre(int width, int height, PixelRect display) =>
        Fit(display.CenterX - (width / 2), display.CenterY - (height / 2), width, height, display);
}
