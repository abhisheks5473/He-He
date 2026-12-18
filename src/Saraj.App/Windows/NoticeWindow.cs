using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Saraj.Platform.Windowing;

namespace Saraj.App.Windows;

/// <summary>
/// A short notice in the bottom-right corner of the main display, above the taskbar. It doesn't take focus, closes
/// by itself after 20 seconds, and can be closed with its X. A new notice replaces the one on show.
/// </summary>
internal sealed class NoticeWindow : Window
{
    public static readonly TimeSpan ShowFor = TimeSpan.FromSeconds(20);

    private static NoticeWindow? current;
    private readonly DispatcherTimer timer;

    private NoticeWindow(string title, string text)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        Width = 380;
        SizeToContent = SizeToContent.Height;
        Title = "Saraj notice";
        AutomationProperties.SetName(this, "Saraj notice");

        var close = new Button
        {
            Content = new TextBlock { FontFamily = (FontFamily)FindResource("Saraj.IconFont"), FontSize = 10, Text = "\uE711" },
            Style = (Style)FindResource("Saraj.IconButton"),
            VerticalAlignment = VerticalAlignment.Top,
            ToolTip = "Close",
        };
        AutomationProperties.SetName(close, "Close the notice");
        close.Click += (_, _) => Close();
        DockPanel.SetDock(close, Dock.Right);

        var body = new StackPanel { Margin = new Thickness(0, 2, 6, 0) };
        body.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 14, Foreground = (Brush)FindResource("Saraj.SaffronBrush"), TextWrapping = TextWrapping.Wrap });
        var message = new TextBlock { Text = text, Margin = new Thickness(0, 3, 0, 0), FontSize = 13, Foreground = (Brush)FindResource("Saraj.TextBrush"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(message, AutomationLiveSetting.Polite);
        body.Children.Add(message);

        var dock = new DockPanel();
        dock.Children.Add(close);
        dock.Children.Add(body);
        Content = new Border
        {
            Margin = new Thickness(10),
            Padding = new Thickness(14, 10, 8, 12),
            CornerRadius = new CornerRadius(12),
            Background = (Brush)FindResource("Saraj.PanelBrush"),
            BorderBrush = (Brush)FindResource("Saraj.SaffronBrush"),
            BorderThickness = new Thickness(1),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 14, ShadowDepth = 2, Opacity = 0.5, Color = Colors.Black },
            Child = dock,
        };

        timer = new DispatcherTimer { Interval = ShowFor };
        timer.Tick += (_, _) => Close();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowTools.MakeOverlay(hwnd, clickThrough: false);
            CaptureGuard.Apply(hwnd, "notice");
        };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 8;
            Top = area.Bottom - ActualHeight - 8;
            timer.Start();
        };
        Closed += (_, _) =>
        {
            timer.Stop();
            if (ReferenceEquals(current, this))
            {
                current = null;
            }
        };
    }

    /// <summary>Shows a notice. Call on the UI thread.</summary>
    public static void Show(string title, string text)
    {
        current?.Close();
        current = new NoticeWindow(title, text);
        current.Show();
    }
}
