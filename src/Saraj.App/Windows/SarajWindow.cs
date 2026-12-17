using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Saraj.App.Tray;
using Saraj.Platform.Windowing;

namespace Saraj.App.Windows;

/// <summary>A plain Saraj window: dark, with a dark title bar, and kept out of screen capture like the rest.</summary>
internal abstract class SarajWindow : Window
{
    protected SarajWindow(string title, double width, double height, string captureName)
    {
        Title = title;
        Width = width;
        Height = height;
        MinWidth = Math.Min(width, 420);
        MinHeight = Math.Min(height, 320);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Brush("Saraj.IndigoBrush");
        Icon = IconFactory.CreateImageSource(32);
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            WindowTools.UseDarkTitleBar(hwnd);
            CaptureGuard.Apply(hwnd, captureName);
        };
    }

    protected Brush Brush(string key) => (Brush)FindResource(key);

    protected Style Themed(string key) => (Style)FindResource(key);

    protected TextBlock Body(string text) => new() { Text = text, Style = Themed("Saraj.Body"), TextWrapping = TextWrapping.Wrap };

    protected Button PrimaryButton(string text, RoutedEventHandler click)
    {
        var button = new Button { Content = text, Style = Themed("Saraj.PrimaryButton") };
        button.Click += click;
        return button;
    }
}
