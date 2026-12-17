using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Saraj.Core.Actions;
using Saraj.Core.Layout;
using Saraj.Core.Overlay;

namespace Saraj.App.Overlay;

/// <summary>
/// Turns overlay items into WPF shapes on a canvas whose units are physical pixels from the display's top-left.
/// Text is sized for the display's scaling, then measured and kept inside the display. Returns where each item
/// ended up, in screen pixels, for its X button.
/// </summary>
internal static class OverlayRenderer
{
    public static Dictionary<string, PixelRect> Render(Canvas canvas, IReadOnlyList<OverlayItem> items, PixelRect display, double scale, bool glow)
    {
        canvas.Children.Clear();
        canvas.Width = display.Width;
        canvas.Height = display.Height;
        var placed = new Dictionary<string, PixelRect>();
        if (glow)
        {
            canvas.Children.Add(new Border
            {
                Width = display.Width,
                Height = display.Height,
                BorderThickness = new Thickness(4 * scale),
                BorderBrush = Brush(OverlayColor.WithAlpha(OverlayColor.Saffron, 0.75)),
                IsHitTestVisible = false,
            });
        }

        foreach (var item in items)
        {
            var element = Build(item, scale, new ScreenPoint(display.Left, display.Top));
            var bounds = item.Bounds;
            double left = bounds.Left - display.Left;
            double top = bounds.Top - display.Top;
            if (item is TextItem or PanelItem or DiagramItem)
            {
                // Text is laid out by WPF at the display's scale: measure it, then keep it on the display.
                element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var (w, h) = (element.DesiredSize.Width, element.DesiredSize.Height);
                left = Math.Clamp(left, 8, Math.Max(8, display.Width - w - 8));
                top = Math.Clamp(top, 8, Math.Max(8, display.Height - h - 8));
                bounds = new PixelRect(display.Left + (int)left, display.Top + (int)top, (int)w, (int)h);
            }
            else if (item is PointerItem or ArrowItem or PathItem or CircleItem or BoxItem)
            {
                left = 0;
                top = 0; // these draw in display coordinates directly
            }

            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            canvas.Children.Add(element);
            placed[item.Id] = bounds;
        }

        return placed;
    }

    private static FrameworkElement Build(OverlayItem item, double scale, ScreenPoint o) => item switch
    {
        CircleItem c => Circle(c, scale, o),
        BoxItem b => Box(b, scale, o),
        ArrowItem a => Arrow(a, scale, o),
        PathItem p => Freehand(p, scale, o),
        TextItem t => TextBox(t, scale),
        PanelItem p => Panel(p, scale),
        DiagramItem d => Diagram(d, scale),
        PointerItem p => Pointer(p, scale, o),
        _ => new Canvas(),
    };

    /// <summary>Shapes drawn in display coordinates: a canvas the size of nothing, holding children at absolute spots.</summary>
    private static Canvas Absolute(params UIElement[] children)
    {
        var holder = new Canvas { IsHitTestVisible = false };
        foreach (var child in children)
        {
            holder.Children.Add(child);
        }

        return holder;
    }

    private static Canvas Circle(CircleItem c, double scale, ScreenPoint o)
    {
        var ring = new Ellipse
        {
            Width = c.Radius * 2,
            Height = c.Radius * 2,
            Stroke = Brush(c.Color),
            StrokeThickness = 4 * scale,
            Effect = Glow(c.Color),
        };
        Place(ring, c.Center.X - c.Radius - o.X, c.Center.Y - c.Radius - o.Y);
        return Absolute(ring);
    }

    private static Canvas Box(BoxItem b, double scale, ScreenPoint o)
    {
        var rect = new Rectangle
        {
            Width = b.Rect.Width,
            Height = b.Rect.Height,
            Stroke = Brush(b.Color),
            StrokeThickness = 3 * scale,
            Fill = Brush(OverlayColor.WithAlpha(b.Color, 0.15)),
            RadiusX = 6 * scale,
            RadiusY = 6 * scale,
        };
        Place(rect, b.Rect.Left - o.X, b.Rect.Top - o.Y);
        return Absolute(rect);
    }

