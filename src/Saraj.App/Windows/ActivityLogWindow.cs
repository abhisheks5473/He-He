using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Saraj.Core;
using Saraj.Core.Logging;

namespace Saraj.App.Windows;

/// <summary>The activity log: what Saraj did or was stopped from doing, newest first. No typed text or transcripts.</summary>
internal sealed class ActivityLogWindow : SarajWindow
{
    private readonly ListBox list;
    private readonly TextBlock summary;
    private readonly Func<int> clear;
    private readonly int retentionDays;

    /// <param name="clear">Deletes the log files after you confirm; returns how many.</param>
    public ActivityLogWindow(Func<int> clear, int retentionDays)
        : base("Saraj activity log", 760, 560, "activity log window")
    {
        this.clear = clear;
        this.retentionDays = retentionDays;
        summary = Body("");
        list = new ListBox
        {
            Background = Brush("Saraj.RaisedBrush"),
            Foreground = Brush("Saraj.TextBrush"),
            BorderBrush = Brush("Saraj.LineBrush"),
            FontFamily = new System.Windows.Media.FontFamily("Consolas"),
            FontSize = 12.5,
            Margin = new Thickness(0, 10, 0, 10),
        };
        System.Windows.Automation.AutomationProperties.SetName(list, "Activity log entries");

        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(PrimaryButton("Refresh", (_, _) => Load()));
        var clearButton = PrimaryButton("Clear logs…", (_, _) => OnClear());
        clearButton.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(clearButton);

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 16) };
        DockPanel.SetDock(summary, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(summary);
        root.Children.Add(buttons);
        root.Children.Add(list);
        Content = root;
        Loaded += (_, _) => Load();
    }

    private void Load()
    {
        var entries = ActivityLog.Read(AppPaths.LogDirectory);
        list.ItemsSource = entries.Select(e => string.Create(CultureInfo.CurrentCulture, $"{e.Time:d MMM HH:mm:ss}  {e.Message}")).ToList();
        summary.Text = $"{entries.Count} entries from the last {retentionDays} days (Settings → Privacy changes how long logs are kept). The log records actions, safety rules, reviews and your answers, pauses and stops, drawings and memory changes. It never holds typed text, transcripts or keys.";
    }

    private void OnClear()
    {
        var answer = MessageBox.Show(
            this,
            "Delete all of Saraj's log files, including this activity log? This can't be undone.",
            "Clear logs",
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        if (answer != MessageBoxResult.OK)
        {
            return;
        }

        var deleted = clear();
        Load();
        summary.Text = $"Deleted {deleted} log file{(deleted == 1 ? "" : "s")}. " + summary.Text;
    }
}
