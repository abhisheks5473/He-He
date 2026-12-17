using System.Windows;
using System.Windows.Controls;
using Saraj.Core.Actions;

namespace Saraj.App.SettingsUi;

/// <summary>The Actions section: whether Saraj may act, how fast, and the live model's position convention.</summary>
internal sealed partial class SettingsWindow
{
    private static readonly (ActionSpeed Speed, string Label)[] SpeedChoices =
    [
        (ActionSpeed.Deliberate, "Deliberate: easy to follow"),
        (ActionSpeed.Balanced, "Balanced (default)"),
        (ActionSpeed.Fast, "Fast"),
    ];

    private static readonly (CoordinateSpace Space, string Label)[] PositionChoices =
    [
        (CoordinateSpace.Grid1000, "0–1000 grid over the frame (default)"),
        (CoordinateSpace.FramePixels, "Pixels in the frame"),
    ];

    private void LoadActionSettings()
    {
        var actions = controller.ActionSettings;
        ActionsBox.IsChecked = actions.Enabled;
        AutoResumeBox.IsChecked = actions.AutoResume;
        SecondCheckBox.IsChecked = actions.SecondCheck;
        KeepFocusBox.IsChecked = actions.KeepFocus;
        HandOffBox.Text = actions.HandOffCommand ?? "";
        foreach (var (speed, label) in SpeedChoices)
        {
            SpeedPicker.Items.Add(new ComboBoxItem { Content = label, Tag = speed });
        }

        SpeedPicker.SelectedItem = SpeedPicker.Items.OfType<ComboBoxItem>().First(i => (ActionSpeed)i.Tag == actions.Speed);
        foreach (var (space, label) in PositionChoices)
        {
            PositionsPicker.Items.Add(new ComboBoxItem { Content = label, Tag = space });
        }

        PositionsPicker.SelectedItem = PositionsPicker.Items.OfType<ComboBoxItem>().First(i => (CoordinateSpace)i.Tag == actions.LiveCoordinates);
        PositionsPicker.ToolTip = "How the live model gives screen positions in its tool calls. Change it only if Saraj's clicks land consistently off target.";
    }

    private async void OnSaveActions(object sender, RoutedEventArgs e)
    {
        var updated = controller.ActionSettings.Copy();
        updated.Enabled = ActionsBox.IsChecked == true;
        updated.AutoResume = AutoResumeBox.IsChecked == true;
        updated.SecondCheck = SecondCheckBox.IsChecked == true;
        updated.KeepFocus = KeepFocusBox.IsChecked == true;
        updated.HandOffCommand = HandOffBox.Text;
        updated.Speed = SpeedPicker.SelectedItem is ComboBoxItem { Tag: ActionSpeed speed } ? speed : ActionSpeed.Balanced;
        updated.LiveCoordinates = PositionsPicker.SelectedItem is ComboBoxItem { Tag: CoordinateSpace space } ? space : CoordinateSpace.Grid1000;
        if (!string.IsNullOrWhiteSpace(updated.HandOffCommand) && !updated.HandOffCommand.Contains(HandOffCommand.Placeholder, StringComparison.Ordinal))
        {
            ActionsNote.Text = $"The coding-agent command needs {HandOffCommand.Placeholder} where the task goes. Nothing was saved.";
            return;
        }

        await controller.UpdateActionSettingsAsync(updated);
        ActionsNote.Text = updated.Enabled
            ? "Saved. Saraj can act from the next question. Use the mouse or keyboard to pause it; Stop or Esc twice ends a task."
            : "Saved. Saraj will only look and talk.";
    }
}