    private static Canvas Arrow(ArrowItem a, double scale, ScreenPoint o) =>
        Absolute(ArrowShapes(a.From.X - o.X, a.From.Y - o.Y, a.To.X - o.X, a.To.Y - o.Y, a.Color, 4 * scale, 18 * scale));

    private static Canvas Freehand(PathItem p, double scale, ScreenPoint o)
    {
        var line = new Polyline
        {
            Points = new PointCollection(p.Points.Select(pt => new Point(pt.X - o.X, pt.Y - o.Y))),
            Stroke = Brush(p.Color),
            StrokeThickness = 4 * scale,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        };
        return Absolute(line);
    }

    private static Border TextBox(TextItem t, double scale) => new()
    {
        Background = Brush(t.Style.Background),
        CornerRadius = new CornerRadius((t.IsNote ? 4 : 10) * scale),
        Padding = new Thickness(12 * scale, 8 * scale, 12 * scale, 8 * scale),
        MaxWidth = Math.Max(t.Rect.Width * scale, 120 * scale),
        Effect = t.IsNote ? new DropShadowEffect { BlurRadius = 10, ShadowDepth = 3, Opacity = 0.4 } : null,
        Child = new TextBlock
        {
            Text = t.Text,
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brush(t.Style.TextColor),
            FontSize = t.Style.FontSize * scale,
            FontFamily = new FontFamily("Segoe UI"),
        },
    };

