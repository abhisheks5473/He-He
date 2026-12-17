using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Saraj.App.Overlay;
using Saraj.Core.Overlay;

namespace Saraj.App.Windows;

/// <summary>
/// "How Saraj works": a short, pre-scripted demo on a pretend desktop drawn inside this window. It never looks at
/// your screen or opens the microphone. Left and Right step through it, Space pauses or plays, R starts again.
/// </summary>
internal sealed class HowItWorksWindow : SarajWindow
{
    private static readonly (string Caption, Action<Scene> Show)[] Steps =
    [
        ("Press Win+Alt+Space from any app. Saraj's panel opens at the top of the screen.", s => s.Panel(true)),
        ("Say what you want, or type it: \"Turn on dark mode.\" The badge turns mint while Saraj listens.", s => s.Badge(OverlayColor.Mint, pulse: false).Words("Turn on dark mode")),
        ("Saraj thinks about what it sees on your screen. The badge pulses.", s => s.Badge(OverlayColor.Saffron, pulse: true)),
        ("It opens Settings for you.", s => s.Settings(true).Badge(OverlayColor.Saffron, pulse: false).Glow(true)),
        ("It points at the setting first, so you can follow along.", s => s.Pointer(true)),
        ("Then it clicks. The badge stays solid saffron while Saraj acts, with a glow around the screen.", s => s.Pointer(false).Cursor(true).Toggle(true)),
        ("Before it sends, posts, buys, pays or deletes anything, Saraj asks you first.", s => s.Review(true)),
        ("Your mouse and keyboard always win: move them and Saraj pauses at once. Stop or Esc Esc ends a task.", s => s.Review(false).Glow(false).Badge("#8D8A9E", pulse: false).Cursor(false)),
        ("Ask \"where is…\" any time and Saraj points instead of clicking. That's teach mode: you do the clicking.", s => s.Pointer(true).Badge(OverlayColor.Mint, pulse: false)),
    ];

