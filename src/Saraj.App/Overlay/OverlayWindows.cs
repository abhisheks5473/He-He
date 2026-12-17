using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Saraj.Core;
using Saraj.Core.Layout;
using Saraj.Core.Overlay;
using Saraj.Platform.Display;
using Saraj.Platform.Windowing;

namespace Saraj.App.Overlay;

/// <summary>Shared set-up: topmost, borderless, never activated, kept out of screen capture.</summary>
internal abstract class OverlayWindowBase : Window
{
    private readonly bool clickThrough;

    protected OverlayWindowBase(bool clickThrough)
    {
        this.clickThrough = clickThrough;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Focusable = false;
        SourceInitialized += (_, _) =>
        {
            Handle = new WindowInteropHelper(this).Handle;
            WindowTools.MakeOverlay(Handle, clickThrough);
            if (!DevFlags.ShowSarajInCapture)
            {
                WindowTools.ExcludeFromCapture(Handle);
            }
        };
    }

    public IntPtr Handle { get; private set; }

    /// <summary>Physical pixels per WPF unit on this window's display.</summary>
    public double Scale => VisualTreeHelper.GetDpi(this).DpiScaleX;

    public bool ClickThrough => clickThrough;

    /// <summary>Shows the window (without activating it) at a place in physical pixels.</summary>
    public void ShowAt(PixelRect bounds)
    {
        if (!IsVisible)
        {
            // A first guess in WPF units; SetBounds below puts it exactly, in pixels.
            Left = bounds.Left;
            Top = bounds.Top;
            Width = Math.Max(1, bounds.Width);
            Height = Math.Max(1, bounds.Height);
            Show();
        }

        WindowTools.SetBounds(Handle, bounds);
    }
}

/// <summary>One per display with drawings: transparent, click-through, covering the whole display.</summary>
internal sealed class OverlayWindow : OverlayWindowBase
{
    private readonly Canvas canvas = new() { IsHitTestVisible = false };

    public OverlayWindow(DisplayInfo display)
        : base(clickThrough: true)
    {
        Display = display;
        Title = "Saraj overlay";
        IsHitTestVisible = false;
        Content = canvas;
    }

    public DisplayInfo Display { get; private set; }

    /// <summary>Draws the items for this display. Returns where each landed, for the X buttons.</summary>
    public Dictionary<string, PixelRect> Draw(DisplayInfo display, IReadOnlyList<OverlayItem> items, bool glow)
    {
        Display = display;
        ShowAt(display.Bounds);
        var scale = Scale;
        canvas.RenderTransform = new ScaleTransform(1 / scale, 1 / scale); // canvas units are physical pixels
        return OverlayRenderer.Render(canvas, items, display.Bounds, scale, glow);
    }
}

/// <summary>The X at a drawing's top-left corner: a tiny clickable window, since the overlay lets clicks through.</summary>
internal sealed class CloseButtonWindow : OverlayWindowBase
{
    public const double Size = 22;

    public CloseButtonWindow(string id, Action<string> close)
        : base(clickThrough: false)
    {
        Id = id;
        Title = "Close drawing";
        Width = Size;
        Height = Size;
        Cursor = Cursors.Hand;
        ToolTip = "Remove this drawing";
        AutomationProperties.SetName(this, $"Remove drawing {id}");
        Content = new Border
        {
            Width = Size,
            Height = Size,
            CornerRadius = new CornerRadius(Size / 2),
            Background = OverlayRenderer.Brush(OverlayColor.Indigo),
            BorderBrush = OverlayRenderer.Brush(OverlayColor.Saffron),
            BorderThickness = new Thickness(1.5),
            Child = new TextBlock
            {
                Text = "✕",
                FontSize = 11,
                Foreground = OverlayRenderer.Brush("#F5F3FF"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        MouseLeftButtonUp += (_, _) => close(id);
    }

    public string Id { get; }

    /// <summary>Puts the X on the drawing's top-left corner, in physical pixels.</summary>
    public void PlaceAt(PixelRect itemBounds, double scale)
    {
        var size = (int)Math.Round(Size * scale);
        ShowAt(new PixelRect(itemBounds.Left - (size / 2), itemBounds.Top - (size / 2), size, size));
    }
}

/// <summary>What the badge shows.</summary>
internal enum BadgeState
{
    Hidden,
    Listening,
    Thinking,
    Acting,
    Paused,
}

/// <summary>Saraj's activity badge: a small hexagon on the top edge of the display you're working on.</summary>
internal sealed class BadgeWindow : OverlayWindowBase
{
    private const double Size = 30;
    private readonly Polygon hexagon;
    private BadgeState state = BadgeState.Hidden;

    public BadgeWindow()
        : base(clickThrough: true)
    {
        Title = "Saraj activity";
        Width = Size;
        Height = Size;
        hexagon = new Polygon
        {
            Points = [new(15, 1), new(27.1, 8), new(27.1, 22), new(15, 29), new(2.9, 22), new(2.9, 8)],
            Stroke = OverlayRenderer.Brush(OverlayColor.Indigo),
            StrokeThickness = 2,
        };
        var pointer = new Polygon
        {
            Points = [new(11, 8), new(11, 21), new(14, 18.2), new(16.3, 23), new(18.2, 22.1), new(16, 17.5), new(20.1, 17.3)],
            Fill = OverlayRenderer.Brush(OverlayColor.Indigo),
        };
        Content = new Grid { Children = { hexagon, pointer } };
    }

    public void Show(BadgeState next, DisplayInfo display)
    {
        if (next == BadgeState.Hidden)
        {
            Hide();
            state = next;
            return;
        }

        var size = (int)Math.Round(Size * display.Scale);
        ShowAt(new PixelRect(display.Bounds.Left + (int)(display.Bounds.Width * 0.75), display.Bounds.Top + (int)(6 * display.Scale), size, size));
        if (next == state)
        {
            return;
        }

        state = next;
        hexagon.Fill = OverlayRenderer.Brush(next switch
        {
            BadgeState.Listening => OverlayColor.Mint,
            BadgeState.Paused => "#8D8A9E",
            _ => OverlayColor.Saffron,
        });
        AutomationProperties.SetName(this, $"Saraj is {next.ToString().ToLowerInvariant()}");
        hexagon.BeginAnimation(OpacityProperty, next == BadgeState.Thinking
            ? new DoubleAnimation(1, 0.45, TimeSpan.FromMilliseconds(600)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever }
            : null);
    }
}