    private static Border Panel(PanelItem p, double scale)
    {
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock
        {
            Text = p.Title,
            FontWeight = FontWeights.SemiBold,
            FontSize = p.Style.FontSize * 1.15 * scale,
            Foreground = Brush(p.Style.TextColor),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 6 * scale),
        });
        foreach (var raw in p.Body.ReplaceLineEndings("\n").Split('\n'))
        {
            var line = raw.TrimEnd();
            var bullet = line.StartsWith("- ", StringComparison.Ordinal) || line.StartsWith("• ", StringComparison.Ordinal);
            stack.Children.Add(new TextBlock
            {
                Text = bullet ? "•  " + line[2..] : line,
                FontSize = p.Style.FontSize * scale,
                Foreground = Brush(p.Style.TextColor),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(bullet ? 6 * scale : 0, 1 * scale, 0, 1 * scale),
            });
        }

        return new Border
        {
            Background = Brush(p.Style.Background),
            BorderBrush = Brush(OverlayColor.Saffron),
            BorderThickness = new Thickness(0, 3 * scale, 0, 0),
            CornerRadius = new CornerRadius(10 * scale),
            Padding = new Thickness(14 * scale, 10 * scale, 14 * scale, 12 * scale),
            Width = p.Rect.Width * scale,
            Child = stack,
        };
    }

    private static Border Diagram(DiagramItem d, double scale)
    {
        var area = new Canvas { Width = d.Layout.Width * scale, Height = d.Layout.Height * scale };
        foreach (var link in d.Layout.Links)
        {
            foreach (var shape in ArrowShapes(link.Start.X * scale, link.Start.Y * scale, link.End.X * scale, link.End.Y * scale, OverlayColor.Mint, 2.5 * scale, 11 * scale))
            {
                area.Children.Add(shape);
            }
        }

        foreach (var node in d.Layout.Nodes)
        {
            var box = new Border
            {
                Width = node.Box.Width * scale,
                Height = node.Box.Height * scale,
                Background = Brush(OverlayColor.WithAlpha(OverlayColor.Indigo, 0.95)),
                BorderBrush = Brush(OverlayColor.Saffron),
                BorderThickness = new Thickness(2 * scale),
                CornerRadius = new CornerRadius(8 * scale),
                Child = new TextBlock
                {
                    Text = node.Label,
                    Foreground = Brush(d.Style.TextColor),
                    FontSize = d.Style.FontSize * 0.95 * scale,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6 * scale, 0, 6 * scale, 0),
                },
            };
            Canvas.SetLeft(box, node.Box.Left * scale);
            Canvas.SetTop(box, node.Box.Top * scale);
            area.Children.Add(box);
        }

        return new Border
        {
            Background = Brush(d.Style.Background),
            CornerRadius = new CornerRadius(12 * scale),
            Padding = new Thickness(16 * scale),
            Child = area,
        };
    }

    private static Canvas Pointer(PointerItem p, double scale, ScreenPoint o)
    {
        var at = new Point(p.At.X - o.X, p.At.Y - o.Y);
        var radius = PointerItem.Ring * scale;
        var ring = new Ellipse
        {
            Width = radius * 2,
            Height = radius * 2,
            Stroke = Brush(OverlayColor.Saffron),
            StrokeThickness = 5 * scale,
            Effect = Glow(OverlayColor.Saffron),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new ScaleTransform(1, 1),
        };
        Place(ring, at.X - radius, at.Y - radius);

        // A few gentle pulses to catch the eye, then it holds still (animating a full-screen overlay costs CPU).
        var pulse = new DoubleAnimation(1, 1.3, TimeSpan.FromMilliseconds(450)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(3) };
        ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

        // The arrow comes from the upper left, or the lower right near the top-left corner of the display.
        var dir = at.X < 160 * scale || at.Y < 160 * scale ? 1 : -1;
        var tail = new Point(at.X + (dir * 110 * scale), at.Y + (dir * 90 * scale));
        var tip = new Point(at.X + (dir * radius * 0.85), at.Y + (dir * radius * 0.85));
        var children = new List<UIElement> { ring };
        children.AddRange(ArrowShapes(tail.X, tail.Y, tip.X, tip.Y, OverlayColor.Saffron, 4 * scale, 16 * scale));
        if (!string.IsNullOrEmpty(p.Label))
        {
            var label = new Border
            {
                Background = Brush(OverlayStyle.Default.Background),
                CornerRadius = new CornerRadius(6 * scale),
                Padding = new Thickness(8 * scale, 4 * scale, 8 * scale, 4 * scale),
                Child = new TextBlock { Text = p.Label, Foreground = Brush(OverlayStyle.Default.TextColor), FontSize = 15 * scale, FontWeight = FontWeights.SemiBold },
            };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Place(label, dir > 0 ? tail.X - 6 * scale : tail.X - label.DesiredSize.Width + (6 * scale), dir > 0 ? tail.Y : tail.Y - label.DesiredSize.Height);
            children.Add(label);
        }

        return Absolute([.. children]);
    }

    /// <summary>A line with a filled head at the end.</summary>
    private static UIElement[] ArrowShapes(double x1, double y1, double x2, double y2, string color, double thickness, double head)
    {
        var angle = Math.Atan2(y2 - y1, x2 - x1);
        var back = new Point(x2 - (head * Math.Cos(angle)), y2 - (head * Math.Sin(angle)));
        var left = new Point(back.X + (head * 0.5 * Math.Sin(angle)), back.Y - (head * 0.5 * Math.Cos(angle)));
        var right = new Point(back.X - (head * 0.5 * Math.Sin(angle)), back.Y + (head * 0.5 * Math.Cos(angle)));
        return
        [
            new Line { X1 = x1, Y1 = y1, X2 = back.X, Y2 = back.Y, Stroke = Brush(color), StrokeThickness = thickness, StrokeStartLineCap = PenLineCap.Round },
            new Polygon { Points = [new Point(x2, y2), left, right], Fill = Brush(color) },
        ];
    }

    private static void Place(UIElement element, double left, double top)
    {
        Canvas.SetLeft(element, left);
        Canvas.SetTop(element, top);
    }

    private static DropShadowEffect Glow(string color) => new() { Color = (Color)ColorConverter.ConvertFromString(color), BlurRadius = 12, ShadowDepth = 0, Opacity = 0.8 };

    public static SolidColorBrush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