    private readonly Scene scene = new();
    private readonly TextBlock caption;
    private readonly TextBlock counter;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(4.5) };
    private int step = -1;

    public HowItWorksWindow()
        : base("How Saraj works", 800, 640, "demo window")
    {
        ResizeMode = ResizeMode.NoResize;
        caption = new TextBlock { FontSize = 17, TextWrapping = TextWrapping.Wrap, Foreground = Brush("Saraj.TextBrush"), MinHeight = 52, Margin = new Thickness(0, 14, 0, 6) };
        System.Windows.Automation.AutomationProperties.SetLiveSetting(caption, System.Windows.Automation.AutomationLiveSetting.Polite);
        counter = new TextBlock { Style = Themed("Saraj.Body") };
        var help = Body("← → step   ·   Space pause or play   ·   R start again   ·   Esc close. This demo never uses your screen or microphone.");

        var root = new StackPanel { Margin = new Thickness(24, 18, 24, 18) };
        root.Children.Add(new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = scene.Root, BorderBrush = Brush("Saraj.LineBrush"), BorderThickness = new Thickness(1) });
        root.Children.Add(caption);
        root.Children.Add(counter);
        root.Children.Add(help);
        Content = root;

        timer.Tick += (_, _) => Go(step + 1 < Steps.Length ? step + 1 : step, stopAtEnd: true);
        KeyDown += OnKey;
        Loaded += (_, _) =>
        {
            Go(0);
            timer.Start();
            Focus();
        };
        Closed += (_, _) => timer.Stop();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right:
                timer.Stop();
                Go(Math.Min(step + 1, Steps.Length - 1));
                break;
            case Key.Left:
                timer.Stop();
                Go(Math.Max(step - 1, 0));
                break;
            case Key.Space:
                if (timer.IsEnabled)
                {
                    timer.Stop();
                }
                else
                {
                    timer.Start();
                }

                break;
            case Key.R:
                Go(0);
                timer.Start();
                break;
            case Key.Escape:
                Close();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    /// <summary>Shows a step: the scene is rebuilt from the start up to that step, so going back works too.</summary>
    private void Go(int index, bool stopAtEnd = false)
    {
        step = index;
        scene.Reset();
        for (var i = 0; i <= index; i++)
        {
            Steps[i].Show(scene);
        }

        caption.Text = Steps[index].Caption;
        counter.Text = $"Step {index + 1} of {Steps.Length}{(timer.IsEnabled ? "" : "  (paused)")}";
        if (stopAtEnd && index == Steps.Length - 1)
        {
            timer.Stop();
        }
    }

    /// <summary>The pretend desktop: drawn with shapes, nothing taken from the real screen.</summary>
    private sealed class Scene
    {
        private readonly Border panel;
        private readonly TextBlock words;
        private readonly Polygon badge;
        private readonly Rectangle glow;
        private readonly Border settings;
        private readonly Border toggle;
        private readonly Ellipse knob;
        private readonly Canvas pointer;
        private readonly Path cursor;
        private readonly Border review;

        public Scene()
        {
            Root = new Canvas { Width = 710, Height = 380, Background = new LinearGradientBrush(Color.FromRgb(58, 70, 92), Color.FromRgb(34, 40, 58), 90) };
            Root.Children.Add(new Rectangle { Width = 710, Height = 34, Fill = new SolidColorBrush(Color.FromArgb(230, 22, 22, 30)) });
            Canvas.SetTop(Root.Children[^1], 346);

            words = new TextBlock { Foreground = OverlayRenderer.Brush("#F5F3FF"), FontSize = 14, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            panel = new Border
            {
                Width = 330,
                Height = 44,
                CornerRadius = new CornerRadius(14),
                Background = OverlayRenderer.Brush(OverlayColor.Indigo),
                BorderBrush = OverlayRenderer.Brush("#3A3560"),
                BorderThickness = new Thickness(1),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children = { Hexagon(OverlayColor.Saffron, 22, new Thickness(10, 0, 0, 0)), words },
                },
            };
            Place(panel, 190, 10);

            badge = Hexagon(OverlayColor.Mint, 20, new Thickness(0));
            Place(badge, 540, 4);

            settings = new Border
            {
                Width = 360,
                Height = 210,
                CornerRadius = new CornerRadius(8),
                Background = OverlayRenderer.Brush("#F3F3F5"),
                Child = new StackPanel
                {
                    Margin = new Thickness(18, 14, 18, 14),
                    Children =
                    {
                        new TextBlock { Text = "Settings  ›  Personalisation  ›  Colours", FontSize = 13, Foreground = Brushes.DimGray },
                        new TextBlock { Text = "Choose your mode", FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 18, 0, 8), Foreground = Brushes.Black },
                        new TextBlock { Text = "Dark mode", FontSize = 14, Foreground = Brushes.Black },
                    },
                },
            };
            Place(settings, 175, 86);

            knob = new Ellipse { Width = 14, Height = 14, Fill = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, 0, 4, 0) };
            toggle = new Border { Width = 44, Height = 22, CornerRadius = new CornerRadius(11), Background = Brushes.Gray, Child = knob };
            Place(toggle, 455, 192);

            pointer = new Canvas();
            var ring = new Ellipse { Width = 52, Height = 52, Stroke = OverlayRenderer.Brush(OverlayColor.Saffron), StrokeThickness = 4, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform() };
            Place(ring, 451, 177, pointer);
            pointer.Children.Add(new Line { X1 = 400, Y1 = 140, X2 = 450, Y2 = 180, Stroke = OverlayRenderer.Brush(OverlayColor.Saffron), StrokeThickness = 4 });
            var label = new Border
            {
                Background = OverlayRenderer.Brush(OverlayColor.Indigo),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 2, 6, 2),
                Child = new TextBlock { Text = "Dark mode", Foreground = OverlayRenderer.Brush("#F5F3FF"), FontWeight = FontWeights.SemiBold },
            };
            Place(label, 335, 118, pointer);
            var pulse = new DoubleAnimation(1, 1.25, TimeSpan.FromMilliseconds(500)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever };
            ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
            ring.RenderTransform.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

            cursor = new Path
            {
                Data = Geometry.Parse("M0,0 L0,18 L5,13 L9,21 L12,20 L8,12 L14,12 Z"),
                Fill = Brushes.White,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
            };
            Place(cursor, 470, 200);

            review = new Border
            {
                Width = 300,
                CornerRadius = new CornerRadius(8),
                Background = OverlayRenderer.Brush("#2A2650"),
                BorderBrush = OverlayRenderer.Brush(OverlayColor.Saffron),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 8, 12, 10),
                Child = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = "Saraj wants to", Foreground = OverlayRenderer.Brush("#B9B5D6"), FontSize = 12 },
                        new TextBlock { Text = "Click \"Send\" in Mail", Foreground = OverlayRenderer.Brush("#F5F3FF"), FontSize = 15, FontWeight = FontWeights.SemiBold },
                        new TextBlock { Text = "Approve (Enter)     Cancel (Esc)", Foreground = OverlayRenderer.Brush(OverlayColor.Saffron), Margin = new Thickness(0, 6, 0, 0) },
                    },
                },
            };
            Place(review, 205, 58);

            glow = new Rectangle { Width = 710, Height = 380, Stroke = OverlayRenderer.Brush(OverlayColor.WithAlpha(OverlayColor.Saffron, 0.8)), StrokeThickness = 4 };
            Root.Children.Add(glow);
            Root.Children.Add(pointer);
            Reset();
        }

        public Canvas Root { get; }

        public void Reset()
        {
            Panel(false);
            words.Text = "";
            badge.Visibility = Visibility.Collapsed;
            Glow(false).Settings(false).Toggle(false).Pointer(false).Cursor(false).Review(false);
        }

        public Scene Panel(bool on) => Set(panel, on);

        public Scene Words(string text)
        {
            words.Text = text;
            return this;
        }

        public Scene Badge(string color, bool pulse)
        {
            badge.Visibility = Visibility.Visible;
            badge.Fill = OverlayRenderer.Brush(color);
            badge.BeginAnimation(UIElement.OpacityProperty, pulse ? new DoubleAnimation(1, 0.4, TimeSpan.FromMilliseconds(550)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever } : null);
            return this;
        }

        public Scene Glow(bool on) => Set(glow, on);

        public Scene Settings(bool on)
        {
            Set(settings, on);
            return Set(toggle, on);
        }

        public Scene Toggle(bool on)
        {
            toggle.Background = on ? OverlayRenderer.Brush("#0067C0") : Brushes.Gray;
            knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            return this;
        }

        public Scene Pointer(bool on) => Set(pointer, on);

        public Scene Cursor(bool on) => Set(cursor, on);

        public Scene Review(bool on) => Set(review, on);

        private Scene Set(UIElement element, bool on)
        {
            element.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            return this;
        }

        private void Place(UIElement element, double left, double top, Canvas? into = null)
        {
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            (into ?? Root).Children.Add(element);
        }

        private static Polygon Hexagon(string color, double size, Thickness margin)
        {
            var s = size / 28;
            return new Polygon
            {
                Points = [new(14 * s, 1 * s), new(25.3 * s, 7.5 * s), new(25.3 * s, 20.5 * s), new(14 * s, 27 * s), new(2.7 * s, 20.5 * s), new(2.7 * s, 7.5 * s)],
                Fill = OverlayRenderer.Brush(color),
                Margin = margin,
                VerticalAlignment = VerticalAlignment.Center,
            };
        }
    }
}
