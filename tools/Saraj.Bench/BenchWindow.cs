using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ellipse = System.Windows.Shapes.Ellipse;
using System.Windows.Threading;
using Saraj.Core;
using Saraj.Core.Bench;

namespace Saraj.Bench;

/// <summary>
/// Target practice for measuring how fast Saraj (or you) clicks what it sees. Grid: one target at a time appears in
/// a random cell after a short random wait; the time from appearing to the click is recorded. Moving: one target
/// drifts and bounces; every hit moves it somewhere new. Each run lasts 60 seconds and adds one line to the results
/// file. The targets are plain shapes, not controls, so they can only be found by looking at the screen.
/// </summary>
internal sealed class BenchWindow : Window
{
    public static readonly TimeSpan RunLength = TimeSpan.FromSeconds(60);
    private const double TargetSize = 56;
    private const double MovingSpeed = 160; // device-independent pixels a second

    private static readonly SolidColorBrush Indigo = new(Color.FromRgb(0x1E, 0x1B, 0x3A));
    private static readonly SolidColorBrush Panel = new(Color.FromRgb(0x2A, 0x26, 0x4F));
    private static readonly SolidColorBrush Saffron = new(Color.FromRgb(0xFF, 0x9F, 0x1C));
    private static readonly SolidColorBrush Text = new(Color.FromRgb(0xF4, 0xF1, 0xFF));
    private static readonly SolidColorBrush Dim = new(Color.FromRgb(0xB8, 0xB2, 0xD9));

    private readonly Canvas field = new() { Background = Indigo, ClipToBounds = true };
    private readonly Ellipse target = new() { Width = TargetSize, Height = TargetSize, Fill = Saffron, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly TextBlock status = new() { Foreground = Dim, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock countdown = new() { Foreground = Text, FontSize = 20, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly ComboBox who = new() { Width = 260, IsEditable = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly Button gridButton;
    private readonly Button movingButton;
    private readonly DispatcherTimer frame = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
    private readonly Random random = new();
    private readonly Stopwatch clock = new();
    private BenchScore? score;
    private TimeSpan nextTargetAt = TimeSpan.MaxValue;
    private Vector velocity;
    private Point position;

    public BenchWindow()
    {
        Title = "Saraj.Bench";
        Width = 1100;
        Height = 760;
        Background = Indigo;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        gridButton = Primary("Grid test (60 s)", (_, _) => Start(BenchMode.Grid));
        movingButton = Primary("Moving target (60 s)", (_, _) => Start(BenchMode.Moving));
        foreach (var label in new[] { "You", "Saraj, Gemini Live, Default", "Saraj, Gemini Live, Fastest", "Saraj, Claude" })
        {
            who.Items.Add(label);
        }

        who.SelectedIndex = 0;
        AutomationProperties.SetName(who, "Who is clicking");
        var open = Primary("Results file", (_, _) => OpenResults());
        open.Margin = new Thickness(12, 0, 0, 0);
        movingButton.Margin = new Thickness(8, 0, 0, 0);

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 14, 10) };
        bar.Children.Add(gridButton);
        bar.Children.Add(movingButton);
        bar.Children.Add(new TextBlock { Text = "Clicking:", Foreground = Dim, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(18, 0, 0, 0) });
        bar.Children.Add(who);
        bar.Children.Add(open);
        bar.Children.Add(countdown);

        var top = new DockPanel { Background = Panel };
        DockPanel.SetDock(bar, Dock.Top);
        top.Children.Add(bar);
        top.Children.Add(new Border { Padding = new Thickness(0, 0, 14, 10), Child = status });

        field.Children.Add(target);
        field.MouseLeftButtonDown += OnFieldClick;
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(field);
        Content = root;

        status.Text = "Choose a test. To measure Saraj, start a test, then ask Saraj: \"Click the orange circle each time it appears, until it stops appearing.\" " +
                      "Esc stops a run early. Results are added to " + AppPaths.BenchResultsFile + ".";
        frame.Tick += (_, _) => OnFrame();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && score is not null)
            {
                Finish(stoppedEarly: true);
            }
        };
    }

    private static Button Primary(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Padding = new Thickness(14, 6, 14, 6), Background = Saffron, Foreground = Indigo, FontWeight = FontWeights.SemiBold, BorderThickness = new Thickness(0) };
        button.Click += click;
        return button;
    }

    private void Start(BenchMode mode)
    {
        score = new BenchScore(mode);
        gridButton.IsEnabled = movingButton.IsEnabled = false;
        clock.Restart();
        target.Visibility = Visibility.Collapsed;
        if (mode == BenchMode.Grid)
        {
            nextTargetAt = TimeSpan.FromMilliseconds(random.Next(600, 1200));
        }
        else
        {
            PlaceAtRandom();
            var angle = random.NextDouble() * Math.PI * 2;
            velocity = new Vector(Math.Cos(angle), Math.Sin(angle)) * MovingSpeed;
            ShowTarget();
        }

        status.Text = mode == BenchMode.Grid
            ? "Grid: click the orange circle as soon as it appears. Esc stops."
            : "Moving: click the orange circle as often as you can. Esc stops.";
        frame.Start();
    }

    private void OnFrame()
    {
        if (score is null)
        {
            return;
        }

        var now = clock.Elapsed;
        var left = RunLength - now;
        countdown.Text = $"{Math.Max(0, left.TotalSeconds):0} s   hits {score.Hits}";
        if (left <= TimeSpan.Zero)
        {
            Finish(stoppedEarly: false);
            return;
        }

        if (score.Mode == BenchMode.Grid && now >= nextTargetAt)
        {
            nextTargetAt = TimeSpan.MaxValue;
            PlaceInGridCell();
            ShowTarget();
        }
        else if (score.Mode == BenchMode.Moving && target.Visibility == Visibility.Visible)
        {
            Move(frame.Interval.TotalSeconds);
        }
    }

    private void OnFieldClick(object sender, MouseButtonEventArgs e)
    {
        if (score is null)
        {
            return;
        }

        var at = clock.Elapsed;
        var click = e.GetPosition(field);
        var center = new Point(position.X + (TargetSize / 2), position.Y + (TargetSize / 2));
        if (target.Visibility != Visibility.Visible || (click - center).Length > TargetSize / 2)
        {
            score.Miss();
            return;
        }

        var ms = score.Hit(at);
        status.Text = $"Hit in {ms:0} ms.";
        if (score.Mode == BenchMode.Grid)
        {
            target.Visibility = Visibility.Collapsed;
            nextTargetAt = at + TimeSpan.FromMilliseconds(random.Next(400, 1200));
        }
        else
        {
            PlaceAtRandom();
            ShowTarget();
        }
    }

    private void ShowTarget()
    {
        Canvas.SetLeft(target, position.X);
        Canvas.SetTop(target, position.Y);
        target.Visibility = Visibility.Visible;
        score?.Shown(clock.Elapsed);
    }

    /// <summary>A random cell of a 6 × 4 grid.</summary>
    private void PlaceInGridCell()
    {
        const int columns = 6;
        const int rows = 4;
        var cellWidth = field.ActualWidth / columns;
        var cellHeight = field.ActualHeight / rows;
        var cell = random.Next(columns * rows);
        position = new Point(((cell % columns) * cellWidth) + ((cellWidth - TargetSize) / 2), ((cell / columns) * cellHeight) + ((cellHeight - TargetSize) / 2));
    }

    private void PlaceAtRandom() =>
        position = new Point(random.NextDouble() * Math.Max(1, field.ActualWidth - TargetSize), random.NextDouble() * Math.Max(1, field.ActualHeight - TargetSize));

    private void Move(double seconds)
    {
        var next = position + (velocity * seconds);
        var maxX = Math.Max(0, field.ActualWidth - TargetSize);
        var maxY = Math.Max(0, field.ActualHeight - TargetSize);
        if (next.X < 0 || next.X > maxX)
        {
            velocity.X = -velocity.X;
            next.X = Math.Clamp(next.X, 0, maxX);
        }

        if (next.Y < 0 || next.Y > maxY)
        {
            velocity.Y = -velocity.Y;
            next.Y = Math.Clamp(next.Y, 0, maxY);
        }

        position = next;
        Canvas.SetLeft(target, position.X);
        Canvas.SetTop(target, position.Y);
    }

    private void Finish(bool stoppedEarly)
    {
        frame.Stop();
        var result = score!.Result(clock.Elapsed < RunLength ? clock.Elapsed : RunLength);
        score = null;
        target.Visibility = Visibility.Collapsed;
        gridButton.IsEnabled = movingButton.IsEnabled = true;
        countdown.Text = "";

        var label = string.IsNullOrWhiteSpace(who.Text) ? "unnamed" : who.Text.Trim();
        var line = result.ToLine(DateTimeOffset.Now, label) + (stoppedEarly ? "\tstopped early" : "");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.BenchResultsFile)!);
            File.AppendAllText(AppPaths.BenchResultsFile, line + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            line += $" (not saved: {ex.Message})";
        }

        status.Text = $"{label}, {result.Mode}: {result.Hits} hits of {result.Shown} targets, {result.Misses} misses, {result.HitsPerMinute:0.0} a minute. " +
                      (result.MedianMs is { } median ? $"Median {median:0} ms, 90th percentile {result.P90Ms:0} ms, best {result.BestMs:0} ms." : "No hits.") +
                      (stoppedEarly ? " (Stopped early.)" : "");
    }

    private static void OpenResults()
    {
        if (File.Exists(AppPaths.BenchResultsFile))
        {
            Process.Start(new ProcessStartInfo(AppPaths.BenchResultsFile) { UseShellExecute = true })?.Dispose();
        }
    }
}

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var app = new Application();
        app.Run(new BenchWindow());
    }
}
